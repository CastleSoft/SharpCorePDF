# 28. Paginated Report Layout

`PdfDocumentBuilder` places everything at a coordinate. When a statement, invoice or tabular report has to
flow across pages, the optional report layer in `SharpCorePDF.Infrastructure.Authoring.Reports` adds
paragraphs and simple tables in reading order, breaks pages, repeats a table header and draws page
templates with bands, page numbers, backgrounds and watermarks. Composition blocks add headings,
horizontal rules, spacers, figures with captions, callout panels, explicit page breaks and keep constraints,
and a closing block renders once after the final content. `Render(PdfDocumentBuilder)` emits its pages
through the in-memory builder, so fixed-position content, metadata, XMP, outlines and imported pages still
live on the builder. `RenderAsync(Stream, ...)` and `RenderToWriterAsync(...)` paint the same report model
through the bounded-memory forward-only `PdfStreamingDocumentWriter` (Chapter 12 and the streaming section
below).

The profile is deliberately narrow. It is not an HTML/CSS renderer and not a general layout engine; the
decisions are recorded in
[ADR-0007](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0007-paginated-report-layout.md).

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

`PdfReportBand.Text` draws one line. Its height is the style's leading, or the font's line height when the
leading is zero. The placeholders `{page}`, `{pages}`, `{section}` and `{title}` are replaced with the
formatted section-local page number, the final report page count in the same numbering style, the active
section's title and the report title. A section that suppresses numbering resolves `{page}` and `{pages}`
to empty. The text is aligned `Left`, `Center` or `Right` within the content width; a text that needs more
than one line, or a line wider than the content width, is refused rather than clipped.

`PdfReportBand.Custom(height, draw)` calls a delegate with the page canvas and a `PdfReportBandContext`
carrying the band's `Left`, `Top`, `Width`, `Height`, `PageNumber` and `PageCount` in the canvas's
top-left coordinates, plus `DisplayPageNumber`, `PageLabel`, `PageCountLabel`, `IsPageNumberSuppressed`,
`PageNumberStyle`, `PageKind`, `SectionNumber`, `SectionTitle` and `DocumentTitle`. Use it for a rule, a
logo or a custom footer; the delegate is responsible for staying inside the band it was given.
`PdfReportBand.CustomSurface(height, draw)` is the backend-neutral form: its delegate receives a
`PdfReportPageSurface` instead of a builder canvas, so the same callback paints through the in-memory
builder and through streaming rendering (Chapter 28's streaming section and Chapter 12). A legacy canvas
callback is replayed onto the shared surface when a report uses another backend, keeping existing code
working. `PdfReportBand.None` is a template sentinel that suppresses an inherited header or footer.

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

The table profile draws text only: there are no borders, backgrounds, column or row spans, nested tables,
images or footnotes.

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

Borders, fills, rounded corners, text styling and image fit helpers are the vocabulary the visual table
and page-composition features build on. The table profile remains text-only (visual table styling is the
separate table workstream); callout panels, figures and page template painters already paint fills, borders,
rounded paths and images through the shared page surface, while existing reports keep their exact bytes.
The theme refuses duplicate token names, missing base tokens and inheritance cycles when it is constructed,
and it has no mutable global state.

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
is blank when set. `null` arguments, out-of-range levels, spacing, dimensions and undefined enum values are
refused at the call that supplies them; `PageNumberStart`, `PageNumberStyle` and template geometry are
checked when the report is planned, before the builder receives a page or the stream is touched. Roman
numbering refuses values above 3999 when the label is formatted.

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
  `PdfReportBandContext` carries the final `PageCount`) or any page-template background/watermark painter
  (its `PdfReportPageContext` carries the final `PageCount`). A report with only `{page}` numbering, a
  `{section}`/`{title}` placeholder, templates without painters, sections, blocks or a closing block emits
  single-pass.
- **`TwoPass`** — always runs the pure, deterministic planner against a counting target that retains only
  page and line counters and writes nothing, then runs the planner again and paints each page immediately
  through `PdfStreamingPage`/`CompletePageAsync`, discarding its content buffer before the next page. The
  counting pass never invokes band callbacks or template painters; the emission pass invokes them once per
  page. Page counts from the two passes must agree or the render fails with an `InvalidOperationException`.
- **`SinglePass`** — emits each completed page as soon as the planner closes it. Asking for single-pass mode
  with a `{pages}` band, a custom band or a template painter fails immediately with
  `InvalidOperationException` before the destination is touched; use `TwoPass` or `Auto`, or remove the
  total-dependent band or painter.

`PdfReportLayout` materialises paragraphs as strings, table rows and composition blocks at
`AddParagraph`/`AddTable`/`AddBlock`; the planner only reads that immutable model, so both passes see the
same elements and rows. One-shot external enumerables are not part of this profile; a future element type
that consumes one must require single-pass or materialise it explicitly. Custom band callbacks and template
painters run only during emission, once per page; outline hint handlers run only in an emission pass.

