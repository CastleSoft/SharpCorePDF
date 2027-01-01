namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>Decodes arithmetic generic regions into a bitmap using a caller-owned context pool.</summary>
/// <remarks>
/// The page generic region in <see cref="Jbig2Segments"/> creates its decoder and contexts per segment.
/// A symbol dictionary and a text region share one arithmetic state and its generic-region contexts across
/// every glyph or instance, so this port takes both from the caller. It is the unoptimized template loops of
/// <c>jbig2dec</c>'s <c>jbig2_generic.c</c>, with typical prediction where the segment enables it.
/// </remarks>
internal static class Jbig2GenericArith
{
    /// <summary>Gets the number of generic-region contexts a template uses.</summary>
    /// <param name="template">The template, 0 to 3.</param>
    /// <returns>65 536 for template 0, 8 192 for 1 and 1 024 for 2 or 3.</returns>
    public static int ContextCount(int template) => template switch
    {
        0 => 1 << 16,
        1 => 1 << 13,
        _ => 1 << 10,
    };

    /// <summary>Decodes one arithmetic generic region into an already allocated bitmap.</summary>
    /// <param name="decoder">The arithmetic engine over the segment's coded bytes.</param>
    /// <param name="contexts">The generic-region context pool, shared across the segment's regions.</param>
    /// <param name="image">The bitmap to fill.</param>
    /// <param name="template">The generic-region template, 0 to 3.</param>
    /// <param name="gbat">The adaptive template pixel pairs (four for template 0, one for 1 to 3).</param>
    /// <param name="typicalPrediction">Whether typical prediction is enabled.</param>
    /// <returns><see langword="true"/> when the template and adaptive pixels are in the ported subset.</returns>
    public static bool Decode(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel contexts,
        Jbig2Bitmap image,
        int template,
        int[] gbat,
        bool typicalPrediction)
    {
        if (template == 0)
        {
            if (typicalPrediction && !IsStandardTemplate0(gbat))
            {
                return false;
            }

            if (typicalPrediction)
            {
                DecodeTemplate0Tpgd(decoder, contexts, image);
            }
            else
            {
                DecodeTemplate0(decoder, contexts, image, gbat);
            }

            return true;
        }

        DecodeTemplateSmall(decoder, contexts, image, template, gbat[0], gbat[1], typicalPrediction);
        return true;
    }

    /// <summary>Determines whether the adaptive template pixels are the standard template-0 positions.</summary>
    /// <param name="gbat">The four adaptive template pixel pairs.</param>
    /// <returns><see langword="true"/> for the standard positions.</returns>
    private static bool IsStandardTemplate0(int[] gbat) =>
        gbat[0] == 3 && gbat[1] == -1
        && gbat[2] == -3 && gbat[3] == -1
        && gbat[4] == 2 && gbat[5] == -2
        && gbat[6] == -2 && gbat[7] == -2;

    /// <summary>Decodes a template-0 region without typical prediction.</summary>
    /// <param name="decoder">The arithmetic engine.</param>
    /// <param name="contexts">The generic-region context pool.</param>
    /// <param name="image">The bitmap to fill.</param>
    /// <param name="gbat">The four adaptive template pixel pairs.</param>
    private static void DecodeTemplate0(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel contexts,
        Jbig2Bitmap image,
        int[] gbat)
    {
        var width = image.Width;
        var height = image.Height;

        for (var y = 0; y < height; y++)
        {
            var row = new RowState(image, y);
            InitializeReferenceLines(ref row, includeSecondPrevious: true);

            for (var x = 0; x < width; x++)
            {
                var context = Template0Context(image, ref row, gbat, x);
                var bit = contexts.Decode(decoder, context);
                WriteDecodedBit(ref row, bit, x, writeEveryBit: true);
            }

            FinishRow(ref row);
        }
    }

    /// <summary>Decodes a template-0 region with typical prediction and the standard adaptive pixels.</summary>
    /// <param name="decoder">The arithmetic engine.</param>
    /// <param name="contexts">The generic-region context pool.</param>
    /// <param name="image">The bitmap to fill.</param>
    private static void DecodeTemplate0Tpgd(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel contexts,
        Jbig2Bitmap image)
    {
        var width = image.Width;
        var height = image.Height;
        var stride = image.Stride;
        var pixels = image.Data;
        var typical = 0;

        for (var y = 0; y < height; y++)
        {
            typical ^= contexts.Decode(decoder, 0x9B25);

            if (typical != 0)
            {
                if (y > 0)
                {
                    Array.Copy(pixels, (y - 1) * stride, pixels, y * stride, stride);
                }

                continue;
            }

            var row = new RowState(image, y);
            InitializeReferenceLines(ref row, includeSecondPrevious: true);

            for (var x = 0; x < width; x++)
            {
                var context = Template0TpgdContext(ref row);
                var bit = contexts.Decode(decoder, context);
                WriteDecodedBit(ref row, bit, x, writeEveryBit: false);
            }

            FinishRow(ref row);
        }
    }

