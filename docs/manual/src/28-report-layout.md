# 28. Paginated Report Layout

`PdfDocumentBuilder` places everything at a coordinate. When a statement, invoice or tabular report has to
flow across pages, the optional report layer in `SharpCorePDF.Infrastructure.Authoring.Reports` adds
paragraphs, rich flowable content, styled visual tables and page templates in reading order, breaks pages,
repeats table headers and footers and draws header and footer bands with section-aware page numbers.
The additive 1.14.0 surface composes rich inline runs, nested lists, multi-column sections, callouts, block
quotes, figures, summary panels, rules, footnotes, links, anchors, heading bookmarks and a two-pass table
of contents with styled table fills/borders/spans/images, first/odd/even/default page templates, sections,
a closing block and heading/rule/spacer/text/figure/callout composition blocks. `Render(PdfDocumentBuilder)` emits its pages through the in-memory
builder, so fixed-position content, metadata, XMP, outlines and imported pages still live on the builder.
`RenderAsync(Stream, ...)` and `RenderToWriterAsync(...)` paint the same report model through the
bounded-memory forward-only `PdfStreamingDocumentWriter` (Chapter 12 and the streaming section below).
Tables can also be styled with fills, per-edge borders, rounded corners, per-side padding, images, spans
and auto/fixed/weighted column widths. Pages can use first, odd, even and default templates with
per-template margins, bands and shared-surface background/watermark painters; report-local sections carry
titles and page-number formats, and composition blocks add headings, rules, spacers, text blocks, figures,
callouts, breaks and a closing block with keep constraints. The additive rich flow layer adds inline styled
runs, lists, multi-column sections, callout and quote boxes, captioned figures, summary panels, horizontal
rules, footnotes, anchors, external and internal links, heading bookmarks and a table of contents whose
page numbers resolve in a counting pass.

The profile is deliberately narrow. It is not an HTML/CSS renderer and not a general layout engine; the
decisions are recorded in
[ADR-0007](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0007-paginated-report-layout.md),
[ADR-0009](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0009-streaming-report-rendering.md),
[ADR-0010](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0010-rich-flowable-report-content.md),
[ADR-0011](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0011-visual-report-tables.md)
and [ADR-0012](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0012-report-page-templates-and-composition-blocks.md).

## A report in one builder

```csharp
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
var body = new PdfTextStyle(helvetica, 10, leading: 14);
var heading = new PdfTextStyle(helvetica, 14, leading: 20);

var table = new PdfReportTable(
    [
        new PdfReportTableColumn("Item", 2),
        new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right),
    ],
    Enumerable.Range(1, 200).Select(index => new string?[] { $"Item {index}", $"{index}.00" }));

var report = new PdfReportLayout(new PdfReportLayoutOptions
{
    PageSize = PdfPageSize.A4,
    Margins = PdfReportMargins.Uniform(48),
    Header = PdfReportBand.Text("Monthly statement", body),
    Footer = PdfReportBand.Text("Page {page} of {pages}", body, PdfReportBandAlignment.Center),
})
    .AddParagraph("Statement of account", heading)
    .AddTable(table, new PdfReportTableOptions(heading, body, cellPadding: 4));

var bytes = report
    .Render(PdfDocumentBuilder.Create())
    .ToArray();
```

`Render(builder)` returns the same builder, so calls can be chained into `ToArray`, `SaveAsync` or `Build`.
`PdfReportLayout` appends its pages to whatever the builder already holds; its page numbers count the
pages the report emits, starting at one. An empty report still emits one page, carrying its bands.

## Page geometry and bands

`PdfReportLayoutOptions` carries the page size, outer margins, optional header and footer bands, optional
page templates, page-numbering defaults, a `Title`, an optional `ClosingBlock`, an optional outline hint
handler and an optional `MaxPages` limit. The header band occupies its own height starting at the top
margin; the content area starts below it. The footer band occupies its height immediately above the bottom
margin; the content area ends above it. The content width is the page width less the left and right
margins. Each page template can override those margins and bands for the pages that use it.

`PdfReportBand.Text` draws one line on every page. Its height is the style's leading, or the font's line
height when the leading is zero. The placeholders `{page}`, `{pages}`, `{section}` and `{title}` are
replaced with the formatted section-local page number, the final report page count in the same numbering
style, the active section's title and the report title. A section that suppresses numbering resolves
`{page}` and `{pages}` to empty. The text is aligned `Left`, `Center` or `Right` within the content width;
a text that needs more than one line, or a line wider than the content width, is refused rather than
clipped.

`PdfReportBand.Custom(height, draw)` calls a delegate with the page canvas and a `PdfReportBandContext`
carrying the band's `Left`, `Top`, `Width`, `Height`, `PageNumber` and `PageCount` in the canvas's
top-left coordinates, plus `DisplayPageNumber`, `PageLabel`, `PageCountLabel`, `IsPageNumberSuppressed`,
`PageNumberStyle`, `PageKind`, `SectionNumber`, `SectionTitle` and `DocumentTitle`. Use it for a rule, a
logo or a custom footer; the delegate is responsible for staying inside the band it was given. `PdfReportBand.CustomSurface(height, draw)` is the backend-neutral
form: its delegate receives a `PdfReportPageSurface` instead of a builder canvas, so the same callback
paints through the in-memory builder and through streaming rendering (Chapter 28's streaming section
and Chapter 12). A legacy canvas callback is replayed onto the shared surface when a report uses another
backend, keeping existing code working. `PdfReportBand.None` is a template sentinel that suppresses an
inherited header or footer.

`PdfReportPageSurface` carries the common authoring vocabulary reports need — text, laid-out lines,
images, rectangles, ellipses, paths, clipping, transforms, alpha, colour spaces, graphics-state
save/restore, resource registration and annotations — without referencing `PdfDocumentBuilder`,
`PdfPageCanvas`, `PdfStreamingDocumentWriter` or `PdfStreamingPage`. The builder and streaming adapters
live separately. Planning is pure and deterministic: it computes pages and placed text lines without
creating a page canvas, invoking a band callback or mutating a builder, so a limit such as `MaxPages`
fails before any target is touched.

## Paragraph profile

`AddParagraph(text, style, options?)` wraps the text greedily in the content width with the face's own
metrics. Line breaks in the text are kept, an empty line stays blank, runs of spaces collapse, and a word
wider than the line is split by character (runes) so a long URL or reference does not fail the report.
One style applies to the whole paragraph, and right-to-left text is not reordered or shaped.

`PdfReportParagraphOptions` carries the horizontal alignment (`Left`, `Center`, `Right` or `Justify`),
`SpaceAfter` in points, and a `PdfReportParagraphBreakPolicy`:

| Policy | What happens at a page boundary |
| --- | --- |
| `Allow` | Lines fill the page and continue on the next page; a widow or orphan is allowed. |
| `AvoidWidowsAndOrphans` (default) | A paragraph that fits on a fresh page moves there rather than leaving fewer than two lines on either side of a split, when the page can hold two lines. A paragraph taller than a page splits across pages; a one-line last page is avoided by moving a line from the previous page when that page can spare it. |
| `KeepTogether` | A paragraph that fits on one page is placed on one page. A paragraph taller than a page splits greedily across the pages it needs. |

