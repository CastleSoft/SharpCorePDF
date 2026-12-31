using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The visual text style of a report block or table cell.</summary>
/// <remarks>
/// The style extends <see cref="PdfTextStyle"/> with a foreground colour, an optional background fill,
/// optional underline and strike-through decorations, and horizontal and vertical alignment. The
/// underlying <see cref="PdfTextStyle"/> remains the source of typeface, size, leading, spacing, scale
/// and rise. The style is immutable and value-comparable.
/// </remarks>
public sealed record PdfReportTextStyle
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTextStyle"/> record.</summary>
    /// <param name="style">The underlying typeface, size, leading and text-state style.</param>
    /// <param name="foregroundColor">The text colour; the underlying style's colour when omitted.</param>
    /// <param name="background">The background fill; none when omitted.</param>
    /// <param name="underline">Whether the text is underlined.</param>
    /// <param name="strikeThrough">Whether the text is struck through.</param>
    /// <param name="horizontalAlignment">How lines are aligned horizontally within their box.</param>
    /// <param name="verticalAlignment">How the text is aligned vertically within its box.</param>
    /// <exception cref="ArgumentNullException"><paramref name="style"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An alignment is not defined.</exception>
    public PdfReportTextStyle(
        PdfTextStyle style,
        PdfColor? foregroundColor = null,
        PdfReportFill? background = null,
        bool underline = false,
        bool strikeThrough = false,
        PdfTextAlignment horizontalAlignment = PdfTextAlignment.Left,
        PdfReportVerticalAlignment verticalAlignment = PdfReportVerticalAlignment.Top)
    {
        ArgumentNullException.ThrowIfNull(style);

        if (!Enum.IsDefined(horizontalAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(horizontalAlignment), horizontalAlignment, "The text alignment is not one the engine defines.");
        }

        if (!Enum.IsDefined(verticalAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(verticalAlignment), verticalAlignment, "The vertical alignment is not one the report layout defines.");
        }

        TextStyle = style;
        ForegroundColor = foregroundColor ?? style.Color;
        Background = background ?? PdfReportFill.None;
        Underline = underline;
        StrikeThrough = strikeThrough;
        HorizontalAlignment = horizontalAlignment;
        VerticalAlignment = verticalAlignment;
    }

    /// <summary>Gets the underlying typeface, size, leading and text-state style.</summary>
    public PdfTextStyle TextStyle { get; }

    /// <summary>Gets the text colour.</summary>
    public PdfColor ForegroundColor { get; }

    /// <summary>Gets the background fill behind the text.</summary>
    public PdfReportFill Background { get; }

    /// <summary>Gets a value indicating whether the text is underlined.</summary>
    public bool Underline { get; }

    /// <summary>Gets a value indicating whether the text is struck through.</summary>
    public bool StrikeThrough { get; }

    /// <summary>Gets how lines are aligned horizontally within their box.</summary>
    public PdfTextAlignment HorizontalAlignment { get; }

    /// <summary>Gets how the text is aligned vertically within its box.</summary>
    public PdfReportVerticalAlignment VerticalAlignment { get; }

    /// <summary>Gets the underlying text style with the foreground colour applied.</summary>
    /// <returns>The resolved <see cref="PdfTextStyle"/>.</returns>
    public PdfTextStyle ResolveTextStyle() =>
        new(
            TextStyle.Typeface,
            TextStyle.FontSize,
            ForegroundColor,
            TextStyle.Leading,
            TextStyle.CharacterSpacing,
            TextStyle.WordSpacing,
            TextStyle.HorizontalScale,
            TextStyle.Rise);

    /// <summary>Creates a copy with a different foreground colour.</summary>
    /// <param name="color">The text colour.</param>
    /// <returns>The new style.</returns>
    public PdfReportTextStyle WithForeground(PdfColor color) =>
        new(TextStyle, color, Background, Underline, StrikeThrough, HorizontalAlignment, VerticalAlignment);

    /// <summary>Creates a copy with a different background fill.</summary>
    /// <param name="background">The background fill.</param>
    /// <returns>The new style.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="background"/> is <see langword="null"/>.</exception>
    public PdfReportTextStyle WithBackground(PdfReportFill background)
    {
        ArgumentNullException.ThrowIfNull(background);
        return new(TextStyle, ForegroundColor, background, Underline, StrikeThrough, HorizontalAlignment, VerticalAlignment);
    }

    /// <summary>Creates a copy with different underline and strike-through decorations.</summary>
    /// <param name="underline">Whether the text is underlined.</param>
    /// <param name="strikeThrough">Whether the text is struck through.</param>
    /// <returns>The new style.</returns>
    public PdfReportTextStyle WithDecoration(bool underline, bool strikeThrough) =>
        new(TextStyle, ForegroundColor, Background, underline, strikeThrough, HorizontalAlignment, VerticalAlignment);
}
