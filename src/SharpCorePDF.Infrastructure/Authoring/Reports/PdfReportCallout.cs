namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A panel block with a background, per-edge border, padding, corner radius and wrapped text.</summary>
/// <remarks>
/// The panel is kept whole on one page. Its text wraps inside the content width less the style's left
/// and right padding; a panel taller than a full content area is refused rather than split.
/// </remarks>
public sealed class PdfReportCallout : PdfReportBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportCallout"/> class.</summary>
    /// <param name="text">The text of the callout; line breaks are kept and long lines wrap.</param>
    /// <param name="textStyle">The text style, including colour and alignment, of the callout text.</param>
    /// <param name="style">The panel background, border, padding and corner radius.</param>
    /// <param name="options">The block spacing, break and keep options; the defaults when omitted.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="text"/>, <paramref name="textStyle"/> or <paramref name="style"/> is <see langword="null"/>.
    /// </exception>
    public PdfReportCallout(
        string text,
        PdfReportTextStyle textStyle,
        PdfReportStyle style,
        PdfReportBlockOptions? options = null)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(textStyle);
        ArgumentNullException.ThrowIfNull(style);

        Text = text;
        TextStyle = textStyle;
        Style = style;
    }

    /// <summary>Gets the text of the callout.</summary>
    public string Text { get; }

    /// <summary>Gets the text style of the callout text.</summary>
    public PdfReportTextStyle TextStyle { get; }

    /// <summary>Gets the panel background, border, padding and corner radius.</summary>
    public PdfReportStyle Style { get; }
}
