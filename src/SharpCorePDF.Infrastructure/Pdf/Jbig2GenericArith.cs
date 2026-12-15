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
        var stride = image.Stride;
        var pixels = image.Data;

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
                pd = (uint)pixels[pline] << 8;
                pline++;

                if (width > 8)
                {
                    pd |= pixels[pline];
                    pline++;
                }
            }

            if (y >= 2)
            {
                ppline = stride * (y - 2);
                ppd = (uint)pixels[ppline] << 8;
                ppline++;

                if (width > 8)
                {
                    ppd |= pixels[ppline];
                    ppline++;
                }
            }

            for (var x = 0; x < width; x++)
            {
                var context = (int)(outByte & 0x000F);
                context |= image.GetPixel(x + gbat[0], y + gbat[1]) << 4;
                context |= (int)((pd >> 8) & 0x03E0);
                context |= image.GetPixel(x + gbat[2], y + gbat[3]) << 10;
                context |= image.GetPixel(x + gbat[4], y + gbat[5]) << 11;
                context |= (int)((ppd >> 2) & 0x7000);
                context |= image.GetPixel(x + gbat[6], y + gbat[7]) << 15;

                var bit = contexts.Decode(decoder, context);

                pd <<= 1;
                ppd <<= 1;
                outByte = unchecked((outByte << 1) | (uint)bit);
                outBits--;
                pixels[d] = (byte)(outByte << outBits);

                if (outBits == 0)
                {
                    outBits = 8;
                    d++;

                    if (x + 9 < width && pline >= 0)
                    {
                        pd |= pixels[pline];
                        pline++;

                        if (ppline >= 0)
                        {
                            ppd |= pixels[ppline];
                            ppline++;
                        }
                    }
                }
            }

            if (outBits != 8)
            {
                pixels[d] = (byte)(outByte << outBits);
            }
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
                pd = (uint)pixels[pline] << 8;
                pline++;

                if (width > 8)
                {
                    pd |= pixels[pline];
                    pline++;
                }

                if (y > 1)
                {
                    ppline = stride * (y - 2);
                    ppd = (uint)pixels[ppline] << 8;
                    ppline++;

                    if (width > 8)
                    {
                        ppd |= pixels[ppline];
                        ppline++;
                    }
                }
            }

            for (var x = 0; x < width; x++)
            {
                var context = (int)(outByte & 0x00F);
                context |= (int)((pd >> 8) & 0x7F0);
                context |= (int)((ppd >> 2) & 0xF800);

                var bit = contexts.Decode(decoder, context);

                pd <<= 1;
                ppd <<= 1;
                outByte = unchecked((outByte << 1) | (uint)bit);
                outBits--;

                if (outBits == 0)
                {
                    outBits = 8;
                    pixels[d] = (byte)outByte;
                    d++;

                    if (x + 9 < width && y > 0 && pline >= 0)
                    {
                        pd |= pixels[pline];
                        pline++;

                        if (y > 1 && ppline >= 0)
                        {
                            ppd |= pixels[ppline];
                            ppline++;
                        }
                    }
                }
            }

            if (outBits != 8)
            {
                pixels[d] = (byte)(outByte << outBits);
            }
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
                pd = (uint)pixels[pline] << 8;
                pline++;

                if (width > 8)
                {
                    pd |= pixels[pline];
                    pline++;
                }
            }

            if (template <= 2 && y >= 2)
            {
                ppline = stride * (y - 2);
                ppd = (uint)pixels[ppline] << 8;
                ppline++;

                if (width > 8)
                {
                    ppd |= pixels[ppline];
                    ppline++;
                }
            }

            for (var x = 0; x < width; x++)
            {
                var at = image.GetPixel(x + adaptiveX, y + adaptiveY);
                var context = template switch
                {
                    1 => (int)(outByte & 0x07) | (at << 3) | (int)((pd >> 9) & 0x1F0) | (int)((ppd >> 4) & 0x1E00),
                    2 => (int)(outByte & 0x03) | (at << 2) | (int)((pd >> 11) & 0x078) | (int)((ppd >> 7) & 0x380),
                    _ => (int)(outByte & 0x0F) | (at << 4) | (int)((pd >> 9) & 0x3E0),
                };

                var bit = contexts.Decode(decoder, context);

                pd <<= 1;
                ppd <<= 1;
                outByte = unchecked((outByte << 1) | (uint)bit);
                outBits--;
                pixels[d] = (byte)(outByte << outBits);

                if (outBits == 0)
                {
                    outBits = 8;
                    d++;

                    if (x + 9 < width && pline >= 0)
                    {
                        pd |= pixels[pline];
                        pline++;

                        if (ppline >= 0)
                        {
                            ppd |= pixels[ppline];
                            ppline++;
                        }
                    }
                }
            }

            if (outBits != 8)
            {
                pixels[d] = (byte)(outByte << outBits);
            }
        }
    }

}