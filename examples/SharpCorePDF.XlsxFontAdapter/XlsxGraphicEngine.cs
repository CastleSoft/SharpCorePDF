using System.Text;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using ClosedXML.Graphics;

namespace SharpCorePDF.XlsxFontAdapter;

/// <summary>Measures ClosedXML text with SharpCorePDF's <c>PdfTypeface</c> over caller-supplied TrueType bytes.</summary>
/// <remarks>
/// The conversions follow ClosedXML 0.105.1's <c>DefaultGraphicEngine</c>: points to pixels is
/// <c>points / 72 * dpi</c>; height is <c>(Ascender - 2 * Descender)</c>; descent is <c>-Descender</c>;
/// glyph-box values are rounded away from zero. Pictures have no SharpCorePDF equivalent and are refused
/// explicitly rather than delegated to the SixLabors-backed engine. Text is measured rune by rune the way
/// <c>PdfTypeface.Measure</c> sums advances: no shaping and no normalization are applied, a combining mark is
/// its own rune, and a font without a glyph for a rune raises the named <see cref="ArgumentException"/>.
/// </remarks>
internal sealed class XlsxGraphicEngine : IXLGraphicEngine
{
    private readonly FontSet fonts;

    /// <summary>Initializes the adapter over a caller-supplied font set.</summary>
    /// <param name="fonts">The faces to measure with.</param>
    public XlsxGraphicEngine(FontSet fonts) => this.fonts = fonts;

    /// <inheritdoc />
    public XLPictureInfo GetPictureInfo(Stream imageStream, XLPictureFormat expectedFormat) =>
        throw new NotSupportedException("The SharpCorePDF font adapter measures text only; pictures are not supported.");

    /// <inheritdoc />
    public double GetTextHeight(IXLFontBase font, double dpiY)
    {
        var metrics = fonts.For(font).Metrics;

        return Pixels((metrics.Ascent - (2 * metrics.Descent)) * font.FontSize / metrics.UnitsPerEm, dpiY);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A line break is not passed to <c>PdfTypeface.Measure</c>, which refuses it; the widest line is the
    /// width, and an empty line contributes nothing.
    /// </remarks>
    public double GetTextWidth(string text, IXLFontBase font, double dpiX)
    {
        ArgumentNullException.ThrowIfNull(text);

        var face = fonts.For(font);
        var widest = 0d;

        foreach (var line in text.Split(['\r', '\n']))
        {
            if (line.Length == 0)
            {
                continue;
            }

            widest = Math.Max(widest, face.Measure(line, font.FontSize));
        }

        return Pixels(widest, dpiX);
    }

    /// <inheritdoc />
    public double GetMaxDigitWidth(IXLFontBase font, double dpiX)
    {
        var face = fonts.For(font);
        var widest = 0d;

        for (var digit = '0'; digit <= '9'; digit++)
        {
            widest = Math.Max(widest, face.Measure(digit.ToString(), font.FontSize));
        }

        return Pixels(widest, dpiX);
    }

    /// <inheritdoc />
    public double GetDescent(IXLFontBase font, double dpiY)
    {
        var metrics = fonts.For(font).Metrics;

        return Pixels(-metrics.Descent * font.FontSize / metrics.UnitsPerEm, dpiY);
    }

    /// <inheritdoc />
    public GlyphBox GetGlyphBox(ReadOnlySpan<int> graphemeCluster, IXLFontBase font, Dpi dpi)
    {
        var face = fonts.For(font);
        var text = string.Concat(graphemeCluster.ToArray().Select(codePoint => new Rune(codePoint).ToString()));
        var advance = Pixels(face.Measure(text, font.FontSize), dpi.X);
        var em = font.FontSize / 72d * dpi.X;
        var descent = GetDescent(font, dpi.Y);

        return new GlyphBox(
            (float)Math.Round(advance, MidpointRounding.AwayFromZero),
            (float)Math.Round(em, MidpointRounding.AwayFromZero),
            (float)Math.Round(descent, MidpointRounding.AwayFromZero));
    }

    private static double Pixels(double points, double dpi) => points / 72d * dpi;
}
