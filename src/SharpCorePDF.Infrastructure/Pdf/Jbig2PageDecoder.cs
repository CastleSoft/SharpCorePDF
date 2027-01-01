using System.Buffers.Binary;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>The segment walk, page composition and region dispatch of the JBIG2 decoder.</summary>
internal static class Jbig2PageDecoder
{
    private const int MaxDimension = 1 << 20;

    /// <summary>Decodes a page stream, with optional globals, into the page's packed one-bit bitmap.</summary>
    /// <param name="globals">The global segments, or an empty span.</param>
    /// <param name="data">The page segment stream.</param>
    /// <param name="imageWidth">The width the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="imageHeight">The height the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="maxBytes">The largest page bitmap that is kept.</param>
    /// <param name="bitmap">The packed page bitmap, or <see langword="null"/>.</param>
    /// <param name="length">The page bitmap length in bytes.</param>
    /// <returns>What became of the page.</returns>
    public static Jbig2Outcome TryDecode(
        ReadOnlySpan<byte> globals,
        ReadOnlySpan<byte> data,
        int? imageWidth,
        int? imageHeight,
        int maxBytes,
        out byte[]? bitmap,
        out long length)
    {
        bitmap = null;
        length = 0;

        var state = new PageDecodeState(imageWidth, imageHeight, maxBytes);

        if (!TryParseSegments(globals, state.Registry, page: null)
            || !TryParseSegments(data, state.Registry, state.PageSegments)
            || state.PageSegments.Count == 0)
        {
            return Jbig2Outcome.Failed;
        }

        var outcome = state.Decode();

        if (outcome is Jbig2Outcome.Decoded or Jbig2Outcome.TooLarge)
        {
            bitmap = state.ResultBitmap;
            length = state.ResultLength;
        }

        return outcome;
    }

    private static bool TryParseSegments(
        ReadOnlySpan<byte> source,
        Dictionary<uint, Jbig2RawSegment> registry,
        List<Jbig2RawSegment>? page)
    {
        var offset = 0;

        while (offset < source.Length)
        {
            if (source.Length - offset < 11)
            {
                return false;
            }

            var number = BinaryPrimitives.ReadUInt32BigEndian(source[offset..]);
            offset += 4;

            var flags = source[offset++];
            var type = flags & 0x3F;
            var pageAssociationSize = (flags & 0x40) != 0 ? 4 : 1;

            if (!TryReadSegmentReferencesHeader(source, ref offset, out var referred)
                || !TryReadReferences(source, ref offset, referred, number, out var references)
                || !TryReadPageAssociation(source, ref offset, pageAssociationSize, out var pageAssociation)
                || !TryReadSegmentData(source, ref offset, out var bytes))
            {
                return false;
            }

            var record = new Jbig2RawSegment(number, type, pageAssociation, references, bytes);
            registry[number] = record;
            page?.Add(record);

            if (type == 51)
            {
                break;
            }
        }

        return true;
    }

    private static bool TryReadSegmentReferencesHeader(
        ReadOnlySpan<byte> source,
        ref int offset,
        out long referred)
    {
        var countsByte = source[offset];

        if ((countsByte & 0xE0) == 0xE0)
        {
            if (source.Length - offset < 4)
            {
                referred = 0;
                return false;
            }

            referred = BinaryPrimitives.ReadUInt32BigEndian(source[offset..]) & 0x1FFFFFFF;
            offset += 4 + (int)((referred + 1) / 8);
        }
        else
        {
            referred = countsByte >> 5;
            offset += 1;
        }

        return offset <= source.Length;
    }

    private static bool TryReadReferences(
        ReadOnlySpan<byte> source,
        ref int offset,
        long referred,
        uint number,
        out uint[] references)
    {
        references = [];
        int referredSize;

        if (number <= 256)
        {
            referredSize = 1;
        }
        else if (number <= 65536)
        {
            referredSize = 2;
        }
        else
        {
            referredSize = 4;
        }

        if (referred * referredSize > source.Length - offset)
        {
            return false;
        }

        references = new uint[(int)referred];

        for (var index = 0; index < references.Length; index++)
        {
            references[index] = ReadReference(source[offset..], referredSize);
            offset += referredSize;
        }

        return true;
    }

