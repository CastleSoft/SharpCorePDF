using System.Buffers.Binary;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>The arithmetic text region path of JBIG2 (T.88 6.4).</summary>
/// <remarks>
/// A text region draws symbol instances from the dictionaries it refers to, in strips of one or more
/// symbol rows. This slice ports the arithmetic form with <c>SBHUFF</c> and <c>SBREFINE</c> clear —
/// the shape <c>jbig2enc</c> writes — and names the Huffman and refinement forms as variants. A region
/// that draws from no dictionary cannot be reconstructed and is a variant as well.
/// </remarks>
internal static class Jbig2TextCodec
{
    private const int MaxDimension = 1 << 20;
    private const int MaxInstances = 1_000_000;

    /// <summary>Decodes one text region segment into its own bitmap.</summary>
    /// <param name="segment">The raw text region segment.</param>
    /// <param name="registry">Every segment seen in the globals and page streams, by number.</param>
    /// <param name="cache">The symbol dictionaries already decoded, by segment number.</param>
    /// <param name="active">The dictionaries being decoded, to detect a reference cycle.</param>
    /// <param name="image">The decoded region bitmap, when decoded.</param>
    /// <returns>The decode status: decoded, variant, or failed.</returns>
    public static Jbig2CodecStatus TryDecodeTextRegion(
        Jbig2RawSegment segment,
        IReadOnlyDictionary<uint, Jbig2RawSegment> registry,
        Dictionary<uint, Jbig2SymbolDictionary> cache,
        HashSet<uint> active,
        out Jbig2Bitmap? image)
    {
        image = null;
        var data = segment.Data;

        // Region segment info (17 bytes), text region flags (2) and SBNUMINSTANCES (4).
        if (data.Length < 23)
        {
            return Jbig2CodecStatus.Failed;
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(data);
        var height = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
        var regionFlags = data[16];

        if (width == 0 || height == 0 || width > MaxDimension || height > MaxDimension || (regionFlags & 8) != 0)
        {
            return Jbig2CodecStatus.Failed;
        }

        var flags = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(17));
        var huffman = (flags & 0x0001) != 0;
        var refinement = (flags & 0x0002) != 0;

        if (huffman || refinement)
        {
            return Jbig2CodecStatus.Variant;
        }

        var logStrips = (flags & 0x000C) >> 2;
        var strips = 1 << logStrips;
        var referenceCorner = (flags & 0x0030) >> 4;
        var transposed = (flags & 0x0040) != 0;
        var combine = (flags & 0x0180) >> 7;
        var defaultPixel = (flags & 0x0200) != 0;
        var stripOffset = (flags & 0x7C00) >> 10;
        stripOffset = stripOffset > 0x0F ? stripOffset - 0x20 : stripOffset;
        var instanceCount = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(19));

        if (instanceCount > MaxInstances)
        {
            return Jbig2CodecStatus.Failed;
        }

        var glyphs = new List<Jbig2Bitmap>();

        foreach (var referred in segment.Referred)
        {
            if (!registry.TryGetValue(referred, out var candidate) || candidate.Type != 0)
            {
                continue;
            }

            var status = Jbig2SymbolCodec.TryDecodeSymbolDictionary(candidate, registry, cache, active, out var dictionary);

            if (status != Jbig2CodecStatus.Decoded || dictionary is null)
            {
                return status == Jbig2CodecStatus.Failed ? Jbig2CodecStatus.Failed : Jbig2CodecStatus.Variant;
            }

            glyphs.AddRange(dictionary.Glyphs);
        }

        if (glyphs.Count == 0)
        {
            // A text region that draws nothing cannot be reconstructed: it is the form the slice names,
            // not damage.
            return Jbig2CodecStatus.Variant;
        }

        var codeLength = 0;

        while ((1 << codeLength) < glyphs.Count)
        {
            codeLength++;
        }

        var region = new Jbig2Bitmap((int)width, (int)height);
        region.Clear(defaultPixel ? 1 : 0);

        var decoder = new Jbig2ArithDecoder(data.AsSpan(23));
        var iadt = new Jbig2ContextModel(512);
        var iafs = new Jbig2ContextModel(512);
        var iads = new Jbig2ContextModel(512);
        var iait = new Jbig2ContextModel(512);
        var iaid = new Jbig2ContextModel(1 << codeLength);
        var decodeStatus = DecodeInstances(
            decoder, iadt, iafs, iads, iait, iaid, codeLength, glyphs, region,
            strips, referenceCorner, transposed, combine, stripOffset, (int)instanceCount);

