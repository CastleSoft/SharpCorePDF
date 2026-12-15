# Requirements checklist: JBIG2 (`JBIG2Decode`) Image Decoding

## Functional coverage

- [x] A page coded as one MMR (G4) generic region covering it decodes to `Gray8` (FR-001).
- [x] The bitmap reproduces `jbig2dec`'s decode of the same bytes bit for bit (FR-002).
- [x] The segment walk finds the page information and the generic region, and skips a global header it does not
  need (FR-003).
- [x] A page this build cannot reconstruct is a variant with its stored bytes, never half-decoded (FR-004).
- [x] A malformed or truncated stream is damage, with no pixels and no throw (FR-005).
- [x] A decoded page above the inline budget is measured and not held (FR-006).
- [x] The work is bounded by `MaxDecodedStreamBytes` (FR-007).
- [x] No package, native library or target framework is added (FR-008).
- [x] The public API snapshot is untouched (FR-009).

## Success criteria

- [x] SC-001 — 100% of samples equal `jbig2dec`'s decode on the committed fixture.
- [x] SC-002 — variant and damage each produce their named warning and never throw.
- [x] SC-003 — the budget cases measure rather than hold.
- [x] SC-004 — zero warnings on both legs; the full suite passes on both.
- [x] SC-005 — a scoped Stryker run is recorded with its survivors read.
- [x] SC-006 — row 14 and the manual state the claim and the `jbig2dec` command.

## Open (Phase B)

- [x] The arithmetic (MQ) generic region for templates 0–3 — delivered and held to `jbig2dec`.
- [x] Typical prediction (TPGD) for templates 0–3 — delivered and held to `jbig2dec`.
- [x] Symbol dictionaries, text regions, refinement, composition and `JBIG2Globals` — delivered and held to
  `jbig2dec`: `PdfJbig2FilterTests` decodes the symbol/text page, the globals stream, the refinement region and
  the composed page against the committed bitmaps, and `PdfContentReaderTests.Jbig2` takes the globals page
  through the read model; `docs/validation.md` check 14.
