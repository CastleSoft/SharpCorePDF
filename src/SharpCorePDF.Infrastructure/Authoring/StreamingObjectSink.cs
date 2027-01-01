using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// Writes the objects of a streaming document in order, asynchronously, while retaining only the
/// offset of each object for the cross-reference table.
/// </summary>
internal sealed class StreamingObjectSink : IPdfObjectSink, IDisposable
{
    private const int RawBatchBytes = 4 * 1024;
    private const int OffsetChunkShift = 6;
    private const int OffsetChunkSize = 1 << OffsetChunkShift;
    private const int OffsetChunkMask = OffsetChunkSize - 1;
    private static readonly byte[] StreamObjectFooter = "\nendstream\nendobj\n"u8.ToArray();

    private readonly StreamingPdfOutput output;
    private readonly List<(int Number, PdfObject Body)> pending = [];
    private readonly StreamingByteBuffer chunk = new();
    private readonly StreamingByteBuffer rawBatch = new();
    private readonly StagingStream staging;
    private readonly PdfOutputBuffer stagingOutput;
    private readonly List<long[]> offsetChunks = [new long[OffsetChunkSize]];
    private long rawBatchStart;
    private int lastObjectNumber;

    /// <summary>Initializes a new instance of the <see cref="StreamingObjectSink"/> class.</summary>
    /// <param name="output">The destination of the document.</param>
    public StreamingObjectSink(StreamingPdfOutput output)
    {
        this.output = output;
        staging = new StagingStream();
        stagingOutput = new PdfOutputBuffer(staging, 4096);
    }

    /// <summary>Gets the highest object number allocated.</summary>
    public int HighestObjectNumber => lastObjectNumber;

    /// <summary>Releases the reusable staging stream.</summary>
    public void Dispose() => staging.Dispose();

    /// <summary>Reserves the next object number.</summary>
    /// <returns>The reserved object number.</returns>
    public int AllocateObject() => ++lastObjectNumber;

    /// <summary>Queues an object to be written when the pending objects are flushed.</summary>
    /// <param name="objectNumber">The object number.</param>
    /// <param name="body">The object body.</param>
    public void WriteObject(int objectNumber, PdfObject body) => pending.Add((objectNumber, body));

    /// <summary>Writes every queued object to the destination and clears the queue.</summary>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>A task that completes when every queued object was written.</returns>
    public async Task FlushPendingAsync(CancellationToken cancellationToken)
    {
        foreach (var (number, body) in pending)
        {
            await WriteQueuedObjectAsync(number, body, cancellationToken).ConfigureAwait(false);
        }

        pending.Clear();
    }