The page also has to be able to hold at least one line; a line taller than the content area is refused.

## Table profile

`PdfReportTable` has fixed columns, each with a header, a positive `WidthWeight` and a `PdfTextAlignment`.
Column widths are the content width divided in proportion to the weights, and the last column ends at the
right edge of the content area. Every row has one cell per column; a `null` or empty cell is an empty
cell. `PdfReportTableOptions` states the header and cell styles, one `CellPadding` applied on all four
sides of a cell, whether the header repeats on continuation pages (`RepeatHeader`, true by default),
`SpaceAfter`, and a `PdfReportRowBreakPolicy`.

A cell wraps inside its column with the same greedy wrapping as a paragraph, splitting a word wider than
the column. A row's height is its tallest cell's wrapped line count times the cell style's line height,
plus twice the cell padding; a header row is measured the same way with the header style. The table
header is never left alone at the bottom of a page: the header and at least the first row (or the first
one-line chunk of a split row) must fit together, or the table starts on the next page. When
`RepeatHeader` is true the measured header row is redrawn at the top of every continuation page.

| Row break policy | What happens when a row does not fit the space left |
| --- | --- |
| `KeepTogether` (default) | The row moves whole to the next page. If the row is taller than a page's table body area (the content height less the table header height), the render is refused with `InvalidOperationException`, and the message names `AllowSplit`. |
| `AllowSplit` | A row that fits the table body area still moves whole to the next page. A row taller than the table body area is split between its wrapped lines across pages; each chunk gets the cell padding, the header repeats as above, and a one-line final chunk is avoided by moving a line from a chunk of three or more lines when it can. If even one padded line cannot fit, the render is refused. |

The table cells of the 1.13.0 `PdfReportTable(columns, rows)` constructor are text only. A table that sets
any of the visual options described below — rich rows from `PdfReportTable.FromRows`, table/column styles,
width modes, border collapse or spacing, a repeating footer or a minimum row height — is planned and
painted by the visual table path; a table with only the 1.13.0 options keeps the original planning path
and exactly the same bytes. There are no nested tables or footnotes in either path.

## Visual style primitives and themes

The style vocabulary is independent of `PdfDocumentBuilder` and the streaming writer, so the same value
can be used by any report backend. All types are immutable and value-comparable, validate their inputs at
construction, and refuse negative or non-finite lengths rather than clamping them.

| Type | What it describes |
| --- | --- |
| `PdfReportFill` | `None` or a solid colour with opacity from 0 to 1; `ToPaint()` returns the drawing paint. |
| `PdfReportBorderStyle`, `PdfReportBorderEdge`, `PdfReportBorderSide`, `PdfReportBorder` | Per-edge borders: width, colour, opacity and `None`, `Solid`, `Dashed` or `Dotted`. `Collapse` resolves shared edges deterministically (painted beats none, wider wins, solid beats dashed beats dotted, earlier edge wins ties); `PaintingOrder` is top, right, bottom, left. |
| `PdfReportThickness` | Top, right, bottom and left lengths in points, with `Uniform`, `Symmetric`, `Horizontal` and `Vertical`. |
| `PdfReportCornerRadius` | Four corner radii; `Fit(width, height)` limits them to half the smaller box dimension and `Quantize(step)` rounds them deterministically. |
| `PdfReportTextStyle` | Extends `PdfTextStyle` with foreground colour, background fill, optional underline and strike-through, `PdfTextAlignment` and `PdfReportVerticalAlignment`. |
| `PdfReportImageStyle`, `PdfReportImageFit`, `PdfReportImagePlacement`, `PdfReportSize` | Image fit (`Natural`, `Contain`, `Cover`, `Stretch`), horizontal and vertical alignment, DPI-to-points conversion and optional maximum dimensions; `Place` computes the placed size and offset in a box. |
| `PdfReportStyle`, `PdfReportStyleOverride`, `PdfReportStyleToken`, `PdfReportTheme` | Resolved style values, partial override layers (a null field inherits and an explicit `None` clears), and immutable named tokens. Resolution walks the base token chain from the document style upward and applies each layer deterministically; the caller can layer table, row, column and cell overrides with `Apply` or `Resolve(token, overrides)`. |

The visual table model paints these primitives: a cell resolves its style from the base header/cell/footer
text style, then the table options, column, row and cell overrides, so existing reports that do not use
them keep their exact bytes. Borders, fills, rounded corners, text styling and image fit helpers are also
the vocabulary the page-composition features build on. A theme resolves tokens to `PdfReportStyle` values
that can be passed to a table, column, row or cell as its override layer. The theme refuses duplicate token
names, missing base tokens and inheritance cycles when it is constructed, and it has no mutable global
state.

## Visual tables

`PdfReportTable.FromRows(columns, rows)` creates a visual table of `PdfReportTableRow` values. Each row is
`Header`, `Body` or `Footer` (rows must be ordered header, body, footer) and carries cells, an optional
style override, a minimum height and a vertical alignment override. Each `PdfReportTableCell` carries a
discriminated content value, a `ColumnSpan` and `RowSpan`, optional style and alignment overrides and
optional alternative text metadata. Inline text, images and custom painters are the three cell contents:

| Cell content | What is drawn |
| --- | --- |
| `PdfReportTextContent` / `PdfReportTableCell.Text` | Wrapped text in the resolved text style, with optional underline and strike-through, horizontal alignment (`Left`, `Center`, `Right`, `Justify`) and vertical alignment (`Top`, `Center`, `Bottom`). |
| `PdfReportImageContent` / `PdfReportTableCell.Image` | A prepared `PdfImage` placed by `PdfReportImageStyle`: `Natural`, `Contain`, `Cover` or `Stretch`, DPI-to-point natural size, optional maximum width/height, and horizontal/vertical alignment. Aspect ratio is preserved except for `Stretch`; `Cover` and `Natural` overflow is clipped to the cell content box. The same image object is embedded once per document however many cells, rows or pages use it. The cell's `AltText` is retained as metadata for a future tagging pass; it is not yet written as a tagged-PDF structure. |
| `PdfReportCustomContent` / `PdfReportTableCell.Custom` | A callback `(PdfReportCellPaintContext, PdfReportPageSurface)` invoked once per painted cell during emission, clipped to the cell content box. Its preferred `Size` sizes auto columns and rows; `Bounds` is the padded content box and `CellBounds` the merged cell. It works through both report backends and is never invoked during the counting pass. |

Rows that contain no explicit `Header` row use the column `Header` texts as an implicit header row when
any column header is non-empty; a legacy table converted to the visual path keeps its implicit header row.
`PdfReportTableOptions` adds `TableStyle` (table-level override), `FooterStyle`, `BorderCollapse`,
`BorderSpacing`, `RepeatFooter` and `MinRowHeight`. Columns add `WidthMode`, `FixedWidth`, `MinWidth`,
`MaxWidth`, `VerticalAlignment` and `Style`.

