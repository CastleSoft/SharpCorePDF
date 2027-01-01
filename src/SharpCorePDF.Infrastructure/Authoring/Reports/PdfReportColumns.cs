using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A multi-column flow section: two or more columns side by side that fill sequentially or balance,
/// spilling onto the next page when the last column is full.
/// </summary>
/// <remarks>
/// <para>
/// A section starts at the current flow position and uses the page content width divided between its
/// columns. <see cref="PdfReportColumnFill.Sequential"/> fills each column to the bottom of the content
/// area before moving to the next; <see cref="PdfReportColumnFill.Balanced"/> measures the section and
/// distributes it across the columns of its pages. When the section ends, the following outer element
/// starts below the tallest column of the last page the section used.
/// </para>
/// <para>
/// Tables, images, callouts, quotes, lists and headings flow inside columns. Nested column sections are
/// not supported, and a footnote reference inside a column section is refused with a clear error rather
/// than drawn over the column.
/// </para>
/// </remarks>
public sealed class PdfReportColumns
{
    private readonly List<IPdfReportElement> elements = [];

    /// <summary>Initializes a new instance of the <see cref="PdfReportColumns"/> class.</summary>
    /// <param name="columnCount">The number of columns; at least two.</param>
    /// <param name="gap">The gap between adjacent columns in points; finite and non-negative.</param>
    /// <param name="fill">Whether columns fill sequentially or balance.</param>
    /// <param name="spaceAfter">The extra space after the section, in points; finite and non-negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="columnCount"/> is less than two, a spacing is negative or not finite, or
    /// <paramref name="fill"/> is not defined.
    /// </exception>
    public PdfReportColumns(
        int columnCount,
        double gap,
        PdfReportColumnFill fill = PdfReportColumnFill.Sequential,
        double spaceAfter = 0d)
    {
        if (columnCount < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(columnCount), columnCount, "A column section needs at least two columns.");
        }

