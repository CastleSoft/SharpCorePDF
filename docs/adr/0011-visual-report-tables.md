# 0011. Visual report tables beside the text-only 1.13.0 profile

- **Status:** Accepted
- **Recorded:** 2026-12-31

## Context

ADR-0007 added `PdfReportTable` as a fixed-column text grid with weighted widths, uniform padding, one
repeating header row and line-based row splitting. ADR-0007 intentionally drew text only. ADR-0009 added
the bounded-memory streaming backend and the shared `PdfReportPageSurface`, and issue #60 added immutable
style primitives (fills, per-edge borders, thickness, corner radii, extended text style, image fit and
themes). Issue #63 extends the table model and planner with those primitives without changing the 1.13.0
public surface or the bytes of existing reports.

The visual layer must keep the narrow profile contract: one declarative report model, deterministic
pagination, identical output in the builder and streaming backends, bounded retained state, and explicit
refusals instead of silent clipping or accidental HTML/CSS layout.

## Decision

Add an additive visual table model in `SharpCorePDF.Infrastructure.Authoring.Reports`:

- `PdfReportTable.FromRows(columns, rows)` creates a table of `PdfReportTableRow` values (`Header`, `Body`
  or `Footer`, ordered header then body then footer) with `PdfReportTableCell` values. A cell holds a
  closed content union — `PdfReportTextContent`, `PdfReportImageContent` or `PdfReportCustomContent` — plus
  `ColumnSpan`/`RowSpan`, optional style and alignment overrides and optional `AltText` metadata.
- `PdfReportTableColumn` gains validated init properties `WidthMode` (`Weighted`, `Fixed`, `Auto`),
  `FixedWidth`, `MinWidth`, `MaxWidth`, `VerticalAlignment` and `Style`. `PdfReportTableOptions` gains
  `TableStyle`, `FooterStyle`, `BorderCollapse` (`Collapse` or `Separate`), `BorderSpacing`, `RepeatFooter`
  and `MinRowHeight`. The 1.13.0 constructors and properties are unchanged; the snapshot additions are in
  `PublicAPI.Unshipped.txt`.
- The existing two-argument `PdfReportTable(columns, rows)` still uses the original text-only planner
  whenever no visual option is set, so its output remains byte-identical. Setting any visual option or
  creating a rich table converts the table to the visual planner.
- Style resolution starts from the row kind's base text style, the column alignment and the uniform
  `CellPadding`, then applies `TableStyle`, column, row and cell overrides. Null inherits; explicit `None`
  clears a fill or border. A single resolver cache shares identical resolved styles across cells.
- A table grid validates at `FromRows` construction: every row covers its columns, spans stay inside the
  table and inside their header/body/footer group, and rectangles never overlap. Cells are placed
  sequentially into free slots, skipping slots occupied by an earlier rowspan.
- Column widths resolve deterministically: fixed widths validate constraints, auto columns measure content
  (text as one line, image natural width limited by max dimensions, custom preferred width) and clamp to
  min/max then shrink toward minimums when fixed+auto exceed the content width, and weighted columns
  water-fill the remaining width against min/max (all capped weighted columns may leave space unused at
  the right edge). Every cell, including spanning cells, must retain positive inner width after padding.
- Row heights are the tallest cell content plus vertical padding, at least the row/table minimum. Text-only
  rows use a uniform max-line height/padding formula so split chunks agree. A connected block formed by
  rowspans is kept together and is atomic; image/custom rows are also atomic. Under `AllowSplit`, only
  text-only, non-rowspan rows split by wrapped lines. An oversized atomic row or rowspan block is refused
  with `InvalidOperationException` naming the reason.
- Painting is ordered fills, content, then borders. Collapse resolves each collinear atomic edge segment
  deterministically using `PdfReportBorderSide.Collapse` (painted beats none, wider wins, solid beats
  dashed beats dotted, earlier cell wins ties) and merges contiguous equal winners; separate paints every
  cell's own border in an inset box, with a uniform border + non-zero radii stroked as a rounded path.
  Rounded fills/clips use cubic Bézier rounded rectangles. Image and custom cell drawing is clipped to the
  padded content box and rounded cell outline. Text supports per-line horizontal alignment, block vertical
  alignment, underline and strike-through.
- All headers repeat at the top of continuation pages when `RepeatHeader` is true; footer rows draw once
  at the end and, when `RepeatFooter` is true, are reserved and painted at the bottom of each table page.
- The planner emits backend-neutral visual operations through the shared page target: the builder collects
  them for `PaintPage`, the streaming target applies them immediately to `PdfStreamingPageSurface`, and the
  counting target ignores them. Work accounting for visual tables counts row placements and split chunks so
  counting and emission agree; `MaxWork` and `MaxPages` fail in the counting pass before the destination is
  touched. `MaxPlanBytes` additionally reserves one double per row when rowspans require precomputed row
  heights. Only header/footer layouts, the current row layout, a rowspan height array when needed and the
  current page chunk are retained; page chunks are discarded at each break. Images are `PdfImage` values
  embedded once by key; fonts reuse the writer/page resource cache.

## Consequences

- Existing text-only report output remains byte-identical; the existing 1.13.0 builder hash regression test
  and all legacy report/streaming tests continue to pass.
- Every visual feature works in both backends and builder/streaming bytes match for fixed identity, both
  uncompressed and Flate compressed. Repeated streams are byte-identical.
- The profile stays narrow: no nested tables, no HTML/CSS, no tagged-PDF structure (alt text is retained),
  no images outside table cells and no arbitrary floats. Invalid geometry and impossible widths fail with
  explicit diagnostics rather than clipping.
- The 100-page styled table measurement (`docs/measurements.md` §17) allocates 45,953 KB transiently in the
  handler (~450 KB per page of row layouts/paint operations) and leaves 2.52 MB live after GC; the 200-page
  control allocates 91,168 KB and leaves 4.73 MB live. The test asserts a 64 MiB handler-allocation ceiling
  for the 100-page shape and the harness records live retained memory; allocation scales with processed rows
  (transient) while retained planning state stays bounded per page plus the caller's row model.
- Golden evidence: the validation corpus writes `report-visual-table.pdf` and
  `report-visual-table-streaming.pdf` (byte-identical), checked by qpdf/pikepdf, pypdf, pdfminer.six and
  MuPDF text extraction and by `docs/tools/validate-report-tables.py`, which renders with PDFium and MuPDF
  and checks renderer agreement and sampled RGB fills, image, border and span rectangles.
