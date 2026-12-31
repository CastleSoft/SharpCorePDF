# 0010. Rich flowable report content: inline runs, lists, columns, blocks, links, footnotes and TOC

- **Status:** Accepted
- **Recorded:** 2026-12-31

## Context

ADR-0007 added a deliberately narrow `PdfReportLayout` flow profile — single-style paragraphs and
fixed-column text tables with repeating headers, bands and page numbers — over `PdfDocumentBuilder`.
Issue #60 added visual style primitives (fills, borders, text style, image fit, themes), #61 separated a
backend-neutral `PdfReportPageSurface` and pure planner, #62 added bounded-memory streaming rendering
with deterministic two-pass page numbers (ADR-0009), and #65 added forward-only link annotations,
outlines and XMP to `PdfStreamingDocumentWriter`.

Epic #59 (issue #66) asks the report layer to reach the level of a rich structured report — styled
inline runs, nested lists, explicit multi-column sections, callout/quote boxes, captioned figures,
summary panels, horizontal rules, footnotes, anchors/cross-references, external links, heading outline
entries and a table of contents whose page numbers resolve — while keeping the library's explicit narrow
boundary (no HTML/CSS, no general shaping engine) and streaming from day one. All existing 1.13.0 public
APIs and output must remain unchanged when the new constructs are unused.

The hard design problem is page numbers for forward-only streaming: a table of contents on page 1 needs
the pages of headings that stream much later, and an internal link needs its target page before either
page has been assigned a final object number. The report planner also previously painted straight to
either a builder canvas or a streaming page; rich blocks need a third kind of paint operation (link
annotations and outline entries) that the shared page surface did not yet carry.

## Decision

Add an additive rich flow model, planner, painter and navigation path in
`SharpCorePDF.Infrastructure.Authoring.Reports` and the shared surface/writer adapters.

### Model and API (additive only)

- `PdfReportInline` with `PdfReportInlineKind` (`Text`, `LineBreak`, `Image`, `Footnote`) and
  `PdfReportTextScript` (`Normal`, `Superscript`, `Subscript`), created through `Text`, `Image`,
  `Footnote`, `UrlLink`, `AnchorLink` and `LineBreak`. A run carries `PdfReportTextStyle` (face, size,
  colour, background, underline, strike-through). A text or image item may link to an absolute URL or
  to a report anchor, never both.
- `PdfReportListItem`, `PdfReportListOptions`, `PdfReportListKind` (`Bullet`, `Numeric`, `LowerAlpha`,
  `UpperAlpha`, `LowerRoman`, `UpperRoman`), `PdfReportBlockStyle` (`Default`, `Callout`, `Quote`,
  `Summary` presets), `PdfReportFigureOptions`, `PdfReportRuleOptions`, `PdfReportSummaryField`,
  `PdfReportTocEntry`, `PdfReportTableOfContentsOptions` and `PdfReportColumnFill` (`Sequential`,
  `Balanced`).
- `PdfReportColumns(columnCount, gap, fill, spaceAfter)` composes the same flow elements inside a
  multi-column section.
- `PdfReportLayout` gains `AddRichParagraph`, `AddHeading`/`AddRichHeading`, `AddAnchor`, `AddList`,
  `AddColumns`, `AddCallout`/`AddRichCallout`, `AddBlockQuote`/`AddRichBlockQuote`, `AddFigure`,
  `AddSummaryPanel`, `AddHorizontalRule` and `AddTableOfContents` (style or options).
- `PdfReportLayoutOptions` gains six quotas: `MaxNestingDepth` (16), `MaxListItems` (100,000),
  `MaxFootnotes` (1,000), `MaxFootnotesPerPage` (50), `MaxTocEntries` (10,000) and `MaxColumns` (16).
- Every new symbol is listed in `src/SharpCorePDF.Infrastructure/PublicAPI.Unshipped.txt`; no shipped
  API snapshot is edited and no existing method signature or default changes.

### Shared paint and navigation model

