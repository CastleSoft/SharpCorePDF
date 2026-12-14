# Requirements checklist — 008-xlsx-font-metrics

Use this as the gate before implementation starts and again before a pull request claims an acceptance criterion.
Each item names the evidence that closes it.

## Scope and boundary

- [ ] The placement decision is recorded in `docs/adr/0006-...`: consumer/example, not a core capability; ADR-001
  package and product boundary unchanged.
- [ ] No `src/` project references ClosedXML or SixLabors; no fifth package; the example is not packed.
- [ ] M1 (adapter proof) and M2 (dependency removal) are reported separately; no removal is claimed from M1.

## Adapter contract

- [ ] Every `IXLGraphicEngine` member of ClosedXML 0.105.1 is inspected and either mapped or explicitly refused.
- [ ] Style mapping (regular/bold/italic/bold-italic) and the fallback chain are declared; no system-font
  discovery.
- [ ] DPI conversion and rounding are documented and tested at 96, 120, 144 and 192 dpi.
- [ ] Picture metadata is refused explicitly; the adapter never delegates to the SixLabors-backed default engine.

## Measurements and text

- [ ] Exact-match cases (maximum digit width, descent where the formula agrees) are exact; every tolerance case
  has a justified tolerance.
- [ ] A font whose `hhea` and `OS/2` vertical metrics differ is covered; the chosen convention is recorded.
- [ ] The text table covers Dutch/English, digits, spaces, diacritics, euro, multiline, missing glyphs and
  combining marks; every outcome is pinned.
- [ ] Supported font formats and refusals (PostScript outlines, unsupported containers) are documented and tested.

## Export contract

- [ ] The three export shapes are verified by an independent reader: data, types, styles, tables, names, bounds
  and column/row sizes.
- [ ] The 5,000-cell auto-fit cap is retained; time and allocation are measured; the shared-font concurrency
  test passes.
- [ ] Declared supported cases are checked for text clipping.

## Dependency evidence

- [ ] The M1 report shows `SixLabors.Fonts` present through ClosedXML, as expected.
- [ ] The shipped packages, publish output and SBOM contain no `SixLabors.*` or `ClosedXML`.
- [ ] Any M2 claim shows no `SixLabors.*` in restore, publish and SBOM output, with no `ExcludeAssets` and no
  suppressed dependency checks.
- [ ] The removal requirement has a recorded decision: M2a (upstream ClosedXML optional backend) and M2b
  (`DocumentFormat.OpenXml` replacement) are both evaluated, with effort and evidence recorded, and M1 is not
  reported as removal.

## Existing gates

- [ ] Build 0 warnings on both legs; both test legs green (1,559+).
- [ ] `PublicAPI.*.txt` updated only if an additive member is accepted; 90 % new-code coverage; a scoped mutation
  reading where `src/` changed.
