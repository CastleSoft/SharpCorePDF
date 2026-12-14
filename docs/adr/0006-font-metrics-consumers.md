# ADR-006: Font metrics for non-PDF consumers stay in a consumer-side adapter

- **Status**: **Accepted** (2026-12-13)
- **Date**: 2026-12-13
- **Related**: [`specs/008-xlsx-font-metrics`](../../specs/008-xlsx-font-metrics/spec.md),
  [`ADR-001`](0001-pdf-platform-boundary.md),
  [`PdfTypeface`](../../src/SharpCorePDF.Infrastructure/PdfTypeface.cs)

## Context

A consumer uses SharpCorePDF 1.10.0 for PDF work and ClosedXML 0.105.1 for XLSX exports. ClosedXML declares
`SixLabors.Fonts [1.0.0,3.0.0)` unconditionally and uses it for `AdjustToContents()`. The consumer wants to
reuse SharpCorePDF's managed font metrics (caller-supplied TrueType bytes, `PdfTypeface.Measure`, `Metrics`)
for XLSX auto-fit and ultimately remove the second font stack, while preserving XLSX output.

ADR-001 keeps the shipped packages a dependency-free PDF creation, editing and reading library and forbids a
fifth low-level package. ClosedXML's `IXLGraphicEngine` is a spreadsheet-writing contract, not a PDF one; a
custom engine over SharpCorePDF can answer it, but ClosedXML 0.105.1 still brings SixLabors.Fonts into
restore, publish and SBOM output because the dependency is unconditional. An adapter alone therefore cannot
remove the package.

## Decision

1. **The integration is a consumer-side example, not a core capability.** The adapter proof lives in a
   non-packed project under `examples/` (`examples/SharpCorePDF.XlsxFontAdapter`). No shipped package depends
   on ClosedXML or SixLabors.Fonts, no fifth package is added, and the four-layer package shape is unchanged
   (ADR-001).
2. **The public API changes only for a demonstrated gap.** The proof starts on the 1.10.0 surface
   (`PdfTypeface.FromTrueType`, `Measure`, `Metrics`, `PdfTextMetrics`). An additive member is proposed only
   when the adapter proof shows a gap the existing API cannot close; it is snapshotted in
   `PublicAPI.Unshipped.txt`, tested and mutation-read like any other addition.
3. **The removal requirement is part of the workstream, not a footnote.** The adapter milestone (M1) reports
   that ClosedXML still brings Fonts. The removal path (M2) is one of two deliberate options:
   - **M2a — upstream ClosedXML**: an upstream change that makes its default font backend optional or exposes
     an extension point that lets a consumer supply the engine without the Fonts dependency; or
   - **M2b — OpenXML SDK**: a replacement of the consumer's bounded ClosedXML XLSX-writing surface with
     `DocumentFormat.OpenXml`, reusing SharpCorePDF for measurement.
   M2 is accepted only when restore, publish and SBOM output contain no `SixLabors.*`, with no `ExcludeAssets`
   and no suppressed dependency checks. M1 does not claim removal.
4. **Measurements are evidence, not assumptions.** The proof records exact matches and justified tolerances
   against ClosedXML's `DefaultGraphicEngine` at several DPIs and styles, covers a font whose `hhea` and
   `OS/2` vertical metrics differ, pins the text policy for combining marks and missing glyphs, verifies three
   XLSX export shapes with an independent reader, keeps the 5,000-cell auto-fit cap, and measures time,
   allocation and shared-font concurrency.

## Consequences

**Positive**: the consumer gets a documented, tested path that uses one managed font stack for measurements;
the shipped packages stay dependency-free; the removal decision has named evidence instead of a hopeful claim.

**Constraints**: the example adds ClosedXML/SixLabors to the repository's restore graph (example only, not
shipped and not in the published packages); the adapter must refuse pictures and unsupported font formats
explicitly; a true text shaping engine is out of scope; any additive API follows the snapshot, coverage and
mutation gates; the example is not a spreadsheet product.

## Alternatives considered

- **Put the adapter in `src/`**: rejected — adds a non-PDF dependency and a non-PDF surface to the shipped
  layers, violating ADR-001.
- **Add a fifth package**: rejected — no agreement and no PDF capability added.
- **System font discovery or native graphics**: rejected — non-deterministic across Windows and Linux and
  contrary to the caller-supplied-font rule.
- **Claim removal from the adapter-only (M1) result**: rejected — ClosedXML 0.105.1 declares Fonts
  unconditionally; the restore graph would contradict the claim.
