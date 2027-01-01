namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>Decodes the arithmetic generic refinement region of ISO/IEC 14492-2 (T.88 6.3).</summary>
/// <remarks>
/// A refinement region decodes a new bitmap from a reference bitmap and the bits it has already set in
/// the new one. The two templates are the context builders of <c>jbig2dec</c>'s
/// <c>jbig2_refinement.c</c>; typical prediction is its <c>TPGRON</c> loop, and the generic refinement
/// segment that uses this code names the page or an intermediate region as its reference.
/// </remarks>
internal static class Jbig2Refinement
{
    /// <summary>Decodes one generic refinement region into an already allocated bitmap.</summary>
    /// <param name="decoder">The arithmetic engine over the segment's coded bytes.</param>
    /// <param name="contexts">The refinement context pool (8 192 for template 0, 1 024 for 1).</param>
    /// <param name="image">The bitmap to fill.</param>
    /// <param name="reference">The reference bitmap.</param>
    /// <param name="template">The refinement template, 0 or 1.</param>
    /// <param name="grat">The four adaptive template offsets (template 0 only).</param>
    /// <param name="typicalPrediction">Whether <c>TPGRON</c> is enabled.</param>
    public static void Decode(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel contexts,
        Jbig2Bitmap image,
        Jbig2Bitmap reference,
        int template,
        int[] grat,
        bool typicalPrediction)
    {
        var width = image.Width;
        var height = image.Height;
        var typical = 0;
        var startContext = template == 0 ? 0x100 : 0x40;

        for (var y = 0; y < height; y++)
        {
            if (typicalPrediction)
            {
                typical ^= contexts.Decode(decoder, startContext);
            }

            for (var x = 0; x < width; x++)
            {
                DecodePixel(decoder, contexts, image, reference, template, grat, typical, x, y);
            }
        }
    }

    private static void DecodePixel(
        Jbig2ArithDecoder decoder,
        Jbig2ContextModel contexts,
        Jbig2Bitmap image,
        Jbig2Bitmap reference,
        int template,
        int[] grat,
        int typical,
        int x,
        int y)
    {
        if (typical != 0)
        {
            var implicitBit = ImplicitValue(reference, x, y);

            if (implicitBit >= 0)
            {
                image.SetPixel(x, y, implicitBit);
                return;
            }
        }

        var context = template == 0
            ? Context0(image, reference, x, y, grat)
            : Context1(image, reference, x, y);
        image.SetPixel(x, y, contexts.Decode(decoder, context));
    }

    private static int ImplicitValue(Jbig2Bitmap reference, int x, int y)
    {
        var value = reference.GetPixel(x, y);

        for (var row = y - 1; row <= y + 1; row++)
        {
            for (var column = x - 1; column <= x + 1; column++)
            {
                if (reference.GetPixel(column, row) != value)
                {
                    return -1;
                }
            }
        }

        return value;
    }

    private static int Context0(Jbig2Bitmap image, Jbig2Bitmap reference, int x, int y, int[] grat)
    {
        var context = image.GetPixel(x - 1, y);
        context |= image.GetPixel(x + 1, y - 1) << 1;
        context |= image.GetPixel(x, y - 1) << 2;
        context |= image.GetPixel(x + grat[0], y + grat[1]) << 3;
        context |= reference.GetPixel(x + 1, y + 1) << 4;
        context |= reference.GetPixel(x, y + 1) << 5;
        context |= reference.GetPixel(x - 1, y + 1) << 6;
        context |= reference.GetPixel(x + 1, y) << 7;
        context |= reference.GetPixel(x, y) << 8;
        context |= reference.GetPixel(x - 1, y) << 9;
        context |= reference.GetPixel(x + 1, y - 1) << 10;
        context |= reference.GetPixel(x, y - 1) << 11;
        context |= reference.GetPixel(x + grat[2], y + grat[3]) << 12;
        return context;
    }

    private static int Context1(Jbig2Bitmap image, Jbig2Bitmap reference, int x, int y)
    {
        var context = image.GetPixel(x - 1, y);
        context |= image.GetPixel(x + 1, y - 1) << 1;
        context |= image.GetPixel(x, y - 1) << 2;
        context |= image.GetPixel(x - 1, y - 1) << 3;
        context |= reference.GetPixel(x + 1, y + 1) << 4;
        context |= reference.GetPixel(x, y + 1) << 5;
        context |= reference.GetPixel(x + 1, y) << 6;
        context |= reference.GetPixel(x, y) << 7;
        context |= reference.GetPixel(x - 1, y) << 8;
        context |= reference.GetPixel(x, y - 1) << 9;
        return context;
    }
}