### Style inheritance, padding and alignment

A cell's resolved style starts with the row kind's base text style (`HeaderStyle`, `CellStyle` or
`FooterStyle`), the column alignment/vertical alignment and `CellPadding` on every side. The overrides are
then applied in order: `TableStyle`, column `Style`, row `Style`, cell `Style`. A non-null override value
replaces the inherited value; an explicit `PdfReportFill.None` or `PdfReportBorder.None` clears it; a null
value inherits. Cell horizontal/vertical alignment overrides and the row/column alignment settings follow
the same precedence. Padding is per side through `PdfReportStyle.Padding`; `CellPadding` is the uniform
base. Row height is the tallest cell's content height plus that cell's vertical padding, never less than
the row `MinHeight` or the table `MinRowHeight`.

### Fills, rounded corners, opacity and borders

A cell background is filled before its content, and the content is drawn before cell borders. A
`PdfReportFill` opacity and a border edge opacity are written through the paint's alpha; rounded corners
are fitted to the cell box and applied to the fill path, image clipping and a uniform separate border
stroke. Per-edge borders carry width, colour, style (`None`, `Solid`, `Dashed`, `Dotted`) and opacity.

- `PdfReportBorderCollapse.Collapse` (default) resolves collinear shared edges deterministically: painted
  beats none, a wider edge wins, solid beats dashed beats dotted, and an earlier cell edge wins a complete
  tie. Each winner is drawn once, after fills and content. Top and bottom edges are painted in coordinate
  order, then vertical edges; rounded corners do not change the straight collapsed edge geometry.
- `PdfReportBorderCollapse.Separate` paints every cell's own border independently, inset by half of
  `BorderSpacing` on every side (a uniform painted border with non-zero radii is stroked as a rounded
  rectangle path). `BorderSpacing` is ignored in collapse mode.

### Spans and row breaks

Cells are placed left to right into the free grid slots of their row, skipping slots occupied by a
`RowSpan` from an earlier row. `FromRows` validates at construction that every row leaves no uncovered
slot, that spans do not run past the table or overlap another cell, and that a span stays inside its
header, body or footer row group; invalid geometry throws `ArgumentException`. A spanning cell paints one
merged rectangle covering the sum of its columns and rows.

`KeepTogether` moves a row that fits a page as a whole and refuses a row taller than the table body area,
naming `AllowSplit`. `AllowSplit` splits a row taller than the body area between its wrapped text lines by
the same rules as the text-only profile, repeating per-chunk fills and borders (the first chunk keeps the
top border, the last keeps the bottom border, and side borders/backgrounds repeat). Rows containing a
`RowSpan`, an image cell or a custom cell — and a whole connected rowspan block — are atomic: if they are
taller than the body area they are refused with `InvalidOperationException` explaining the reason instead
of slicing an image, custom drawing or span across pages. A split row chunk is top-aligned.

### Column width modes and deterministic resolution

| `WidthMode` | Width |
| --- | --- |
| `Weighted` (default) | The remaining width after fixed and auto columns is shared in proportion to `WidthWeight`, then water-filled against each column's `MinWidth`/`MaxWidth`; if every weighted column reaches its maximum the remaining space stays empty at the right edge. |
| `Fixed` | Exactly `FixedWidth`; setting `FixedWidth` without `Fixed` mode, omitting it in `Fixed` mode, contradicting `MinWidth`/`MaxWidth`, or a width too narrow for the cell padding throws `InvalidOperationException` naming the column. |
| `Auto` | The widest content in the column (text measured as one line, image natural width limited by max dimensions, custom preferred width), clamped to `MinWidth`/`MaxWidth`. If fixed plus auto widths exceed the content width, auto columns shrink toward their minimums; if minimums cannot fit, the render is refused with the required width, content width and padding in the message. Empty auto columns retain a positive 1-point content width plus padding. |

After resolution every cell — including each spanning cell — must have a positive inner width after its
padding or the render throws with the cell's row, column, spanned width and padding. The resolved table is
left-aligned in the content area and its last column ends at the table's used width (the content right
edge unless maximum constraints left space unused).

### Repeated headers, footers and continuation pages

All `Header` rows are drawn at the top of the table and, when `RepeatHeader` is true (default), again at
the top of every continuation page with their fills, borders, backgrounds, images and spans. All `Footer`
rows are drawn once at the end of the table, and when `RepeatFooter` is true their height is also reserved
at the bottom of every table page and the footer rows are painted there before a page break (and after the
last body row on the final page); `RepeatFooter` is false by default. Continuous tables keep their cell
fills and collapsed borders on every continuation page, and table footer rows must fit together with the
header rows in the content area.

### Example

```csharp
var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
var bodyStyle = new PdfTextStyle(helvetica, 9, leading: 11);
var headerFill = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 110));
var stripe = PdfReportFill.Solid(PdfColor.FromRgb(242, 244, 248));
var rows = new List<PdfReportTableRow>
{
    PdfReportTableRow.Header(
        [
            PdfReportTableCell.Text("Code"),
            PdfReportTableCell.Text("Description"),
            PdfReportTableCell.Text("Quantity", horizontalAlignment: PdfTextAlignment.Right),
        ],
        style: new PdfReportStyleOverride(background: headerFill)),
};

for (var i = 1; i <= 120; i++)
{
    rows.Add(PdfReportTableRow.Body(
        [
            PdfReportTableCell.Text($"R{i:D3}"),
            PdfReportTableCell.Text($"Item {i} with a wrapped description"),
            PdfReportTableCell.Text(i.ToString(), horizontalAlignment: PdfTextAlignment.Right),
        ],
        style: i % 2 == 0 ? new PdfReportStyleOverride(background: stripe) : null));
}

var table = PdfReportTable.FromRows(
    [
        new PdfReportTableColumn("Code", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60 },
        new PdfReportTableColumn("Description", 2) { MinWidth = 120 },
        new PdfReportTableColumn("Quantity", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60 },
    ],
    rows);
var options = new PdfReportTableOptions(bodyStyle, bodyStyle, cellPadding: 3)
{
    TableStyle = new PdfReportStyleOverride(
        background: PdfReportFill.Solid(PdfColor.White),
        border: PdfReportBorder.Uniform(0.75, PdfColor.Black),
        padding: new PdfReportThickness(2, 4, 2, 4)),
};
report.AddTable(table, options);
```

The same visual table paints through `Render(PdfDocumentBuilder)` and through
`RenderAsync`/`RenderToWriterAsync`; `docs/measurements.md` section 19 records a 100-page styled table
whose streaming output is byte-identical to the builder and deterministic with fixed identity.

## Page templates, sections and composition blocks

`PdfReportPageTemplate` describes the optional margins, header band, footer band, `BackgroundPainter` and
`WatermarkPainter` of pages that use it. `PdfReportLayoutOptions` selects up to four templates:
`DefaultPageTemplate`, `FirstPageTemplate`, `OddPageTemplate` and `EvenPageTemplate`. A template is laid over
the layout's own margins/bands and the default template: a null value inherits the layer below, and
`PdfReportBand.None` suppresses an inherited band. Template selection uses the report-local physical page
index starting at one, independent of section restarts and of pages the builder already held: page one
uses the first template when it is set (otherwise the odd template), later even pages use the even template
and odd pages the odd template, each falling back to the default template.