    /// <summary>Writes a stream object whose body is already encoded, in bounded chunks.</summary>
    /// <param name="objectNumber">The object number.</param>
    /// <param name="body">The stream body.</param>
    /// <param name="flate">Whether the body is Flate compressed.</param>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>A task that completes when the object was written.</returns>
    public async Task WriteContentStreamAsync(
        int objectNumber,
        ReadOnlyMemory<byte> body,
        bool flate,
        CancellationToken cancellationToken)
    {
        RecordOffset(objectNumber);
        staging.Reset();
        stagingOutput.WriteInteger(objectNumber);
        stagingOutput.Write(" 0 obj\n<<"u8);

        if (flate)
        {
            stagingOutput.Write(" /Filter /FlateDecode"u8);
        }

        stagingOutput.Write(" /Length "u8);
        stagingOutput.WriteInteger(body.Length);
        stagingOutput.Write(" >>\nstream\n"u8);
        stagingOutput.Flush();
        await output.WriteChunkedAsync(staging.WrittenMemory, cancellationToken).ConfigureAwait(false);
        await output.WriteChunkedAsync(body, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(StreamObjectFooter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes a raw object body, without a stream, in bounded writes.</summary>
    /// <param name="objectNumber">The object number.</param>
    /// <param name="body">The serialized body between the object header and <c>endobj</c>.</param>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>A task that completes when the object was written.</returns>
    public async Task WriteRawObjectAsync(
        int objectNumber,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        RecordOffset(objectNumber);
        staging.Reset();
        stagingOutput.WriteInteger(objectNumber);
        stagingOutput.Write(" 0 obj\n"u8);
        stagingOutput.Write(body.Span);
        stagingOutput.Write("\nendobj\n"u8);
        stagingOutput.Flush();
        await output.WriteChunkedAsync(staging.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Appends one raw object to the completion batch, recording its offset immediately.</summary>
    /// <param name="objectNumber">The object number.</param>
    /// <param name="body">The serialized body between the object header and <c>endobj</c>.</param>
    public void WriteRawObject(int objectNumber, ReadOnlyMemory<byte> body)
    {
        if (rawBatch.Length == 0)
        {
            rawBatchStart = output.Length;
        }

        RecordOffset(objectNumber, rawBatchStart + rawBatch.Length);
        rawBatch.WriteInteger(objectNumber);
        rawBatch.WriteAscii(" 0 obj\n"u8);
        rawBatch.Write(body.Span);
        rawBatch.WriteAscii("\nendobj\n"u8);
    }

    /// <summary>Gets a value indicating whether the completion batch should be flushed now.</summary>
    public bool RawBatchFull => rawBatch.Length >= RawBatchBytes;

    /// <summary>Writes the pending completion batch in bounded chunks and resets it.</summary>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>A task that completes when the batch was written.</returns>
    public async Task FlushRawBatchAsync(CancellationToken cancellationToken)
    {
        if (rawBatch.Length == 0)
        {
            return;
        }

        await output.WriteChunkedAsync(rawBatch.WrittenMemory, cancellationToken).ConfigureAwait(false);
        rawBatch.Reset();
        rawBatchStart = output.Length;
    }

    /// <summary>Writes the page tree object, in chunks that keep the buffer bounded.</summary>
    /// <param name="objectNumber">The object number of the page tree.</param>
    /// <param name="pageNumbers">The object number of each page, in order.</param>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>A task that completes when the page tree was written.</returns>
    public async Task WritePageTreeAsync(
        int objectNumber,
        IReadOnlyList<int> pageNumbers,
        CancellationToken cancellationToken)
    {
        RecordOffset(objectNumber);
        staging.Reset();
        stagingOutput.WriteInteger(objectNumber);
        stagingOutput.Write(" 0 obj\n<< /Type /Pages /Kids ["u8);
        stagingOutput.Flush();
        await output.WriteChunkedAsync(staging.WrittenMemory, cancellationToken).ConfigureAwait(false);

        chunk.Reset();

        for (var index = 0; index < pageNumbers.Count; index++)
        {
            if (index > 0)
            {
                chunk.WriteByte((byte)' ');
            }

            chunk.WriteInteger(pageNumbers[index]);
            chunk.WriteAscii(" 0 R"u8);

            if (chunk.Length >= 1024)
            {
                await output.WriteChunkedAsync(chunk.WrittenMemory, cancellationToken).ConfigureAwait(false);
                chunk.Reset();
            }
        }

        chunk.WriteAscii("] /Count "u8);
        chunk.WriteInteger(pageNumbers.Count);
        chunk.WriteAscii(" >>\nendobj\n"u8);
        await output.WriteChunkedAsync(chunk.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the classic cross-reference table, trailer and closing startxref marker.</summary>
    /// <param name="startXref">The offset of the cross-reference table.</param>
    /// <param name="trailer">The trailer dictionary.</param>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>A task that completes when the trailer was written.</returns>
    public async Task WriteCrossReferenceAsync(
        long startXref,
        PdfDictionary trailer,
        CancellationToken cancellationToken)
    {
        var count = lastObjectNumber;

        for (var number = 1; number <= count; number++)
        {
            if (OffsetOf(number) == 0)
            {
                throw new InvalidOperationException($"The object {number} was allocated but never written.");
            }
        }

        chunk.Reset();
        chunk.WriteAscii("xref\n0 1\n0000000000 65535 f \n1 "u8);
        chunk.WriteInteger(count);
        chunk.WriteAscii("\n"u8);

        for (var number = 1; number <= count; number++)
        {
            chunk.WriteOffsetField(OffsetOf(number));
            chunk.WriteAscii(" 00000 n \n"u8);

            if (chunk.Length >= 1024)
            {
                await output.WriteChunkedAsync(chunk.WrittenMemory, cancellationToken).ConfigureAwait(false);
                chunk.Reset();
            }
        }

        await output.WriteChunkedAsync(chunk.WrittenMemory, cancellationToken).ConfigureAwait(false);

        staging.Reset();
        stagingOutput.Write("trailer\n"u8);
        PdfSerializer.WriteDictionary(trailer, stagingOutput);
        stagingOutput.Write("\nstartxref\n"u8);
        stagingOutput.WriteInteger(startXref);
        stagingOutput.Write("\n%%EOF\n"u8);
        stagingOutput.Flush();
        await output.WriteChunkedAsync(staging.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Appends a serialized dictionary to a small byte buffer.</summary>
    /// <param name="target">The buffer to append to.</param>
    /// <param name="dictionary">The dictionary to serialize.</param>
    public void AppendSerializedDictionary(StreamingByteBuffer target, PdfDictionary dictionary)
    {
        staging.Reset();
        PdfSerializer.WriteDictionary(dictionary, stagingOutput);
        stagingOutput.Flush();
        target.Write(staging.WrittenSpan);
    }

    private async Task WriteQueuedObjectAsync(
        int objectNumber,
        PdfObject body,
        CancellationToken cancellationToken)
    {
        RecordOffset(objectNumber);

        if (body is PdfStream stream)
        {
            staging.Reset();
            stagingOutput.WriteInteger(objectNumber);
            stagingOutput.Write(" 0 obj\n"u8);
            PdfSerializer.WriteStreamHeader(stream, stagingOutput, stream.Raw.Length);
            stagingOutput.Flush();
            await output.WriteChunkedAsync(staging.WrittenMemory, cancellationToken).ConfigureAwait(false);
            await output.WriteChunkedAsync(stream.Raw, cancellationToken).ConfigureAwait(false);
            await output.WriteAsync(StreamObjectFooter, cancellationToken).ConfigureAwait(false);
            return;
        }

        staging.Reset();
        stagingOutput.WriteInteger(objectNumber);
        stagingOutput.Write(" 0 obj\n"u8);
        PdfSerializer.Write(body, stagingOutput);
        stagingOutput.Write("\nendobj\n"u8);
        stagingOutput.Flush();
        await output.WriteChunkedAsync(staging.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    private void RecordOffset(int objectNumber) => RecordOffset(objectNumber, output.Length);

    private void RecordOffset(int objectNumber, long offset)
    {
        if (objectNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(objectNumber), objectNumber, "An object number must be positive.");
        }

        var chunkIndex = objectNumber >> OffsetChunkShift;

        while (offsetChunks.Count <= chunkIndex)
        {
            offsetChunks.Add(new long[OffsetChunkSize]);
        }

        offsetChunks[chunkIndex][objectNumber & OffsetChunkMask] = offset;
    }

    private long OffsetOf(int objectNumber)
    {
        var chunkIndex = objectNumber >> OffsetChunkShift;
        return chunkIndex < offsetChunks.Count ? offsetChunks[chunkIndex][objectNumber & OffsetChunkMask] : 0;
    }

    /// <summary>A tiny append-only stream over a reusable byte array.</summary>
    private sealed class StagingStream : Stream
    {
        private byte[] buffer = new byte[4096];
        private int count;

        public ReadOnlyMemory<byte> WrittenMemory => buffer.AsMemory(0, count);

        public ReadOnlySpan<byte> WrittenSpan => buffer.AsSpan(0, count);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => count;

        public override long Position
        {
            get => count;
            set => throw new NotSupportedException();
        }

        public void Reset() => count = 0;

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (count + buffer.Length > this.buffer.Length)
            {
                var size = this.buffer.Length;

                while (size < count + buffer.Length)
                {
                    size = checked(size * 2);
                }

                Array.Resize(ref this.buffer, size);
            }

            buffer.CopyTo(this.buffer.AsSpan(count));
            count += buffer.Length;
        }
    }
}