### Streamed quotas and failure contract

| Setting | Limit |
| --- | --- |
| `MaxPages` (layout and/or writer options) | Total report/document pages; the smaller remaining limit applies. |
| `MaxWork` | Placed lines and block drawing operations in one planning pass (default ten million; `null` disables). |
| `MaxPlanBytes` | Concurrent planner state: the reusable paragraph line buffer, current table row/header estimates and current heading/caption/callout layout estimates (default 16 MiB; `null` disables). |
| `MaxResources` | Distinct fonts and images registered for the document (default 1,024; `null` disables). Fonts/images are registered once and reused across pages; duplicates do not count twice. |
| `MaxPageContentBytes` | Uncompressed content stream bytes of one page, enforced by the writer while the page is drawn. |
| `Deadline` | Wall-clock limit of the whole render (default none); an elapsed deadline throws `TimeoutException`. |

`CancellationToken` cancellation throws `OperationCanceledException`, including while a slow destination
is blocking; the writer observes a linked token so backpressure and cancellation propagate. Quota failures
throw `InvalidOperationException` naming the quota. The counting pass leaves the destination untouched. Once
emission starts, the output is not a valid PDF until completion (`RenderAsync` completes the writer,
`RenderToWriterAsync` leaves `CompleteAsync` to the caller); partial bytes after a failure, cancellation or
interrupted write must be discarded. `RenderAsync` disposes the writer in all paths and respects `LeaveOpen`.
The streaming path never falls back to `PdfDocumentBuilder`.

### Determinism, parity and measured memory

With a fixed `CreationDate` and `DocumentId`, repeated streams are byte-identical. For both the existing
text report profile (paragraphs, tables, bands, `{page}`/`{pages}`, page limits, widow/orphan and row-break
policies) and the page-template/composition profile (first/odd/even/default templates, background and
watermark painters, sections, closing blocks, headings, rules, spacers, figures, callouts and breaks)
streaming output is byte-identical to `PdfDocumentBuilder` output, uncompressed and Flate compressed,
including object order; no object-order difference exists for this profile. Streamed paragraph lines use a
reusable span buffer and single-run lines paint directly through the writer's span text path, and block
drawings go through the same shared page surface. The 1,000-page statement with `Page {page} of {pages}`
allocates 775 KB in the handler with Flate (544 KB uncompressed in the test) against 117,241 KB for the
in-memory builder; the 2,000-page control allocates 1,439 KB (983 KB uncompressed). The 1,000-page
templated statement with distinct first/odd/even headers, a closing callout block and the same footer
allocates 1,267 KB with Flate in `--report-composition`, and its stream is deterministic (`E7D19EC6…DB0D`).
`docs/measurements.md` sections 16 and 17 record both harness rows and independent qpdf, pypdf,
pdfminer.six, MuPDF, fontTools/OTS and PDFium/MuPDF checks (`report-streaming.pdf` is byte-identical to
`report-layout.pdf`, and `report-composition-streaming.pdf` to `report-composition.pdf`).

## What it does not do

There is no HTML or CSS import, no inline runs of mixed style inside one paragraph, no hyphenation, no
columns, no text wrapped around images, no footnotes, no table borders or spans, and no shaped or
bidirectional text. Paragraphs and tables are a flow of text; figures and callouts are whole composition
blocks, not inline objects around which paragraphs wrap. Use `PdfDocumentBuilder` for arbitrary
fixed-position drawing, or a reporting library when a general layout engine is required. Both backends
exist: `Render(PdfDocumentBuilder)` holds the report in the builder until `ToArray` or `SaveAsync` returns,
while `RenderAsync`/`RenderToWriterAsync` emit bounded-memory pages through `PdfStreamingDocumentWriter`
(Chapter 12). Custom bands, template painters and `{pages}` depend on the total page count and use two-pass
streaming; single-pass refuses them rather than passing an unknown total. Templates can change margins
between pages, but a single paragraph or table that crosses onto a differently sized template keeps the
wrap width it started with; table cells stay text-only until the table-styling workstream.

The regression suites are `PdfReportLayoutTests`, `PdfReportStreamingTests`,
`PdfReportPageSurfaceTests`, `PdfReportStyleTests` and `PdfReportCompositionTests` in
`tests/SharpCorePDF.Tests`; `docs/measurements.md` sections 8, 16 and 17 record the builder and streaming
1,000-page statement benchmarks, and the validation corpus includes `report-layout.pdf`,
`report-streaming.pdf`, `report-composition.pdf` and `report-composition-streaming.pdf`, whose text is read
back by pypdf, pdfminer.six and MuPDF in `validate-text.py`.
