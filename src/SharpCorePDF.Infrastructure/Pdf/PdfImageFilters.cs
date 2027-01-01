using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;
using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>The payload of a stream, as the read models carry it.</summary>
/// <param name="IsDecodable">Whether the bytes are in the form the caller asked for.</param>
/// <param name="Failed">Whether a filter the library does implement refused the data.</param>
/// <param name="Filter">The filter chain as the document declares it, or <see langword="null"/>.</param>
/// <param name="Length">The length of the payload, whether or not it is buffered.</param>
/// <param name="Data">The payload, or <see langword="null"/> when it is above the inline budget.</param>
/// <param name="Samples">The samples a JPEG 2000 payload decoded to, or <see langword="null"/>.</param>
/// <param name="UnsupportedVariant">Whether the payload states a form of its filter that this build does not decode.</param>
internal readonly record struct PdfPayload(
    bool IsDecodable,
    bool Failed,
    string? Filter,
    long Length,
    ReadOnlyMemory<byte>? Data,
    JpxSampleImage? Samples = null,
    bool UnsupportedVariant = false);

/// <summary>
/// Decodes image and attachment payloads without throwing for what the library does not implement.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="PdfFilters.Decode(PdfStream, string, long)"/> answers a different question and answers it correctly: an object
/// stream that cannot be inflated means a broken document, so it raises. An image is different — a
/// <c>JPXDecode</c> scan is a perfectly valid document this library simply does not decode — so this
/// class reports what it could not do and hands back the raw bytes (NFR-7.6, NFR-7.8).
/// </para>
/// <para>
/// The payload is buffered only while it fits the inline budget. A payload above it is still measured,
/// never held: the Flate path counts what it decompresses and stops capturing the moment the budget is
/// crossed, so a 300 MB image costs one chunk of working set rather than 300 MB.
/// </para>
/// </remarks>
internal static class PdfImageFilters
{
    /// <summary>The size of the buffer the copy route works through.</summary>
    public const int CopyChunkSize = 64 * 1024;
    private const string FlateFilter = "FlateDecode";
    private const string LzwFilter = "LZWDecode";

    /// <summary>Describes the filter chain a stream declares, or <see langword="null"/> for none.</summary>
    /// <param name="dictionary">The stream dictionary.</param>
    /// <returns>The filter names in the order they are applied, joined by a space.</returns>
    public static string? DescribeFilter(PdfDictionary dictionary)
    {
        var filters = PdfFilters.ReadFilterNames(dictionary);
        return filters.Count == 0 ? null : string.Join(" ", filters);
    }

    /// <summary>Decodes a stream, buffering the payload only within a budget.</summary>
    /// <param name="stream">The stream to decode.</param>
    /// <param name="maxInlineBytes">The largest payload that is buffered.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="reader">The document, when a filter parameter such as <c>JBIG2Globals</c> names another stream.</param>
    /// <returns>What was produced, and how large the payload is whether or not it was produced.</returns>
    public static PdfPayload Decode(PdfStream stream, int maxInlineBytes, string sourceName, PdfFileReader? reader = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var filters = PdfFilters.ReadFilterNames(stream.Dictionary);
        var description = filters.Count == 0 ? null : string.Join(" ", filters);

        if (filters.Count == 0)
        {
            return new PdfPayload(true, false, null, stream.Raw.Length, Buffer(stream.Raw, maxInlineBytes));
        }

        var parameters = PdfFilters.ReadDecodeParameters(stream.Dictionary);
        var current = stream.Raw;
        var length = (long)stream.Raw.Length;
        var buffered = true;

        for (var index = 0; index < filters.Count; index++)
        {
            var name = Normalize(filters[index]);
            var forFilter = index < parameters.Count ? parameters[index] : null;

            // A JBIG2 page is decoded here rather than passed through: the segment walk either reconstructs
            // the page as a one-bit bitmap (the same contract CCITT keeps), names a form this build does not
            // decode, or reports damage — three answers a boolean could not carry.
            if (name == "JBIG2Decode")
            {
                return DecodeJbig2(stream.Dictionary, forFilter, current, description, maxInlineBytes, reader, sourceName);
            }

            if (IsPassThrough(name))
            {
                return DecodePassThrough(
                    name,
                    IsDecodablePassThrough(name) && index == filters.Count - 1,
                    current,
                    description,
                    length,
                    buffered,
                    maxInlineBytes);
            }

            if (!TryDecodeOne(name, new FilterDecodeInput(current, sourceName, maxInlineBytes), forFilter, stream.Dictionary, out var bytes, out var decodedLength))
            {
                return new PdfPayload(false, true, description, length, buffered ? Buffer(current, maxInlineBytes) : null);
            }

            length = decodedLength;
            buffered = bytes is not null;
            current = bytes ?? ReadOnlyMemory<byte>.Empty;

            // A decode that crossed the budget stops capturing, so a later filter in the chain has
            // nothing to work on. Such a chain is reported rather than guessed at.
            if (!buffered && index < filters.Count - 1)
            {
                return new PdfPayload(false, true, description, length, null);
            }
        }

        return new PdfPayload(true, false, description, length, buffered ? Buffer(current, maxInlineBytes) : null);
    }

