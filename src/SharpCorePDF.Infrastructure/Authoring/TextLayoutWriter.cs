using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Writes laid-out text runs into a content stream as PDF text objects.</summary>
/// <remarks>
/// Every run becomes one text object with its own font, size, colour and text state. The position is
/// stated in the canvas's top-left coordinates and converted to PDF user space here, so the canvas never
/// has to know the height of the page.
/// </remarks>
internal static class TextLayoutWriter
{
    /// <summary>Writes one text operation.</summary>
    /// <param name="destination">The content stream.</param>
    /// <param name="page">The page, which states the height the y coordinate is measured from.</param>
    /// <param name="text">The operation.</param>
    /// <param name="resources">The resources of the page.</param>
    public static void Write(
        ContentStreamBuilder destination,
        PdfPageCanvas page,
        TextOperation text,
        PageResources resources) =>
        Write(
            destination,
            page.Height,
            text.Text,
            text.X,
            text.Y,
            text.Typeface,
            text.Size,
            text.Color,
            text.CharacterSpacing,
            text.WordSpacing,
            text.HorizontalScale,
            text.Rise,
            resources);

    /// <summary>Writes one line of text with its text state.</summary>
    /// <param name="destination">The content stream.</param>
    /// <param name="pageHeight">The height of the page, which the baseline is measured from.</param>
    /// <param name="text">The text to draw.</param>
    /// <param name="x">The x coordinate of the start of the baseline.</param>
    /// <param name="y">The y coordinate of the baseline.</param>
    /// <param name="typeface">The face to set the text in.</param>
    /// <param name="size">The font size in points.</param>
    /// <param name="color">The fill colour.</param>
    /// <param name="characterSpacing">Extra space after every glyph, in points.</param>
    /// <param name="wordSpacing">Extra space after every space character, in points.</param>
    /// <param name="horizontalScale">The horizontal scale as a percentage.</param>
    /// <param name="rise">The baseline offset, in points.</param>
    /// <param name="resources">The resources of the page.</param>
    public static void Write( // NOSONAR S107: internal streaming writer contract shared with PdfStreamingPage; grouping would change those call sites
        ContentStreamBuilder destination,
        double pageHeight,
        ReadOnlySpan<char> text,
        double x,
        double y,
        PdfTypeface typeface,
        double size,
        PdfColor color,
        double characterSpacing,
        double wordSpacing,
        double horizontalScale,
        double rise,
        PageResources resources)
    {
        var font = resources.Font(typeface);
        font.ValidateString(text);

        destination.Write("BT\n");
        destination.Write("/");
        destination.Write(font.Name);
        destination.Write(" ");
        destination.WriteNumber(size);
        destination.Write(" Tf\n");
        destination.WriteNumber(characterSpacing);
        destination.Write(" Tc\n");
        destination.WriteNumber(wordSpacing);
        destination.Write(" Tw\n");
        destination.WriteNumber(horizontalScale);
        destination.Write(" Tz\n");
        destination.WriteNumber(rise);
        destination.Write(" Ts\n");
        destination.WriteNumber(color.Red / 255d);
        destination.Write(" ");
        destination.WriteNumber(color.Green / 255d);
        destination.Write(" ");
        destination.WriteNumber(color.Blue / 255d);
        destination.Write(" rg\n");
        destination.Write("1 0 0 1 ");
        destination.WriteNumber(x);
        destination.Write(" ");
        destination.WriteNumber(pageHeight - y);
        destination.Write(" Tm\n");
        font.WriteString(destination, text);
        destination.Write(" Tj\nET\n");
    }
}