```csharp
var bodyStyle = body;
var textStyle = new PdfReportTextStyle(body);
var panelStyle = new PdfReportStyle(
    PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8)),
    PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
    PdfReportThickness.Uniform(6));
var logo = PdfImage.Open(File.ReadAllBytes("logo.png"));

var firstHeader = PdfReportBand.Text("ACME INVOICE — {section}", heading, PdfReportBandAlignment.Center);
var oddHeader = PdfReportBand.Text("ACME — {section}", body);
var evenHeader = PdfReportBand.Text("ACME — {title}", body, PdfReportBandAlignment.Right);
var footer = PdfReportBand.Text("Page {page} of {pages}", body, PdfReportBandAlignment.Center);

var options = new PdfReportLayoutOptions
{
    PageSize = PdfPageSize.A4,
    Margins = PdfReportMargins.Uniform(48),
    Title = "Invoice INV-100",
    Footer = footer,
    DefaultPageTemplate = new PdfReportPageTemplate
    {
        BackgroundPainter = (surface, page) => surface.DrawRectangle(
            new PdfRectangle(0, 0, page.PageSize.WidthPoints, page.PageSize.HeightPoints),
            new PdfPaint(PdfColor.FromRgb(0xF7, 0xF9, 0xFC)),
            stroke: null),
    },
    FirstPageTemplate = new PdfReportPageTemplate { Header = firstHeader },
    OddPageTemplate = new PdfReportPageTemplate { Header = oddHeader },
    EvenPageTemplate = new PdfReportPageTemplate { Header = evenHeader },
    ClosingBlock = new PdfReportClosingBlock(
        new PdfReportHeading("Totals", 2, heading),
        new PdfReportCallout("Total due: 100.00", textStyle, panelStyle)),
};

var report = new PdfReportLayout(options)
    .AddSection(new PdfReportSection("Summary"))
    .AddHeading("Invoice INV-100", 1, heading, new PdfReportBlockOptions(spaceAfter: 6, keepWithNext: true))
    .AddParagraph("Line item 1", bodyStyle)
    .AddPageBreak()
    .AddSection(new PdfReportSection("Details"))
    .AddHeading("Details", 2, heading)
    .AddFigure(logo, new PdfReportImageStyle(PdfReportImageFit.Contain), width: 120, caption: "Logo", captionStyle: body)
    .AddCallout("Thank you for your business.", textStyle, panelStyle);
```

A template painter receives the shared `PdfReportPageSurface` and a `PdfReportPageContext` with the page
size, resolved margins, content geometry, physical and displayed page numbers, formatted labels, numbering
style, suppression flag, template kind, section number/title and report title. The background paints before
the header and flow content; the watermark paints after the content and before the footer. Both backends
invoke the same callback once per emitted page. A template painter is treated as total-page-dependent
because its context carries the final page count: `Auto` mode uses two-pass streaming and `SinglePass`
refuses the report before touching the destination; the counting pass never calls a painter.

`PdfReportPageNumberStyle` selects `Decimal` (1, 2), `LowerRoman`/`UpperRoman` (i, ii / I, II; up to 3999) or
`LowerAlphabetic`/`UpperAlphabetic` (a, b / A, B). `PageNumberStart` sets the first displayed number and
`SuppressPageNumbers` silences labels. `AddSection(new PdfReportSection(title, pageNumberStyle,
startPageNumber, suppressPageNumbers, startOnNewPage))` starts a report-local section: a section at the
start configures page one without adding a blank page, a section in the middle starts a new page when the
current page has content, a section at the end adds no blank page, and `StartOnNewPage = false` changes
state for pages started after the marker while the current page keeps the band it already painted. A null
numbering option inherits the preceding section's state; a set `StartPageNumber` restarts the next page.
`{section}` resolves to the section title and `{title}` to the report title. Page labels format `{page}`
from the section-local number and `{pages}` from the total physical report page count in the page's style.

`PdfReportClosingBlock` holds one or more composition blocks planned once after the last flow element and
before the final page is finished. It flows onto a new page when it does not fit, using the active template
and page numbering on that page; an empty report still renders page one with the closing block on it.

Composition blocks are added with `AddBlock`, `AddHeading`, `AddHorizontalRule`, `AddSpacer`, `AddFigure`,
`AddCallout` or `AddPageBreak`:

| Block | What it places |
| --- | --- |
| `PdfReportHeading` | A level 1–6 heading that is kept whole, wraps in the content width and emits a `PdfReportOutlineHint` (title, level, physical page, x, y) to `OutlineHintHandler` on each emission pass. |
| `PdfReportHorizontalRule` | A stroke (`Solid`, `Dashed` or `Dotted` with width and opacity) across a fraction of the content width. |
| `PdfReportSpacer` | A fixed vertical gap. |
| `PdfReportTextBlock` | A flowing paragraph with block-level before/after spacing and paragraph alignment/spacing/break policy. |
| `PdfReportFigure` | A prepared `PdfImage` in a box derived from its pixel size and DPI (or a stated width/height), with `Natural`, `Contain`, `Cover` (clipped to the box) or `Stretch` fit, alignment, maximum dimensions, aspect-ratio preservation and an optional wrapped caption. |
| `PdfReportCallout` | A whole panel with solid background, per-edge border, padding, corner radius and wrapped text; rounded panels paint a path, mixed borders paint edges in the deterministic top/right/bottom/left order. |

`PdfReportBlockOptions` states `SpaceBefore` (ignored at the top of a fresh page), `SpaceAfter`,
`KeepWithNext`, `KeepWithPrevious` and `BreakBefore`/`BreakAfter` as `Auto`, `Avoid` or `Force`. `Avoid` is
the boundary form of keep-with-previous/next. A block's keep-with-next considers the following block or the
first one or two lines of a following paragraph or table header/first row; a following block's
keep-with-previous is honored while the preceding block is placed. A forced break after the last content or
at the end of the report adds no trailing blank page. Figure and callout blocks are atomic: a figure or
panel taller than a full content area is refused rather than split or clipped, while a text block flows
like a paragraph.

## Limits and refusals

`MaxPages` is checked as the report is planned. Planning finishes before the builder receives any page, so
a report that needs more than `MaxPages` pages throws `InvalidOperationException` and leaves the builder
unchanged. `MaxPages` must be positive when it is set; `null` means no limit. In streaming mode the
effective page limit is the smaller of `PdfReportLayoutOptions.MaxPages` and the remaining pages allowed by
`PdfStreamingWriterOptions.MaxPages`; in two-pass mode it is checked in the counting pass before the
destination is touched.

