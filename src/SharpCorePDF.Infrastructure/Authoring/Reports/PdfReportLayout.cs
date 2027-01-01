using SharpCorePDF.Domain.ValueObjects;

#pragma warning disable RS0026 // Additive overload sets merged from independent feature branches.
#pragma warning disable RS0027 // Optional overloads from independent feature branches coexist additively.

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

    /// <summary>Gets the elements added to the layout, in order, for focused planner tests.</summary>
    internal IReadOnlyList<IPdfReportElement> Elements => elements;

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

    /// <summary>Adds a paragraph composed of styled inline runs that wraps across run boundaries.</summary>
    /// <param name="inlines">The inline items, in reading order.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inlines"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="inlines"/> is empty or contains a null item.</exception>
    public PdfReportLayout AddRichParagraph(
        IEnumerable<PdfReportInline> inlines,
        PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.RichParagraph(inlines, options));
        return this;
    }

    /// <summary>Adds a heading that can declare an anchor, a bookmark and a table-of-contents entry.</summary>
    /// <param name="text">The heading text.</param>
    /// <param name="style">The heading text style.</param>
    /// <param name="level">The one-based heading level, from one to eight.</param>
    /// <param name="anchor">The explicit anchor, or <see langword="null"/> to generate one.</param>
    /// <param name="bookmark">Whether the heading adds a bookmark to the document outline.</param>
    /// <param name="includeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
    /// <param name="keepWithNext">Whether the heading avoids being left alone at the foot of a page.</param>
    /// <param name="isOpen">Whether the bookmark shows its children by default.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddHeading( // NOSONAR S107: published fluent API with optional defaults; splitting the signature would break PublicAPI.
        string text,
        PdfTextStyle style,
        int level = 1,
        string? anchor = null,
        bool bookmark = true,
        bool includeInTableOfContents = true,
        bool keepWithNext = true,
        bool isOpen = true,
        PdfReportParagraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        var inline = PdfReportInline.Text(text, new PdfReportTextStyle(style));
        elements.Add(PdfReportFlowFactory.Heading(new PdfReportHeadingParameters(
            [inline],
            text,
            level,
            anchor,
            bookmark,
            includeInTableOfContents,
            keepWithNext,
            isOpen,
            options)));
        return this;
    }

    /// <summary>Adds a heading composition block.</summary>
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

    /// <summary>Adds a heading made of styled inline runs.</summary>
    /// <param name="inlines">The heading content.</param>
    /// <param name="level">The one-based heading level, from one to eight.</param>
    /// <param name="anchor">The explicit anchor, or <see langword="null"/> to generate one.</param>
    /// <param name="bookmark">Whether the heading adds a bookmark to the document outline.</param>
    /// <param name="includeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
    /// <param name="keepWithNext">Whether the heading avoids being left alone at the foot of a page.</param>
    /// <param name="isOpen">Whether the bookmark shows its children by default.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inlines"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddRichHeading( // NOSONAR S107: published fluent API with optional defaults; splitting the signature would break PublicAPI.
        IEnumerable<PdfReportInline> inlines,
        int level = 1,
        string? anchor = null,
        bool bookmark = true,
        bool includeInTableOfContents = true,
        bool keepWithNext = true,
        bool isOpen = true,
        PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Heading(new PdfReportHeadingParameters(
            inlines,
            Title: null,
            level,
            anchor,
            bookmark,
            includeInTableOfContents,
            keepWithNext,
            isOpen,
            options)));
        return this;
    }

    /// <summary>Adds a named destination at the current flow position with no visible content.</summary>
    /// <param name="name">The anchor name.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
    public PdfReportLayout AddAnchor(string name)
    {
        elements.Add(PdfReportFlowFactory.Anchor(name));
        return this;
    }

    /// <summary>Adds an ordered, unordered or nested list.</summary>
    /// <param name="items">The list items.</param>
    /// <param name="options">The marker style, indentation and spacing; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddList(IEnumerable<PdfReportListItem> items, PdfReportListOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.List(items, options));
        return this;
    }

    /// <summary>Adds a multi-column flow section.</summary>
    /// <param name="columns">The columns and their content.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddColumns(PdfReportColumns columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        elements.Add(new PdfReportColumnsElement(columns));
        return this;
    }

    /// <summary>Adds a callout or admonition box with plain body text.</summary>
    /// <param name="title">The optional title.</param>
    /// <param name="body">The body text.</param>
    /// <param name="bodyStyle">The body text style.</param>
    /// <param name="style">The box style; <see cref="PdfReportBlockStyle.Callout"/> when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> or <paramref name="bodyStyle"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddCallout(
        string? title,
        string body,
        PdfReportTextStyle bodyStyle,
        PdfReportBlockStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(bodyStyle);
        var box = style ?? PdfReportBlockStyle.Callout;
        return AddRichCallout(title, [PdfReportInline.Text(body, bodyStyle)], box with { TitleStyle = box.TitleStyle ?? bodyStyle });
    }

    /// <summary>Adds a callout or panel composition block with a background, border, padding and wrapped text.</summary>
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

    /// <summary>Adds a callout or admonition box with rich body content.</summary>
    /// <param name="title">The optional title.</param>
    /// <param name="body">The body inlines.</param>
    /// <param name="style">The box style; <see cref="PdfReportBlockStyle.Callout"/> when omitted.</param>
    /// <param name="options">The body alignment and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddRichCallout(
        string? title,
        IEnumerable<PdfReportInline> body,
        PdfReportBlockStyle? style = null,
        PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Callout(title, body, style, options));
        return this;
    }

    /// <summary>Adds a block quote with plain text.</summary>
    /// <param name="text">The quote text.</param>
    /// <param name="style">The quote text style.</param>
    /// <param name="blockStyle">The box style; <see cref="PdfReportBlockStyle.Quote"/> when omitted.</param>
    /// <param name="options">The alignment and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddBlockQuote(
        string text,
        PdfReportTextStyle style,
        PdfReportBlockStyle? blockStyle = null,
        PdfReportParagraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        return AddRichBlockQuote([PdfReportInline.Text(text, style)], blockStyle, options);
    }

    /// <summary>Adds a block quote with rich content.</summary>
    /// <param name="body">The quote inlines.</param>
    /// <param name="blockStyle">The box style; <see cref="PdfReportBlockStyle.Quote"/> when omitted.</param>
    /// <param name="options">The alignment and break policy; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddRichBlockQuote(
        IEnumerable<PdfReportInline> body,
        PdfReportBlockStyle? blockStyle = null,
        PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.BlockQuote(body, blockStyle, options));
        return this;
    }

    /// <summary>Adds a captioned figure image that flows with the surrounding content.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF image.</param>
    /// <param name="caption">The optional caption text.</param>
    /// <param name="captionStyle">The caption style; required when a caption is stated.</param>
    /// <param name="options">The figure options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddFigure(
        ReadOnlyMemory<byte> image,
        string? caption = null,
        PdfReportTextStyle? captionStyle = null,
        PdfReportFigureOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Figure(image, caption, captionStyle, options));
        return this;
    }

    /// <summary>Adds an image figure composition block with an optional caption.</summary>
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
    public PdfReportLayout AddFigure( // NOSONAR S107: published fluent API with optional defaults; splitting the signature would break PublicAPI.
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

    /// <summary>Adds a panel of label and value fields.</summary>
    /// <param name="title">The optional panel title.</param>
    /// <param name="fields">The fields in order.</param>
    /// <param name="labelStyle">The label style.</param>
    /// <param name="valueStyle">The value style.</param>
    /// <param name="style">The box style; <see cref="PdfReportBlockStyle.Summary"/> when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddSummaryPanel(
        string? title,
        IEnumerable<PdfReportSummaryField> fields,
        PdfReportTextStyle labelStyle,
        PdfReportTextStyle valueStyle,
        PdfReportBlockStyle? style = null)
    {
        elements.Add(PdfReportFlowFactory.SummaryPanel(title, fields, labelStyle, valueStyle, style));
        return this;
    }

    /// <summary>Adds a horizontal rule.</summary>
    /// <param name="options">The line and spacing; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddHorizontalRule(PdfReportRuleOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Rule(options));
        return this;
    }

    /// <summary>Adds a horizontal rule composition block with explicit options.</summary>
    /// <param name="options">The spacing, break and keep options.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddHorizontalRule(PdfReportBlockOptions? options) =>
        AddBlock(new PdfReportHorizontalRule(null, 1d, options));

    /// <summary>Adds a horizontal rule composition block.</summary>
    /// <param name="line">The stroke style of the rule; a thin dark solid line when omitted.</param>
    /// <param name="widthFraction">The fraction of the content width the rule spans.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddHorizontalRule(
        PdfReportBorderSide? line,
        double widthFraction = 1d,
        PdfReportBlockOptions? options = null) =>
        AddBlock(new PdfReportHorizontalRule(line, widthFraction, options));

    /// <summary>Adds a table of contents with the stated entry style that includes every heading automatically.</summary>
    /// <param name="style">The style entries and page numbers are drawn with.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="style"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddTableOfContents(PdfReportTextStyle style) =>
        AddTableOfContents(new PdfReportTableOfContentsOptions(style));

    /// <summary>Adds a table of contents block whose page numbers resolve in the two-pass planning pass.</summary>
    /// <param name="options">The style, entries and layout of the table of contents.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public PdfReportLayout AddTableOfContents(PdfReportTableOfContentsOptions options)
    {
        elements.Add(PdfReportFlowFactory.TableOfContents(options));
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

    /// <summary>Adds vertical space to the report flow.</summary>
    /// <param name="height">The vertical space in points.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <returns>This layout, so calls can be chained.</returns>
    public PdfReportLayout AddSpacer(double height, PdfReportBlockOptions? options = null) =>
        AddBlock(new PdfReportSpacer(height, options));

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

        var scan = PdfReportFlowAnalysis.Scan(elements, options);
        var pageOffset = builder.PageCount;
        IReadOnlyDictionary<string, PdfReportAnchor>? anchors = null;

        if (scan.RequiresAnchorResolution)
        {
            var countingPlanner = new PdfReportPlanner(
                options,
                guard: null,
                maxWork: null,
                maxPlanBytes: null,
                knownAnchors: null,
                pageOffset: pageOffset);
            var counting = new PdfReportCountingTarget();
            countingPlanner.PlanTo(elements, counting, scan);
            anchors = countingPlanner.Anchors;
        }

        var planner = new PdfReportPlanner(
            options,
            guard: null,
            maxWork: null,
            maxPlanBytes: null,
            knownAnchors: anchors,
            pageOffset: pageOffset);
        var collector = new PdfReportCollectingTarget();
        planner.PlanTo(elements, collector, scan);
        var pages = collector.Pages;
        var pageCount = pages.Count;
        var pageSize = options.PageSize;

        for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            var page = pages[pageIndex];

            builder.AddPage(page.Info?.PageSize ?? pageSize, canvas =>
                PdfReportPainter.PaintPage(
                    page,
                    new PdfReportBuilderPageSurface(canvas),
                    pageCount));
        }

        builder.AppendOutline(PdfReportOutlineBuilder.Build(collector.Outline));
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
