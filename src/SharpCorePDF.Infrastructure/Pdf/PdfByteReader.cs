using System.Buffers;
using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Reads the bytes of a document into memory.
/// </summary>
/// <remarks>
/// The engine trades memory for simplicity on purpose: a document is read once, its objects are
/// resolved on demand from those bytes, and nothing is written until every source has been
/// understood. <see cref="PdfEngineOptions.MaxSourceBytes"/> is what keeps that trade safe. A source
/// whose length is known is read directly into its one exact array; an unknown-length stream is gathered
/// in pooled 1 MiB chunks and copied once into its exact array, so a huge input never leaves a huge
/// rented buffer parked in the shared pool.
/// </remarks>
internal static class PdfByteReader
{
    private const int ReadChunkSize = 1024 * 1024;
    private const string ByteUnit = "bytes";

    /// <summary>Reads a stream into a byte array.</summary>
    /// <param name="source">The stream to read; it is read from its current position to its end and is not disposed.</param>
    /// <param name="maxBytes">The largest number of bytes that is acceptable.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The bytes that were read.</returns>
    /// <exception cref="PdfSourceFormatException">The stream does not contain a PDF document, or it exceeds the configured limit.</exception>
    /// <remarks>
    /// When the stream is a <see cref="MemoryStream"/> that already owns the whole document as one
    /// array — the shape <c>PdfByteArraySource</c> hands in — those bytes are used as they are. A
    /// second copy of a document that is already in memory is the cost a cold extract used to pay
    /// before every page walk, and it is not paid here. Refusals for <paramref name="maxBytes"/> carry
    /// <c>LimitName = "MaxSourceBytes"</c> and <c>LimitValue</c> in <see cref="Exception.Data"/>.
    /// </remarks>
    public static async Task<byte[]> ReadAllAsync(
        Stream source,
        long maxBytes,
        string sourceName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (TryGetOwnedDocumentBytes(source, maxBytes, sourceName, out var owned))
        {
            return owned;
        }

        var length = TryGetLength(source);

        if (length > maxBytes)
        {
            throw PdfLimitInfo.Attach(
                new PdfSourceFormatException(
                    sourceName,
                    $"the document is {length} bytes long, which exceeds the configured limit of {maxBytes} bytes."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxSourceBytes,
                    Stage = PdfLimitStages.ReadSource,
                    Operation = "open document",
                    SourceName = sourceName,
                    ActualValue = length,
                    ConfiguredLimit = maxBytes,
                    Unit = ByteUnit,
                    Remedy = "Raise PdfEngineOptions.MaxSourceBytes or enable PdfEngineOptions.UseSeekBasedRead for a large seekable file.",
                });
        }

        if (length > Array.MaxLength)
        {
            throw PdfLimitInfo.Attach(
                new PdfSourceFormatException(
                    sourceName,
                    $"the document is {length} bytes long, which is past the {Array.MaxLength} byte array limit the runtime allows."),
                new PdfLimitInfo
                {
                    LimitName = "Array.MaxLength",
                    Stage = PdfLimitStages.ReadSource,
                    Operation = "open document",
                    SourceName = sourceName,
                    ActualValue = length,
                    ConfiguredLimit = Array.MaxLength,
                    Unit = ByteUnit,
                    Remedy = "Read the document through the seek-based path or split it below the runtime array limit.",
                });
        }

        if (length > 0)
        {
            return await ReadKnownLengthAsync(source, (int)length, sourceName, cancellationToken).ConfigureAwait(false);
        }

        return await ReadUnknownLengthAsync(source, maxBytes, sourceName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a source whose length is known into one exact array, without a copied intermediate buffer.</summary>
    /// <param name="source">The stream to read.</param>
    /// <param name="length">The declared remaining length of the stream.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The bytes of the document.</returns>
    private static async Task<byte[]> ReadKnownLengthAsync(
        Stream source,
        int length,
        string sourceName,
        CancellationToken cancellationToken)
    {
        var buffer = GC.AllocateUninitializedArray<byte>(length);
        var total = 0;

        while (total < length)
        {
            var read = await source.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            total += read;
        }

        if (total == 0)
        {
            throw new PdfSourceFormatException(sourceName, "the stream is empty.");
        }

        if (total == length)
        {
            // Probe once at the end, as the streaming loop did before: a stream that reports its drain on
            // the first read past its last byte keeps the same observable pass count without allocating.
            _ = await source.ReadAsync(Memory<byte>.Empty, cancellationToken).ConfigureAwait(false);
            return buffer;
        }

        // The stream ended before the length it announced: keep only what it actually held, as before.
        var exact = new byte[total];
        buffer.AsSpan(0, total).CopyTo(exact);
        return exact;
    }

    /// <summary>Reads an unknown-length stream through bounded pooled chunks and one exact result array.</summary>
    /// <param name="source">The stream to read.</param>
    /// <param name="maxBytes">The largest number of bytes that is acceptable.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The bytes of the document.</returns>
    private static async Task<byte[]> ReadUnknownLengthAsync(
        Stream source,
        long maxBytes,
        string sourceName,
        CancellationToken cancellationToken)
    {
        var chunks = new List<(byte[] Buffer, int Length)>();
        var total = 0L;

        try
        {
            var eof = false;

            while (!eof)
            {
                var chunk = ArrayPool<byte>.Shared.Rent(ReadChunkSize);
                var filled = 0;

                try
                {
                    while (filled < ReadChunkSize)
                    {
                        var read = await source
                            .ReadAsync(chunk.AsMemory(filled, ReadChunkSize - filled), cancellationToken)
                            .ConfigureAwait(false);

                        if (read == 0)
                        {
                            eof = true;
                            break;
                        }

                        filled += read;
                        total += read;

                        if (total > maxBytes)
                        {
                            throw PdfLimitInfo.Attach(
                                new PdfSourceFormatException(
                                    sourceName,
                                    $"the document is longer than the configured limit of {maxBytes} bytes."),
                                new PdfLimitInfo
                                {
                                    LimitName = PdfLimitNames.MaxSourceBytes,
                                    Stage = PdfLimitStages.ReadSource,
                                    Operation = "read document",
                                    SourceName = sourceName,
                                    ActualValue = total,
                                    ConfiguredLimit = maxBytes,
                                    Unit = ByteUnit,
                                    Remedy = "Raise PdfEngineOptions.MaxSourceBytes or enable PdfEngineOptions.UseSeekBasedRead for a large seekable file.",
                                });
                        }
                    }
                }
                catch
                {
                    ArrayPool<byte>.Shared.Return(chunk);
                    throw;
                }

                if (filled > 0)
                {
                    chunks.Add((chunk, filled));
                }
                else
                {
                    ArrayPool<byte>.Shared.Return(chunk);
                }
            }

            if (total == 0)
            {
                throw new PdfSourceFormatException(sourceName, "the stream is empty.");
            }

            if (total > Array.MaxLength)
            {
                throw PdfLimitInfo.Attach(
                    new PdfSourceFormatException(
                        sourceName,
                        $"the document is {total} bytes long, which is past the {Array.MaxLength} byte array limit the runtime allows."),
                    new PdfLimitInfo
                    {
                        LimitName = "Array.MaxLength",
                        Stage = PdfLimitStages.ReadSource,
                        Operation = "read document",
                        SourceName = sourceName,
                        ActualValue = total,
                        ConfiguredLimit = Array.MaxLength,
                        Unit = ByteUnit,
                        Remedy = "Read the document through the seek-based path or split it below the runtime array limit.",
                    });
            }

            var result = GC.AllocateUninitializedArray<byte>((int)total);
            var offset = 0;

            foreach (var (chunk, length) in chunks)
            {
                chunk.AsSpan(0, length).CopyTo(result.AsSpan(offset));
                offset += length;
            }

            return result;
        }
        finally
        {
            foreach (var (chunk, _) in chunks)
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }
    }

    /// <summary>
    /// Returns the document bytes a memory stream already owns when they are the whole array and the
    /// stream is still at the start of that document.
    /// </summary>
    /// <param name="source">The stream that may already hold the document.</param>
    /// <param name="maxBytes">The largest number of bytes that is acceptable.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="bytes">The owned array when the stream can be used without a copy.</param>
    /// <returns><see langword="true"/> when <paramref name="bytes"/> is the document.</returns>
    /// <exception cref="PdfSourceFormatException">The stream is empty or longer than the limit.</exception>
    internal static bool TryGetOwnedDocumentBytes(
        Stream source,
        long maxBytes,
        string sourceName,
        out byte[] bytes)
    {
        bytes = [];

        if (source is not MemoryStream memory
            || memory.Position != 0L
            || !memory.TryGetBuffer(out var segment)
            || segment.Array is null
            || segment.Offset != 0
            || segment.Count != segment.Array.Length
            || segment.Count != memory.Length)
        {
            return false;
        }

        if (segment.Count == 0)
        {
            throw new PdfSourceFormatException(sourceName, "the stream is empty.");
        }

        if (segment.Count > maxBytes)
        {
            throw PdfLimitInfo.Attach(
                new PdfSourceFormatException(
                    sourceName,
                    $"the document is {segment.Count} bytes long, which exceeds the configured limit of {maxBytes} bytes."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxSourceBytes,
                    Stage = PdfLimitStages.ReadSource,
                    Operation = "open document",
                    SourceName = sourceName,
                    ActualValue = segment.Count,
                    ConfiguredLimit = maxBytes,
                    Unit = ByteUnit,
                    Remedy = "Raise PdfEngineOptions.MaxSourceBytes or enable PdfEngineOptions.UseSeekBasedRead for a large seekable file.",
                });
        }

        bytes = segment.Array;
        return true;
    }

    private static long TryGetLength(Stream source)
    {
        try
        {
            return source.CanSeek ? source.Length - source.Position : 0L;
        }
        catch (NotSupportedException)
        {
            return 0L;
        }
        catch (ObjectDisposedException)
        {
            return 0L;
        }
    }
}