The layout refuses, by throwing, a page size, margin or band combination that leaves no positive content
area (including any resolved page template); a paragraph line taller than the content area; a table column
too narrow for its padding; a table header taller than the content area; a row taller than the table body
area under `KeepTogether`; a padded row line that cannot fit at all under `AllowSplit`; band text wider
than the content area; a heading, rule, spacer, figure or callout taller than the content area; a figure
box wider than the content width; a callout whose padding leaves no text width; and an outline title that
is blank when set. A visual table additionally refuses invalid span rectangles at `FromRows` with
`ArgumentException`, a missing or contradictory fixed width, column `MinWidth`/`MaxWidth` conflicts,
combined fixed/auto/weighted minimums that exceed the content width (with the required width, content
width and padding in the message), a fixed/auto/weighted column or spanning cell whose padding leaves no
positive content width, a header plus repeating footer that leaves no room for rows, and an atomic row or
connected rowspan block taller than the body area (naming the row span, image or custom content). `null`
arguments, out-of-range levels, spacing, dimensions and undefined enum values are refused at the call that
supplies them; `PageNumberStart`, `PageNumberStyle` and template geometry are checked when the report is
planned, before the builder receives a page or the stream is touched. Roman numbering refuses values above
3999 when the label is formatted.

## Streaming a report

`RenderAsync(Stream destination, PdfReportStreamingOptions? options = null, CancellationToken cancellationToken = default)`
renders directly to a caller-owned stream through a new `PdfStreamingDocumentWriter`, applies optional
metadata, completes the document and leaves the destination open only when
`PdfStreamingWriterOptions.LeaveOpen` is true. `RenderToWriterAsync(PdfStreamingDocumentWriter writer, ...)`
appends the report's pages to an existing writer and leaves `CompleteAsync` to the caller; the writer owns
the destination and any metadata the report options do not override.

```csharp
var options = new PdfReportStreamingOptions
{
    WriterOptions = new PdfStreamingWriterOptions
    {
        Authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = PdfContentCompression.Flate,
        },
        LeaveOpen = true,
        BufferSize = 64 * 1024,
        MaxPages = 20_000,
        MaxPageContentBytes = 4 * 1024 * 1024,
    },
    Metadata = new PdfMetadata { Title = "Monthly statement" },
    Mode = PdfReportStreamingMode.Auto,
    MaxPlanBytes = 16 * 1024 * 1024,
    MaxWork = 10_000_000,
    MaxResources = 1_024,
    Deadline = TimeSpan.FromMinutes(5),
};

await using var destination = File.Create(@"C:\reports\statement.pdf");
await report.RenderAsync(destination, options, cancellationToken);
```

`PdfReportStreamingOptions` carries the writer settings (`WriterOptions`), optional `Metadata`, the pass
`Mode`, the `MaxPlanBytes`, `MaxWork`, `MaxResources` and `Deadline` quotas, and validates them before the
destination is touched. The writer options keep `Authoring` (including compression and fixed identity),
`LeaveOpen`, `BufferSize`, `MaxPages` and `MaxPageContentBytes` as described in Chapter 12.

### Pass modes and replayability

- **`Auto` (default)** — uses two-pass counting and emission when the report depends on its total page
  count, namely a `{pages}` placeholder in any header/footer text band, any custom band callback (its
  `PdfReportBandContext` carries the final `PageCount`), any page-template background/watermark painter
  (its `PdfReportPageContext` carries the final `PageCount`), a table of contents or an internal anchor
  link whose page number is only known after the counting pass. A report with only `{page}` numbering, a
  `{section}`/`{title}` placeholder, templates without painters, sections, blocks or a closing block and no
  anchor resolution emits single-pass.
- **`TwoPass`** — always runs the pure, deterministic planner against a counting target that retains only
  page and line counters and writes nothing, then runs the planner again and paints each page immediately
  through `PdfStreamingPage`/`CompletePageAsync`, discarding its content buffer before the next page. The
  counting pass never invokes band callbacks; the emission pass invokes them once per page. Page counts from
  the two passes must agree or the render fails with an `InvalidOperationException`.
- **`SinglePass`** — emits each completed page as soon as the planner closes it. Asking for single-pass mode
  with a `{pages}` band, a custom band, a template painter, a table of contents or an internal anchor link
  fails immediately with `InvalidOperationException` before the destination is touched; use `TwoPass` or
  `Auto`, or remove the total-dependent band, painter or anchor resolution.

`PdfReportLayout` materialises paragraphs as strings, table rows and composition blocks at
`AddParagraph`/`AddTable`/`AddBlock`; the planner only reads that immutable model, so both passes see the
same elements and rows. One-shot external enumerables are not part of this profile; a future element type
that consumes one must require single-pass or materialise it explicitly. Custom band callbacks and
template painters run only during emission, once per page; outline hint handlers run only in an emission
pass.

### Streamed quotas and failure contract

| Setting | Limit |
| --- | --- |
| `MaxPages` (layout and/or writer options) | Total report/document pages; the smaller remaining limit applies. |
| `MaxWork` | Placed lines, visual table row/chunk placements or block drawing operations in one planning pass (default ten million; `null` disables). |
| `MaxPlanBytes` | Concurrent planner state: the reusable paragraph line buffer, current table row/header estimates, current heading/caption/callout layout estimates and, for a visual table with rowspans, one double height per row (default 16 MiB; `null` disables). |
| `MaxResources` | Distinct fonts and images registered for the document (default 1,024; `null` disables). Fonts/images are registered once and reused across pages; duplicates do not count twice. |
| `MaxPageContentBytes` | Uncompressed content stream bytes of one page, enforced by the writer while the page is drawn. |
| `MaxNestingDepth`, `MaxListItems` | List nesting depth and total list items (layout options). |
| `MaxFootnotes`, `MaxFootnotesPerPage` | Footnote references in the report and on one page (layout options). |
| `MaxTocEntries`, `MaxColumns` | Table-of-contents entries per block and columns per section (layout options). |
| `Deadline` | Wall-clock limit of the whole render (default none); an elapsed deadline throws `TimeoutException`. |

`CancellationToken` cancellation throws `OperationCanceledException`, including while a slow destination
is blocking; the writer observes a linked token so backpressure and cancellation propagate. Quota failures
throw `InvalidOperationException` naming the quota. The counting pass leaves the destination untouched. Once
emission starts, the output is not a valid PDF until completion (`RenderAsync` completes the writer,
`RenderToWriterAsync` leaves `CompleteAsync` to the caller); partial bytes after a failure, cancellation or
interrupted write must be discarded. `RenderAsync` disposes the writer in all paths and respects `LeaveOpen`.
The streaming path never falls back to `PdfDocumentBuilder`.

### Determinism, parity and measured memory