The planner emits backend-neutral `PdfReportPageOperation` values (`PdfReportStyledTextOperation`,
`PdfReportRectangleOperation`, `PdfReportLineOperation`, `PdfReportImageOperation`,
`PdfReportAnnotationOperation`) for rich blocks; `PdfReportPlannedPage` carries them alongside the
existing legacy text operations. `PdfReportPageSurface` already accepted annotation paints, so both
adapters now implement them:

- Builder: `PdfPageCanvas` records report link annotations; `PdfAuthoringWriter` writes their `/Annots`
  arrays and Link dictionaries (URI action or GoTo destination) when the document is written, resolving
  report page numbers against the pages the report appended. `PdfDocumentBuilder` appends heading
  outline entries to its outline tree.
- Streaming: `PdfReportStreamingTarget` forwards annotations to `PdfStreamingPage.AddLink` (rectangle
  converted from PDF page space to the writer's top-left space) and outline entries to
  `PdfStreamingDocumentWriter.AddBookmark`, which resolve annotations and the outline at completion
  using the writer's existing bounded link/outline state. Annotations other than links are refused
  through the shared surface adapter; both adapters accept link annotations.

### Layout rules

- **Inline wrapping and measurement** is greedy across run boundaries using each run's face and size;
  spaces between runs are drawn in the following run's style; `\n` and `LineBreak` force breaks; empty
  runs are accepted; oversized words split by Unicode scalar value and a single glyph wider than the
  line is refused; inline images are atomic boxes. Superscript/subscript scale to 0.65 and rise 0.33 em
  or fall 0.15 em. Underline, strike-through and background rectangles follow the effective run style.
  Rich paragraphs and headings reuse `PdfReportParagraphOptions` break policies (`Allow`,
  `AvoidWidowsAndOrphans`, `KeepTogether`), and headings honour keep-with-next by measuring the next
  element's minimum first chunk through the same planner.
- **Lists** use hanging indents (`IndentPerLevel`, `MarkerGap`), markers reset per list and depth, rich
  item text plus optional nested children with inherited or overridden options, loose spacing, and the
  item paragraph break policy. Indents that leave no positive text width or missing marker styles are
  refused.
- **Columns** are explicit 2+ column sections (no floats, no wrapping around objects). `Sequential`
  fills each column to the content bottom and then the next column/page. `Balanced` measures the
  section once at one column width through a fresh measurement-only planner and computes per-column
  targets for the section's pages, with deterministic fallback to the full column height when content
  cannot fit its target. The section starts on a fresh page when less than 25% of the content height
  remains, and following outer flow continues below the tallest used column on the section's last page.
  Nested sections and footnotes inside columns are refused at scan time.
- **Boxes, quotes, figures, summary panels and rules** draw through rectangles, lines, images and rich
  lines. A box or panel that fits a page moves whole rather than splitting; taller ones split between
  lines/rows while repeating their frame and padding. Figures honour `PdfReportImageStyle` fit and
  alignment within content and column widths, keep the image with the first caption line when
  `KeepTogether` is set, carry alt text and an optional anchor, and refuse images that cannot fit.
  Rules move to the next page when they do not fit remaining space and are refused on a fresh page if
  taller than the content height plus spacing.
- **Footnotes** are limited to top-level flow (rich paragraphs, headings, top-level list items); they
  are refused inside boxes and columns. Each page numbers its footnotes from 1 in line order, reserves
  the body height (and one separator line the first time) from the bottom of the page before placing
  the referring line, draws the separator (0.5pt grey, at most 180pt or 35% of content width, 4pt
  before and 2pt after) and draws `"{n}. "` plus the wrapped body in the footnote style. `MaxFootnotes`
  and `MaxFootnotesPerPage` are checked during scan/reservation with explicit errors; a line plus its
  footnote that cannot fit an otherwise empty page is refused with its height.
- **Anchors, cross-references and outline**: explicit `AddAnchor`, heading anchors (explicit or
  generated `heading-N`) and figure anchors define destinations at their top-left page corner.
  Duplicate anchors (`ArgumentException`), references to unknown anchors (`InvalidOperationException`)
  and missing TOC titles for non-heading anchors are refused by the pre-plan scan before any destination
  is touched. Headings add outline entries at normalized levels (at most one deeper than the previous
  heading) with open state, through the builder outline or streaming `AddBookmark`.
- **Table of contents**: automatic entries are headings with `IncludeInTableOfContents` and
  `Level <= MaxLevel` (default 3); explicit entries name anchor, optional title and one-based level.
  Titles wrap in the width left by indentation and a page-number column; page numbers are right-aligned
  on the last line with dot leaders and the entry carries a link annotation to its anchor. Entries
  never split across pages.

### Two-pass, single-pass and quotas

`PdfReportFlowAnalysis.Scan` runs before planning, validates quotas and anchors, and reports whether
anchor resolution is needed (`HasTableOfContents` or any referenced anchor). Builder `Render` runs a
counting planner first whenever anchors must resolve. Streaming `Auto` uses two-pass when either the
bands depend on `{pages}`/custom callbacks or anchors need resolution; `TwoPass` always counts first.
The counting pass collects report-page anchors and destinations; the emission pass receives them through
the planner. Streaming `SinglePass` refuses a table of contents or internal anchor link immediately with
`InvalidOperationException` before touching the destination, alongside its existing refusal of
`{pages}`/custom bands. Quotas are checked in the scan/counting pass, so failures leave the builder or
destination untouched. Nothing retains a page canvas or placed page operations after a page is emitted;
the only retained navigation state is the streaming writer's bounded links/outline.

## Consequences

- Existing 1.13.0 reports that use none of the new `Add*` calls produce byte-identical output on both
  backends; the regression suites and hash tests cover uncompressed and Flate legacy paths. New
  annotations and outline entries are only written when the new elements are used.
- The feature set reaches rich structured reports without adding an HTML/CSS or shaping engine: text runs
  draw in logical order with the font's own glyphs; there is no hyphenation, bidirectional reordering or
  complex-script shaping, no nested columns, no footnotes in boxes/columns, no arbitrary floats, and no
  footnote PDF annotations. These boundaries are documented in Chapter 28.
- Memory on streaming: the 1,000-page mixed rich-flow report (inline runs, nested list, callout, image,
  heading/bookmark, footnote and two-pass `Page n of pages` per page) allocates about 102 MB in the
  handler — roughly 100 KB per page of short-lived rich layout objects, collected page by page — and is
  5.11 MB live after GC including the prebuilt model and retained outline records; the 2,000-page control
  with the footnote quota raised allocates 204 MB (see `docs/measurements.md` section 18). Allocation
  scales with page count and is bounded in retained state by page/outline/layout quotas, not by content
  height or placed pages. The same test shape guards a 170 KB/page allocation bound in the test suite.
- Output object order for link annotations and bookmarks differs between the builder and streaming
  writers because the forward-only writer emits annotations and outline objects at completion; rendered
  pages, extracted text, links, destinations and outline are equivalent, and the rich corpus validates
  both documents independently.
- Independent validation adds `report-flow-builder.pdf` and `report-flow-streaming.pdf` to the corpus
  and `validate-flow-report.py` to `validation.yml`: qpdf/pikepdf, pypdf strict, pdfminer.six, MuPDF and
  PDFium read the tokens, outline, links and TOC page numbers, and MuPDF/PDFium renders agree across
  backends and engines; fontTools/OTS check the embedded subset. The corpus mixes standard Helvetica
  with the embedded face, so it makes no PDF/A claim.
- The public surface grows by the new report types/methods plus `PdfReportLayoutOptions` quotas; all are
  in `PublicAPI.Unshipped.txt`. ADR-0009's streaming design is extended, not replaced: the counting
  target, planner replay and writer completion contracts stay as decided there.
