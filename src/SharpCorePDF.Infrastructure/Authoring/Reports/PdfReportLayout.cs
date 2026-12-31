using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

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
/// The page geometry is stated in <see cref="PdfReportLayoutOptions"/>: a page size, outer margins,
/// header and footer bands whose heights sit inside the margins, and optional first, odd, even and default
/// page templates with their own margins, bands, background and watermark painters. Composition blocks add
/// headings, rules, spacers, text, figures, callouts, breaks and report-local sections; a closing block
/// renders once after the final content. A fresh report with no elements emits one page carrying only its
/// bands (and closing block when one is set). Page numbers are report-local, starting at
/// <see cref="PdfReportLayoutOptions.PageNumberStart"/> unless a section restarts them, regardless of pages
/// the builder already held before <see cref="Render"/>.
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

    /// <summary>Adds a composition block to the report flow.</summary>
    /// <param name="block">The heading, rule, spacer, text, figure or callout block.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddBlock(PdfReportBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        elements.Add(new PdfReportBlockElement(block));
        return this;
    }

    /// <summary>Adds a heading block.</summary>
    /// <param name="text">The heading text.</param>
    /// <param name="level">The heading level from 1 to 6.</param>
    /// <param name="style">The text style the heading is drawn with.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <param name="outlineTitle">The outline hint title, or <see langword="null"/> to use the heading text.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddHeading(
        string text,
        int level,
        PdfTextStyle style,
        PdfReportBlockOptions? options = null,
        string? outlineTitle = null) =>
        AddBlock(new PdfReportHeading(text, level, style, options, outlineTitle));

    /// <summary>Adds a horizontal rule block.</summary>
    /// <param name="line">The stroke style of the rule; a thin dark solid line when omitted.</param>
    /// <param name="widthFraction">The fraction of the content width the rule spans.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddHorizontalRule(
        PdfReportBorderSide? line = null,
        double widthFraction = 1d,
        PdfReportBlockOptions? options = null) =>
        AddBlock(new PdfReportHorizontalRule(line, widthFraction, options));

    /// <summary>Adds vertical space to the report flow.</summary>
    /// <param name="height">The vertical space in points.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddSpacer(double height, PdfReportBlockOptions? options = null) =>
        AddBlock(new PdfReportSpacer(height, options));

    /// <summary>Adds an image figure block with an optional caption.</summary>
    /// <param name="image">The prepared image to draw.</param>
    /// <param name="style">The image fit, alignment, DPI and maximum dimensions; the defaults when omitted.</param>
    /// <param name="width">The figure box width in points, or <see langword="null"/> to derive it.</param>
    /// <param name="height">The figure box height in points, or <see langword="null"/> to keep the aspect ratio.</param>
    /// <param name="caption">The caption text, or <see langword="null"/> for none.</param>
    /// <param name="captionStyle">The caption text style; required when <paramref name="caption"/> is set.</param>
    /// <param name="captionAlignment">How the caption lines are aligned within the content width.</param>
    /// <param name="captionSpacing">The space between the image box and the caption, in points.</param>
    /// <param name="options">The block spacing, break and keep options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddFigure(
        PdfImage image,
        PdfReportImageStyle? style = null,
        double? width = null,
        double? height = null,
        string? caption = null,
        PdfTextStyle? captionStyle = null,
        PdfTextAlignment captionAlignment = PdfTextAlignment.Center,
        double captionSpacing = 2d,
        PdfReportBlockOptions? options = null) =>
        AddBlock(new PdfReportFigure(
            image,
            style,
            width,
            height,
            caption,
            captionStyle,
            captionAlignment,
            captionSpacing,
            options));

    /// <summary>Adds a callout or panel block with a background, border, padding and wrapped text.</summary>
    /// <param name="text">The text of the callout.</param>
    /// <param name="textStyle">The text style of the callout text.</param>
    /// <param name="style">The panel background, border, padding and corner radius.</param>
    /// <param name="options">The block spacing, break and keep options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddCallout(
        string text,
        PdfReportTextStyle textStyle,
        PdfReportStyle style,
        PdfReportBlockOptions? options = null) =>
        AddBlock(new PdfReportCallout(text, textStyle, style, options));

    /// <summary>Adds an explicit page break between flow elements.</summary>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddPageBreak()
    {
        elements.Add(new PdfReportPageBreakElement());
        return this;
    }

    /// <summary>Adds a report-local section marker with an optional title and page-numbering changes.</summary>
    /// <param name="section">The section to start.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddSection(PdfReportSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        elements.Add(new PdfReportSectionElement(section));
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
        var pageSize = options.PageSize;

        for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            var page = pages[pageIndex];

            builder.AddPage(pageSize, canvas =>
                PdfReportPainter.PaintPage(
                    page,
                    new PdfReportBuilderPageSurface(canvas),
                    pageCount));
        }

        return builder;
    }

    /// <summary>Renders the report to a caller-owned stream through a bounded-memory forward-only writer.</summary>
    /// <param name="destination">The writable stream that receives the PDF.</param>
    /// <param name="options">The pass mode, writer settings, quotas and deadline; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token that cancels the render.</param>
    /// <returns>A task that completes when the PDF is valid and flushed to the destination.</returns>
    /// <remarks>
    /// With fixed authoring identity (<see cref="PdfAuthoringOptions.CreationDate"/> and
    /// <see cref="PdfAuthoringOptions.DocumentId"/>) the output is reproducible byte for byte. The
    /// destination is left open only when <see cref="PdfStreamingWriterOptions.LeaveOpen"/> is set; the
    /// output is not a valid PDF until this method completes successfully, and partial bytes must be
    /// discarded after a failure or cancellation. Reports that depend on the total page count
    /// (<c>{pages}</c> or a custom band) use two-pass counting and emission by default; single-pass mode
    /// refuses them before touching the destination.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is not writable.</exception>
    /// <exception cref="InvalidOperationException">
    /// The options or report are not usable, the report exceeds a quota, or single-pass mode is asked to
    /// render a report that depends on its total page count.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="TimeoutException"><see cref="PdfReportStreamingOptions.Deadline"/> elapsed.</exception>
    public Task RenderAsync(
        Stream destination,
        PdfReportStreamingOptions? options = null,
        CancellationToken cancellationToken = default) =>
        PdfReportStreamingRenderer.RenderToStreamAsync(elements, this.options, destination, options, cancellationToken);

    /// <summary>Renders the report's pages into an existing forward-only writer without completing it.</summary>
    /// <param name="writer">The writer that receives the report pages.</param>
    /// <param name="options">The pass mode, metadata, quotas and deadline; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token that cancels the render.</param>
    /// <returns>A task that completes when every report page was written; the caller completes the writer.</returns>
    /// <remarks>
    /// The writer owns the destination, metadata when <see cref="PdfReportStreamingOptions.Metadata"/> is
    /// omitted, and the final <see cref="PdfStreamingDocumentWriter.CompleteAsync"/> call, matching how
    /// <see cref="Render(PdfDocumentBuilder)"/> appends pages without building the builder. The report
    /// engine never falls back to <see cref="PdfDocumentBuilder"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The options or report are not usable, the report exceeds a quota, or single-pass mode is asked to
    /// render a report that depends on its total page count.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="TimeoutException"><see cref="PdfReportStreamingOptions.Deadline"/> elapsed.</exception>
    public Task RenderToWriterAsync(
        PdfStreamingDocumentWriter writer,
        PdfReportStreamingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return PdfReportStreamingRenderer.RenderToWriterAsync(elements, this.options, writer, options, cancellationToken);
    }
}