    private static uint ReadReference(ReadOnlySpan<byte> source, int size) => size switch
    {
        1 => source[0],
        2 => BinaryPrimitives.ReadUInt16BigEndian(source),
        _ => BinaryPrimitives.ReadUInt32BigEndian(source),
    };

    private static bool TryReadPageAssociation(
        ReadOnlySpan<byte> source,
        ref int offset,
        int size,
        out int pageAssociation)
    {
        if (source.Length - offset < size)
        {
            pageAssociation = 0;
            return false;
        }

        pageAssociation = size == 4
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(source[offset..])
            : source[offset];
        offset += size;
        return true;
    }

    private static bool TryReadSegmentData(ReadOnlySpan<byte> source, ref int offset, out byte[] bytes)
    {
        bytes = [];

        if (source.Length - offset < 4)
        {
            return false;
        }

        var segmentLength = BinaryPrimitives.ReadUInt32BigEndian(source[offset..]);
        offset += 4;

        if (segmentLength > (uint)(source.Length - offset))
        {
            return false;
        }

        bytes = source.Slice(offset, (int)segmentLength).ToArray();
        offset += (int)segmentLength;
        return true;
    }

    private sealed class PageDecodeState
    {
        private readonly int? imageWidth;
        private readonly int? imageHeight;
        private readonly int maxBytes;

        private int pageWidth;
        private int pageHeight;
        private Jbig2Bitmap? pageBitmap;
        private bool pageTooLarge;
        private bool decodedRegion;
        private long pageLength;

        public PageDecodeState(int? imageWidth, int? imageHeight, int maxBytes)
        {
            this.imageWidth = imageWidth;
            this.imageHeight = imageHeight;
            this.maxBytes = maxBytes;
            pageWidth = imageWidth is > 0 and <= MaxDimension ? imageWidth.Value : 0;
            pageHeight = imageHeight is > 0 and <= MaxDimension ? imageHeight.Value : 0;
        }

        public Dictionary<uint, Jbig2RawSegment> Registry { get; } = [];

        public List<Jbig2RawSegment> PageSegments { get; } = [];

        public Dictionary<uint, Jbig2SymbolDictionary> Dictionaries { get; } = [];

        public HashSet<uint> Active { get; } = [];

        public Dictionary<uint, Jbig2Bitmap> Intermediate { get; } = [];

        public byte[]? ResultBitmap { get; private set; }

        public long ResultLength { get; private set; }

        public int MaxBytes => maxBytes;

        public Jbig2Bitmap? PageBitmap => pageBitmap;

        public Jbig2Outcome Decode()
        {
            foreach (var segment in PageSegments)
            {
                var outcome = ProcessSegment(segment);

                if (outcome is not null)
                {
                    return outcome.Value;
                }
            }

            if (pageTooLarge)
            {
                ResultLength = pageLength;
                return Jbig2Outcome.TooLarge;
            }

            if (decodedRegion && pageBitmap is not null)
            {
                ResultBitmap = pageBitmap.Data;
                ResultLength = ResultBitmap.Length;
                return Jbig2Outcome.Decoded;
            }

            return Jbig2Outcome.Variant;
        }

        private static Jbig2Outcome Map(Jbig2CodecStatus status) => status switch
        {
            Jbig2CodecStatus.Decoded => Jbig2Outcome.Decoded,
            Jbig2CodecStatus.TooLarge => Jbig2Outcome.TooLarge,
            Jbig2CodecStatus.Variant => Jbig2Outcome.Variant,
            _ => Jbig2Outcome.Failed,
        };

