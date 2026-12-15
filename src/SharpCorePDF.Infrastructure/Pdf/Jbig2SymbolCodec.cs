using System.Buffers.Binary;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>One raw JBIG2 segment: its header facts and its data bytes.</summary>
/// <param name="Number">The segment number.</param>
/// <param name="Type">The segment type code, 0 to 63.</param>
/// <param name="PageAssociation">The page the segment belongs to.</param>
/// <param name="Referred">The numbers of the segments it refers to.</param>
/// <param name="Data">The segment's data bytes, bounded by its stated length.</param>
internal readonly record struct Jbig2RawSegment(
    uint Number,
    int Type,
    int PageAssociation,
    uint[] Referred,
    byte[] Data);

/// <summary>The glyphs an exported symbol dictionary carries.</summary>
/// <param name="Glyphs">The exported symbols in symbol-ID order.</param>
internal sealed record Jbig2SymbolDictionary(IReadOnlyList<Jbig2Bitmap> Glyphs);

/// <summary>What one symbol or text segment decoded to.</summary>
internal enum Jbig2CodecStatus
{
    /// <summary>The segment decoded.</summary>
    Decoded,

    /// <summary>The segment is well-formed but states a form this slice does not decode.</summary>
    Variant,

    /// <summary>The segment is malformed or truncated.</summary>
    Failed,

    /// <summary>The region or bitmap is larger than the caller's inline budget.</summary>
    TooLarge,
}

/// <summary>The arithmetic symbol dictionary and text region paths of JBIG2 (T.88 6.5 and 6.4).</summary>
/// <remarks>
/// <para>
/// The ported subset is the arithmetic forms <c>jbig2enc</c> writes by default: symbol dictionaries with
/// independent generic-region glyphs (<c>SDHUFF</c> and <c>SDREFAGG</c> clear) and text regions with
/// arithmetic symbol IDs and instances (<c>SBHUFF</c> and <c>SBREFINE</c> clear). The other flag
/// combinations are named variants; a malformed segment is damage. The layout follows <c>jbig2dec</c>'s
/// <c>jbig2_symbol_dict.c</c> and <c>jbig2_text.c</c>, the reader ADR-005 holds the slice to.
/// </para>
/// <para>
/// A symbol dictionary is decoded on demand when a text region refers to it, so a dictionary in
/// <c>JBIG2Globals</c> or earlier in the page stream is resolved by segment number without a separate pass.
/// </para>
/// </remarks>
internal static class Jbig2SymbolCodec
{
    private const int MaxSymbols = 1 << 16;
    private const int MaxDimension = 1 << 20;

    /// <summary>Decodes a symbol dictionary segment, or returns a named variant/damage verdict.</summary>
    /// <param name="segment">The raw dictionary segment.</param>
    /// <param name="registry">Every segment seen in the globals and page streams, by number.</param>
    /// <param name="cache">The dictionaries already decoded, by segment number.</param>
    /// <param name="active">The dictionaries being decoded, to detect a reference cycle.</param>
    /// <param name="dictionary">The exported dictionary, when decoded.</param>
    /// <returns>The decode status: decoded, variant, or failed.</returns>
    public static Jbig2CodecStatus TryDecodeSymbolDictionary(
        Jbig2RawSegment segment,
        IReadOnlyDictionary<uint, Jbig2RawSegment> registry,
        Dictionary<uint, Jbig2SymbolDictionary> cache,
        HashSet<uint> active,
        out Jbig2SymbolDictionary? dictionary)
    {
        dictionary = null;

        if (cache.TryGetValue(segment.Number, out var cached))
        {
            dictionary = cached;
            return Jbig2CodecStatus.Decoded;
        }

        if (!active.Add(segment.Number))
        {
            return Jbig2CodecStatus.Variant;
        }

        try
        {
            var status = DecodeDictionary(segment, registry, cache, active, out dictionary);

            if (status == Jbig2CodecStatus.Decoded && dictionary is not null)
            {
                cache[segment.Number] = dictionary;
            }

            return status;
        }
        finally
        {
            active.Remove(segment.Number);
        }
    }

