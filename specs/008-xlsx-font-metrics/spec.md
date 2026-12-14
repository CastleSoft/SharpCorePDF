# Feature Specification: Font metrics for XLSX auto-fit — consumer adapter and dependency assessment

**Feature Branch**: `008-xlsx-font-metrics`

**Created**: 2026-12-13

**Status**: Implemented as a non-packed example proof (M1) and the `DocumentFormat.OpenXml` prototype (M2b) on
2026-12-14; no shipped package changed and no dependency was added to one. The placement decision is
[ADR-006](../../docs/adr/0006-font-metrics-consumers.md), the evidence is in [tasks.md](./tasks.md) and
[dependencies.md](./dependencies.md), and the remaining follow-ups (the upstream issue, production migration and
the changelog condition) are recorded in
[dependencies.md](./dependencies.md#follow-ups-outside-this-spec-2026-12-14).

**Input**: User description: "An ASP.NET Core consumer uses SharpCorePDF 1.10.0 and ClosedXML 0.105.1 for three
XLSX export paths and ClosedXML brings SixLabors.Fonts for `AdjustToContents()`. Reuse SharpCorePDF's managed
font metrics for XLSX auto-fit with a small consumer-side ClosedXML adapter as the initial proof, extend the
public API only where that proof shows a real gap, and keep an adapter-only milestone (ClosedXML still brings
Fonts) separate from a later dependency-removal claim."

## Why this feature

ClosedXML 0.105.1 declares `SixLabors.Fonts [1.0.0,3.0.0)` unconditionally. The current tested Fonts 1.0.1
package is Apache-2.0, so this is a scope and duplication request, not a licensing problem: the consumer wants
one managed font stack instead of two, and wants to know whether SharpCorePDF's shipped metrics can carry the
XLSX measurements without a new text engine.

SharpCorePDF 1.10.0 already exposes the starting surface:

- `PdfTypeface.FromTrueType(ReadOnlyMemory<byte>)` parses caller-supplied font bytes (immutable, shareable);
- `PdfTypeface.Measure(text, fontSize)` returns the advance width in points;
- `PdfTypeface.Measure(text, fontSize, characterSpacing, wordSpacing)` adds the PDF text-state spacing;
- `PdfTypeface.Metrics` returns `PdfTextMetrics` (ascent, descent, line gap, cap height, x-height, units per
  em), with `LineHeight(fontSize)`.

The issue's probe loaded the same embedded `CarlitoBare-Regular.ttf` bytes into SharpCorePDF and ClosedXML's
`DefaultGraphicEngine`. At 11 pt and 96 dpi, max digit width, descent and the vertical height formula matched
exactly (`7.43359375`, `3.9388020833` and `21.8424479167` px); `Hello world`, `0123456789` and `Resume`
differed by less than 0.87 px (below 1.30 px at 144 dpi). Those are fixture results, not evidence of general
Excel equivalence, and the probe does not settle OS/2 versus `hhea` metrics, combining marks, styles,
multiline cells or the rest of `IXLGraphicEngine`.

Two facts keep the boundary sharp:

1. **ADR-001 keeps the shipped packages PDF-only.** No shipped package may depend on a third-party engine,
   native library or platform binary, and no fifth package is introduced for a non-PDF surface.
2. **Replacing the graphic engine does not remove the package.** ClosedXML 0.105.1 declares Fonts
   unconditionally; a custom `IXLGraphicEngine` therefore does not remove `SixLabors.*` from restore, publish or
   SBOM output. `ExcludeAssets` or suppressed warnings are not a removal solution.

## Scope decision (proposed; to be recorded in ADR-006)

**Recommended placement: a non-packed example project plus its validation harness, not a core capability and not
a new package.** Concretely:

- the adapter proof lives under `examples/SharpCorePDF.XlsxFontAdapter` (a project that references the shipped
  SharpCorePDF projects and ClosedXML 0.105.1, and is not packed or referenced by `src/`);
- no `src/` project gains a ClosedXML or SixLabors reference; the four-layer package shape and the PDF product
  boundary are unchanged;
- the public API grows only if the adapter proof demonstrates a gap that the existing API cannot close; any
  addition is additive, snapshotted in `PublicAPI.Unshipped.txt`, and covered by the normal test/coverage/mutation
  gates;
- the three consumer export shapes (table download, registration-data export, demo export) are reproduced in the
  example, including the existing 5,000-cell auto-fit work cap;
- **M1 (adapter proof)** reports explicitly that ClosedXML still brings SixLabors.Fonts; **M2 (dependency
  removal)** is a separate track — an upstream ClosedXML change that makes the font backend optional, or a
  replacement of the bounded XLSX-writing surface with `DocumentFormat.OpenXml` reusing SharpCorePDF for
  measurements — and is not claimed until restore, publish and SBOM show no `SixLabors.*` without hiding assets.

The maintainer records the accepted decision in `docs/adr/0006-...` before the example is merged.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - An adapter proof over the shipped API (Priority: P1)

The consumer wants a small `IXLGraphicEngine` implementation that measures text with SharpCorePDF's
`PdfTypeface` for caller-supplied fonts and keeps ClosedXML's XLSX output as it is today. The initial proof must
use the existing 1.10.0 API — no new text engine, no system-font discovery, no native graphics — and must show
where the existing API is enough and where it is not.

**Why this priority**: it answers the scope question with running code and isolates any public API gap.

**Independent Test**: the example builds, loads a committed licensed TTF byte set, measures the fixture strings
and the ClosedXML baseline side by side at several DPIs, and writes the three XLSX shapes; every comparison and
XLSX check has an explicit tolerance or exact expected value.

**Acceptance Scenarios**:

1. **Given** a font byte set (regular, bold, italic, bold-italic), **When** the adapter measures a plain string
   at 96, 120, 144 and 192 dpi, **Then** the pixel width equals the ClosedXML baseline within the stated
   tolerance for that string and DPI, and the max digit width and descent equal the baseline where the probe
   already matched exactly.
2. **Given** a picture request, **When** the adapter receives it, **Then** it refuses explicitly (a named
   exception or documented unsupported result) rather than silently delegating to the SixLabors-backed default
   engine.
3. **Given** no new public API, **When** the adapter is built, **Then** no `src/` project references ClosedXML
   or SixLabors and the shipped-package dependency graph contains neither.

### User Story 2 - Vertical metrics follow the contract, not the guess (Priority: P1)

ClosedXML's vertical formula refers to Excel's Windows/OS/2 ascent and descent conventions; SharpCorePDF's
`PdfTextMetrics` today comes from `hhea` (with optional `OS/2` data used elsewhere). The adapter must be
checked on fonts where `hhea` and `OS/2` disagree, and the decision — adapter formula, or an additive metrics
member — must be recorded.

**Why this priority**: a silent vertical mismatch clips text in every workbook for the affected fonts, and the
current fixture does not exercise the difference.

**Independent Test**: at least one committed, redistributable font whose `hhea` and `OS/2` vertical metrics
differ is measured against ClosedXML at several DPIs; the height and descent deltas are recorded and the chosen
formula is named.

**Acceptance Scenarios**:

1. **Given** a font with differing `hhea` and `OS/2` values, **When** text height and descent are measured,
   **Then** the adapter uses the convention the proof documents and the delta against ClosedXML is recorded.
2. **Given** the existing `PdfTextMetrics` is insufficient for that convention, **When** an additive member is
   proposed, **Then** the gap, the rejected workaround and the snapshot/test/mutation plan are recorded before
   the API changes.

### User Story 3 - Supported text and font formats are explicit (Priority: P2)

The consumer needs Dutch and English text, diacritics, euro signs, digits, spaces, multiline cells and the four
font styles, and must know what happens with combining marks, unsupported scripts and missing glyphs. The
adapter must not treat UTF-16 code units or a constant width as typography.

**Why this priority**: `A\u0301` already throws a missing-glyph `ArgumentException` in SharpCorePDF with the
probe font; a consumer-facing contract has to name the behaviour instead of discovering it in production.

**Independent Test**: a text case table covering every named class runs through the adapter and the baseline;
missing and combining cases assert the documented outcome (normalize, fall back, or throw a named error).

**Acceptance Scenarios**:

1. **Given** `A` followed by U+0301, **When** it is measured, **Then** the documented policy applies (NFC
   normalization and/or declared fallback, or an explicit `ArgumentException` naming the character) and the
   test pins it.
2. **Given** multiline text, **When** it is measured, **Then** the width is the widest line and the height
   follows the documented line-height rule; line breaks are not passed to `PdfTypeface.Measure`, which refuses
   them.
3. **Given** a PostScript-outline or unsupported font program, **When** it is loaded, **Then** the adapter
   reports the unsupported format explicitly and uses no system fallback.

### User Story 4 - The export contract is preserved (Priority: P2)

The three export paths keep their current output: XLSX sheets, sheet names, typed values, date/number formats,
bold/filled headers, borders, table creation, safe download filenames, and the demo export's 5,000-cell
auto-fit cap. No PDF conversion or application endpoint changes are part of the proof.

**Why this priority**: a font swap that changes a workbook is a regression even if the measurements are close.

**Independent Test**: the example writes the three representative workbooks and an independent reader
(`openpyxl` or `DocumentFormat.OpenXml`) checks data, types, styles, tables, names, bounds and column/row sizes;
every named contract item has a check.

**Acceptance Scenarios**:

1. **Given** each export shape, **When** the workbook is written, **Then** an independent reader finds the
   same sheet names, typed values, formats, header styling, borders and tables as the baseline.
2. **Given** the 5,000-cell cap, **When** a larger sheet is auto-fitted, **Then** the cap is retained and the
   behaviour is measured and recorded.

### User Story 5 - The dependency outcome is stated, not implied (Priority: P3)

The consumer must be able to tell an adapter-only result from dependency removal. The M1 report says ClosedXML
still brings Fonts; M2 describes the two viable paths and the evidence each needs.

**Why this priority**: the most likely misreading of the issue is that a custom engine removes the package.

**Independent Test**: the dependency report is produced from the restore graph (`dotnet list package
--include-transitive` or `project.assets.json`) and from the published output/SBOM; no `ExcludeAssets` or
suppression is used.

**Acceptance Scenarios**:

1. **Given** the M1 example, **When** its restore graph is read, **Then** `SixLabors.Fonts` is present through
   ClosedXML and this is reported as expected.
2. **Given** the shipped SharpCorePDF packages, **When** their dependency graph and SBOM are read, **Then** no
   `SixLabors.*` or `ClosedXML` appears.
3. **Given** an M2 claim, **When** it is made, **Then** restore, publish and SBOM output show no `SixLabors.*`
   package or assembly, with no hidden assets and no suppressed dependency checks.
4. **Given** the removal requirement is in scope, **When** the workstream is planned and executed, **Then**
   both removal paths are evaluated with a recorded decision — an upstream ClosedXML change that makes the
   font backend optional (M2a), and a `DocumentFormat.OpenXml` replacement of the bounded XLSX writer (M2b) —
   and M1 is never reported as removal.

## Requirements

### Functional requirements

- **FR-001** The adapter proof uses only the shipped public API of SharpCorePDF (1.10.0 or later) for
  measurement and metrics; no PDF is created and no system-font discovery is performed.
- **FR-002** Font inputs are caller-supplied bytes: regular, bold, italic and bold-italic faces, pinned in the
  example with a redistributable licence. Unsupported programs (for example PostScript outlines) are refused by
  name.
- **FR-003** The adapter implements the ClosedXML 0.105.1 `IXLGraphicEngine` contract: text width, text height,
  maximum digit width, descent, grapheme `GlyphBox` and picture metadata.
- **FR-004** Picture metadata is refused explicitly; the adapter never delegates to the SixLabors-backed default
  engine.
- **FR-005** Widths convert points to pixels with `dpiX / 72`; heights and descent with `dpiY / 72`; the
  rounding rules for glyph boxes and Excel column widths are documented and matched to the baseline.
- **FR-006** Vertical metrics follow the convention the proof selects between `hhea` and `OS/2`
  (Windows/typographic ascent and descent), verified on at least one font where the tables disagree.
- **FR-007** Text handling covers Dutch/English text, digits, spaces, diacritics, euro signs, multiline cells,
  the four styles, missing glyphs and combining marks; each class has a named outcome. UTF-16 code units and a
  constant character width are never used as an approximation.
- **FR-008** The public API changes only if the adapter proof shows a gap the existing API cannot close; an
  addition is additive, recorded in `PublicAPI.Unshipped.txt`, tested, covered and mutation-read.
- **FR-009** The three export shapes preserve the XLSX contract: sheets and names, typed values, date/number
  formats, bold/filled headers, borders, tables, safe download filenames and the 5,000-cell auto-fit work cap.
- **FR-010** An independent reader validates the workbooks: data, types, styles, tables, names, bounds and
  column/row sizes; declared supported cases are checked for clipping.
- **FR-011** Time and allocation are measured for the representative workload; a cache/thread-safety test
  covers shared parsed fonts and measurements.
- **FR-012** Dependency evidence is explicit: M1 reports `SixLabors.Fonts` still present through ClosedXML;
  M2 is claimed only with no `SixLabors.*` in restore, publish or SBOM output.
- **FR-013** The existing gates continue to pass: build with zero warnings on both legs, both test legs green,
  the public API snapshot, coverage, mutation where production code changes, and the ADR-001 package boundary.
- **FR-014** The removal requirement is a planned deliverable, not deferred: evaluate an upstream ClosedXML
  change that makes its font backend optional (issue/PR or a documented refusal), and prototype the
  `DocumentFormat.OpenXml` replacement of the three XLSX shapes with SharpCorePDF measurement; record the
  decision and the evidence each path needs. No removal is claimed until one path shows no `SixLabors.*` in
  restore, publish and SBOM output without hiding assets.

### Key entities

- **Font set**: caller-supplied TTF bytes for regular/bold/italic/bold-italic, loaded once as `PdfTypeface`.
- **Adapter**: the `IXLGraphicEngine` implementation mapping ClosedXML's style and DPI to the font set.
- **Export shape**: a representative workbook (table download, registration data, demo) plus its baseline.
- **Measurement report**: the per-string/per-DPI/style comparison against ClosedXML's default engine.
- **Dependency report**: the restore/publish/SBOM reading for M1 and the M2 evidence, kept separate.

## Success criteria

- **SC-001** The example builds and runs on `net11.0` with pinned ClosedXML 0.105.1 and committed licensed
  fonts; no `src/` project references ClosedXML or SixLabors.
- **SC-002** Measurement deltas against ClosedXML are recorded for every named string/DPI/style with explicit,
  justified tolerances; exact-match cases (max digit width, descent where the formula agrees) are exact.
- **SC-003** At least one font with differing `hhea`/`OS/2` vertical metrics is covered and the chosen
  convention is documented.
- **SC-004** Text cases (Dutch/English, diacritics, euro, digits, spaces, multiline, styles, missing glyphs,
  combining marks) each have a pinned outcome; unsupported formats are refused by name.
- **SC-005** An independent reader verifies the three representative workbooks and the 5,000-cell cap; time and
  allocation are recorded and a shared-font thread-safety test passes.
- **SC-006** M1 and M2 are reported separately; no removal is claimed while ClosedXML declares Fonts.
- **SC-007** The existing 1,559-test suite, build, API snapshot and release gates stay green; any additive API
  has its snapshot entry, tests and (if production code changed) a scoped mutation reading.
- **SC-008** The removal requirement has a recorded decision with evidence: the upstream ClosedXML path is
  investigated (issue/PR or documented refusal) and the `DocumentFormat.OpenXml` prototype covers the three
  shapes; the dependency proof is produced for whichever path is chosen, and M1 is not reported as removal.

## Assumptions and dependencies

- The consumer's fonts are redistributable and pinned in the example; no system font is read.
- ClosedXML 0.105.1 supports `net11.0`; the restore graph is verified before implementation.
- SharpCorePDF's `PdfTypeface` is immutable and safe to share; the proof verifies this under concurrency.
- ClosedXML's `IXLGraphicEngine` surface is inspected at 0.105.1 before the adapter is written; the issue's
  member list is the starting point, not the final signature list.
- The example follows the existing `examples/` pattern (not packed, `net11.0`, `InvariantGlobalization`), and
  its dependency cost is confined to the example/test harness.

## Out of scope

- Adding ClosedXML or SixLabors as a dependency of any shipped SharpCorePDF package, or adding a fifth package.
- A text shaping engine (OpenType GSUB/GPOS), a spreadsheet product, PDF conversion, or application endpoints.
- System-font discovery, native graphics or platform-specific measurement.
- Claiming Excel pixel identity beyond the measured, justified tolerances.
- Claiming dependency removal (M2) from an adapter-only (M1) result.


