# Requirements checklist — 008-xlsx-font-metrics

Use this as the gate before implementation starts and again before a pull request claims an acceptance criterion.
Each item names the evidence that closes it.

## Scope and boundary

- [x] The placement decision is recorded in `docs/adr/0006-...`: consumer/example, not a core capability; ADR-001
  package and product boundary unchanged. — [ADR-006](../../../docs/adr/0006-font-metrics-consumers.md).
- [x] No `src/` project references ClosedXML or SixLabors; no fifth package; the example is not packed. —
  `check-xlsx-dependencies.py` reports all five shipped packages clean; `IsPackable=false` on both examples;
  the solution's five packages are unchanged.
- [x] M1 (adapter proof) and M2 (dependency removal) are reported separately; no removal is claimed from M1. —
  [dependencies.md](../dependencies.md), guard outputs "M1" and "M2 claim".

## Adapter contract

- [x] Every `IXLGraphicEngine` member of ClosedXML 0.105.1 is inspected and either mapped or explicitly refused. —
  `XlsxGraphicEngine.cs` (six members; `GetPicture` refused); [measurements.md](../measurements.md).
- [x] Style mapping (regular/bold/italic/bold-italic) and the fallback chain are declared; no system-font
  discovery. — `FontSet.cs` (caller-supplied bytes; a missing style falls back to regular); `Assets/NOTICE.md`.
- [x] DPI conversion and rounding are documented and tested at 96, 120, 144 and 192 dpi. — `Verify.Dpis`;
  [measurements.md](../measurements.md).
- [x] Picture metadata is refused explicitly; the adapter never delegates to the SixLabors-backed default engine.
  — `Verify` picture refusal check; `XlsxGraphicEngine.GetPicture` throws by name.

## Measurements and text

- [x] Exact-match cases (maximum digit width, descent where the formula agrees) are exact; every tolerance case
  has a justified tolerance. — `Verify` exact checks at 1e-9; width tolerances per style/dpi and the Lato
  combining-mark 0.5 px tolerance in [measurements.md](../measurements.md).
- [x] A font whose `hhea` and `OS/2` vertical metrics differ is covered; the chosen convention is recorded. —
  Lato fixture; ClosedXML 0.105.1 follows `hhea` exactly; [measurements.md](../measurements.md).
- [x] The text table covers Dutch/English, digits, spaces, diacritics, euro, multiline, missing glyphs and
  combining marks; every outcome is pinned. — `Verify.Samples`, multiline sum, named `ArgumentException` for the
  missing glyph, Lato combining-mark measurement.
- [x] Supported font formats and refusals (PostScript outlines, unsupported containers) are documented and tested.
  — TrueType accepted; `OTTO` header refused with `NotSupportedException` naming CFF; empty/malformed bytes raise
  `ArgumentException` (`Verify`, `Assets/cff-otto-header.bin`).

## Export contract

- [x] The three export shapes are verified by an independent reader: data, types, styles, tables, names, bounds
  and column/row sizes. — `validate-xlsx.py` (openpyxl): 23 checks per path, for the ClosedXML adapter and the
  OpenXML prototype.
- [x] The 5,000-cell auto-fit cap is retained; time and allocation are measured; the shared-font concurrency
  test passes. — demo export 5,400 cells skipped; per-workbook ms and allocated bytes printed; `Parallel.For`
  thread-safety check in `Verify`.
- [x] Declared supported cases are checked for text clipping. — supported cases are single-line/multiline plain
  text; `Verify` pins the adapter's text width to ClosedXML's own baseline within tolerance, and
  `validate-xlsx.py` confirms every below-cap column is widened by `AdjustToContents` (the 5,400-cell demo is
  the declared exception).

## Dependency evidence

- [x] The M1 report shows `SixLabors.Fonts` present through ClosedXML, as expected. — [dependencies.md](../dependencies.md);
  guard output `ClosedXML/0.105.1, SixLabors.Fonts/1.0.0`.
- [x] The shipped packages, publish output and SBOM contain no `SixLabors.*` or `ClosedXML`. — guard checks all
  five `project.assets.json`; prototype `dotnet publish` output lists none.
- [x] Any M2 claim shows no `SixLabors.*` in restore, publish and SBOM output, with no `ExcludeAssets` and no
  suppressed dependency checks. — `check-xlsx-dependencies.py --m2` passes; the script fails on `ExcludeAssets`,
  `NoWarn` or a filtered graph.
- [x] The removal requirement has a recorded decision: M2a (upstream ClosedXML optional backend) and M2b
  (`DocumentFormat.OpenXml` replacement) are both evaluated, with effort and evidence recorded, and M1 is not
  reported as removal. — [dependencies.md](../dependencies.md): M2a unavailable upstream, M2b recommended,
  production migration out of scope.

## Existing gates

- [x] Build 0 warnings on both legs; both test legs green (1,559+). — `build.ps1 -Target Verify` green; CI on
  `97c6ddd` green (all jobs, with validation, CodeQL and PDF/A).
- [x] `PublicAPI.*.txt` updated only if an additive member is accepted; 90 % new-code coverage; a scoped mutation
  reading where `src/` changed. — no additive member and no `src/` change; the API snapshot is untouched and
  coverage/mutation do not apply to an example-only change.