    private static Jbig2CodecStatus DecodeDictionary(
        Jbig2RawSegment segment,
        IReadOnlyDictionary<uint, Jbig2RawSegment> registry,
        Dictionary<uint, Jbig2SymbolDictionary> cache,
        HashSet<uint> active,
        out Jbig2SymbolDictionary? dictionary)
    {
        dictionary = null;
        var data = segment.Data;

        if (data.Length < 10)
        {
            return Jbig2CodecStatus.Failed;
        }

        var flags = BinaryPrimitives.ReadUInt16BigEndian(data);
        var huffman = (flags & 0x0001) != 0;
        var refinementAggregate = (flags & 0x0002) != 0;
        var template = (flags >> 10) & 0x03;

        // The bitmap context flags are not part of this slice; a Huffman or refinement/aggregate dictionary
        // is a well-formed form not ported here.
        if (huffman || refinementAggregate || (flags & 0x0300) != 0)
        {
            return Jbig2CodecStatus.Variant;
        }

        if ((flags & 0x003C) != 0)
        {
            return Jbig2CodecStatus.Failed;
        }

        var gbatBytes = template == 0 ? 8 : 2;
        var offset = 2 + gbatBytes;

        if (offset + 8 > data.Length)
        {
            return Jbig2CodecStatus.Failed;
        }

        var gbat = new int[8];

        for (var index = 0; index < gbatBytes; index++)
        {
            gbat[index] = (sbyte)data[2 + index];
        }

        var exportedCount = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
        var newSymbols = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 4));
        offset += 8;

        if (newSymbols > MaxSymbols || exportedCount > MaxSymbols)
        {
            return Jbig2CodecStatus.Failed;
        }

        var inputGlyphs = new List<Jbig2Bitmap>();

        foreach (var referred in segment.Referred)
        {
            if (!registry.TryGetValue(referred, out var candidate) || candidate.Type != 0)
            {
                continue;
            }

            var referredStatus = TryDecodeSymbolDictionary(candidate, registry, cache, active, out var referredDictionary);

            if (referredStatus != Jbig2CodecStatus.Decoded || referredDictionary is null)
            {
                return referredStatus == Jbig2CodecStatus.Failed ? Jbig2CodecStatus.Failed : Jbig2CodecStatus.Variant;
            }

            inputGlyphs.AddRange(referredDictionary.Glyphs);
        }

        if (inputGlyphs.Count + newSymbols > MaxSymbols)
        {
            return Jbig2CodecStatus.Failed;
        }

        var decoder = new Jbig2ArithDecoder(data.AsSpan(offset));
        var iadh = new Jbig2ContextModel(512);
        var iadw = new Jbig2ContextModel(512);
        var iaex = new Jbig2ContextModel(512);
        var generic = new Jbig2ContextModel(Jbig2GenericArith.ContextCount(template));
        var newGlyphs = new Jbig2Bitmap[newSymbols];
        var heightClassHeight = 0;
        var decoded = 0;
        var steps = 0;
        var stepLimit = (newSymbols * 4) + 256;

        while (decoded < newSymbols)
        {
            if (Jbig2ArithInt.Decode(decoder, iadh, out var deltaHeight) != 0)
            {
                return Jbig2CodecStatus.Failed;
            }

            heightClassHeight += deltaHeight;

            if (heightClassHeight < 0 || heightClassHeight > MaxDimension)
            {
                return Jbig2CodecStatus.Failed;
            }

            var symbolWidth = 0L;
            var before = decoded;

            for (;;)
            {
                if (++steps > stepLimit)
                {
                    return Jbig2CodecStatus.Failed;
                }

                var widthCode = Jbig2ArithInt.Decode(decoder, iadw, out var deltaWidth);

                if (widthCode > 0)
                {
                    break;
                }

                if (widthCode < 0 || decoded >= newSymbols)
                {
                    return Jbig2CodecStatus.Failed;
                }

                symbolWidth += deltaWidth;

                if (symbolWidth < 0 || symbolWidth > MaxDimension)
                {
                    return Jbig2CodecStatus.Failed;
                }

                var glyph = new Jbig2Bitmap((int)symbolWidth, heightClassHeight);

                if (!Jbig2GenericArith.Decode(decoder, generic, glyph, template, gbat, typicalPrediction: false))
                {
                    return Jbig2CodecStatus.Variant;
                }

                newGlyphs[decoded++] = glyph;
            }

            if (decoded == before)
            {
                return Jbig2CodecStatus.Failed;
            }
        }

        return DecodeExports(decoder, iaex, inputGlyphs, newGlyphs, exportedCount, out dictionary);
    }

    private static Jbig2CodecStatus DecodeExports(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel iaex,
        List<Jbig2Bitmap> inputGlyphs,
        Jbig2Bitmap[] newGlyphs,
        int exportedCount,
        out Jbig2SymbolDictionary? dictionary)
    {
        dictionary = null;
        var limit = inputGlyphs.Count + newGlyphs.Length;
        var exported = new List<Jbig2Bitmap>(exportedCount);
        var index = 0;
        var exportedFlag = false;
        var zeroRuns = 0;

        while (index < limit)
        {
            var code = Jbig2ArithInt.Decode(decoder, iaex, out var run);

            if (code != 0 || run < 0)
            {
                return Jbig2CodecStatus.Failed;
            }

            if (run == 0)
            {
                if (++zeroRuns == 1000)
                {
                    return Jbig2CodecStatus.Failed;
                }
            }
            else
            {
                zeroRuns = 0;
            }

            if (run > limit - index)
            {
                run = limit - index;
            }

            if (exportedFlag && exported.Count + run > exportedCount)
            {
                run = exportedCount - exported.Count;
            }

            for (var count = 0; count < run; count++)
            {
                if (exportedFlag)
                {
                    exported.Add(index < inputGlyphs.Count
                        ? inputGlyphs[index]
                        : newGlyphs[index - inputGlyphs.Count]);
                }

                index++;
            }

            exportedFlag = !exportedFlag;
        }

        if (exported.Count != exportedCount)
        {
            return Jbig2CodecStatus.Failed;
        }

        dictionary = new Jbig2SymbolDictionary(exported);
        return Jbig2CodecStatus.Decoded;
    }
}