With a fixed `CreationDate` and `DocumentId`, repeated streams are byte-identical. For the existing text
report profile (paragraphs, tables, bands, `{page}`/`{pages}`, page limits, widow/orphan and row-break
policies) streaming output is byte-identical to `PdfDocumentBuilder` output, uncompressed and Flate
compressed, including object order; no object-order difference exists for this profile. Streamed paragraph
lines use a reusable span buffer and single-run lines paint directly through the writer's span text path,
so the 1,000-page statement with `Page {page} of {pages}` allocates 775 KB in the handler with Flate
(544 KB uncompressed in the test) against 40,092 KB for the in-memory report layout after issue #80
(down from 71,584 KB on this branch; the 117,241 KB row in section 16 was an older pre-epic tree); the
2,000-page control allocates 1,439 KB (983 KB uncompressed), scaling with the writer's per-page
bookkeeping rather than with content height. `docs/measurements.md` section 16 records the harness rows and independent qpdf, pypdf,
pdfminer.six and PDFium checks (`report-streaming.pdf` is byte-identical to `report-layout.pdf`).

Rich flow constructs paint through the shared page surface: the planner emits styled text, rectangles,
lines, images and link annotations as `PdfReportPageOperation` values, and each backend paints them.
Link annotations and heading outline entries (collected through `AddBookmark`) are resolved at
completion by the streaming writer; nothing retains a page canvas or its drawing operations after a page
is emitted. The planner reuses pooled rich-text line, word and fragment workspaces across paragraphs and
pages, avoids per-item closure, LINQ, marker-string and anchor allocations, and the streaming page
serializes lines, rectangles, paths and clips directly without converting path objects; image keys are
cached per prepared image/content and clipped to pooled buffers. For a 1,000-page mixed rich-flow report
(inline runs, nested lists, callouts, an inline image, a heading/bookmark and a footnote on every page,
two-pass `Page {page} of {pages}`) the reproducible `--report-flow` harness measures 9,571 KB allocated in
the handler, 321 ms wall, 1,417,702 B Flate output and 5.13 MB live after GC (down from 102,468 KB in
1.14.0); the 2,000-page control with the footnote quota raised allocates 19,004 KB, 247 ms (median),
2,839,166 B and 9.90 MB live, scaling linearly at about 9.6 KB per page. Live after GC includes the
caller's prebuilt report model and the heading/bookmark records the streaming writer retains until
completion, so retained state is bounded by `MaxOutlines`/`MaxLinks` and the layout quotas; the hard
handler budget is 10 MiB for 1,000 pages and 20 MiB for the 2,000-page scaling control, enforced by
`PdfReportFlowTests` on both target frameworks (`docs/adr/0016-streaming-memory-budgets.md`). What still
scales with content is the caller's model, retained outline/bookmark state and per-page transient
planner/page objects, not page canvases or drawing operations. `docs/measurements.md` section 18 records
the full before/after rows, cost-centre profile, deterministic SHA-256 and independent checks;
`report-flow-builder.pdf` and `report-flow-streaming.pdf` are validated by `validate-flow-report.py` with
qpdf, pypdf, pdfminer.six, MuPDF and PDFium, including rendered-page equality between the backends and the
two independent rasterisers.

The visual table path is also byte-identical between the builder and streaming backends, uncompressed and
Flate compressed, and repeats deterministically. The planner measures intrinsic text without per-line
arrays, resolves each cell's text style once, reuses pooled page-cell snapshots and border-collapse
buffers, keeps the graphics state in fields/struct snapshots and serializes fills, borders, text spans and
rectangular clips directly on the streaming page without per-cell path or wrapper objects. A 100-page
styled 5-column table (2,100 rows with borders, alternating fills, a repeated header and repeated image
cells) now allocates 7,071 KB in the `--report-tables` harness (down from a 34,208 KB same-branch baseline,
and 45,953 KB in 1.14.0): 203 ms wall time, 295,360 bytes output and 2.51 MB live after GC
(`docs/measurements.md` section 19 update). The 200-page control allocates 13,838 KB and stays 4.73 MB
live; the 1,000-page and 2,000-page `--report-visual` controls allocate 67,957 KB (603.91 ms, 2,907,041 B)
and 135,698 KB (1,162.16 ms, 5,813,342 B), about 66 KiB per page, with unchanged deterministic bytes.
What remains is the caller's prebuilt row model and writer bookkeeping (live after GC 22.45 MB/44.64 MB),
two normalized grid builds per two-pass render (about 27 KiB/page), and bounded transient row metrics;
the hard regression budget is 100 KiB per page (102,400 bytes/page) at 100, 1,000 and 2,000 pages, and the
100-page test also asserts builder/streaming byte parity. The counting pass allocates no page operations
and never invokes custom cell painters. All of these workload budgets, together with text/report streaming,
navigation, composition and in-memory ceilings, are checked by the scheduled `perf.yml` job running
`tools/SharpCorePDF.Measure -- --memory-budgets --json ...` and `docs/tools/check-memory-budgets.py`; see
`docs/measurements.md` section 22 and ADR-0016 for the ceilings and the reviewed update process.

The page-template and composition profile is byte-identical between the builder and streaming backends,
uncompressed and Flate compressed, and repeats deterministically. The 1,000-page templated statement with
distinct first/odd/even headers, a closing callout block and the same footer allocates 1,267 KB with Flate
in `--report-composition`, and its stream is deterministic (`E7D19EC6...DB0D`). `docs/measurements.md`
section 20 records the harness row and independent qpdf, pypdf, pdfminer.six, MuPDF, fontTools/OTS and
PDFium/MuPDF checks; `report-composition.pdf` and `report-composition-streaming.pdf` are byte-identical.
Templates can change margins between pages, but a single paragraph or table that crosses onto a differently
sized template keeps the wrap width it started with.

## Rich flowable content

Every construct below is additive: a report that uses none of the new `Add*` methods produces the same
bytes it produced before this layer existed. All flow constructs are planned by the same deterministic
planner and painted through `PdfReportPageSurface`, so `Render(PdfDocumentBuilder)` and streaming
`RenderAsync`/`RenderToWriterAsync` share one layout model. The exception is output object order for
link annotations, bookmarks and resolved destinations, which the streaming writer emits at completion.

### Inline styled runs

`AddRichParagraph(IEnumerable<PdfReportInline>, PdfReportParagraphOptions?)` takes items created by
`PdfReportInline.Text`, `UrlLink`, `AnchorLink`, `Image`, `Footnote` and the `LineBreak` singleton. Each
text run carries a `PdfReportTextStyle` — face, size, colour, foreground (`PdfTextStyle`), background
fill, underline and strike-through — plus a `PdfReportTextScript` (`Normal`, `Superscript` or
`Subscript`). Superscript and subscript scale the run to 0.65 of its size and shift the baseline up by
0.33 em or down by 0.15 em respectively; the box, background and decoration rectangles follow the
effective style. A run may link to an absolute URL (`uri`) or a report anchor (`anchor`), never both.

Line breaking is greedy across run boundaries using each run's own face and size, including the space
between two runs in the style of the run that follows it. Runs of spaces collapse within a run, `\n` in
a text run and `PdfReportInline.LineBreak` both force a hard break, and an empty run contributes no
width but is accepted. A word wider than the available width is split by Unicode scalar value; a
single glyph wider than the line is refused. Inline images are atomic words placed on the current line
at their stated point width and height; an inline image wider than the line is refused, and an image can
carry a URL or anchor link. The paragraph's `PdfReportParagraphOptions` (`Alignment`, `SpaceAfter`,
`BreakPolicy`) apply to rich paragraphs and headings just as they do to plain paragraphs, including
widow/orphan and keep-together rules. `AddHeading` and `AddRichHeading` place a styled heading made of
lines or runs; `AddHeading` keeps its convenience parameters for level, anchor, bookmark, automatic
table-of-contents inclusion, keep-with-next and open state.

