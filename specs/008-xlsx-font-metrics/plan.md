# Implementation Plan: XLSX font metrics adapter — consumer proof and dependency assessment

**Branch**: `008-xlsx-font-metrics` | **Date**: 2026-12-13 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/008-xlsx-font-metrics/spec.md`

## Summary

The issue asks for an assessment and a documented, tested way to reuse SharpCorePDF's managed font metrics for
XLSX auto-fit with a small consumer-side ClosedXML 0.105.1 adapter, extending the public API only where the
proof shows a real gap. The plan keeps two outcomes apart:

- **M1 — adapter proof (this feature).** A non-packed example project implements `IXLGraphicEngine` over the
  existing `PdfTypeface` API (caller-supplied TTF bytes), reproduces the three export shapes and their 5,000-cell
  cap, and validates measurements against ClosedXML's default engine and the workbooks against an independent
  reader. M1 reports that ClosedXML still brings `SixLabors.Fonts`.
- **M2 — dependency removal (evaluated and decided in the same workstream, not claimed by M1).** Two paths:
  **M2a**, an upstream ClosedXML change that makes the font backend optional; **M2b**, replacing the bounded
  XLSX-writing surface with `DocumentFormat.OpenXml` and keeping SharpCorePDF only for measurement. The plan
  evaluates both, records the decision, and accepts a removal only when restore, publish and SBOM output contain
  no `SixLabors.*`, without `ExcludeAssets` or suppressed checks.

No shipped SharpCorePDF package changes its dependency set, package shape or PDF boundary (ADR-001).

## Technical Context

**Language/Version**: C# 15 on `net11.0` for the example (the same as `examples/SharpCorePDF.Examples`); any
additive core member is C# 14/15 on both `net10.0` and `net11.0`.

**Primary Dependencies**: ClosedXML 0.105.1 (with its transitive `SixLabors.Fonts`), in the example only. The
shipped packages gain nothing. The proof adds no native or platform graphics.

**Existing API under test**: `PdfTypeface.FromTrueType(ReadOnlyMemory<byte>)`, `Measure(text, fontSize)`,
`Measure(text, fontSize, characterSpacing, wordSpacing)`, `Metrics` (`PdfTextMetrics`: Ascent, Descent, LineGap,
CapHeight, XHeight, UnitsPerEm, `LineHeight(fontSize)`). `TrueTypeFont` parses `head`, `hhea`, `maxp`, `hmtx`,
`cmap`, `loca`, `glyf`; `OS/2` is optional; `Ascender`/`Descender`/`LineGap` currently come from `hhea`;
PostScript outlines are refused with `NotSupportedException`; a missing glyph makes `Measure` throw
`ArgumentException`.

**Testing**: the example's own verification run (exit code) plus a committed text/font case table; an
independent `openpyxl` (or `DocumentFormat.OpenXml`) reader for the workbooks; a measurement report against
ClosedXML's `DefaultGraphicEngine`; the existing xUnit suite stays green (1,559 tests per leg).

**Constraints**: ADR-001 (no third-party/native dependency in shipped packages; four layers; additive API only);
zero build warnings; `PublicAPI.*` snapshot for any addition; existing coverage/mutation gates; no system font;
the 5,000-cell auto-fit cap is retained; no PDF conversion or endpoint changes.

**Scale/Scope**: one example project, one validation script, licensed TTF fixtures, measurements across
DPIs/styles/fonts, three workbook shapes, dependency-graph evidence, docs; an additive API member only if the
proof demonstrates a gap.

## Constitution Check

| Principle | How this plan meets it |
| --- | --- |
| I. Every PDF byte is ours | No shipped package changes; the example measures with the existing managed `PdfTypeface`; no package, native library or platform binary enters `src/`. |
| II. Dependencies point inward | The example references `src/` projects and ClosedXML; nothing under `src/` references ClosedXML or SixLabors. |
| III. Copy bytes, never re-encode | No PDF bytes are involved; font bytes are caller-supplied and measured, never rewritten. |
| IV. A test that fails on revert | The adapter, measurement and XLSX checks fail if the mapping is removed or changed; any additive core member gets its own failing-on-revert test. |
| V. Public surface is snapshotted | No API change by default; any addition is additive and recorded in `PublicAPI.Unshipped.txt` with tests. |
| VI. Zero warnings | The example uses the same nullable and analyzer settings as the existing examples; the build is the check. |
| VII. The boundary is part of the API | ADR-001 is unchanged; the example is not a shipped capability; ADR-006 records the placement decision. |

## Recommended placement decision (to be recorded in ADR-006)

**Decision**: the integration is a consumer/example concern, not a core PDF capability.

1. The adapter and its workbook proof live in a non-packed example project under `examples/`.
2. No shipped package gains a ClosedXML or SixLabors reference; no fifth package is introduced.
3. The public API grows only when the adapter proof shows a gap the existing API cannot close; additions are
   additive, snapshotted and covered by the existing gates.
4. M1 (adapter proof) and M2 (dependency removal) are reported separately; M2 is not claimed from M1, and both
   M2 paths (upstream ClosedXML; `DocumentFormat.OpenXml`) are evaluated with a recorded decision.
5. The example is not part of the Sonar analysis (examples/tools/docs are already excluded) and does not enter
   the published packages, but it is built and run by the local/CI gate once accepted.

**Alternatives rejected**:

- **Adapter in `src/`**: violates ADR-001 (a non-PDF dependency and a non-PDF surface in the shipped layers).
- **A fifth package**: no agreement for a new package and no capability added to the PDF product.
- **System font discovery or platform graphics**: non-deterministic across Windows/Linux and against the
  caller-supplied-font rule the issue states.
- **Claiming removal from an adapter-only result**: ClosedXML 0.105.1 declares Fonts unconditionally; the
  restore graph would contradict the claim.

## Adapter contract (ClosedXML 0.105.1 `IXLGraphicEngine`)

The interface is inspected at 0.105.1 before implementation; the issue's member list is the starting point.

| Member / rule | Source in SharpCorePDF | Mapping and open point |
| --- | --- | --- |
| Text width | `PdfTypeface.Measure(text, size)` | `pt * dpiX / 72`; multiline text is split before measuring (the API refuses line breaks); the width is the widest line. |
| Text height | `PdfTextMetrics` (`Ascent`, `Descent`, `LineGap`, `LineHeight`) | Convert with `size / UnitsPerEm * dpiY / 72`; the vertical convention (hhea vs OS/2) is decided by Phase 2, not assumed. |
| Maximum digit width | `"0123456789".Max(d => face.Measure(d.ToString(), size))` | `pt * dpiX / 72`; rounding matches the baseline where the probe already matched exactly. |
| Descent | `-Metrics.Descent` | Positive descent in ClosedXML; `* size / UnitsPerEm * dpiY / 72`; sign pinned by a test. |
| Grapheme `GlyphBox` | advance width + vertical metrics | Enumerate grapheme clusters (`StringInfo`), never UTF-16 code units; the box rule is matched to the baseline; a true per-glyph bounds API is an additive-only decision after the proof. |
| Picture metadata | none | Refused explicitly (named exception or documented unsupported result); never delegated to the SixLabors-backed default engine. |
| Style mapping | font set: regular / bold / italic / bold-italic | Caller-supplied TTF bytes per style, with a declared fallback chain; no system-font discovery; a missing style is explicit. |
| DPI | caller's `dpiX` / `dpiY` | Widths use `dpiX / 72`, heights and descent use `dpiY / 72`; validated at 96, 120, 144 and 192 dpi. |
| Rounding | baseline's `DefaultGraphicEngine` | Column width, row height and glyph-box rounding documented and tested against the baseline. |
| Multiline cells | line split + `LineHeight` | Width is the widest line; height is line count × the line-height rule; a line break never reaches `Measure`. |
| Cache and thread safety | `PdfTypeface` is immutable and shareable | Cache per font byte set/style; a concurrent measurement test pins it. |

## Public API gap assessment

The initial spike must use the existing API only. Each gap is measured before any additive member is proposed.

| Gap | Existing API today | Adapter workaround | Decision point |
| --- | --- | --- | --- |
| Windows/typographic vertical metrics | `PdfTextMetrics` reports `hhea` ascent, descent and line gap (`OS/2` is parsed for cap/x-height in `TrueTypeFont`) | Use hhea until a differing font shows a delta; record the delta | Additive metrics member (e.g. Windows/typographic ascent/descent) only if the proof shows it is required. |
| Missing glyph | `Measure` throws `ArgumentException` naming the rune | Normalise/fall back in the adapter, or propagate a named error | Consider a `TryMeasure` only if try/catch is shown to be the wrong contract. |
| Combining marks and shaping | No OpenType shaping; `A\u0301` throws with the fixture font | NFC normalisation and grapheme enumeration; declared fallback or refusal | Document supported scripts; a shaping engine is out of scope. |
| Glyph box / bounds | Advance width and vertical metrics only | Approximate per the baseline's rule | Additive bounds API only if ClosedXML requires true glyph extents. |
| Font formats | sfnt TrueType (`head`, `hhea`, `maxp`, `hmtx`, `cmap`, `loca`, `glyf`); PostScript outlines refused | Restrict to TTF; refuse OTF/CFF/TTC by name (or prove TTC support if the consumer needs it) | Document the supported formats and the refusal. |
| Line height | `PdfTextMetrics.LineHeight(size)` = `(Ascent - Descent + LineGap) * size / UnitsPerEm` | Compare with ClosedXML's formula | Additive only if the OS/2 convention changes the answer. |

## Phases and deliverables

- **Phase 0 — decision record.** Accept the placement recommendation, write `docs/adr/0006-...` (status:
  accepted when agreed), and index this spec in `docs/history/roadmap.md`.
- **Phase 1 — adapter spike over the existing API.** Create the non-packed example project, add the licensed TTF
  fixture set, implement the adapter contract with no `src/` change, and make the example build on `net11.0`.
- **Phase 2 — measurement and vertical metrics.** Reproduce the issue's probe; extend to 120/144/192 dpi and the
  four styles; add at least one font whose `hhea` and `OS/2` vertical metrics differ; record every delta and the
  chosen convention.
- **Phase 3 — text and font support.** Build the text case table (Dutch/English, digits, spaces, diacritics,
  euro, multiline, missing glyphs, combining marks) and the format refusal cases; pin each outcome.
- **Phase 4 — XLSX export proof.** Reproduce the three export shapes (table download, registration data, demo)
  with the 5,000-cell auto-fit cap; verify with an independent reader; measure time and allocation; add the
  shared-font thread-safety test.
- **Phase 5 — public API decision.** For each gap in the table above, record "existing API is enough" or propose
  an additive member with the snapshot change, tests, coverage and a scoped mutation reading.
- **Phase 6 — dependency outcome (M1 report + M2 evaluation and decision).**
  - **M1 — report.** `dotnet list package --include-transitive` / `project.assets.json` on the example:
    `SixLabors.Fonts` is present through ClosedXML and is reported as expected; the shipped packages carry no
    `SixLabors.*` or `ClosedXML` in restore, publish or SBOM.
  - **M2a — upstream ClosedXML.** Inspect 0.105.1 and the latest release for an optional font backend or an
    extension point that lets a consumer supply the engine without the Fonts dependency; prototype a local
    patched build or file an upstream issue/PR; record feasibility, API needs, effort and the decision.
  - **M2b — OpenXML SDK replacement.** Prototype the three export shapes with `DocumentFormat.OpenXml` and
    SharpCorePDF measurement; verify data, types, styles, tables, names and bounds with the independent reader;
    record effort, gaps and the decision.
  - **Gate.** A removal claim is accepted only when restore, publish and SBOM show no `SixLabors.*` with no
    `ExcludeAssets` and no suppressed dependency checks; M1 is never reported as removal.
- **Phase 7 — docs and gates.** Document the adapter in `examples/README.md` and the relevant docs; wire the
  example run/validation into `build.ps1`/CI; keep build 0 warnings, both test legs, API snapshot and release
  gates green; add the changelog entry only when the proof ships.

## Project Structure

```text
examples/SharpCorePDF.XlsxFontAdapter/
├── SharpCorePDF.XlsxFontAdapter.csproj   # NEW: net11.0, not packed; ClosedXML 0.105.1 + src project refs
├── XlsxGraphicEngine.cs                  # NEW: IXLGraphicEngine over PdfTypeface
├── FontSet.cs                            # NEW: caller-supplied TTF bytes, styles, fallback chain
├── MeasurementReport.cs                  # NEW: adapter vs ClosedXML DefaultGraphicEngine baseline
├── Workbooks.cs                          # NEW: three export shapes + 5,000-cell cap
├── Program.cs                            # NEW: --verify (exit code), --measure, --write
└── Assets/                               # NEW: licensed TTF fixtures (four styles + differing hhea/OS/2)
docs/tools/
└── validate-xlsx.py                      # NEW: openpyxl independent reader over the produced workbooks
docs/adr/
└── 0006-font-metrics-consumers.md        # NEW: accepted placement decision (Phase 0)
```

**Structure Decision**: the adapter lives outside the shipped packages as a non-packed example, next to
`SharpCorePDF.Examples`; the independent reader follows the existing `docs/tools/validate-*.py` pattern.

## Risks and mitigations

| Risk | Mitigation |
| --- | --- |
| `hhea` and `OS/2` vertical metrics differ for some fonts | Commit a redistributable font where they differ; measure both conventions; additive metrics member only if the proof requires it. |
| `IXLGraphicEngine` has more members than the probe names (pictures, glyph boxes) | Inspect ClosedXML 0.105.1 before the spike; refuse pictures explicitly; record any gap. |
| Combining marks and shaping | NFC normalisation, grapheme-cluster enumeration, declared fallback or refusal; no shaping engine is claimed. |
| ClosedXML/SixLabors leaking into shipped packages or SBOM | No `src/` reference; example not packed; guard script/test reads restore, publish and SBOM; report M1 honestly. |
| ClosedXML 0.105.1 compatibility with `net11.0` | Verify restore/build before implementing; the example can pin `net10.0` only if the solution requires it, recorded. |
| Example `InvariantGlobalization` affects ClosedXML | Verify workbook writing under the example settings; adjust the example only, not the shipped defaults. |
| Font licensing | Use OFL/redistributable fixtures with the licence committed; no system fonts. |
| Auto-fit cost and the 5,000-cell cap | Keep the cap in the consumer wrapper; measure time and allocation on the representative workload. |
| Removal path (M2) stalls upstream or is expensive in OpenXML | Evaluate both M2a and M2b with a recorded decision and effort estimate; M1 still delivers the adapter proof; no removal claim until one path is proven. |
| Rounding drift between engines | Document the rounding rule; assert exact values where the probe matched, tolerances elsewhere with justification. |
| Scope creep into a spreadsheet product or a text engine | Out-of-scope list in the spec; each phase has a decision gate; additive API only after a demonstrated gap. |

## Complexity Tracking

No constitutional violation is expected. If a gap is demonstrated and an additive member is accepted, the change
is a small additive type/member in Domain or Infrastructure, recorded in `PublicAPI.Unshipped.txt`, covered by
tests and the 90 % new-code gate, and followed by a scoped Stryker reading over the touched file.

## Acceptance criteria mapping

| Issue criterion | Evidence in this plan |
| --- | --- |
| Decide and document consumer/example vs core support (ADR-001) | Phase 0: ADR-006 and the scope decision in [spec.md](./spec.md). |
| Runnable adapter/probe using shipped API and supplied font bytes | Phases 1–2: `examples/SharpCorePDF.XlsxFontAdapter` with no `src/` dependency. |
| Measurements vs independent baseline at multiple DPIs/styles; differing metrics; combining characters | Phases 2–3: measurement report, fixture fonts, text case table. |
| Representative XLSX exports verified by an independent reader | Phase 4: `Workbooks.cs` + `docs/tools/validate-xlsx.py`. |
| Retain 5,000-cell cap; time/allocation; cache/thread-safety | Phase 4: cap test, measurement run, concurrent shared-font test. |
| Adapter-only reports Fonts still present; complete removal has no `SixLabors.*` | Phase 6: M1 dependency report and guard; M2a upstream ClosedXML evaluation and M2b OpenDocument prototype with the restore/publish/SBOM proof; M1 and M2 reported separately. |
| Existing gates stay green | Phase 7: build 0 warnings, 1,559+ tests both legs, API snapshot, coverage, mutation where src changes. |

## Verification commands (once the example exists)

```powershell
./build.ps1                                                  # build + both test legs + examples
dotnet run --project ./examples/SharpCorePDF.XlsxFontAdapter -c Release -- --verify
python ./docs/tools/validate-xlsx.py ./artifacts/xlsx        # independent reader
dotnet list package --include-transitive                     # dependency report (M1 / shipped packages)
```


