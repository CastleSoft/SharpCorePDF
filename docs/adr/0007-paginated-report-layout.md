# 0007. A narrow paginated report layout beside the fixed-position builder

- **Status:** Accepted
- **Recorded:** 2026-12-31

## Context

`PdfDocumentBuilder` is fixed-position by design: the caller adds a page and places every line at a
coordinate. `PdfTextLayouter.Layout` wraps and aligns a string inside a given width, but it does not break
a block at a page boundary, repeat a table header, or number pages. Building a multi-page statement,
invoice or tabular report therefore meant placing every line and page offset by hand: the 1,000-page
statement referenced by issue #58 took 42,000 manually placed text operations.

The library still refuses to become a general layout engine: rendering HTML/CSS, columns, hyphenation,
floats, shaped scripts and bidirectional text stay outside the product boundary. The missing capability is
a bounded flow layer for the report shapes the library already writes with standard and embedded fonts.

## Decision

Add an optional, additive paginated report profile in the existing Infrastructure assembly, in the
namespace `SharpCorePDF.Infrastructure.Authoring.Reports`, rather than a new package or a change to
`PdfDocumentBuilder`:

- `PdfReportLayout` holds an ordered list of paragraphs and simple tables, lays them out into pages, and
  emits those pages through `PdfDocumentBuilder.AddPage`.
- `PdfReportLayoutOptions` states the page size, outer margins, optional header and footer bands, and an
  optional maximum page count. The bands occupy their stated heights inside the top and bottom margins;
  the content area is what remains.
- `PdfReportBand.Text` draws one line on every page and substitutes `{page}` and `{pages}` from the final
  page count. `PdfReportBand.Custom` hands the caller the band geometry and page numbers for anything the
  one-line profile does not cover.
- Paragraphs wrap greedily in the content width, keep explicit line breaks and blank lines, and follow a
  documented `PdfReportParagraphBreakPolicy`: `Allow`, `AvoidWidowsAndOrphans` (the default) or
  `KeepTogether` (with a greedy split when a paragraph is taller than a page).
- `PdfReportTable` is a fixed-column table of wrapped text cells with weighted column widths, per-column
  alignment, padded cells, an optional repeated header row and a documented `PdfReportRowBreakPolicy`:
  `KeepTogether` (the default) moves a row that does not fit to the next page and refuses a row taller
  than the page's table body area; `AllowSplit` moves a fitting row whole but splits a row taller than
  the page's table body area between its wrapped lines, with the header repeated on continuation pages.
- `PdfReportLayoutOptions.MaxPages` is checked while planning, before the builder receives a page, so a
  run-away report fails without leaving a partial document in the caller's builder.
- The profile draws text only: no borders, backgrounds, spans, nested tables, images in the flow,
  footnotes, hyphenation or HTML/CSS. Callers that need those use a reporting library, or combine fixed
  position drawing with `PdfDocumentBuilder`.

Planning finishes before emission, because `{pages}` and a maximum page count both need the whole
document's page count. Streaming-writer integration is deliberately left to the related streaming-writer
issue: the layout can emit through a streaming target later without changing its public surface.

## Consequences

- Callers get a small, documented flow API without a new package, solution project, dependency or target
  framework leg; the public surface is added to `SharpCorePDF.Infrastructure`'s `PublicAPI.Unshipped.txt`.
- `PdfDocumentBuilder` stays a fixed-position builder and all existing authoring behaviour is unchanged.
  A report is a normal set of drawn pages and can be combined with fixed-position pages, metadata, XMP,
  outlines and imported pages on the same builder.
- The policies are explicit rather than implied. A row that is too tall for `KeepTogether` fails with a
  message that names `AllowSplit`; a paragraph taller than a page still flows, because refusing it would
  make long text unusable, and its fallback is recorded in the manual.
- The flow profile is intentionally narrower than issue #58's external reference. Extending it with
  borders, cell backgrounds, columns or a streaming sink is additive work with its own tests, not a
  reason to turn this layer into an HTML layout engine.

## Amendment (2026-12-31)

ADR-0009 adds the bounded-memory streaming backend and the shared plan/page-surface split that ADR-0007
left to later issues. `PdfReportLayout.Render(PdfDocumentBuilder)` and all 1.13.0 report output remain
unchanged and byte-identical; `RenderAsync`/`RenderToWriterAsync` use the same deterministic planner and
paint through `PdfStreamingDocumentWriter` with two-pass counting when the report depends on its total page
count. See ADR-0009 for the replayability, quota, failure and determinism contracts.

## Amendment (2026-12-31)

ADR-0011 adds the visual table model (`PdfReportTable.FromRows`, rich text/image/custom cells, spans,
per-edge borders with collapse/separate semantics, fills/rounded corners/opacity, per-side padding,
alignment, fixed/auto/weighted column sizing, multiple repeating header and footer rows) on top of the
style primitives from issue #60 and the shared surface from issue #61. The original 1.13.0 constructor and
options without visual settings still take the unchanged text-only planning path, so `Render` output stays
byte-identical when no new table feature is used; see ADR-0011 for the visual model, sizing algorithm,
rowspan/atomic split policy and streaming memory evidence.

## Amendment (2026-12-31, issue #64)

ADR-0012 adds page templates (first, odd, even and default), per-template margins and bands, shared-surface
background and watermark painters, report-local sections with page-number formats/restarts/suppression,
a closing/summary block and heading, rule, spacer, text, figure and callout composition blocks with break
and keep constraints. The existing `Header`, `Footer`, `Margins`, paragraph, table and band behavior stays
unchanged and is byte-identical when the new features are not used; see ADR-0012 for the selection,
numbering, painting-order and streaming contracts.