### Links, anchors, cross-references and outline

`PdfReportInline.UrlLink` and `PdfReportInline.AnchorLink` (and the `uri`/`anchor` arguments of
`PdfReportInline.Text` and `PdfReportInline.Image`) write a link annotation on the
shared page surface: the builder adapter records it on the page canvas and `PdfAuthoringWriter` writes
the `/Annots` array at document write time, while the streaming adapter forwards it to
`PdfStreamingPage.AddLink` and the forward-only writer resolves the page and action objects at
completion. Both backends emit a URI action for an external link and a `GoTo` destination at the top-left
corner of the target line, figure, heading or anchor for an internal link. Adjacent inline fragments that
link to the same URI or anchor are merged into one rectangle; a wrapped link contributes one rectangle
per line. The rectangle's fill is invisible and the annotation has the printable flag.

An anchor is defined by `AddAnchor(name)`, by a heading's explicit `anchor` (or a generated
`heading-N` key), or by `PdfReportFigureOptions.Anchor`. Duplicate anchor names are refused with
`ArgumentException`; an inline or table-of-contents link naming an anchor no element defines is refused
with `InvalidOperationException` before any page is painted. A heading records its destination at the
top-left corner of the heading's first line and, with `bookmark: true` (the default), adds an outline
entry through the writer's bounded outline API. Heading levels are one-based (1 to 8); the outline
clamps a level so it is at most one deeper than the previous heading, keeping the tree valid, and
`isOpen` controls whether a parent shows its children by default. `PdfReportOutlineEntry` and the
internal outline builder are shared by the builder and streaming targets.

### Table of contents

`AddTableOfContents(PdfReportTextStyle)` or `AddTableOfContents(PdfReportTableOfContentsOptions)` places
a table-of-contents block in the flow. With `Entries` omitted, the block automatically lists every
heading whose `IncludeInTableOfContents` is true and whose `Level` is at most `MaxLevel` (default 3).
With explicit `PdfReportTocEntry` values, each states its anchor, optional title (when `null` the title
of the heading at that anchor is used, and a non-heading anchor then needs an explicit title) and
one-based indentation `Level`. Entry titles wrap to the content width less the indentation and a page
number column; the resolved page number is right-aligned on the entry's last line, dotted leaders fill
the gap when `DotLeaders` is true, and the whole entry is a clickable link to the anchor. Entries never
split across pages; one taller than a full page is refused.

The page number is the report page number recorded in the counting pass. In-memory `Render` runs a
counting pass automatically when the report contains a table of contents or an internal anchor link.
Streaming `Auto` and `TwoPass` run the same counting pass and feed the discovered anchors into the
emission pass; pagination and page numbers are deterministic and both passes must agree. Streaming
`SinglePass` cannot know an anchor's page number before emitting the page that defines it, so it refuses
such a report immediately with `InvalidOperationException` before touching the destination; `Auto`
chooses two-pass when a table of contents or internal anchor link is present.

### Lists

`AddList(IEnumerable<PdfReportListItem>, PdfReportListOptions?)` supports unordered bullets with a
configurable glyph and ordered markers in `Numeric`, `LowerAlpha`, `UpperAlpha`, `LowerRoman` and
`UpperRoman` kinds. An item has rich `Inlines`, optional nested `Children` items and optional
`ChildOptions` controlling the child list's kind and spacing (inheriting the parent options when
omitted). Items use a hanging indent: each nesting level adds `IndentPerLevel` points (default 18), the
marker is right-aligned `MarkerGap` points (default 4) before the item text, and wrapped lines align at
the item text column. `Loose` adds `LooseItemSpacing` (default 4) after each item; `SpaceAfter` adds
space after the whole list. Item paragraphs obey `BreakPolicy` (default `AvoidWidowsAndOrphans`), so a
split item keeps at least two lines on either side when the page can hold them; `KeepTogether` moves a
one-page item whole and splits items taller than a page greedily. `MarkerStyle` overrides the marker
drawing; otherwise the item's first text style is used. A nesting level deeper than `MaxNestingDepth`,
a total item count above `MaxListItems`, an indent that leaves no positive text width, or a missing
marker style is refused with a clear error. Markers reset per list and per nesting depth.

### Multi-column sections

`PdfReportColumns(columnCount, gap, fill, spaceAfter)` builds a section of two or more columns whose
content area is `(contentWidth - gap * (columnCount - 1)) / columnCount` and which can contain plain
paragraphs, rich paragraphs, headings, tables, lists, callout boxes, block quotes, figures, summary
panels, anchors and horizontal rules. `PdfReportColumnFill.Sequential` fills each column from the top of
its column area to the bottom of the content area before moving to the next column, then spills onto
the next page's first column. `PdfReportColumnFill.Balanced` first measures the section at one column
width with an unbounded page, computes per-column height targets for the section's pages (filling whole
pages while the content exceeds them and splitting the remainder evenly over the last page's columns),
and uses those targets as the column bottoms; if a balanced column's content still needs more room it
expands that page's columns to the full content height rather than overflowing, keeping pagination
deterministic.

A section begins at the current flow position; if fewer than a quarter of the content height remains
below it on the current page, the section starts on a fresh page first. The following outer element
starts below the tallest column bottom used on the last page of the section (plus `spaceAfter`). Tables
inside a column wrap cells to the column width and can split rows by their own policy; figures scale to
the column width; callout and quote boxes and summary panels wrap inside the column and split across
columns/pages by their normal rules. **Limits:** column sections may not be nested (refused with
`InvalidOperationException`), footnote references are not supported inside a column section (refused at
scan time), and balancing is defined over the section's own elements rather than arbitrary later
content; `MaxColumns` (default 16) bounds the column count and a section whose columns or gap leave no
positive width is refused.

### Structured blocks

- **Callouts and block quotes** — `AddCallout`/`AddRichCallout` and
  `AddBlockQuote`/`AddRichBlockQuote` paint a `PdfReportBlockStyle`: background fill, optional border on
  each edge, left accent bar, padding and space after. `PdfReportBlockStyle.Callout`, `Quote` and
  `Summary` are starting presets and every value can be replaced with `with`. The box title (callout)
  draws in `TitleStyle`, or the body's first text style when `TitleStyle` is omitted, separated by 3
  points. A box that fits the content height moves to the next page rather than being split; one taller
  than a page splits between lines, drawing the box frame around each fragment and repeating padding.
  Footnote references inside boxes are refused.