    /// <summary>Decodes a template 1, 2 or 3 region into an already allocated bitmap.</summary>
    private static void DecodeTemplateSmall(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel contexts,
        Jbig2Bitmap image,
        int template,
        int adaptiveX,
        int adaptiveY,
        bool typicalPrediction)
    {
        var width = image.Width;
        var height = image.Height;
        var stride = image.Stride;
        var pixels = image.Data;
        var ltpContext = template switch { 1 => 0x0795, 2 => 0x00E5, _ => 0x0195 };
        var typical = 0;

        for (var y = 0; y < height; y++)
        {
            if (typicalPrediction)
            {
                typical ^= contexts.Decode(decoder, ltpContext);

                if (typical != 0)
                {
                    if (y > 0)
                    {
                        Array.Copy(pixels, (y - 1) * stride, pixels, y * stride, stride);
                    }

                    continue;
                }
            }

            var row = new RowState(image, y);
            InitializeReferenceLines(ref row, includeSecondPrevious: template <= 2);

            for (var x = 0; x < width; x++)
            {
                var at = image.GetPixel(x + adaptiveX, y + adaptiveY);
                var context = SmallContext(template, ref row, at);
                var bit = contexts.Decode(decoder, context);
                WriteDecodedBit(ref row, bit, x, writeEveryBit: true);
            }

            FinishRow(ref row);
        }
    }

    private static void InitializeReferenceLines(ref RowState row, bool includeSecondPrevious)
    {
        var y = row.Y;
        var width = row.Width;
        var stride = row.Stride;
        var pixels = row.Pixels;

        if (y >= 1)
        {
            row.Pline = stride * (y - 1);
            row.Pd = (uint)pixels[row.Pline] << 8;
            row.Pline++;

            if (width > 8)
            {
                row.Pd |= pixels[row.Pline];
                row.Pline++;
            }
        }

        if (includeSecondPrevious && y >= 2)
        {
            row.Ppline = stride * (y - 2);
            row.Ppd = (uint)pixels[row.Ppline] << 8;
            row.Ppline++;

            if (width > 8)
            {
                row.Ppd |= pixels[row.Ppline];
                row.Ppline++;
            }
        }
    }

    private static int Template0Context(Jbig2Bitmap image, ref RowState row, int[] gbat, int x)
    {
        var context = (int)(row.OutByte & 0x000F);
        context |= image.GetPixel(x + gbat[0], row.Y + gbat[1]) << 4;
        context |= (int)((row.Pd >> 8) & 0x03E0);
        context |= image.GetPixel(x + gbat[2], row.Y + gbat[3]) << 10;
        context |= image.GetPixel(x + gbat[4], row.Y + gbat[5]) << 11;
        context |= (int)((row.Ppd >> 2) & 0x7000);
        context |= image.GetPixel(x + gbat[6], row.Y + gbat[7]) << 15;
        return context;
    }

    private static int Template0TpgdContext(ref RowState row)
    {
        var context = (int)(row.OutByte & 0x00F);
        context |= (int)((row.Pd >> 8) & 0x7F0);
        context |= (int)((row.Ppd >> 2) & 0xF800);
        return context;
    }

    private static int SmallContext(int template, ref RowState row, int at) => template switch
    {
        1 => (int)(row.OutByte & 0x07) | (at << 3) | (int)((row.Pd >> 9) & 0x1F0) | (int)((row.Ppd >> 4) & 0x1E00),
        2 => (int)(row.OutByte & 0x03) | (at << 2) | (int)((row.Pd >> 11) & 0x078) | (int)((row.Ppd >> 7) & 0x380),
        _ => (int)(row.OutByte & 0x0F) | (at << 4) | (int)((row.Pd >> 9) & 0x3E0),
    };

    private static void WriteDecodedBit(ref RowState row, int bit, int x, bool writeEveryBit)
    {
        unchecked
        {
            row.Pd <<= 1;
            row.Ppd <<= 1;
            row.OutByte = (row.OutByte << 1) | (uint)bit;
            row.OutBits--;

            if (writeEveryBit)
            {
                row.Pixels[row.D] = (byte)(row.OutByte << row.OutBits);
            }

            if (row.OutBits != 0)
            {
                return;
            }

            row.OutBits = 8;

            if (!writeEveryBit)
            {
                row.Pixels[row.D] = (byte)row.OutByte;
            }

            row.D++;
            RefillLineBuffers(ref row, x);
        }
    }

    private static void RefillLineBuffers(ref RowState row, int x)
    {
        if (x + 9 >= row.Width || row.Pline < 0)
        {
            return;
        }

        row.Pd |= row.Pixels[row.Pline];
        row.Pline++;

        if (row.Ppline >= 0)
        {
            row.Ppd |= row.Pixels[row.Ppline];
            row.Ppline++;
        }
    }

    private static void FinishRow(ref RowState row)
    {
        if (row.OutBits != 8)
        {
            row.Pixels[row.D] = (byte)(row.OutByte << row.OutBits);
        }
    }

    private ref struct RowState
    {
        public RowState(Jbig2Bitmap image, int y)
        {
            Image = image;
            Y = y;
            D = image.Stride * y;
            OutByte = 0;
            OutBits = 8;
            Pd = 0;
            Ppd = 0;
            Pline = -1;
            Ppline = -1;
        }

        public Jbig2Bitmap Image { get; }

        public int Y { get; }

        public byte[] Pixels => Image.Data;

        public int Width => Image.Width;

        public int Stride => Image.Stride;

        public int D;

        public uint OutByte;

        public int OutBits;

        public uint Pd;

        public uint Ppd;

        public int Pline;

        public int Ppline;
    }
}