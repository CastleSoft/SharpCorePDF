# Tasks: Font metrics for XLSX auto-fit — consumer adapter and dependency assessment

**Feature**: `008-xlsx-font-metrics` | **Plan**: [plan.md](./plan.md) | **Spec**: [spec.md](./spec.md)

**Tests**: required for every implementation task. Constitution IV makes a test that fails on revert part of
every behaviour change; a task is checked only when its evidence exists. This is currently an assessment: only
the planning deliverables are checked.

## Phase 0 — decision and scope

- [x] **T001** `specs/008-xlsx-font-metrics/{spec,plan,tasks}.md` and the roadmap index row: the issue restated,
  the placement recommendation, the adapter contract, the API-gap table and the M1/M2 separation.
- [x] **T002** `docs/adr/0006-font-metrics-consumers.md` recording the accepted placement: consumer/example,
  no ClosedXML/SixLabors in shipped packages, additive API only for a demonstrated gap.
- [x] **T003** Maintainer decision recorded: M1 (adapter proof) accepted; the removal requirement (M2) is in
  scope with both paths evaluated and a decision gate; M1 is not reported as removal.

## Phase 1 — adapter spike over the existing API

- [x] **T004** `examples/SharpCorePDF.XlsxFontAdapter` (non-packed, `net11.0`) referencing the shipped projects and
  ClosedXML 0.105.1; no `src/` project references ClosedXML or SixLabors.
- [x] **T005** Inspect `IXLGraphicEngine` at 0.105.1 (every member, not only the issue's list) and record the
  contract; pictures are refused explicitly. Six members: `GetPictureInfo`, `GetTextHeight`, `GetTextWidth`,
  `GetMaxDigitWidth`, `GetDescent`, `GetGlyphBox`; the probe matches `DefaultGraphicEngine`'s formulas.
- [x] **T006** Licensed TTF fixture set (regular/bold/italic/bold-italic) committed with its licence; no system
  fonts; `FontSet` loads `PdfTypeface` from caller-supplied bytes. Carlito (four styles) and Lato Regular,
  OFL, subsets with the metrics preserved (`Assets/NOTICE.md`).
- [x] **T007** Adapter implementation over the existing API: width, height, max digit width, descent, grapheme
  `GlyphBox`, multiline handling, style mapping and DPI conversion.

## Phase 2 — measurement and vertical metrics

- [x] **T008** Reproduce the issue's probe at 11 pt and 96 dpi; match the exact cases (max digit width, descent,
  height formula) and record the string deltas. See [measurements.md](./measurements.md).
- [x] **T009** Extend to 120/144/192 dpi and all four styles; state tolerances with justification. See
  [measurements.md](./measurements.md).
- [x] **T010** Add at least one redistributable font whose `hhea` and `OS/2` vertical metrics differ; measure and
  record the delta; choose the convention (hhea/OS/2) used by the adapter. Lato: ClosedXML 0.105.1 matches
  `hhea` exactly; `OS/2` win would differ by 4.4367 px height and 1.2687 px descent.

## Phase 3 — text and font support

- [x] **T011** Text case table: Dutch/English, digits, spaces, diacritics, euro, multiline, missing glyphs,
  combining marks (`A\u0301`); each case pins its outcome (normalise, fall back, or named error). Pinned in
  `Verify.cs` and recorded in [measurements.md](./measurements.md).
- [x] **T012** Font-format support/refusal cases: TrueType accepted; PostScript outlines/unsupported containers
  refused by name; no silent system fallback. Empty and malformed font bytes and the `OTTO` (CFF) header
  fixture are pinned in `Verify` (`cff-otto-header.bin`, `Assets/NOTICE.md`).

## Phase 4 — XLSX export proof

- [x] **T013** Three export shapes in the example (table download, registration data, demo) preserving sheet
  names, typed values, date/number formats, header styling, borders, tables and safe filenames.
- [x] **T014** Retain the 5,000-cell auto-fit cap; test above and below the cap; measure time and allocation for
  the representative workload. Demo 5,400 cells skipped; 2 below-cap workbooks fitted.