- **Captioned figures** — `AddFigure(image, caption?, captionStyle?, PdfReportFigureOptions?)` embeds a
  PNG, JPEG, BMP or GIF image sized by `PdfReportImageStyle` (`Natural`, `Contain`, `Cover`, `Stretch`,
  alignment and maximum size), scaled to the content width and to the content height less the caption;
  `CaptionAlignment`, `CaptionGap`, `SpaceBefore`, `SpaceAfter`, `AltText` (stored as the image's
  alternative text) and an optional anchor are supported. With `KeepTogether` (the default) the image and
  first caption line stay together; an image taller than the content area or content width is refused.
  Captions wrap in the content width and obey the figure's options; a figure anchor destination is the
  image's top-left corner.
- **Key/value summary panels** — `AddSummaryPanel(title?, fields, labelStyle, valueStyle, style?)` lays
  out label and value columns (label column clamped to 45% of the inner width), wraps both sides, and
  draws the panel frame. A panel that fits the content height moves to the next page to stay whole; a
  taller panel splits between rows on the frame and repeats the padding and title rules per fragment.
- **Horizontal rules** — `AddHorizontalRule(PdfReportRuleOptions?)` draws a line in the content width
  with `Line` (`PdfReportBorderSide`, default 0.5pt grey), `SpaceBefore` and `SpaceAfter`; a rule that
  does not fit the remaining space moves to the next page, and one that cannot fit a fresh page is
  refused.

### Footnotes

A `PdfReportInline.Footnote(text, style)` item draws a superscript reference marker (the footnote
number, derived from the footnote style's face and size) in the line like a two-digit wide word, and its
body is drawn at the foot of the page that carries the line. Footnotes number from 1 on each page in
order of appearance across the lines on that page; the body is prefixed with `"{n}. "` in the footnote
style, wraps at the content width and is laid out above the bottom content edge. When the first footnote
on a page is committed, a 0.5pt grey separator line, at most 180 points or 35% of the content width
wide, is drawn above the footnote area with 4 points before and 2 points after it. Space
for the footnote body (and separator, once) is reserved from the bottom of the page before the line
carrying the reference is placed, so body lines do not overlap footnotes; a line and its footnote that
cannot fit on an otherwise empty page are refused with an explicit error naming the page and height.
`MaxFootnotes` (default 1,000) bounds total references in a report and `MaxFootnotesPerPage` (default
50) bounds references on one page; both are checked before any destination is painted. Footnotes are
allowed in top-level rich paragraphs, headings and list items; references inside boxes or column
sections are refused rather than drawn in the wrong place. Footnotes are a report-flow feature and do
not create PDF annotation objects.

### Rich flow refusals and quotas

The report scan validates the flow model before planning or painting and enforces these quotas, all
configurable as positive `PdfReportLayoutOptions` properties:

| Quota | Default | Applies to |
| --- | ---: | --- |
| `MaxNestingDepth` | 16 | Deepest list nesting level. |
| `MaxListItems` | 100,000 | Total list items in the report, nested items included. |
| `MaxFootnotes` | 1,000 | Total footnote references in the report. |
| `MaxFootnotesPerPage` | 50 | Footnote references placed on one page. |
| `MaxTocEntries` | 10,000 | Entries of one explicit table of contents, or headings an automatic one expands to. |
| `MaxColumns` | 16 | Columns in one section. |

Existing `MaxPages`, `MaxWork`, `MaxPlanBytes` and `MaxResources` apply unchanged. A quota violation
throws `InvalidOperationException` naming the quota; malformed arguments (negative spacing, an undefined
enum, an empty anchor, a missing image or a heading anchor duplicate) throw at construction or scan.
Nested columns, footnotes in columns or boxes, an unresolved anchor, a duplicate anchor and a table of
contents entry without a title or heading are refused with clear diagnostics. No input loops
unboundedly: the scan bounds depth and item totals, the planner advances by at least one line per page
break, and every planning pass observes the caller token, `Deadline`, `MaxWork` and `MaxPlanBytes`.

Rich flow has no HTML/CSS import, no hyphenation, no arbitrary page floats or text wrapped around
images, no complex-script shaping or bidirectional reordering (runs draw in logical order with the
font's own glyphs), no footnotes inside boxes or columns, no nested column sections, no table borders or
cell spans in the 1.13 table profile, and no footnote annotations. These are deliberate boundaries, not
silent fallbacks.

## What it does not do

There is no HTML or CSS import, no hyphenation, no text wrapped around images, no nested tables, no
tagged-PDF table structure, and no shaped or bidirectional text. The original paragraph/table profile and
the fixed-position builder remain a narrow flow of text; the visual table model adds fills, borders,
rounded corners, spans, images and custom painted cells (images are only painted inside table cells, not
floating around text); the page-template and composition layer adds per-page templates, sections, closing
blocks and atomic heading/rule/spacer/text/figure/callout blocks; and the rich flow layer adds inline
styled runs, lists, columns, footnotes, figures, summary panels, rules, links and navigation blocks through
`PdfReportLayout` while keeping those boundaries. Figures and callouts are whole composition blocks, not
inline objects around which paragraphs wrap; table cells stay text-only except through the visual table
model, and template margins can change between pages while a paragraph or table crossing onto a different
template keeps its initial wrap width. Use `PdfDocumentBuilder` for fixed-position drawings and images, or
a reporting library when a general layout engine is required. Both backends exist: `Render(PdfDocumentBuilder)`
holds the report in the builder until `ToArray` or `SaveAsync` returns and is explicitly not bounded (the
builder retains every page canvas and drawing operation; issue #80 reduced its 1,000-page statement from
94,167 KB to 34,686 KB uncompressed and its 42-line report layout from 71,584 KB to 40,092 KB but those
still scale with all pages), while `RenderAsync`/`RenderToWriterAsync` emit bounded-memory pages through
`PdfStreamingDocumentWriter` (Chapter 12; hundreds of KB for the same statement). Use streaming for large
reports; see ADR-0016 and `docs/measurements.md` section 14 update. Custom bands, template
painters, `{pages}`, tables of contents and internal anchor links need the final page count and use
two-pass streaming; single-pass refuses them rather than passing an unknown total. Custom cell painters
run only during emission.

The regression suites are `PdfReportLayoutTests`, `PdfReportStreamingTests`, `PdfReportFlowTests`,
`PdfReportVisualTableTests`, `PdfReportVisualTableRenderingTests`, `PdfReportVisualTableContentTests`,
`PdfReportVisualTableStreamingTests`, `PdfReportPageSurfaceTests`, `PdfReportStyleTests` and
`PdfReportCompositionTests` in `tests/SharpCorePDF.Tests`; `docs/measurements.md` sections 8, 16, 18, 19
and 20 record the builder, streaming statement, mixed rich-flow, visual-table and page-template/composition
benchmarks, and the validation corpus includes `report-layout.pdf`, `report-streaming.pdf`,
`report-flow-builder.pdf`, `report-flow-streaming.pdf`, `report-visual-table.pdf`,
`report-visual-table-streaming.pdf`, `report-composition.pdf` and `report-composition-streaming.pdf`, whose
text, links, outline and renders are read back by qpdf, pypdf, pdfminer.six, MuPDF and PDFium in
`validate-text.py`, `validate-flow-report.py` and `validate-report-tables.py`.