    private static PdfPayload DecodePassThrough(
        string name,
        bool decodable,
        ReadOnlyMemory<byte> current,
        string? description,
        long length,
        bool buffered,
        int maxInlineBytes)
    {
        // A DCT stream is a JPEG: nothing to do, and re-encoding it would only lose quality. Any
        // other pass-through filter is one the library does not decode, and its raw bytes are
        // still better than nothing.
        //
        // A JPXDecode payload is the one pass-through filter this library also decodes: the codestream
        // states its own geometry and a subset of it is reconstructed below. The stored bytes stay the
        // payload, so a caller that wants the codestream still has it — the same contract DCTDecode
        // keeps with the JPEG.
        //
        // What became of it is reported rather than collapsed into a boolean: a codestream that cannot
        // be read is damage, one that states a form this build does not reconstruct is a variant, and
        // one whose samples would not fit the caller's budget is neither. Only a payload that
        // positively identifies itself as JPEG 2000 is judged this way.
        if (name == "JPXDecode" && JpxCodestream.LooksLikeJpx(current.Span))
        {
            return DecodeJpxPayload(current, description, length, buffered, maxInlineBytes);
        }

        return new PdfPayload(decodable, false, description, length, buffered ? Buffer(current, maxInlineBytes) : null);
    }

    private static PdfPayload DecodeJpxPayload(
        ReadOnlyMemory<byte> current,
        string? description,
        long length,
        bool buffered,
        int maxInlineBytes)
    {
        var data = buffered ? Buffer(current, maxInlineBytes) : null;

        if (!buffered)
        {
            // Nothing was buffered, so nothing could be decoded and nothing is judged: a payload above
            // the inline budget is measured, not called damaged.
            return new PdfPayload(false, false, description, length, null);
        }

        JpxSamples.TryDecode(current.Span, maxInlineBytes, out var samples, out var outcome);

        return outcome switch
        {
            JpxSampleOutcome.Decoded => new PdfPayload(true, false, description, length, data, samples),
            JpxSampleOutcome.TooLarge => new PdfPayload(true, false, description, length, data),
            JpxSampleOutcome.Variant => new PdfPayload(false, false, description, length, data, UnsupportedVariant: true),
            _ => new PdfPayload(false, true, description, length, data),
        };
    }

