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

        if (!IsValidRegionSize(width, height, regionFlags))
        {
            return Jbig2CodecStatus.Failed;
        }

        var flags = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(17));

        if ((flags & 0x0003) != 0)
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

        var glyphStatus = CollectGlyphs(segment, registry, cache, active, out var glyphs);

        if (glyphStatus != Jbig2CodecStatus.Decoded)
        {
            return glyphStatus;
        }

        var codeLength = CalculateCodeLength(glyphs.Count);
        var region = new Jbig2Bitmap((int)width, (int)height);
        region.Clear(defaultPixel ? 1 : 0);

        var decoder = new TextRegionDecoder
        {
            Arithmetic = new Jbig2ArithDecoder(data.AsSpan(23)),
            Iadt = new Jbig2ContextModel(512),
            Iafs = new Jbig2ContextModel(512),
            Iads = new Jbig2ContextModel(512),
            Iait = new Jbig2ContextModel(512),
            Iaid = new Jbig2ContextModel(1 << codeLength),
            CodeLength = codeLength,
            Glyphs = glyphs,
            Region = region,
            Strips = strips,
            ReferenceCorner = referenceCorner,
            Transposed = transposed,
            Combine = combine,
            StripOffset = stripOffset,
            InstanceCount = (int)instanceCount,
        };

        var decodeStatus = decoder.Decode();

        if (decodeStatus == Jbig2CodecStatus.Decoded)
        {
            image = region;
        }

        return decodeStatus;
    }

    private static bool IsValidRegionSize(uint width, uint height, int regionFlags) =>
        width != 0 && height != 0
        && width <= MaxDimension && height <= MaxDimension
        && (regionFlags & 8) == 0;

    private static int CalculateCodeLength(int glyphCount)
    {
        var codeLength = 0;

        while ((1 << codeLength) < glyphCount)
        {
            codeLength++;
        }

        return codeLength;
    }

    private static Jbig2CodecStatus CollectGlyphs(
        Jbig2RawSegment segment,
        IReadOnlyDictionary<uint, Jbig2RawSegment> registry,
        Dictionary<uint, Jbig2SymbolDictionary> cache,
        HashSet<uint> active,
        out List<Jbig2Bitmap> glyphs)
    {
        glyphs = [];

        foreach (var referred in segment.Referred)
        {
            if (!registry.TryGetValue(referred, out var candidate) || candidate.Type != 0)
            {
                continue;
            }

            var status = Jbig2SymbolCodec.TryDecodeSymbolDictionary(
                candidate,
                registry,
                cache,
                active,
                out var dictionary);

            if (status != Jbig2CodecStatus.Decoded || dictionary is null)
            {
                return status == Jbig2CodecStatus.Failed ? Jbig2CodecStatus.Failed : Jbig2CodecStatus.Variant;
            }

            glyphs.AddRange(dictionary.Glyphs);
        }

        // A text region that draws nothing cannot be reconstructed: it is the form the slice names,
        // not damage.
        return glyphs.Count == 0 ? Jbig2CodecStatus.Variant : Jbig2CodecStatus.Decoded;
    }

    private sealed class TextRegionDecoder
    {
        private int stripT;
        private int firstS;
        private int cursorS;
        private int instances;
        private int steps;
        private int stepLimit;

        public required Jbig2ArithDecoder Arithmetic { get; init; }

        public required Jbig2ContextModel Iadt { get; init; }

        public required Jbig2ContextModel Iafs { get; init; }

        public required Jbig2ContextModel Iads { get; init; }

        public required Jbig2ContextModel Iait { get; init; }

        public required Jbig2ContextModel Iaid { get; init; }

        public required int CodeLength { get; init; }

        public required List<Jbig2Bitmap> Glyphs { get; init; }

        public required Jbig2Bitmap Region { get; init; }

        public required int Strips { get; init; }

        public required int ReferenceCorner { get; init; }

        public required bool Transposed { get; init; }

        public required int Combine { get; init; }

        public required int StripOffset { get; init; }

        public required int InstanceCount { get; init; }

        public Jbig2CodecStatus Decode()
        {
            stepLimit = (InstanceCount * 8) + 64;

            if (Jbig2ArithInt.Decode(Arithmetic, Iadt, out var initialStrip) != 0)
            {
                return Jbig2CodecStatus.Failed;
            }

            stripT = initialStrip * -Strips;

            while (instances < InstanceCount)
            {
                if (Jbig2ArithInt.Decode(Arithmetic, Iadt, out var deltaT) != 0)
                {
                    return Jbig2CodecStatus.Failed;
                }

                stripT += deltaT * Strips;

                if (!DecodeStrip())
                {
                    return Jbig2CodecStatus.Failed;
                }
            }

            return Jbig2CodecStatus.Decoded;
        }

        private bool DecodeStrip()
        {
            var firstSymbol = true;

            for (;;)
            {
                if (++steps > stepLimit)
                {
                    return false;
                }

                if (firstSymbol)
                {
                    if (!DecodeFirstCursor())
                    {
                        return false;
                    }

                    firstSymbol = false;
                }
                else
                {
                    var next = ReadNextCursor();

                    if (next > 0)
                    {
                        break;
                    }

                    if (next < 0)
                    {
                        return false;
                    }
                }

                if (!DecodeSymbol())
                {
                    return false;
                }
            }

            return true;
        }

        private bool DecodeFirstCursor()
        {
            if (Jbig2ArithInt.Decode(Arithmetic, Iafs, out var firstDelta) != 0)
            {
                return false;
            }

            firstS += firstDelta;
            cursorS = firstS;
            return true;
        }

        private int ReadNextCursor()
        {
            if (instances > InstanceCount)
            {
                return 1;
            }

            var cursorCode = Jbig2ArithInt.Decode(Arithmetic, Iads, out var deltaS);

            if (cursorCode > 0)
            {
                return 1;
            }

            if (cursorCode < 0)
            {
                return -1;
            }

            cursorS += deltaS + StripOffset;
            return 0;
        }

        private bool DecodeSymbol()
        {
            if (!TryReadT(out var t))
            {
                return false;
            }

            var id = Jbig2ArithIaid.Decode(Arithmetic, Iaid, CodeLength);
            var glyph = id >= 0 && id < Glyphs.Count ? Glyphs[id] : null;

            ApplyLeadingOffset(glyph);
            var (x, y) = Place(glyph, cursorS, t, ReferenceCorner, Transposed);

            if (glyph is not null)
            {
                Region.Compose(glyph, x, y, Combine);
            }

            ApplyTrailingOffset(glyph);
            instances++;
            return true;
        }

        private bool TryReadT(out int t)
        {
            var cursorT = 0;

            if (Strips != 1)
            {
                var tCode = Jbig2ArithInt.Decode(Arithmetic, Iait, out cursorT);

                if (tCode != 0)
                {
                    t = 0;
                    return false;
                }
            }

            t = stripT + cursorT;
            return true;
        }

        private void ApplyLeadingOffset(Jbig2Bitmap? glyph)
        {
            if (glyph is null)
            {
                return;
            }

            var leading = Transposed ? (ReferenceCorner & 1) == 0 : ReferenceCorner > 1;

            if (leading)
            {
                cursorS += (Transposed ? glyph.Height : glyph.Width) - 1;
            }
        }

        private void ApplyTrailingOffset(Jbig2Bitmap? glyph)
        {
            if (glyph is null)
            {
                return;
            }

            var trailing = Transposed ? (ReferenceCorner & 1) != 0 : ReferenceCorner < 2;

            if (trailing)
            {
                cursorS += (Transposed ? glyph.Height : glyph.Width) - 1;
            }
        }

        private static (int X, int Y) Place(
            Jbig2Bitmap? glyph,
            int s,
            int t,
            int referenceCorner,
            bool transposed)
        {
            var horizontal = transposed ? t : s;
            var vertical = transposed ? s : t;

            if (referenceCorner is 2 or 3)
            {
                horizontal = Anchored(horizontal, glyph?.Width);
            }

            if (referenceCorner is 0 or 2)
            {
                vertical = Anchored(vertical, glyph?.Height);
            }

            return (horizontal, vertical);
        }

        private static int Anchored(int coordinate, int? extent) =>
            extent is { } value ? coordinate - value + 1 : coordinate + 1;
    }
}