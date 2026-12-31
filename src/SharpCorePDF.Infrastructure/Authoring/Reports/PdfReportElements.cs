using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>An element added to a flow report, before it is paginated.</summary>
internal interface IPdfReportElement;

/// <summary>A paragraph to wrap and flow across pages.</summary>
/// <param name="Text">The text, which may contain line breaks.</param>
/// <param name="Style">The style the text is drawn with.</param>
/// <param name="Options">The alignment, spacing and break policy.</param>
internal sealed record PdfReportParagraphElement(
    string Text,
    PdfTextStyle Style,
    PdfReportParagraphOptions Options) : IPdfReportElement;

/// <summary>A table to place row by row across pages.</summary>
/// <param name="Table">The columns and rows.</param>
/// <param name="Options">The styles, padding and break policy.</param>
internal sealed record PdfReportTableElement(
    PdfReportTable Table,
    PdfReportTableOptions Options) : IPdfReportElement;

/// <summary>A paragraph made of styled inline runs.</summary>
/// <param name="Inlines">The inline items, in reading order.</param>
/// <param name="Options">The alignment, spacing and break policy.</param>
internal sealed record PdfReportRichParagraphElement(
    IReadOnlyList<PdfReportInline> Inlines,
    PdfReportParagraphOptions Options) : IPdfReportElement;

/// <summary>A heading that can declare an anchor, a bookmark and a table-of-contents entry.</summary>
/// <param name="Inlines">The heading content.</param>
/// <param name="Title">The plain title used for the bookmark and table of contents.</param>
/// <param name="Level">The one-based heading level.</param>
/// <param name="Anchor">The explicit anchor, or <see langword="null"/> for a generated one.</param>
/// <param name="Bookmark">Whether the heading adds a bookmark.</param>
/// <param name="IncludeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
/// <param name="KeepWithNext">Whether the heading avoids being left alone at the foot of a page.</param>
/// <param name="IsBookmarkOpen">Whether the bookmark is open by default.</param>
/// <param name="Options">The alignment, spacing and break policy.</param>
internal sealed record PdfReportHeadingElement(
    IReadOnlyList<PdfReportInline> Inlines,
    string Title,
    int Level,
    string? Anchor,
    bool Bookmark,
    bool IncludeInTableOfContents,
    bool KeepWithNext,
    bool IsBookmarkOpen,
    PdfReportParagraphOptions Options) : IPdfReportElement;

/// <summary>A named destination at the current flow position with no visual content.</summary>
/// <param name="Name">The anchor name.</param>
internal sealed record PdfReportAnchorElement(string Name) : IPdfReportElement;

/// <summary>A list of rich items with optional nested child lists.</summary>
/// <param name="Options">The marker, indentation and spacing.</param>
/// <param name="Items">The items, in order.</param>
internal sealed record PdfReportListElement(
    PdfReportListOptions Options,
    IReadOnlyList<PdfReportListItem> Items) : IPdfReportElement;

/// <summary>A multi-column section.</summary>
/// <param name="Columns">The section model.</param>
internal sealed record PdfReportColumnsElement(PdfReportColumns Columns) : IPdfReportElement;

/// <summary>A framed callout or admonition box.</summary>
/// <param name="Title">The optional title.</param>
/// <param name="Body">The body inlines.</param>
/// <param name="Style">The box style.</param>
/// <param name="ParagraphOptions">The body alignment and break policy.</param>
internal sealed record PdfReportCalloutElement(
    string? Title,
    IReadOnlyList<PdfReportInline> Body,
    PdfReportBlockStyle Style,
    PdfReportParagraphOptions ParagraphOptions) : IPdfReportElement;

/// <summary>A block quote.</summary>
/// <param name="Body">The quote inlines.</param>
/// <param name="Style">The box style.</param>
/// <param name="ParagraphOptions">The alignment and break policy.</param>
internal sealed record PdfReportBlockQuoteElement(
    IReadOnlyList<PdfReportInline> Body,
    PdfReportBlockStyle Style,
    PdfReportParagraphOptions ParagraphOptions) : IPdfReportElement;

/// <summary>A captioned figure image.</summary>
/// <param name="Image">The prepared image.</param>
/// <param name="Caption">The optional caption text.</param>
/// <param name="CaptionStyle">The caption style when a caption is stated.</param>
/// <param name="Options">The figure options.</param>
internal sealed record PdfReportFigureElement(
    PdfImage Image,
    string? Caption,
    PdfReportTextStyle? CaptionStyle,
    PdfReportFigureOptions Options) : IPdfReportElement;

/// <summary>A panel of label and value fields.</summary>
/// <param name="Title">The optional panel title.</param>
/// <param name="Fields">The fields in order.</param>
/// <param name="Style">The box style.</param>
/// <param name="LabelStyle">The label style.</param>
/// <param name="ValueStyle">The value style.</param>
internal sealed record PdfReportSummaryPanelElement(
    string? Title,
    IReadOnlyList<PdfReportSummaryField> Fields,
    PdfReportBlockStyle Style,
    PdfReportTextStyle LabelStyle,
    PdfReportTextStyle ValueStyle) : IPdfReportElement;

/// <summary>A horizontal rule block.</summary>
/// <param name="Options">The line and spacing.</param>
internal sealed record PdfReportRuleElement(PdfReportRuleOptions Options) : IPdfReportElement;

/// <summary>A table of contents block.</summary>
/// <param name="Options">The style, entries and layout.</param>
internal sealed record PdfReportTableOfContentsElement(PdfReportTableOfContentsOptions Options) : IPdfReportElement;

/// <summary>A composition block to place in the report flow.</summary>
/// <param name="Block">The block.</param>
internal sealed record PdfReportBlockElement(PdfReportBlock Block) : IPdfReportElement;

/// <summary>A report-local section marker.</summary>
/// <param name="Section">The section.</param>
internal sealed record PdfReportSectionElement(PdfReportSection Section) : IPdfReportElement;

/// <summary>An explicit page break between flow elements.</summary>
internal sealed record PdfReportPageBreakElement : IPdfReportElement;