        private static int ReadPosition(byte[] data, int offset) =>
            BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset)) is var value && value <= int.MaxValue
                ? (int)value
                : int.MaxValue;

        private static Jbig2CodecStatus TryDecodeGenericRegion(
            Jbig2RawSegment segment,
            int maxBytes,
            out Jbig2Bitmap? image,
            out int x,
            out int y,
            out int op)
        {
            image = null;
            x = 0;
            y = 0;
            op = 0;
            var data = segment.Data;

            if (data.Length < 18)
            {
                return Jbig2CodecStatus.Failed;
            }

            var width = BinaryPrimitives.ReadUInt32BigEndian(data);
            var height = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
            x = ReadPosition(data, 8);
            y = ReadPosition(data, 12);
            op = data[16] & 7;

            if (width == 0 || height == 0 || width > MaxDimension || height > MaxDimension || op > 4)
            {
                return Jbig2CodecStatus.Failed;
            }

            var stride = ((int)width + 7) / 8;
            var total = (long)stride * height;

            if (total > maxBytes)
            {
                return Jbig2CodecStatus.TooLarge;
            }

            var genericFlags = data[17];
            image = new Jbig2Bitmap((int)width, (int)height);

            if ((genericFlags & 0x01) != 0)
            {
                return DecodeGenericCcitt(data, (int)width, (int)height, total, maxBytes, image);
            }

            var template = (genericFlags & 0x06) >> 1;
            var typicalPrediction = (genericFlags & 0x08) != 0;
            return DecodeGenericArith(data, image, template, typicalPrediction);
        }

        private static Jbig2CodecStatus DecodeGenericCcitt(
            byte[] data,
            int width,
            int height,
            long total,
            int maxBytes,
            Jbig2Bitmap image)
        {
            var parameters = new PdfDictionary()
                .SetInteger("K", -1)
                .SetInteger("Columns", width)
                .SetInteger("Rows", height);
            parameters.Set("BlackIs1", PdfBoolean.From(true));

            if (!PdfFilters.TryDecodeCcitt(data.AsSpan(18), parameters, null, maxBytes, out var decoded, out var produced)
                || decoded is null)
            {
                return decoded is null && produced == total ? Jbig2CodecStatus.TooLarge : Jbig2CodecStatus.Failed;
            }

            decoded.CopyTo(image.Data.AsSpan());
            return Jbig2CodecStatus.Decoded;
        }

        private static Jbig2CodecStatus DecodeGenericArith(
            byte[] data,
            Jbig2Bitmap image,
            int template,
            bool typicalPrediction)
        {
            if (template == 0)
            {
                if (data.Length < 26)
                {
                    return Jbig2CodecStatus.Failed;
                }

                var gbat = new int[8];

                for (var index = 0; index < 8; index++)
                {
                    gbat[index] = (sbyte)data[18 + index];
                }

                if (typicalPrediction && !IsStandardTemplate0(gbat))
                {
                    return Jbig2CodecStatus.Variant;
                }

                return DecodeGenericArithmetic(data.AsSpan(26), image, template, gbat, typicalPrediction);
            }

            if (data.Length < 20)
            {
                return Jbig2CodecStatus.Failed;
            }

            var shortGbat = new[] { (int)(sbyte)data[18], (int)(sbyte)data[19] };
            return DecodeGenericArithmetic(data.AsSpan(20), image, template, shortGbat, typicalPrediction);
        }

        private static Jbig2CodecStatus DecodeGenericArithmetic(
            ReadOnlySpan<byte> code,
            Jbig2Bitmap image,
            int template,
            int[] gbat,
            bool typicalPrediction)
        {
            var decoder = new Jbig2ArithDecoder(code);
            var contexts = new Jbig2ContextModel(Jbig2GenericArith.ContextCount(template));

            return Jbig2GenericArith.Decode(decoder, contexts, image, template, gbat, typicalPrediction)
                ? Jbig2CodecStatus.Decoded
                : Jbig2CodecStatus.Variant;
        }

        private static bool IsStandardTemplate0(int[] gbat) =>
            gbat[0] == 3 && gbat[1] == -1
            && gbat[2] == -3 && gbat[3] == -1
            && gbat[4] == 2 && gbat[5] == -2
            && gbat[6] == -2 && gbat[7] == -2;

        private static Jbig2CodecStatus TryDecodeRefinementRegion(
            Jbig2RawSegment segment,
            PageDecodeState state,
            out Jbig2Bitmap? image,
            out int x,
            out int y,
            out int op)
        {
            image = null;
            x = 0;
            y = 0;
            op = 0;
            var data = segment.Data;

            if (data.Length < 18)
            {
                return Jbig2CodecStatus.Failed;
            }

            var width = BinaryPrimitives.ReadUInt32BigEndian(data);
            var height = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
            x = ReadPosition(data, 8);
            y = ReadPosition(data, 12);
            op = data[16] & 7;
            var flags = data[17];
            var template = flags & 0x01;
            var typicalPrediction = (flags & 0x02) != 0;

            if ((flags & 0xFC) != 0)
            {
                return Jbig2CodecStatus.Variant;
            }

            if (width == 0 || height == 0 || width > MaxDimension || height > MaxDimension || op > 4)
            {
                return Jbig2CodecStatus.Failed;
            }

            var codedAt = template == 0 ? 22 : 18;

            if (data.Length < codedAt)
            {
                return Jbig2CodecStatus.Failed;
            }

            var total = (long)(((int)width + 7) / 8) * height;

            if (total > state.MaxBytes)
            {
                return Jbig2CodecStatus.TooLarge;
            }

            var grat = ReadRefinementAt(template, data);

            if (!TryGetRefinementReference(segment, state, out var reference))
            {
                return Jbig2CodecStatus.Failed;
            }

            image = new Jbig2Bitmap((int)width, (int)height);
            DecodeRefinement(data, image, reference!, template, grat, typicalPrediction);
            return Jbig2CodecStatus.Decoded;
        }

        private static int[] ReadRefinementAt(int template, byte[] data)
        {
            var grat = new int[4];

            if (template != 0)
            {
                return grat;
            }

            for (var index = 0; index < 4; index++)
            {
                grat[index] = (sbyte)data[18 + index];
            }

            return grat;
        }

        private static bool TryGetRefinementReference(
            Jbig2RawSegment segment,
            PageDecodeState state,
            out Jbig2Bitmap? reference)
        {
            reference = null;

            if (segment.Referred.Length == 0)
            {
                reference = state.PageBitmap;
                return reference is not null;
            }

            foreach (var referred in segment.Referred)
            {
                if (!state.Intermediate.TryGetValue(referred, out reference))
                {
                    continue;
                }

                return reference is not null;
            }

            return false;
        }

        private static void DecodeRefinement(
            byte[] data,
            Jbig2Bitmap image,
            Jbig2Bitmap reference,
            int template,
            int[] grat,
            bool typicalPrediction)
        {
            var codedAt = template == 0 ? 22 : 18;
            var decoder = new Jbig2ArithDecoder(data.AsSpan(codedAt));
            var contexts = new Jbig2ContextModel(template == 0 ? 1 << 13 : 1 << 10);
            Jbig2Refinement.Decode(decoder, contexts, image, reference, template, grat, typicalPrediction);
        }

        private static bool TryReadPageInformation(
            byte[] segment,
            int? imageWidth,
            int? imageHeight,
            out int width,
            out int height)
        {
            width = 0;
            height = 0;

            if (segment.Length < 8)
            {
                return false;
            }

            var statedWidth = BinaryPrimitives.ReadUInt32BigEndian(segment);
            var statedHeight = BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(4));

            if (statedWidth is 0 or > MaxDimension || statedHeight is 0 or > MaxDimension)
            {
                return false;
            }

            if ((imageWidth is { } declaredWidth && declaredWidth != (int)statedWidth)
                || (imageHeight is { } declaredHeight && declaredHeight != (int)statedHeight))
            {
                return false;
            }

            width = (int)statedWidth;
            height = (int)statedHeight;
            return true;
        }

        private Jbig2Outcome? ProcessSegment(Jbig2RawSegment segment)
        {
            switch (segment.Type)
            {
                case 48: // Page information
                    return ProcessPageInformation(segment);

                case 0: // Symbol dictionary: decoded on demand by a referring text region.
                case 49: // End of page
                case 50: // End of stripe
                case 51: // End of file
                    return null;

                case 36: // Intermediate generic region
                case 38: // Immediate generic region
                case 39: // Immediate lossless generic region
                    return ProcessGenericRegion(segment);

                case 4: // Intermediate text region
                case 6: // Immediate text region
                case 7: // Immediate lossless text region
                    return ProcessTextRegion(segment);

                case 40: // Intermediate generic refinement region
                case 42: // Immediate generic refinement region
                case 43: // Immediate lossless generic refinement region
                    return ProcessRefinementRegion(segment);

                default:
                    return null;
            }
        }

        private Jbig2Outcome? ProcessPageInformation(Jbig2RawSegment segment)
        {
            if (!TryReadPageInformation(segment.Data, imageWidth, imageHeight, out var width, out var height))
            {
                return Jbig2Outcome.Failed;
            }

            pageWidth = width;
            pageHeight = height;
            var defaultPixel = segment.Data.Length > 16 && (segment.Data[16] & 4) != 0 ? 1 : 0;
            pageLength = (long)((pageWidth + 7) / 8) * pageHeight;

            if (pageLength > maxBytes)
            {
                pageTooLarge = true;
                pageBitmap = null;
            }
            else
            {
                pageBitmap = new Jbig2Bitmap(pageWidth, pageHeight);
                pageBitmap.Clear(defaultPixel);
            }

            return null;
        }

        private Jbig2Outcome? ProcessGenericRegion(Jbig2RawSegment segment)
        {
            if (pageWidth <= 0 || pageHeight <= 0)
            {
                return Jbig2Outcome.Variant;
            }

            if (pageTooLarge)
            {
                ResultLength = pageLength;
                return Jbig2Outcome.TooLarge;
            }

            var status = TryDecodeGenericRegion(segment, maxBytes, out var image, out var x, out var y, out var op);

            if (status != Jbig2CodecStatus.Decoded || image is null)
            {
                return Map(status);
            }

            PlaceRegion(segment, image, x, y, op, intermediateType: 36);
            return null;
        }

        private Jbig2Outcome? ProcessTextRegion(Jbig2RawSegment segment)
        {
            if (pageWidth <= 0 || pageHeight <= 0)
            {
                return Jbig2Outcome.Variant;
            }

            if (pageTooLarge)
            {
                ResultLength = pageLength;
                return Jbig2Outcome.TooLarge;
            }

            var status = Jbig2TextCodec.TryDecodeTextRegion(
                segment,
                Registry,
                Dictionaries,
                Active,
                out var image);

            if (status != Jbig2CodecStatus.Decoded || image is null)
            {
                return Map(status);
            }

            PlaceRegion(
                segment,
                image,
                ReadPosition(segment.Data, 8),
                ReadPosition(segment.Data, 12),
                segment.Data[16] & 7,
                intermediateType: 4);
            return null;
        }

        private Jbig2Outcome? ProcessRefinementRegion(Jbig2RawSegment segment)
        {
            if (pageWidth <= 0 || pageHeight <= 0)
            {
                return Jbig2Outcome.Variant;
            }

            if (pageTooLarge)
            {
                ResultLength = pageLength;
                return Jbig2Outcome.TooLarge;
            }

            var status = TryDecodeRefinementRegion(segment, this, out var image, out var x, out var y, out var op);

            if (status != Jbig2CodecStatus.Decoded || image is null)
            {
                return Map(status);
            }

            PlaceRegion(segment, image, x, y, op, intermediateType: 40);
            return null;
        }

        private void PlaceRegion(
            Jbig2RawSegment segment,
            Jbig2Bitmap image,
            int x,
            int y,
            int op,
            int intermediateType)
        {
            if (segment.Type != intermediateType)
            {
                pageBitmap!.Compose(image, x, y, op);
                decodedRegion = true;
            }
            else
            {
                Intermediate[segment.Number] = image;
            }
        }
    }
}

