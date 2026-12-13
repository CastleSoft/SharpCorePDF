using System.Buffers.Binary;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>What became of a JBIG2 page the reader tried to reconstruct.</summary>
internal enum Jbig2Outcome
{
    /// <summary>The page decoded to the bitmap <see cref="Jbig2Segments.TryDecode"/> returned.</summary>
    Decoded,

    /// <summary>The page decoded, but the bitmap is larger than the caller's inline budget.</summary>
    TooLarge,

    /// <summary>The stream is well-formed JBIG2 in a form this build does not reconstruct.</summary>
    Variant,

    /// <summary>The stream is malformed or truncated.</summary>
    Failed,
}

/// <summary>
/// The JBIG2 half of the image filters: a segment walk that finds a page, and the generic region it is
/// coded in when that region is one this build reconstructs (an MMR/G4 region covering the whole page).
/// </summary>
/// <remarks>
/// <para>
/// ADR-005 schedules <c>JBIG2Decode</c> after JPEG 2000 and asks for bit-exact bilevel output against
/// <c>jbig2dec</c>. This is the first slice of that work: it reads the segment structure far enough to find
/// the page information and the generic region a page is coded in, and it reconstructs the common scanned
/// shape — a single MMR (T.6 / CCITT Group 4) generic region covering the page — by handing those bytes to
/// the CCITT decoder this repository already has. Symbol dictionaries, text regions, generic refinement and
/// the arithmetic generic region are the next slices; a page that needs one is reported as a
/// <see cref="Jbig2Outcome.Variant"/> rather than half-decoded.
/// </para>
/// <para>
/// Nothing here re-encodes a byte; the stored payload stays the payload, and the bitmap is a decode of it.
/// The walk is bounded by the lengths the stream states and never reads past its end, so a crafted stream
/// cannot run it out of bounds.
/// </para>
/// </remarks>
internal static class Jbig2Segments
{
    // Segment types (ISO/IEC 14492-2 / T.88, 7.2.4 Table 2) this slice names.
    private const int SymbolDictionary = 0;
    private const int IntermediateTextRegion = 4;
    private const int ImmediateTextRegion = 6;
    private const int IntermediateGenericRegion = 36;
    private const int ImmediateGenericRegion = 38;
    private const int IntermediateGenericRefinement = 39;
    private const int ImmediateGenericRefinement = 40;
    private const int PageInformation = 48;
    private const int EndOfPage = 49;
    private const int EndOfFile = 50;

    // A page wider or taller than this is malformed rather than a size worth allocating for. It matches
    // the bound the CCITT decoder already applies to a fax width.
    private const int MaxDimension = 1 << 20;
    /// <summary>Decodes a JBIG2 page stream into the one-bit bitmap its page is coded in.</summary>
    /// <param name="data">The JBIG2 payload: the segment stream a <c>JBIG2Decode</c> filter carries.</param>
    /// <param name="imageWidth">The width the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="imageHeight">The height the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="maxBytes">The largest bitmap that is kept; above it the length is still stated.</param>
    /// <param name="bitmap">The packed one-bit page bitmap, or <see langword="null"/>.</param>
    /// <param name="length">The bitmap length in bytes, whether or not it was kept.</param>
    /// <returns>What became of the page.</returns>
    public static Jbig2Outcome TryDecode(
        ReadOnlySpan<byte> data,
        int? imageWidth,
        int? imageHeight,
        int maxBytes,
        out byte[]? bitmap,
        out long length)
    {
        bitmap = null;
        length = 0;

        // A page may state its geometry in a page information segment or rely on the image dictionary; a
        // region covering the page is the shape this slice reconstructs.
        var pageWidth = imageWidth is > 0 and <= MaxDimension ? imageWidth.Value : 0;
        var pageHeight = imageHeight is > 0 and <= MaxDimension ? imageHeight.Value : 0;

        var offset = 0;
        var sawSegment = false;

        while (offset < data.Length)
        {
            // The shortest segment header: number (4), flags (1), referred-to count (1), page association
            // (1) and data length (4).
            if (data.Length - offset < 11)
            {
                return Jbig2Outcome.Failed;
            }

            var number = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
            offset += 4;

            var flags = data[offset++];
            var type = flags & 0x3F;
            var pageAssociationSize = (flags & 0x40) != 0 ? 4 : 1;

            // Referred-to segment count and retention flags: the high three bits hold the count in the
            // short form; an all-ones high three bits start the long form, whose low 29 bits are the count.
            var countsByte = data[offset];
            long referred;

            if ((countsByte & 0xE0) == 0xE0)
            {
                if (data.Length - offset < 4)
                {
                    return Jbig2Outcome.Failed;
                }

                referred = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]) & 0x1FFFFFFF;
                offset += 4 + (int)((referred + 1) / 8);
            }
            else
            {
                referred = countsByte >> 5;
                offset += 1;
            }

