using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// Flows paragraphs and simple tables across pages and emits the result through
/// <see cref="PdfDocumentBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// This is a narrow report profile, not a general layout engine. Callers add paragraphs and tables in
/// order; the layout wraps text in the content width, places lines and rows, starts new pages when the
/// content area is full, and draws optional header and footer bands with page numbers. It keeps
/// <see cref="PdfDocumentBuilder"/> for fixed-position content: the layout only adds pages through
/// <see cref="PdfDocumentBuilder.AddPage(PdfPageSize, Action{PdfPageCanvas}?)"/>, so metadata, XMP,
/// outlines and imported pages can be combined on the same builder.
/// </para>
/// <para>
/// The page geometry is stated in <see cref="PdfReportLayoutOptions"/>: a page size, outer margins, and
/// header and footer bands whose heights sit inside the margins. A fresh report with no elements emits
/// one page carrying only its bands. Page numbers in bands count the pages the report emits, starting at
/// one, regardless of pages the builder already held before <see cref="Render"/>.
/// </para>
/// <para>
/// Instances are not thread safe. Elements may be added between renders; each render lays the current
/// elements out afresh and appends its pages to the builder.
/// </para>
/// </remarks>
public sealed class PdfReportLayout
{
    private readonly List<IPdfReportElement> elements = [];
    private readonly PdfReportLayoutOptions options;

    /// <summary>Initializes a new instance of the <see cref="PdfReportLayout"/> class.</summary>
    /// <param name="options">The page geometry, bands and page limit; the defaults when omitted.</param>
    public PdfReportLayout(PdfReportLayoutOptions? options = null) =>
        this.options = options ?? new PdfReportLayoutOptions();

    /// <summary>Adds a paragraph that wraps in the content width and flows across pages.</summary>
    /// <param name="text">The paragraph text; line breaks are kept as separate lines.</param>
    /// <param name="style">The face, size, colour and leading the paragraph is drawn with.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddParagraph(
        string text,
        PdfTextStyle style,
        PdfReportParagraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        elements.Add(new PdfReportParagraphElement(text, style, options ?? new PdfReportParagraphOptions()));
        return this;
    }

    /// <summary>Adds a table whose rows flow across pages as a unit or, when taller than a page, split by line.</summary>
    /// <param name="table">The columns and rows to place.</param>
    /// <param name="options">The header and cell styles, padding and break policy.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddTable(PdfReportTable table, PdfReportTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);

        elements.Add(new PdfReportTableElement(table, options));
        return this;
    }

    /// <summary>Lays the report out and appends its pages to the builder through <see cref="PdfDocumentBuilder.AddPage"/>.</summary>
    /// <param name="builder">The builder that receives the pages.</param>
    /// <returns>The same builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The report needs more pages than <see cref="PdfReportLayoutOptions.MaxPages"/> allows, or a row or
    /// paragraph cannot fit a page under its break policy.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The page size, margins and bands leave no content area, or text cannot fit its column or band.
    /// </exception>
    public PdfDocumentBuilder Render(PdfDocumentBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var planner = new PdfReportPlanner(options);
        var pages = planner.Plan(elements);
        var pageCount = pages.Count;
        var margins = options.Margins;
        var pageSize = options.PageSize;
        var contentWidth = pageSize.WidthPoints - margins.Left - margins.Right;
        var headerHeight = options.Header?.Height ?? 0d;
        var footerHeight = options.Footer?.Height ?? 0d;
        var headerTop = margins.Top;
        var footerTop = pageSize.HeightPoints - margins.Bottom - footerHeight;

        for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            var page = pages[pageIndex];
            var pageNumber = pageIndex + 1;

            builder.AddPage(pageSize, canvas =>
            {
                if (options.Header is { } header)
                {
                    header.Draw(
                        canvas,
                        new PdfReportBandContext(pageNumber, pageCount, margins.Left, headerTop, contentWidth, headerHeight));
                }

                foreach (var operation in page.Text)
                {
                    canvas.DrawTextLine(operation.Style, operation.Line, operation.Origin);
                }

                if (options.Footer is { } footer)
                {
                    footer.Draw(
                        canvas,
                        new PdfReportBandContext(pageNumber, pageCount, margins.Left, footerTop, contentWidth, footerHeight));
                }
            });
        }

        return builder;
    }
}
