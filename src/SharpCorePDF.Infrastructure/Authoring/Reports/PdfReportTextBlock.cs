using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A flowing paragraph block with block-level spacing and break options.</summary>
/// <remarks>
/// Unlike the fixed-height atomic blocks, a text block flows line by line across pages using its
/// <see cref="ParagraphOptions"/> widow/orphan policy, which makes it suitable for the closing text
/// of a report. Keep-with-neighbour options are honoured by the block before it; a text block at a page
/// break flows as a paragraph does.
/// </remarks>
public sealed class PdfReportTextBlock : PdfReportBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTextBlock"/> class.</summary>
    /// <param name="text">The text to wrap and flow; line breaks are kept.</param>
    /// <param name="style">The face, size, colour and leading the text is drawn with.</param>
    /// <param name="paragraphOptions">The alignment, after-spacing and break policy; the defaults when omitted.</param>
    /// <param name="options">The block spacing, break and keep options; the defaults when omitted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    public PdfReportTextBlock(
        string text,
        PdfTextStyle style,
        PdfReportParagraphOptions? paragraphOptions = null,
        PdfReportBlockOptions? options = null)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        Text = text;
        Style = style;
        ParagraphOptions = paragraphOptions ?? new PdfReportParagraphOptions();
    }

    /// <summary>Gets the text to flow.</summary>
    public string Text { get; }

    /// <summary>Gets the text style.</summary>
    public PdfTextStyle Style { get; }

    /// <summary>Gets the paragraph alignment, spacing and break policy.</summary>
    public PdfReportParagraphOptions ParagraphOptions { get; }
}