- [x] **T015** `docs/tools/validate-xlsx.py` (openpyxl or DocumentFormat.OpenXml) reads the produced workbooks and
  checks data, types, styles, tables, names, bounds and column/row sizes; clipping is checked in supported cases.
  23 independent checks pass.
- [x] **T016** Shared-font cache and thread-safety test (concurrent measurements over one `PdfTypeface` set):
  8 parallel measurements equal.

## Phase 5 — public API decision

- [x] **T017** For each row of the API-gap table, record "existing API is enough" or the additive proposal with
  its rationale. See [api-decision.md](./api-decision.md): every gap is met by the existing API or refused.
- [x] **T018** If an additive member is accepted: additive implementation, `PublicAPI.Unshipped.txt`, tests,
  coverage, a scoped mutation reading, and the documentation updates. Not applicable — no additive member is
  accepted; the decision is recorded in [api-decision.md](./api-decision.md).

## Phase 6 — dependency outcome

- [x] **T019** M1 dependency report from the restore graph (`dotnet list package --include-transitive` /
  `project.assets.json`): `SixLabors.Fonts` present through ClosedXML, reported as expected. See
  [dependencies.md](./dependencies.md).
- [x] **T020** Shipped-package guard: no `SixLabors.*` or `ClosedXML` in the five packages' restore, publish or
  SBOM output; no `ExcludeAssets`, no suppressed dependency checks. `check-xlsx-dependencies.py` passes;
  `--m2` fails until removal is proven.
- [x] **T021** M2a — upstream ClosedXML: inspect 0.105.1 and the latest release for an optional font backend or
  extension point; prototype a local patched build or file an upstream issue/PR; record feasibility, effort and
  the decision. 0.105.1 is the latest NuGet release; `develop` still declares `SixLabors.Fonts` unconditionally;
  no optional backend or upstream issue exists ([dependencies.md](./dependencies.md)). Follow-up 2026-12-14:
  the ask is filed upstream as [ClosedXML/ClosedXML#2921](https://github.com/ClosedXML/ClosedXML/issues/2921);
  the M2b decision gate is unchanged ([dependencies.md](./dependencies.md)).
- [x] **T022** M2b — OpenXML SDK replacement: prototype the three export shapes with `DocumentFormat.OpenXml` and
  SharpCorePDF measurement; verify with the independent reader; record effort, gaps and the decision. See
  `examples/SharpCorePDF.XlsxOpenXmlPrototype` and [dependencies.md](./dependencies.md): 23 independent checks
  pass, the graph and publish output are clean, the cap is retained.
- [x] **T023** M2 decision gate: one path chosen with the evidence (no `SixLabors.*` in restore, publish and
  SBOM without hiding assets); M1 is not reported as removal. M2b is the recommended path; M2a is unavailable
  upstream; production migration stays outside this spec and M1 is not reported as removal.

## Phase 7 — docs and gates

- [x] **T024** Documentation: `examples/README.md`, the relevant `docs/` page, and a `CHANGELOG.md` entry only when
  the proof ships. `examples/README.md`, `docs/validation.md` check 15, `measurements.md`, `api-decision.md`,
  `dependencies.md` and the roadmap row are updated; the proof is example-only so no CHANGELOG entry is due.
- [x] **T025** Wire the example verification (`--verify` and `validate-xlsx.py`) into `build.ps1`/CI. `build.ps1
  -Target Xlsx` runs both proofs, both openpyxl validators and the dependency guard (M1 and `--m2`);
  `validation.yml` runs the same in the readers job, after `dotnet restore ./SharpCorePDF.slnx`.
- [x] **T026** Gates: build 0 warnings on both legs, both test legs green (1,559+), public API snapshot, coverage
  and mutation where `src/` changed; ADR-001 package boundary unchanged. Build 0 warnings; CI (all jobs),
  CodeQL, validation and PDF/A green; no `src/` or test change, snapshot untouched, so coverage/mutation do not
  apply to this change.
