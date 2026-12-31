# 28. Paginated Report Layout

`PdfDocumentBuilder` places everything at a coordinate. When a statement, invoice or tabular report has to
flow across pages, the optional report layer in `SharpCorePDF.Infrastructure.Authoring.Reports` adds
paragraphs and simple tables in reading order, breaks pages, repeats a table header and draws a header
and footer band with page numbers. It emits its pages through `PdfDocumentBuilder`, so fixed-position
content, metadata, XMP, outlines and imported pages still live on the builder.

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

`PdfReportLayoutOptions` carries the page size, outer margins, optional header and footer bands, and an
optional `MaxPages` limit. The header band occupies its own height starting at the top margin; the content
area starts below it. The footer band occupies its height immediately above the bottom margin; the content
area ends above it. The content width is the page width less the left and right margins.

`PdfReportBand.Text` draws one line on every page. Its height is the style's leading, or the font's line
height when the leading is zero. The two placeholders `{page}` and `{pages}` are replaced with the
one-based page number and the final page count. The text is aligned `Left`, `Center` or `Right` within the
content width; a text that needs more than one line, or a line wider than the content width, is refused
rather than clipped.

`PdfReportBand.Custom(height, draw)` calls a delegate with the page canvas and a `PdfReportBandContext`
carrying the band's `Left`, `Top`, `Width`, `Height`, `PageNumber` and `PageCount` in the canvas's
top-left coordinates. Use it for a rule, a logo or a custom footer; the delegate is responsible for
staying inside the band it was given. `PdfReportBand.CustomSurface(height, draw)` is the backend-neutral
form: its delegate receives a `PdfReportPageSurface` instead of a builder canvas, so the same callback
paints through the in-memory builder and through streaming rendering (Chapter 28's streaming section
and Chapter 12). A legacy canvas callback is replayed onto the shared surface when a report uses another
backend, keeping existing code working.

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
and page-composition features build on; the 1.13.0 text-only layout itself does not yet paint them, so
existing reports keep their exact bytes. The theme refuses duplicate token names, missing base tokens and
inheritance cycles when it is constructed, and it has no mutable global state.

## Limits and refusals

`MaxPages` is checked as the report is planned. Planning finishes before the builder receives any page, so
a report that needs more than `MaxPages` pages throws `InvalidOperationException` and leaves the builder
unchanged. `MaxPages` must be positive when it is set; `null` means no limit.

The layout refuses, by throwing, a page size, margin or band combination that leaves no positive content
area; a paragraph line taller than the content area; a table column too narrow for its padding; a table
header taller than the content area; a row taller than the table body area under `KeepTogether`; a padded
row line that cannot fit at all under `AllowSplit`; and band text wider than the content area. `null`
arguments and undefined enum values are refused at the call that supplies them.

## What it does not do

There is no HTML or CSS import, no inline runs of mixed style inside one paragraph, no hyphenation, no
columns, no text wrapped around images, no footnotes, no images inside the flowing content, no table
borders or spans, and no shaped or bidirectional text. Paragraphs and tables are a flow of text; use
`PdfDocumentBuilder` for fixed-position drawings and images, or a reporting library when a general layout
engine is required. The layout emits pages through `PdfDocumentBuilder` and does not target the
forward-only `PdfStreamingDocumentWriter` (Chapter 12), so the whole report is still held in memory by
the builder before `ToArray` or `SaveAsync` returns.

The regression suite is `PdfReportLayoutTests` in `tests/SharpCorePDF.Tests`; `docs/measurements.md`
records the 1,000-page statement benchmark, and the validation corpus includes a three-page table report
whose text is read back by pypdf, pdfminer.six and MuPDF in `validate-text.py`.