        if (decodeStatus == Jbig2CodecStatus.Decoded)
        {
            image = region;
        }

        return decodeStatus;
    }

    private static Jbig2CodecStatus DecodeInstances(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel iadt,
        Jbig2ContextModel iafs,
        Jbig2ContextModel iads,
        Jbig2ContextModel iait,
        Jbig2ContextModel iaid,
        int codeLength,
        List<Jbig2Bitmap> glyphs,
        Jbig2Bitmap region,
        int strips,
        int referenceCorner,
        bool transposed,
        int combine,
        int stripOffset,
        int instanceCount)
    {
        if (Jbig2ArithInt.Decode(decoder, iadt, out var initialStrip) != 0)
        {
            return Jbig2CodecStatus.Failed;
        }

        var stripT = initialStrip * -strips;
        var firstS = 0;
        var cursorS = 0;
        var instances = 0;
        var steps = 0;
        var stepLimit = (instanceCount * 8) + 64;

        while (instances < instanceCount)
        {
            if (Jbig2ArithInt.Decode(decoder, iadt, out var deltaT) != 0)
            {
                return Jbig2CodecStatus.Failed;
            }

            stripT += deltaT * strips;
            var firstSymbol = true;

            for (;;)
            {
                if (++steps > stepLimit)
                {
                    return Jbig2CodecStatus.Failed;
                }

                if (firstSymbol)
                {
                    if (Jbig2ArithInt.Decode(decoder, iafs, out var firstDelta) != 0)
                    {
                        return Jbig2CodecStatus.Failed;
                    }

                    firstS += firstDelta;
                    cursorS = firstS;
                    firstSymbol = false;
                }
                else
                {
                    if (instances > instanceCount)
                    {
                        break;
                    }

                    var cursorCode = Jbig2ArithInt.Decode(decoder, iads, out var deltaS);

                    if (cursorCode > 0)
                    {
                        break;
                    }

                    if (cursorCode < 0)
                    {
                        return Jbig2CodecStatus.Failed;
                    }

                    cursorS += deltaS + stripOffset;
                }

                var cursorT = 0;

                if (strips != 1)
                {
                    var tCode = Jbig2ArithInt.Decode(decoder, iait, out cursorT);

                    if (tCode != 0)
                    {
                        return Jbig2CodecStatus.Failed;
                    }
                }

                var t = stripT + cursorT;
                var id = Jbig2ArithIaid.Decode(decoder, iaid, codeLength);
                var glyph = id >= 0 && id < glyphs.Count ? glyphs[id] : null;

                if ((!transposed && referenceCorner > 1 && glyph is not null)
                    || (transposed && (referenceCorner & 1) == 0 && glyph is not null))
                {
                    cursorS += (transposed ? glyph.Height : glyph.Width) - 1;
                }

                var s = cursorS;
                var (x, y) = Place(glyph, s, t, referenceCorner, transposed);

                if (glyph is not null)
                {
                    region.Compose(glyph, x, y, combine);
                }

                if ((!transposed && referenceCorner < 2 && glyph is not null)
                    || (transposed && (referenceCorner & 1) != 0 && glyph is not null))
                {
                    cursorS += (transposed ? glyph.Height : glyph.Width) - 1;
                }

                instances++;
            }
        }

        return Jbig2CodecStatus.Decoded;
    }

    private static (int X, int Y) Place(
        Jbig2Bitmap? glyph,
        int s,
        int t,
        int referenceCorner,
        bool transposed)
    {
        if (!transposed)
        {
            return referenceCorner switch
            {
                1 => (s, t),
                3 => (glyph is null ? s + 1 : s - glyph.Width + 1, t),
                0 => (s, glyph is null ? t + 1 : t - glyph.Height + 1),
                _ => (glyph is null ? s + 1 : s - glyph.Width + 1,
                    glyph is null ? t + 1 : t - glyph.Height + 1),
            };
        }

        return referenceCorner switch
        {
            1 => (t, s),
            3 => (glyph is null ? t + 1 : t - glyph.Width + 1, s),
            0 => (t, glyph is null ? s + 1 : s - glyph.Height + 1),
            _ => (glyph is null ? t + 1 : t - glyph.Width + 1,
                glyph is null ? s + 1 : s - glyph.Height + 1),
        };
    }
}