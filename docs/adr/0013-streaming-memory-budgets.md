# 0013 — Bounded streaming memory: compact navigation state and regression budgets

## Status

Accepted (2027-01-01). Extends [ADR-0009](0009-streaming-report-rendering.md),
[ADR-0010](0010-rich-flowable-report-content.md),
[ADR-0011](0011-visual-report-tables.md) and
[ADR-0012](0012-report-page-templates-and-composition-blocks.md) with memory budgets and allocation
discipline for the forward-only streaming writer and report renderer.

## Decision

Streaming memory is treated as a feature contract, not a benchmark note:

- **Navigation state is compact and bounded.** `PdfStreamingDocumentWriter` keeps links, page link
  ranges and bookmarks in fixed-size chunked arrays of small structs instead of one object graph per
  entry. Each link stores its page-space rectangle, destination kind, page number, area coordinates
  and the caller's URL string reference; each bookmark stores its title reference, destination kind,
  page number/area coordinates and level/open flag. Completion serializes annotations, annotation
  arrays, outline entries, the outline root and XMP directly into reusable byte buffers, batches raw
  objects into bounded writes, and records object offsets in chunked tables. No intermediate
  `PdfDictionary`/`PdfArray`/`PdfReference` objects are allocated per link or bookmark.
- **The output stays byte-identical to 1.13/1.14 for fixed metadata.** The direct serializer mirrors
  `PdfSerializer` and `PdfOutlineWriter` byte for byte (including string escaping, UTF-16 titles and
  number formatting), so existing fixtures and builder/streaming parity are unchanged.
- **Hard budgets are enforced by allocation tests.** The 1,000-page navigation workload (1,000 URL
  links, one internal link, 11 bookmarks and one 341 B XMP packet) must stay at or below 1,536,000 B
  total handler allocation with at most 512 KiB of navigation state added over the plain statement.
  The plain 1,000-page statement keeps its existing 2 MiB bound. The controlled 1,000-page mixed rich-flow
  report (heading/bookmark, rich paragraph with inline image/link-styled runs and footnote, nested list,
  callout; two-pass `Page {page} of {pages}` footer; Flate) must stay at or below **10 MiB**
  (10,485,760 B) handler allocation, with the 2,000-page scaling control at or below **20 MiB**. The
  rich-flow planner reuses pooled line/word/fragment workspaces, a value-keyed style cache and box/footnote
  workspaces; streaming pages serialize canvas lines, rectangles, paths and clips directly the same
  bytes as the converted-path route, and image resource keys are cached/reused without per-page
  `IncrementalHash` allocation. The styled visual-table workload (5-column table with borders, fills,
  repeating header/footer, spans and one image per row) must stay at or below **100 KiB per page
  (102,400 bytes/page)** of handler allocation at 100, 1,000 and 2,000 pages, with builder/streaming byte
  parity and deterministic repeated output; the planner precomputes resolved cell text styles, uses
  allocation-free intrinsic text measurement, pools page-cell snapshots, reuses fill/stroke and border
  collapse buffers, keeps graphics state in struct snapshots and serializes cell rectangles, border lines,
  text spans and rectangular clips directly. Later tasks in epic #71 add budgets for in-memory report
  layout and CI ratchet scenarios.
- **Budgets are allocation-first.** Wall time is recorded as evidence but is not a brittle gate on
  shared runners; deterministic bytes, independent validation and quotas remain part of the evidence
  so allocation gains cannot come from doing less work.

## Consequences

Links and bookmarks no longer construct per-entry PDF object graphs, so streaming navigation with
1,000 pages/links stays around 0.5–0.8 MB total allocation instead of 3.2–3.4 MB and adds about
0.26–0.27 MB over the baseline statement instead of about 2.83 MB. The retained state necessarily
still scales with the number of links/bookmarks and URL/title string lengths; `MaxLinks`,
`MaxOutlines`, `MaxOutlineDepth` and `MaxXmpBytes` remain the hard caps. The mixed rich-flow report drops
from 102,468 KB to 9,571 KB allocated for 1,000 pages (and 204,580 KB to 19,004 KB for 2,000 pages) with
unchanged bytes and a linear per-page slope; retained state still scales with the caller's model and
writer outline/link state, but no page canvas or drawing operation is retained between pages. Styled
visual tables fall from 34,208 KB to 7,071 KB for 100 pages (and 328,238 KB to 67,957 KB for 1,000;
135,698 KB for 2,000) — about 66–83 KiB/page — with identical output hashes and builder/streaming parity;
the remaining transient cost is two independent grid builds for the two-pass contract plus bounded row
metrics, while live heap is the caller's row model and writer bookkeeping. Raising any ceiling is a
reviewed change that must update `docs/measurements.md`, this record and the regression tests together.