            // Referred-to segment numbers are one, two or four bytes each, by this segment's number.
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

            var referredBytes = referred * referredSize;

            if (referredBytes > data.Length - offset)
            {
                return Jbig2Outcome.Failed;
            }

            offset += (int)referredBytes;

            // The page association follows the referred-to numbers.
            if (data.Length - offset < pageAssociationSize)
            {
                return Jbig2Outcome.Failed;
            }

            offset += pageAssociationSize;

            if (data.Length - offset < 4)
            {
                return Jbig2Outcome.Failed;
            }

            var segmentLength = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
            offset += 4;

            if (segmentLength > (uint)(data.Length - offset))
            {
                return Jbig2Outcome.Failed;
            }

            var segment = data.Slice(offset, (int)segmentLength);
            offset += (int)segmentLength;
            sawSegment = true;

            switch (type)
            {
                case PageInformation:
                    if (!TryReadPageInformation(segment, imageWidth, imageHeight, out pageWidth, out pageHeight))
                    {
                        return Jbig2Outcome.Failed;
                    }

                    break;

                case ImmediateGenericRegion:
                case IntermediateGenericRegion:
                    if (TryDecodeGenericRegion(segment, pageWidth, pageHeight, maxBytes, out bitmap, out length)
                        is { } outcome)
                    {
                        return outcome;
                    }

                    break;

                case SymbolDictionary:
                case IntermediateTextRegion:
                case ImmediateTextRegion:
                case IntermediateGenericRefinement:
                case ImmediateGenericRefinement:
                    // A page a producer coded with these is a form this slice does not reconstruct: a
                    // symbol dictionary and the text regions that draw from it, or a refinement of a
                    // region decoded here. It is reported rather than half-decoded.
                    return Jbig2Outcome.Variant;

                case EndOfFile:
                    // The stream has said it is done; whatever follows is not part of the page.
                    offset = data.Length;
                    break;

                case EndOfPage:
                default:
                    // End of page, a profile or table segment, an extension, or a type this slice does
                    // not know: skipped by its own stated length, which the walk already advanced.
                    break;
            }
        }

        // Parsed to the end without a decodable generic region: a well-formed stream this slice does not
        // reconstruct (a blank page, or only segments it skips) is a variant, not damage.
        return sawSegment ? Jbig2Outcome.Variant : Jbig2Outcome.Failed;
    }

    /// <summary>
    /// Reads a page information segment's geometry, insisting that it agrees with the image dictionary when
    /// the dictionary states one.
    /// </summary>
    /// <param name="segment">The segment data.</param>
    /// <param name="imageWidth">The width the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="imageHeight">The height the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="width">The page width, when read.</param>
    /// <param name="height">The page height, when read.</param>
    /// <returns><see langword="true"/> when the geometry is readable and agrees with the dictionary.</returns>
    private static bool TryReadPageInformation(
        ReadOnlySpan<byte> segment,
        int? imageWidth,
        int? imageHeight,
        out int width,
        out int height)
    {
        width = 0;
        height = 0;

        // The page bitmap width and height are the first eight bytes of the segment data.
        if (segment.Length < 8)
        {
            return false;
        }

        var statedWidth = BinaryPrimitives.ReadUInt32BigEndian(segment);
        var statedHeight = BinaryPrimitives.ReadUInt32BigEndian(segment[4..]);

        if (statedWidth is 0 or > MaxDimension || statedHeight is 0 or > MaxDimension)
        {
            return false;
        }

        // A page whose stated geometry disagrees with the image dictionary is not pixels: it is reported
        // as damaged rather than reinterpreted, the rule the reader already applies to a JPEG frame.
        if ((imageWidth is { } declaredWidth && declaredWidth != (int)statedWidth)
            || (imageHeight is { } declaredHeight && declaredHeight != (int)statedHeight))
        {
            return false;
        }

        width = (int)statedWidth;
        height = (int)statedHeight;
        return true;
    }

    /// <summary>Decodes a generic region segment that covers the page, by MMR or by arithmetic coding.</summary>
    /// <param name="segment">The segment data.</param>
    /// <param name="pageWidth">The page width.</param>
    /// <param name="pageHeight">The page height.</param>
    /// <param name="maxBytes">The largest bitmap that is kept.</param>
    /// <param name="bitmap">The packed bitmap, or <see langword="null"/>.</param>
    /// <param name="length">The bitmap length in bytes.</param>
    /// <returns>
    /// An outcome when the region decides the page's fate, or <see langword="null"/> when the region is not
    /// the one this slice reconstructs and the walk should keep looking.
    /// </returns>
    private static Jbig2Outcome? TryDecodeGenericRegion(
        ReadOnlySpan<byte> segment,
        int pageWidth,
        int pageHeight,
        int maxBytes,
        out byte[]? bitmap,
        out long length)
    {
        bitmap = null;
        length = 0;

        // Region segment information field (16 bytes) and the region flags byte precede the generic
        // region flags byte, which precedes the coded data.
        if (segment.Length < 18)
        {
            return Jbig2Outcome.Failed;
        }

        var regionWidth = BinaryPrimitives.ReadUInt32BigEndian(segment);
        var regionHeight = BinaryPrimitives.ReadUInt32BigEndian(segment[4..]);
        var regionX = BinaryPrimitives.ReadUInt32BigEndian(segment[8..]);
        var regionY = BinaryPrimitives.ReadUInt32BigEndian(segment[12..]);

        var genericFlags = segment[17];
        var isMmr = (genericFlags & 0x01) != 0;

        // Composition of several regions onto the page, or a region that does not cover it, is not the
        // shape this slice reconstructs.
        if (pageWidth <= 0
            || pageHeight <= 0
            || regionX != 0
            || regionY != 0
            || regionWidth != (uint)pageWidth
            || regionHeight != (uint)pageHeight)
        {
            return Jbig2Outcome.Variant;
        }

        if (!isMmr)
        {
            return TryDecodeArithmeticRegion(
                segment, genericFlags, pageWidth, pageHeight, maxBytes, out bitmap, out length);
        }

        // An MMR generic region is a T.6 (G4) strip over the page: the same coding the CCITT decoder
        // reads, with the page's own width and height. BlackIs1 keeps the bitmap in the polarity the page
        // states, which is the polarity jbig2dec reports.
        var parameters = new PdfDictionary()
            .SetInteger("K", -1)
            .SetInteger("Columns", pageWidth)
            .SetInteger("Rows", pageHeight);
        parameters.Set("BlackIs1", PdfBoolean.From(true));

        if (!PdfFilters.TryDecodeCcitt(segment[18..], parameters, null, maxBytes, out var decoded, out var produced))
        {
            // The bytes identify themselves as an MMR region and cannot be decoded: damage.
            return Jbig2Outcome.Failed;
        }

        bitmap = decoded;
        length = produced;

        return decoded is null ? Jbig2Outcome.TooLarge : Jbig2Outcome.Decoded;
    }

    /// <summary>Decodes an arithmetic generic region that covers the page, for template 0 without TPGD.</summary>
    /// <param name="segment">The segment data, including the region header and adaptive template pixels.</param>
    /// <param name="genericFlags">The generic region flags byte.</param>
    /// <param name="pageWidth">The page width.</param>
    /// <param name="pageHeight">The page height.</param>
    /// <param name="maxBytes">The largest bitmap that is kept.</param>
    /// <param name="bitmap">The packed bitmap, or <see langword="null"/>.</param>
    /// <param name="length">The bitmap length in bytes.</param>
    /// <returns>What became of the region.</returns>
    private static Jbig2Outcome TryDecodeArithmeticRegion(
        ReadOnlySpan<byte> segment,
        byte genericFlags,
        int pageWidth,
        int pageHeight,
        int maxBytes,
        out byte[]? bitmap,
        out long length)
    {
        bitmap = null;
        length = 0;

        // Generic region flags: bit 0 MMR, bits 1-2 GBTEMPLATE, bit 3 TPGDON (T.88 7.4.6.3). MMR was handled
        // above, so this is the arithmetic path.
        var template = (genericFlags & 0x06) >> 1;
        var typicalPrediction = (genericFlags & 0x08) != 0;

        var stride = (pageWidth + 7) / 8;
        var total = (long)stride * pageHeight;

        if (total > maxBytes)
        {
            length = total;
            return Jbig2Outcome.TooLarge;
        }

        if (template == 0)
        {
            // Template 0 states four adaptive template pixels (eight signed bytes) before the coded data.
            if (segment.Length < 26)
            {
                return Jbig2Outcome.Failed;
            }

            var gbat = new int[8];

            for (var index = 0; index < 8; index++)
            {
                gbat[index] = (sbyte)segment[18 + index];
            }

            if (typicalPrediction)
            {
                // Typical prediction is implemented for the standard adaptive template pixels only.
                if (!IsStandardTemplate0(gbat))
                {
                    return Jbig2Outcome.Variant;
                }

                bitmap = DecodeTemplate0Tpgd(segment[26..], pageWidth, pageHeight, stride);
            }
            else
            {
                bitmap = DecodeTemplate0(segment[26..], pageWidth, pageHeight, gbat, stride);
            }
        }
        else
        {
            // Templates 1-3 state one adaptive template pixel (two signed bytes) before the coded data.
            if (segment.Length < 20)
            {
                return Jbig2Outcome.Failed;
            }

            bitmap = DecodeTemplateSmall(
                segment[20..], pageWidth, pageHeight, template,
                (sbyte)segment[18], (sbyte)segment[19], stride, typicalPrediction);
        }

        length = total;
        return Jbig2Outcome.Decoded;
    }

    /// <summary>Decodes a template-0 generic region into a packed one-bit bitmap.</summary>
    /// <param name="data">The arithmetic-coded bytes.</param>
    /// <param name="width">The region width.</param>
    /// <param name="height">The region height.</param>
    /// <param name="gbat">The four adaptive template pixel pairs, as x/y offsets.</param>
    /// <param name="stride">The packed row length in bytes.</param>
    /// <returns>The packed bitmap.</returns>
    private static byte[] DecodeTemplate0(ReadOnlySpan<byte> data, int width, int height, int[] gbat, int stride)
    {
        var mq = new Jbig2ArithDecoder(data, 1 << 16);
        var image = new byte[stride * height];

        for (var y = 0; y < height; y++)
        {
            uint outByte = 0;
            var outBits = 8;
            uint pd = 0;
            uint ppd = 0;
            var d = stride * y;
            var pline = -1;
            var ppline = -1;

            if (y >= 1)
            {
                pline = stride * (y - 1);
                pd = (uint)image[pline] << 8;
                pline++;

                if (width > 8)
                {
                    pd |= image[pline];
                    pline++;
                }
            }

            if (y >= 2)
            {
                ppline = stride * (y - 2);
                ppd = (uint)image[ppline] << 8;
                ppline++;

                if (width > 8)
                {
                    ppd |= image[ppline];
                    ppline++;
                }
            }

            for (var x = 0; x < width; x++)
            {
                var context = (int)(outByte & 0x000F);
                context |= GetPixel(image, stride, width, height, x + gbat[0], y + gbat[1]) << 4;
                context |= (int)((pd >> 8) & 0x03E0);
                context |= GetPixel(image, stride, width, height, x + gbat[2], y + gbat[3]) << 10;
                context |= GetPixel(image, stride, width, height, x + gbat[4], y + gbat[5]) << 11;
                context |= (int)((ppd >> 2) & 0x7000);
                context |= GetPixel(image, stride, width, height, x + gbat[6], y + gbat[7]) << 15;

                var bit = mq.Decode(context);

                pd <<= 1;
                ppd <<= 1;
                outByte = unchecked((outByte << 1) | (uint)bit);
                outBits--;
                image[d] = (byte)(outByte << outBits);

                if (outBits == 0)
                {
                    outBits = 8;
                    d++;

                    if (x + 9 < width && pline >= 0)
                    {
                        pd |= image[pline];
                        pline++;

                        if (ppline >= 0)
                        {
                            ppd |= image[ppline];
                            ppline++;
                        }
                    }
                }
            }

            if (outBits != 8)
            {
                image[d] = (byte)(outByte << outBits);
            }
        }

        return image;
    }

    /// <summary>Determines whether the adaptive template pixels are the standard ones for template 0.</summary>
    /// <param name="gbat">The four adaptive template pixel pairs.</param>
    /// <returns><see langword="true"/> for the standard positions the typical-prediction path assumes.</returns>
    private static bool IsStandardTemplate0(int[] gbat) =>
        gbat[0] == 3 && gbat[1] == -1
        && gbat[2] == -3 && gbat[3] == -1
        && gbat[4] == 2 && gbat[5] == -2
        && gbat[6] == -2 && gbat[7] == -2;

    /// <summary>Decodes a template-0 generic region with typical prediction into a packed bitmap.</summary>
    /// <param name="data">The arithmetic-coded bytes.</param>
    /// <param name="width">The region width.</param>
    /// <param name="height">The region height.</param>
    /// <param name="stride">The packed row length in bytes.</param>
    /// <returns>The packed bitmap.</returns>
    /// <remarks>
    /// A line starts with one decision against the pseudo-context <c>0x9B25</c>; a set typical-prediction bit
    /// means the line equals the one above it and no pixel is decoded. This path assumes the standard adaptive
    /// template pixels, which merge into the 16-bit context as <c>(out &amp; 0xF) | ((pd &gt;&gt; 8) &amp; 0x7F0) |
    /// ((ppd &gt;&gt; 2) &amp; 0xF800)</c>.
    /// </remarks>
    private static byte[] DecodeTemplate0Tpgd(ReadOnlySpan<byte> data, int width, int height, int stride)
    {
        var mq = new Jbig2ArithDecoder(data, 1 << 16);
        var image = new byte[stride * height];
        var typical = 0;

        for (var y = 0; y < height; y++)
        {
            typical ^= mq.Decode(0x9B25);

            if (typical != 0)
            {
                if (y > 0)
                {
                    Array.Copy(image, (y - 1) * stride, image, y * stride, stride);
                }

                continue;
            }

            uint outByte = 0;
            var outBits = 8;
            uint pd = 0;
            uint ppd = 0;
            var d = stride * y;
            var pline = -1;
            var ppline = -1;

            if (y > 0)
            {
                pline = stride * (y - 1);
                pd = (uint)image[pline] << 8;
                pline++;

                if (width > 8)
                {
                    pd |= image[pline];
                    pline++;
                }

                if (y > 1)
                {
                    ppline = stride * (y - 2);
                    ppd = (uint)image[ppline] << 8;
                    ppline++;

                    if (width > 8)
                    {
                        ppd |= image[ppline];
                        ppline++;
                    }
                }
            }

            for (var x = 0; x < width; x++)
            {
                var context = (int)(outByte & 0x00F);
                context |= (int)((pd >> 8) & 0x7F0);
                context |= (int)((ppd >> 2) & 0xF800);

                var bit = mq.Decode(context);

                pd <<= 1;
                ppd <<= 1;
                outByte = unchecked((outByte << 1) | (uint)bit);
                outBits--;

                if (outBits == 0)
                {
                    outBits = 8;
                    image[d] = (byte)outByte;
                    d++;

                    if (x + 9 < width && y > 0 && pline >= 0)
                    {
                        pd |= image[pline];
                        pline++;

                        if (y > 1 && ppline >= 0)
                        {
                            ppd |= image[ppline];
                            ppline++;
                        }
                    }
                }
            }

            if (outBits != 8)
            {
                image[d] = (byte)(outByte << outBits);
            }
        }

        return image;
    }

    /// <summary>Decodes a generic region for template 1, 2 or 3 into a packed one-bit bitmap.</summary>
    /// <param name="data">The arithmetic-coded bytes.</param>
    /// <param name="width">The region width.</param>
    /// <param name="height">The region height.</param>
    /// <param name="template">The template, 1, 2 or 3.</param>
    /// <param name="adaptiveX">The adaptive template pixel's x offset.</param>
    /// <param name="adaptiveY">The adaptive template pixel's y offset.</param>
    /// <param name="stride">The packed row length in bytes.</param>
    /// <param name="typicalPrediction">Whether the region uses typical prediction, where a line that repeats the one above is copied.</param>
    /// <returns>The packed bitmap.</returns>
    /// <remarks>
    /// Each of these templates packs the current row's decoded pixels, one adaptive template pixel and the one
    /// or two rows above into a 13-bit (template 1) or 10-bit (templates 2 and 3) context. The context masks are
    /// the standard's, ported from <c>jbig2dec</c>'s <c>jbig2_decode_generic_template{1,2,3}_unopt</c>.
    /// </remarks>
    private static byte[] DecodeTemplateSmall(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        int template,
        int adaptiveX,
        int adaptiveY,
        int stride,
        bool typicalPrediction)
    {
        var mq = new Jbig2ArithDecoder(data, 1 << (template == 1 ? 13 : 10));
        var image = new byte[stride * height];
        var ltpContext = template switch { 1 => 0x0795, 2 => 0x00E5, _ => 0x0195 };
        var typical = 0;

        for (var y = 0; y < height; y++)
        {
            if (typicalPrediction)
            {
                typical ^= mq.Decode(ltpContext);

                if (typical != 0)
                {
                    if (y > 0)
                    {
                        Array.Copy(image, (y - 1) * stride, image, y * stride, stride);
                    }

                    continue;
                }
            }

            uint outByte = 0;
            var outBits = 8;
            uint pd = 0;
            uint ppd = 0;
            var d = stride * y;
            var pline = -1;
            var ppline = -1;

            if (y >= 1)
            {
                pline = stride * (y - 1);
                pd = (uint)image[pline] << 8;
                pline++;

                if (width > 8)
                {
                    pd |= image[pline];
                    pline++;
                }
            }

            if (template <= 2 && y >= 2)
            {
                ppline = stride * (y - 2);
                ppd = (uint)image[ppline] << 8;
                ppline++;

                if (width > 8)
                {
                    ppd |= image[ppline];
                    ppline++;
                }
            }

            for (var x = 0; x < width; x++)
            {
                var at = GetPixel(image, stride, width, height, x + adaptiveX, y + adaptiveY);

                var context = template switch
                {
                    1 => (int)(outByte & 0x07) | (at << 3) | (int)((pd >> 9) & 0x1F0) | (int)((ppd >> 4) & 0x1E00),
                    2 => (int)(outByte & 0x03) | (at << 2) | (int)((pd >> 11) & 0x078) | (int)((ppd >> 7) & 0x380),
                    _ => (int)(outByte & 0x0F) | (at << 4) | (int)((pd >> 9) & 0x3E0),
                };

                var bit = mq.Decode(context);

                pd <<= 1;
                ppd <<= 1;
                outByte = unchecked((outByte << 1) | (uint)bit);
                outBits--;
                image[d] = (byte)(outByte << outBits);

                if (outBits == 0)
                {
                    outBits = 8;
                    d++;

                    if (x + 9 < width && pline >= 0)
                    {
                        pd |= image[pline];
                        pline++;

                        if (ppline >= 0)
                        {
                            ppd |= image[ppline];
                            ppline++;
                        }
                    }
                }
            }

            if (outBits != 8)
            {
                image[d] = (byte)(outByte << outBits);
            }
        }

        return image;
    }

    /// <summary>Reads one bit of a packed bitmap, zero outside it.</summary>
    /// <param name="image">The packed bitmap.</param>
    /// <param name="stride">The packed row length in bytes.</param>
    /// <param name="width">The bitmap width.</param>
    /// <param name="height">The bitmap height.</param>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <returns>The bit at that position, or zero when it lies outside the bitmap.</returns>
    private static int GetPixel(byte[] image, int stride, int width, int height, int x, int y)
    {
        if (x < 0 || x >= width || y < 0 || y >= height)
        {
            return 0;
        }

        return (image[(y * stride) + (x >> 3)] >> (7 - (x & 7))) & 1;
    }
}

