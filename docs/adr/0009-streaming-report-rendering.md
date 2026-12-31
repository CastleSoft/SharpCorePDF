# 0009. Bounded-memory streaming report rendering with deterministic two-pass page numbers

- **Status:** Accepted
- **Recorded:** 2026-12-31

## Context

ADR-0007 added `PdfReportLayout` as a narrow flow layer over `PdfDocumentBuilder`. It plans all pages
before painting, which makes `{pages}`, page limits and row-break policies deterministic, but it also holds
every page's drawing operations and the built document in memory: the 1,000-page statement allocated
117,241 KB through the builder. `PdfStreamingDocumentWriter` (1.13.0) writes fixed-position pages in bounded
memory, and the shared `PdfReportPageSurface`/planner split from issue #61 makes the same report model
paintable through either backend.

The streaming report engine has to keep the total-dependent features deterministic while emitting pages
forward-only. A page cannot be revisited after `CompletePageAsync`, so `{pages}`, custom band page counts
and page limits need the final page count before the destination is touched.

## Decision

Add an additive streaming entry point on `PdfReportLayout`, leaving `Render(PdfDocumentBuilder)` and all
1.13.0 output unchanged:

- `RenderAsync(Stream destination, PdfReportStreamingOptions? options = null, CancellationToken cancellationToken = default)`
  creates a `PdfStreamingDocumentWriter` over the caller-owned stream, renders the report and completes the
  document. `RenderToWriterAsync(PdfStreamingDocumentWriter writer, PdfReportStreamingOptions? options = null,
  CancellationToken cancellationToken = default)` renders the report pages into an existing writer and leaves
  `CompleteAsync` to the caller, mirroring how `Render(builder)` appends pages without building the builder.
- `PdfReportStreamingOptions` carries `WriterOptions` (`PdfStreamingWriterOptions` with `Authoring`,
  `ContentCompression`, `LeaveOpen`, `BufferSize`, `MaxPages` and `MaxPageContentBytes`), optional `Metadata`,
  `Mode` (`Auto`, `TwoPass`, `SinglePass`), `MaxPlanBytes`, `MaxWork`, `MaxResources` and a wall-clock
  `Deadline`.
- `Auto` uses two-pass counting and emission when the report depends on its total page count (`{pages}` in a
  text band or any custom band callback) and single-pass emission otherwise. `TwoPass` always counts first;
  `SinglePass` emits as pages complete and refuses a total-dependent report before any byte is written.
  Custom bands are treated as total-dependent because their `PdfReportBandContext` carries `PageCount`.
- Count pass: the deterministic planner runs against a counting target that retains only page and line
  counters. It never paints, invokes band callbacks or writes to the destination; `MaxPages`, `MaxWork` and
  `MaxPlanBytes` fail here before the destination is touched. The counting pass and the emission pass use the
  same planner and compare page counts; a mismatch fails with an explicit replayability error.
- Emission pass: the planner runs again against a streaming target that begins a writer page, paints the
  header band, paints each placed line as the planner produces it, paints the footer band and calls
  `CompletePageAsync` before the next page starts. The paragraph walker reuses one character buffer and word
  slice list, and plain single-run lines are painted through a span fast path that writes the same operators
  as `PdfTextLine` drawing. Tables still wrap one row at a time, so the retained state is the current row and
  header rather than the whole table or report.
- Replayability: `PdfReportLayout` materialises paragraphs as strings and table rows at `AddParagraph`/
  `AddTable`; the planner only reads that immutable list and table rows, so both passes see the same inputs.
  Band callbacks paint only in the emission pass, once per page. One-shot external enumerables are not part
  of the current model; future element types that consume one must either require single-pass or materialise
  explicitly.
- Resources: fonts and images are registered through the writer's shared `AuthoringResources`, so a face or
  image used on every page is one document resource and one object. An internal writer resource limit enforces
  `MaxResources` without changing the public writer API. `MaxPageContentBytes` is the writer's existing page
  content limit; `MaxPlanBytes` bounds concurrent planner state (paragraph line buffer and table row/header
  estimates); `MaxWork` bounds placed lines per planning pass.
- Cancellation and deadline: the planner checks the caller token and optional `Deadline` while counting and
  per placed line, and the writer observes a linked token so a slow destination can be interrupted. Caller
  cancellation throws `OperationCanceledException`; an elapsed deadline throws `TimeoutException`. Quota
  failures throw `InvalidOperationException` with the quota name, matching the writer's existing limits.
- Failure contract: the counting pass leaves the destination untouched; after emission starts the output is
  not a valid PDF until completion (`RenderAsync` completes, `RenderToWriterAsync` leaves completion to the
  caller), and partial bytes after a failure, cancellation or an interrupted write must be discarded. The
  stream overload always disposes the writer (respecting `LeaveOpen`), and the engine never falls back to
  `PdfDocumentBuilder`.
- Determinism and parity: the streaming path paints the same planner operations through the same text writer
  as the builder. For the existing text report profile the streamed bytes are identical to
  `PdfDocumentBuilder` output (uncompressed and Flate), and repeated streams with fixed `CreationDate` and
  `DocumentId` are byte-identical. No object-order difference exists for this profile; future streaming
  features that introduce forward-only links/outlines/XMP may order objects differently and must document it
  when added.

## Consequences

- Callers can stream the existing report model with the same paragraphs, tables, bands, page limits and
  break policies they use with `Render(builder)`.
- The 1,000-page statement drops from 117,241 KB (builder) to 775 KB handler allocation with Flate in the
  reproducible measure harness (544 KB uncompressed in the test); the 2,000-page control allocates 1,439 KB
  (983 KB uncompressed), staying bounded with page count and not with content height. The allocation is
  dominated by the writer's per-page bookkeeping, not by retained page canvases or drawing operations.
- `PdfStreamingDocumentWriter` gains internal resource accounting only; its public surface and existing
  output are unchanged. The public additions are limited to `PdfReportStreamingMode`,
  `PdfReportStreamingOptions` and the two `PdfReportLayout` render methods, recorded in
  `PublicAPI.Unshipped.txt`.
- The wording in ADR-0007 that streaming integration was left to a later issue is now implemented here;
  ADR-0007 remains the record of the flow model itself.