    /// <summary>Copies a stream's payload to a destination through a bounded buffer.</summary>
    /// <param name="stream">The stream whose payload is wanted.</param>
    /// <param name="destination">A writable stream that receives the payload.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="cancellationToken">A token to cancel the copy.</param>
    /// <returns>A task that completes when the payload has been written.</returns>
    public static async Task CopyAsync(
        PdfStream stream,
        Stream destination,
        string sourceName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(destination);

        var filters = PdfFilters.ReadFilterNames(stream.Dictionary);

        if (filters.Count == 0)
        {
            await WriteAsync(stream.Raw, destination, cancellationToken).ConfigureAwait(false);
            return;
        }

        var parameters = PdfFilters.ReadDecodeParameters(stream.Dictionary);
        var name = Normalize(filters[0]);

        // The two shapes worth streaming are the ones a large payload actually uses: bytes that are
        // already the answer, and Flate without a predictor. Everything else is rare enough that
        // materialising it is the honest trade, and it is still correct.
        if (filters.Count == 1 && IsPassThrough(name))
        {
            await WriteAsync(stream.Raw, destination, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (filters.Count == 1 && name == FlateFilter)
        {
            var decodeParameters = parameters.Count > 0 ? parameters[0] : null;

            // A predictor turns the payload into rows, so it is undone a row at a time and written as it
            // is produced, rather than inflated whole and then unpredicted whole. The decoder is itself the
            // answer to whether there is a predictor to undo: asking `HasPredictor` first and then testing
            // the decoder for null asked the same question twice, and left a branch no document could
            // reach, because the two tests name the same predictor values.
            using var predictor = PdfFilters.CreatePredictorDecoder(decodeParameters, sourceName);

            // A damaged stream is the document's fault, not the caller's, and the contract names it with a
            // PdfSourceFormatException: the decompressor's own exception would reach the caller as a failure
            // of the library. What was written before the damage stays written; the caller learns it is
            // incomplete from the exception.
            try
            {
                if (predictor is not null)
                {
                    await InflatePredictorToAsync(stream.Raw, predictor, destination, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await InflateToAsync(stream.Raw, destination, cancellationToken).ConfigureAwait(false);
                }
            }
            // The decompressor reports most damage as InvalidDataException and some as ZLibException, an
            // IOException the runtime does not make public, so it is recognised by name: the destination's own
            // IOException is the caller's, and is not turned into a verdict on the document.
            catch (Exception exception) when (exception is InvalidDataException
                || exception.GetType().FullName == "System.IO.Compression.ZLibException")
            {
                throw new PdfSourceFormatException(
                    sourceName,
                    $"the Flate data of the payload is damaged and could not be decompressed for copying: {exception.Message}");
            }

            return;
        }

        var payload = Decode(stream, int.MaxValue, sourceName);

        if (payload.Data is not { } data)
        {
            throw new PdfSourceFormatException(sourceName, "the payload could not be decoded for copying.");
        }

        await WriteAsync(data, destination, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteAsync(
        ReadOnlyMemory<byte> data,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var offset = 0;

        while (offset < data.Length)
        {
            var count = Math.Min(CopyChunkSize, data.Length - offset);

            await destination
                .WriteAsync(data.Slice(offset, count), cancellationToken)
                .ConfigureAwait(false);

            offset += count;
        }
    }

    private static async Task InflateToAsync(
        ReadOnlyMemory<byte> data,
        Stream destination,
        CancellationToken cancellationToken)
    {
        using var input = OpenInput(data);
        using Stream inflater = LooksLikeZlib(data)
            ? new ZLibStream(input, CompressionMode.Decompress)
            : new DeflateStream(input, CompressionMode.Decompress);

        var chunk = ArrayPool<byte>.Shared.Rent(CopyChunkSize);

        try
        {
            while (true)
            {
                var read = await inflater
                    .ReadAsync(chunk.AsMemory(0, CopyChunkSize), cancellationToken)
                    .ConfigureAwait(false);

                if (read == 0)
                {
                    break;
                }

                await destination
                    .WriteAsync(chunk.AsMemory(0, read), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static long ReadInflatedCapped(
        Stream inflater,
        int cap,
        byte[] scratch,
        ref PooledByteBuffer? output)
    {
        var total = 0L;

        while (true)
        {
            if (output is not null)
            {
                var span = output.GetSpan(CopyChunkSize);
                var read = inflater.Read(span);

                if (read == 0)
                {
                    break;
                }

                total += read;

                // The budget was crossed by this chunk: the bytes that were read are dropped and
                // the rest is only drained, so the length stays truthful without the memory.
                if (total > cap)
                {
                    output.Dispose();
                    output = null;
                    continue;
                }

                output.Advance(read);
                continue;
            }

            var drained = inflater.Read(scratch, 0, CopyChunkSize);

            if (drained == 0)
            {
                break;
            }

            total += drained;
        }

        return total;
    }

    /// <summary>
    /// Decompresses Flate data with a predictor and writes the undone rows as they are produced, so a
    /// payload larger than the inline budget is never held whole on the copy route.
    /// </summary>
    /// <param name="data">The compressed bytes.</param>
    /// <param name="predictor">The decoder that undoes the prediction, owned by the caller.</param>
    /// <param name="destination">A writable stream that receives the payload.</param>
    /// <param name="cancellationToken">A token to cancel the copy.</param>
    /// <returns>A task that completes when the payload has been written.</returns>
    private static async Task InflatePredictorToAsync(
        ReadOnlyMemory<byte> data,
        PdfFilters.PredictorRowDecoder predictor,
        Stream destination,
        CancellationToken cancellationToken)
    {
        using var input = OpenInput(data);
        using Stream inflater = LooksLikeZlib(data)
            ? new ZLibStream(input, CompressionMode.Decompress)
            : new DeflateStream(input, CompressionMode.Decompress);

        var compressed = ArrayPool<byte>.Shared.Rent(CopyChunkSize);

        // One read inflates to at most a chunk of rows plus the row that was left unfinished, so one
        // buffer of that size holds everything a single read produces.
        var rows = ArrayPool<byte>.Shared.Rent(CopyChunkSize + predictor.RowLength);

        try
        {
            while (true)
            {
                var read = await inflater
                    .ReadAsync(compressed.AsMemory(0, CopyChunkSize), cancellationToken)
                    .ConfigureAwait(false);

                if (read == 0)
                {
                    break;
                }

                var written = predictor.Push(compressed.AsSpan(0, read), rows);

                if (written > 0)
                {
                    await destination
                        .WriteAsync(rows.AsMemory(0, written), cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // A payload too short to form a row is written as it was read, which is what the read route
            // reports for the same bytes.
            if (predictor.RowsDecoded == 0 && predictor.PendingRow.Length > 0)
            {
                var remainder = predictor.PendingRow;

                remainder.CopyTo(rows);
                await destination
                    .WriteAsync(rows.AsMemory(0, remainder.Length), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(compressed);
            ArrayPool<byte>.Shared.Return(rows);
        }
    }

    private static bool LooksLikeZlib(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 2)
        {
            return false;
        }

        var header = (data.Span[0] << 8) | data.Span[1];

        return (data.Span[0] & 0x0F) == 8 && header % 31 == 0;
    }

    private readonly record struct FilterDecodeInput(
        ReadOnlyMemory<byte> Data,
        string SourceName,
        int Cap);

    private static bool TryDecodeOne(
        string name,
        FilterDecodeInput input,
        PdfDictionary? parameters,
        PdfDictionary? image,
        out byte[]? bytes,
        out long length)
    {
        var data = input.Data;
        var sourceName = input.SourceName;
        var cap = input.Cap;
        bytes = null;
        length = 0;

        try
        {
            switch (name)
            {
                case FlateFilter when HasPredictor(parameters):
                    return TryInflatePredictorCapped(data, parameters, cap, sourceName, out bytes, out length);

                case FlateFilter:
                    return TryInflateCapped(data, cap, out bytes, out length);

                case LzwFilter when HasPredictor(parameters):
                    return TryLzwPredictorCapped(data, parameters, cap, sourceName, out bytes, out length);

                case LzwFilter:
                    return TryLzwCapped(data, parameters, cap, out bytes, out length);

                case "ASCIIHexDecode":
                {
                    var decoded = PdfFilters.DecodeAsciiHex(data);

                    length = decoded.Length;
                    bytes = Keep(decoded, cap);
                    return true;
                }

                case "ASCII85Decode":
                {
                    var decoded = PdfFilters.DecodeAscii85(data);

                    length = decoded.Length;
                    bytes = Keep(decoded, cap);
                    return true;
                }

                case "RunLengthDecode":
                {
                    var decoded = PdfFilters.DecodeRunLength(data, sourceName, PdfFilters.DefaultMaxDecodedBytes);

                    length = decoded.Length;
                    bytes = Keep(decoded, cap);
                    return true;
                }

                case "CCITTFaxDecode":
                    return PdfFilters.TryDecodeCcitt(data.Span, parameters, image, cap, out bytes, out length);

                default:
                    // Unreachable: `Decode` passes only the names `IsDecodable` states, and every one of
                    // them has a case above. The arm exists because a switch has to end somewhere, and it
                    // answers the same question the decision above answers rather than inventing a decoder.
                    return false;
            }
        }
        catch (PdfSourceFormatException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static bool TryInflateCapped(
        ReadOnlyMemory<byte> data,
        int cap,
        out byte[]? bytes,
        out long length)
    {
        if (TryInflateCappedCore(data, zlibWrapper: true, cap, out bytes, out length))
        {
            return true;
        }

        bytes = null;
        length = 0;

        return TryInflateCappedCore(data, zlibWrapper: false, cap, out bytes, out length);
    }

    private static bool TryInflateCappedCore(
        ReadOnlyMemory<byte> data,
        bool zlibWrapper,
        int cap,
        out byte[]? bytes,
        out long length)
    {
        bytes = null;
        length = 0;

        if (data.IsEmpty)
        {
            return false;
        }

        var scratch = ArrayPool<byte>.Shared.Rent(CopyChunkSize);
        PooledByteBuffer? output = cap > 0 ? new PooledByteBuffer(Math.Min(cap, CopyChunkSize)) : null;

        try
        {
            using var input = OpenInput(data);
            using Stream inflater = zlibWrapper
                ? new ZLibStream(input, CompressionMode.Decompress)
                : new DeflateStream(input, CompressionMode.Decompress);

            var total = ReadInflatedCapped(inflater, cap, scratch, ref output);

            length = total;

            // A stream that decompresses to nothing is not a payload: a truncated or mislabelled Flate
            // stream often ends without an error, and reporting an empty image as decodable would hide
            // exactly the damage the caller needs to know about.
            if (total == 0)
            {
                return false;
            }

            bytes = output?.ToExactArray();
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        finally
        {
            output?.Dispose();
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    /// <summary>
    /// Decompresses Flate data and undoes its predictor row by row, buffering the payload only while it
    /// fits a budget.
    /// </summary>
    /// <param name="data">The compressed bytes.</param>
    /// <param name="parameters">The decode parameters of the filter.</param>
    /// <param name="cap">The largest payload that is buffered; zero or less buffers nothing.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="bytes">The decoded bytes while they fit the budget, otherwise <see langword="null"/>.</param>
    /// <param name="length">The decoded length, whether or not the bytes are returned.</param>
    /// <returns><see langword="true"/> when the data could be decompressed.</returns>
    private static bool TryInflatePredictorCapped(
        ReadOnlyMemory<byte> data,
        PdfDictionary? parameters,
        int cap,
        string sourceName,
        out byte[]? bytes,
        out long length)
    {
        if (TryInflatePredictorCappedCore(data, zlibWrapper: true, parameters, cap, sourceName, out bytes, out length))
        {
            return true;
        }

        bytes = null;
        length = 0;

        return TryInflatePredictorCappedCore(
            data,
            zlibWrapper: false,
            parameters,
            cap,
            sourceName,
            out bytes,
            out length);
    }

    private static bool TryInflatePredictorCappedCore(
        ReadOnlyMemory<byte> data,
        bool zlibWrapper,
        PdfDictionary? parameters,
        int cap,
        string sourceName,
        out byte[]? bytes,
        out long length)
    {
        bytes = null;
        length = 0;

        if (data.IsEmpty)
        {
            return false;
        }

        using var predictor = PdfFilters.CreatePredictorDecoder(parameters, sourceName);

        if (predictor is null)
        {
            return false;
        }

        var scratch = ArrayPool<byte>.Shared.Rent(CopyChunkSize);
        PooledByteBuffer? output = cap > 0 ? new PooledByteBuffer(Math.Min(cap, CopyChunkSize)) : null;

        try
        {
            using var input = OpenInput(data);
            using Stream inflater = zlibWrapper
                ? new ZLibStream(input, CompressionMode.Decompress)
                : new DeflateStream(input, CompressionMode.Decompress);

            var total = 0L;

            while (true)
            {
                var read = inflater.Read(scratch, 0, CopyChunkSize);

                if (read == 0)
                {
                    break;
                }

                predictor.Push(
                    scratch.AsSpan(0, read),
                    row => AppendPredictedRow(row, cap, ref total, ref output));
            }

            if (predictor.RowsDecoded == 0)
            {
                // Nothing formed a whole row, so the bytes that were read are the whole payload — the
                // same answer undoing prediction over a buffer this short gives.
                var remainder = predictor.PendingRow.ToArray();

                length = remainder.Length;
                bytes = Keep(remainder, cap);
                return true;
            }

            length = total;
            bytes = output?.ToExactArray();
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        finally
        {
            output?.Dispose();
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static void AppendPredictedRow(
        ReadOnlySpan<byte> row,
        int cap,
        ref long total,
        ref PooledByteBuffer? output)
    {
        total += row.Length;

        if (output is null)
        {
            return;
        }

        // The budget was crossed by this row: the rows that were captured are dropped and
        // the rest is only counted, so the length stays truthful without the memory.
        if (total > cap)
        {
            output.Dispose();
            output = null;
            return;
        }

        row.CopyTo(output.GetSpan(row.Length));
        output.Advance(row.Length);
    }

    /// <summary>Decodes an LZW stream, keeping the bytes only while they fit the budget.</summary>
    /// <param name="data">The compressed bytes.</param>
    /// <param name="parameters">The decode parameters of the filter, which state <c>EarlyChange</c>.</param>
    /// <param name="cap">The largest payload that is kept.</param>
    /// <param name="bytes">The decoded bytes while they fit the budget, otherwise <see langword="null"/>.</param>
    /// <param name="length">The decoded length, whether or not the bytes are returned.</param>
    /// <returns><see langword="true"/> when the data could be decoded.</returns>
    private static bool TryLzwCapped(
        ReadOnlyMemory<byte> data,
        PdfDictionary? parameters,
        int cap,
        out byte[]? bytes,
        out long length)
    {
        bytes = null;
        length = 0;

        if (data.IsEmpty)
        {
            return false;
        }

        PooledByteBuffer? output = cap > 0 ? new PooledByteBuffer(Math.Min(cap, CopyChunkSize)) : null;

        try
        {
            var decoded = PdfFilters.TryDecodeLzw(
                data.Span,
                PdfFilters.ReadEarlyChange(parameters),
                sequence =>
                {
                    if (output is null)
                    {
                        return;
                    }

                    // The budget is crossed by this sequence: the bytes decoded so far are dropped and
                    // the rest is only counted, so the length stays truthful without the memory.
                    if (output.Length + sequence.Length > cap)
                    {
                        output.Dispose();
                        output = null;
                        return;
                    }

                    output.Write(sequence);
                },
                out length);

            if (!decoded)
            {
                return false;
            }

            bytes = output?.ToExactArray();
            return true;
        }
        finally
        {
            output?.Dispose();
        }
    }

    /// <summary>Decodes an LZW stream with a predictor and keeps the undone rows within a budget.</summary>
    /// <param name="data">The compressed bytes.</param>
    /// <param name="parameters">The decode parameters of the filter.</param>
    /// <param name="cap">The largest payload that is kept.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="bytes">The decoded bytes while they fit the budget, otherwise <see langword="null"/>.</param>
    /// <param name="length">The decoded length, whether or not the bytes are returned.</param>
    /// <returns><see langword="true"/> when the data could be decoded.</returns>
    private static bool TryLzwPredictorCapped(
        ReadOnlyMemory<byte> data,
        PdfDictionary? parameters,
        int cap,
        string sourceName,
        out byte[]? bytes,
        out long length)
    {
        bytes = null;
        length = 0;

        if (data.IsEmpty)
        {
            return false;
        }

        using var predictor = PdfFilters.CreatePredictorDecoder(parameters, sourceName);

        if (predictor is null)
        {
            return false;
        }

        PooledByteBuffer? output = cap > 0 ? new PooledByteBuffer(Math.Min(cap, CopyChunkSize)) : null;
        var total = 0L;

        try
        {
            var decoded = PdfFilters.TryDecodeLzw(
                data.Span,
                PdfFilters.ReadEarlyChange(parameters),
                sequence => predictor.Push(sequence, row =>
                {
                    total += row.Length;

                    if (output is null)
                    {
                        return;
                    }

                    if (total > cap)
                    {
                        output.Dispose();
                        output = null;
                        return;
                    }

                    row.CopyTo(output.GetSpan(row.Length));
                    output.Advance(row.Length);
                }),
                out _);

            if (!decoded)
            {
                return false;
            }

            length = total;
            bytes = output?.ToExactArray();
            return true;
        }
        catch (PdfSourceFormatException)
        {
            return false;
        }
        finally
        {
            output?.Dispose();
        }
    }

    private static ReadOnlyMemory<byte>? Buffer(ReadOnlyMemory<byte> data, int cap)
    {
        if (cap <= 0)
        {
            return null;
        }

        if (data.Length > cap)
        {
            return null;
        }

        return data;
    }

    private static byte[]? Keep(byte[] data, int cap) => data.Length <= cap ? data : null;

    /// <summary>Decodes a JBIG2 page, mapping what became of it onto the payload contract.</summary>
    /// <param name="dictionary">The image dictionary, which states the geometry a page must agree with.</param>
    /// <param name="parameters">The decode parameters for this filter, which may state <c>JBIG2Globals</c>.</param>
    /// <param name="current">The bytes this filter receives.</param>
    /// <param name="description">The filter chain as the document declares it.</param>
    /// <param name="maxInlineBytes">The largest bitmap that is kept.</param>
    /// <param name="reader">The document, when a globals stream must be resolved.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <returns>The payload: the bitmap, a measured size, a variant or damage.</returns>
    private static PdfPayload DecodeJbig2(
        PdfDictionary dictionary,
        PdfDictionary? parameters,
        ReadOnlyMemory<byte> current,
        string? description,
        int maxInlineBytes,
        PdfFileReader? reader,
        string sourceName)
    {
        var width = ToInt(dictionary.GetInteger("Width"));
        var height = ToInt(dictionary.GetInteger("Height"));
        var globals = ReadOnlyMemory<byte>.Empty;

        if (reader is not null
            && parameters is not null
            && reader.Resolve(parameters.Get("JBIG2Globals")) is PdfStream globalsStream)
        {
            try
            {
                globals = PdfFilters.Decode(globalsStream, sourceName, int.MaxValue);
            }
            catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
            {
                return new PdfPayload(false, true, description, current.Length, Buffer(current, maxInlineBytes));
            }
        }

        var outcome = Jbig2Segments.TryDecode(
            globals.Span, current.Span, width, height, maxInlineBytes, out var bitmap, out var bitmapLength);

        return outcome switch
        {
            Jbig2Outcome.Decoded => new PdfPayload(true, false, description, bitmapLength, bitmap),
            Jbig2Outcome.TooLarge => new PdfPayload(true, false, description, bitmapLength, null),
            Jbig2Outcome.Variant => new PdfPayload(
                false, false, description, current.Length, Buffer(current, maxInlineBytes), UnsupportedVariant: true),
            _ => new PdfPayload(false, true, description, current.Length, Buffer(current, maxInlineBytes)),
        };
    }

    private static int? ToInt(long? value) =>
        value is { } number && number is >= int.MinValue and <= int.MaxValue ? (int)number : null;

    private static bool HasPredictor(PdfDictionary? parameters) =>
        parameters is not null && (parameters.GetInteger("Predictor") ?? 1) > 1;

    /// <summary>Determines whether a payload can be turned into samples by a filter with this name.</summary>
    /// <param name="name">The filter name, with its abbreviation expanded.</param>
    /// <returns><see langword="true"/> for the six filters this class decodes.</returns>
    private static bool IsDecodable(string name) =>
        name is FlateFilter or LzwFilter or "ASCIIHexDecode" or "ASCII85Decode"
            or "RunLengthDecode" or "CCITTFaxDecode";

    /// <summary>Determines whether a filter is handed back raw instead of being decoded.</summary>
    /// <param name="name">The filter name, with its abbreviation expanded.</param>
    /// <returns><see langword="true"/> when nothing is decoded and the stored bytes are the answer.</returns>
    /// <remarks>
    /// Every filter that is not decoded passes through, rather than the five the specification names as
    /// passes a library may leave alone. A producer that writes <c>JPXDecode</c> and one that writes a name
    /// invented last year have both written a document this library does not decode, and the contract calls
    /// that an unsupported filter carrying its stored bytes (NFR-7.8); only a filter that is understood and
    /// refuses its data is an unreadable payload. Listing the five and letting every other name reach the
    /// decoder's default reported the second case as the third.
    /// </remarks>
    private static bool IsPassThrough(string name) => IsDecodablePassThrough(name) || !IsDecodable(name);

    /// <summary>Determines whether a filter's bytes are already the image.</summary>
    /// <param name="name">The filter name, with its abbreviation expanded.</param>
    /// <returns><see langword="true"/> for JPEG, whose bytes are handed on without being decoded.</returns>
    private static bool IsDecodablePassThrough(string name) => name == "DCTDecode";

    private static string Normalize(string name) => name switch
    {
        "Fl" => FlateFilter,
        "AHx" => "ASCIIHexDecode",
        "A85" => "ASCII85Decode",
        "DCT" => "DCTDecode",
        "JPX" => "JPXDecode",
        "JBIG2" => "JBIG2Decode",
        "CCF" => "CCITTFaxDecode",
        "RL" => "RunLengthDecode",
        "LZW" => LzwFilter,
        _ => name,
    };

    private static MemoryStream OpenInput(ReadOnlyMemory<byte> data) =>
        MemoryMarshal.TryGetArray(data, out var segment) && segment.Array is { } array
            ? new MemoryStream(array, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(data.ToArray(), writable: false);
}