        if (!double.IsFinite(gap) || gap < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(gap), gap, "A column gap must be finite and non-negative.");
        }

        if (!Enum.IsDefined(fill))
        {
            throw new ArgumentOutOfRangeException(nameof(fill), fill, "The column fill policy is not one the report layout defines.");
        }

        if (!double.IsFinite(spaceAfter) || spaceAfter < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(spaceAfter), spaceAfter, "A column spacing must be finite and non-negative.");
        }

        ColumnCount = columnCount;
        Gap = gap;
        Fill = fill;
        SpaceAfter = spaceAfter;
    }

    /// <summary>Gets the number of columns.</summary>
    public int ColumnCount { get; }

    /// <summary>Gets the gap between adjacent columns in points.</summary>
    public double Gap { get; }

    /// <summary>Gets whether columns fill sequentially or balance.</summary>
    public PdfReportColumnFill Fill { get; }

    /// <summary>Gets the extra space after the section in points.</summary>
    public double SpaceAfter { get; }

    /// <summary>Gets the section's elements in order.</summary>
    internal IReadOnlyList<IPdfReportElement> Elements => elements;

    /// <summary>Adds a paragraph that wraps in the column width and flows across columns and pages.</summary>
    /// <param name="text">The paragraph text.</param>
    /// <param name="style">The text style.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddParagraph(string text, PdfTextStyle style, PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Paragraph(text, style, options));
        return this;
    }

    /// <summary>Adds a rich paragraph made of styled inline runs.</summary>
    /// <param name="inlines">The inline items.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddRichParagraph(IEnumerable<PdfReportInline> inlines, PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.RichParagraph(inlines, options));
        return this;
    }

    /// <summary>Adds a table whose rows flow within the column width.</summary>
    /// <param name="table">The table.</param>
    /// <param name="options">The table styles, padding and break policy.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddTable(PdfReportTable table, PdfReportTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        elements.Add(new PdfReportTableElement(table, options));
        return this;
    }

    /// <summary>Adds a heading that can declare an anchor and a bookmark.</summary>
    /// <param name="text">The heading text.</param>
    /// <param name="style">The heading text style.</param>
    /// <param name="level">The one-based heading level, from one to eight.</param>
    /// <param name="anchor">The explicit anchor, or <see langword="null"/> for a generated one.</param>
    /// <param name="bookmark">Whether the heading adds a bookmark.</param>
    /// <param name="includeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
    /// <param name="keepWithNext">Whether the heading avoids being left alone at the foot of a column.</param>
    /// <param name="isOpen">Whether the bookmark is open by default.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddHeading( // NOSONAR S107: published fluent API with optional defaults; splitting the signature would break PublicAPI.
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

    /// <summary>Adds a heading made of styled inline runs.</summary>
    /// <param name="inlines">The heading content.</param>
    /// <param name="level">The one-based heading level, from one to eight.</param>
    /// <param name="anchor">The explicit anchor, or <see langword="null"/> for a generated one.</param>
    /// <param name="bookmark">Whether the heading adds a bookmark.</param>
    /// <param name="includeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
    /// <param name="keepWithNext">Whether the heading avoids being left alone at the foot of a column.</param>
    /// <param name="isOpen">Whether the bookmark is open by default.</param>
    /// <param name="options">The alignment, spacing and break policy; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddRichHeading( // NOSONAR S107: published fluent API with optional defaults; splitting the signature would break PublicAPI.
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

    /// <summary>Adds a named anchor at the current flow position.</summary>
    /// <param name="name">The anchor name.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddAnchor(string name)
    {
        elements.Add(PdfReportFlowFactory.Anchor(name));
        return this;
    }

    /// <summary>Adds a list with optional nested child lists.</summary>
    /// <param name="items">The list items.</param>
    /// <param name="options">The marker style and spacing; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddList(IEnumerable<PdfReportListItem> items, PdfReportListOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.List(items, options));
        return this;
    }

    /// <summary>Adds a callout box with plain body text.</summary>
    /// <param name="title">The optional title.</param>
    /// <param name="body">The body text.</param>
    /// <param name="bodyStyle">The body text style.</param>
    /// <param name="style">The box style; <see cref="PdfReportBlockStyle.Callout"/> when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddCallout(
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

    /// <summary>Adds a callout box with rich body content.</summary>
    /// <param name="title">The optional title.</param>
    /// <param name="body">The body inlines.</param>
    /// <param name="style">The box style; <see cref="PdfReportBlockStyle.Callout"/> when omitted.</param>
    /// <param name="options">The body alignment and break policy; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddRichCallout(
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
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddBlockQuote(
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
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddRichBlockQuote(
        IEnumerable<PdfReportInline> body,
        PdfReportBlockStyle? blockStyle = null,
        PdfReportParagraphOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.BlockQuote(body, blockStyle, options));
        return this;
    }

    /// <summary>Adds a captioned figure within the column width.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF image.</param>
    /// <param name="caption">The optional caption text.</param>
    /// <param name="captionStyle">The caption style; required when a caption is stated.</param>
    /// <param name="options">The figure options; the defaults when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddFigure(
        ReadOnlyMemory<byte> image,
        string? caption = null,
        PdfReportTextStyle? captionStyle = null,
        PdfReportFigureOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Figure(image, caption, captionStyle, options));
        return this;
    }

    /// <summary>Adds a panel of label and value fields.</summary>
    /// <param name="title">The optional panel title.</param>
    /// <param name="fields">The fields in order.</param>
    /// <param name="labelStyle">The label style.</param>
    /// <param name="valueStyle">The value style.</param>
    /// <param name="style">The box style; <see cref="PdfReportBlockStyle.Summary"/> when omitted.</param>
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddSummaryPanel(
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
    /// <returns>This section, so calls can be chained.</returns>
    public PdfReportColumns AddHorizontalRule(PdfReportRuleOptions? options = null)
    {
        elements.Add(PdfReportFlowFactory.Rule(options));
        return this;
    }
}
