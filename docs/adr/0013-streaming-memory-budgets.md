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
  The plain 1,000-page statement keeps its existing 2 MiB bound. Later tasks in epic #71 add budgets
  for rich flow, styled visual tables, in-memory report layout and CI ratchet scenarios.
- **Budgets are allocation-first.** Wall time is recorded as evidence but is not a brittle gate on
  shared runners; deterministic bytes, independent validation and quotas remain part of the evidence
  so allocation gains cannot come from doing less work.

## Consequences

Links and bookmarks no longer construct per-entry PDF object graphs, so streaming navigation with
1,000 pages/links stays around 0.5–0.8 MB total allocation instead of 3.2–3.4 MB and adds about
0.26–0.27 MB over the baseline statement instead of about 2.83 MB. The retained state necessarily
still scales with the number of links/bookmarks and URL/title string lengths; `MaxLinks`,
`MaxOutlines`, `MaxOutlineDepth` and `MaxXmpBytes` remain the hard caps. Raising the ceilings is a
reviewed change that must update `docs/measurements.md`, this record and the regression tests together.
