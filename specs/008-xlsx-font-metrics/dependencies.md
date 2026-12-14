# Dependency outcome — M1 report and M2 investigation (Phase 6)

Recorded 2026-12-13. The adapter proof (M1) and the removal requirement (M2) are kept apart: M1 does not claim
removal, and M2 is accepted only when restore, publish and SBOM show no `SixLabors.*` without `ExcludeAssets`
or suppressed checks (ADR-006).

## How the graph is read

```powershell
./build.ps1 -Target Build                                 # writes obj/project.assets.json for every project
python ./docs/tools/check-xlsx-dependencies.py            # M1: shipped clean, example reports its graph
python ./docs/tools/check-xlsx-dependencies.py --m2       # M2 claim: the example graph is clean too
```

`check-xlsx-dependencies.py` reads `obj/project.assets.json` for the five shipped projects and the example, and
scans every `PackageReference` line in their `.csproj` files for `ClosedXML` or `SixLabors`.

## M1 — the adapter proof still resolves SixLabors through ClosedXML

The example's restore graph contains, among others:

- `ClosedXML/0.105.1`
- `ClosedXML.Parser/2.0.0`
- `SixLabors.Fonts/1.0.0`

The five shipped projects (`SharpCorePDF.Domain`, `.Application`, `.Infrastructure`, `.DependencyInjection` and
the `SharpCorePDF` entry point) contain no `ClosedXML` or `SixLabors.*` library and no such `PackageReference`.
This is the expected M1 result: supplying a custom `IXLGraphicEngine` does not remove ClosedXML's unconditional
`SixLabors.Fonts [1.0.0,3.0.0)` dependency.

## M2a — upstream ClosedXML investigation

- NuGet's latest ClosedXML is **0.105.1** (the version this proof pins); there is no newer release to test.
- ClosedXML's `develop` branch still declares `<PackageReference Include="SixLabors.Fonts" Version="1.0.0" />`
  unconditionally in `ClosedXML/ClosedXML.csproj`.
- ClosedXML 0.105.1's `DefaultGraphicEngine` always adds its embedded Carlito faces through SixLabors and
  exposes no option to omit the backend; `LoadOptions.GraphicEngine` only replaces the engine at run time and
  leaves the package reference in place.
- The upstream issue search for `SixLabors` found no open request for an optional font backend. The closest is
  [#2210](https://github.com/ClosedXML/ClosedXML/issues/2210), "Prevent Transitive References", which is about
  `PrivateAssets`, not about removing the dependency; #2919 and #2844 are ImageSharp 3.x and a Fonts 3.0
  breaking-change issue.

**Feasibility**: an upstream change — for example splitting the SixLabors-backed default engine into its own
package or making the font backend pluggable — would touch the public `DefaultGraphicEngine` surface and the
package layout, and needs a maintainer conversation before any PR. **Decision: not available today; M2a stays
an open upstream option, not a committed deliverable of this proof.**

**Follow-up (2026-12-14)**: the maintainer asked for the upstream option to be opened rather than left as a
paragraph. The feature request is [ClosedXML/ClosedXML#2921](https://github.com/ClosedXML/ClosedXML/issues/2921)
("Make the SixLabors.Fonts font backend optional, so a custom IXLGraphicEngine does not pull it in"); the filed
text is kept in [upstream-issue.md](./upstream-issue.md). The issue does not change the T023 decision gate —
M2b is still the recommended path — and no upstream change is committed. M2a closes only when upstream answers;
a positive answer would need a PR against `develop` and a fresh restore/publish/SBOM reading.

## M2b — `DocumentFormat.OpenXml` prototype (T022/T023)

`examples/SharpCorePDF.XlsxOpenXmlPrototype` writes the same three export shapes with `DocumentFormat.OpenXml`
3.1.1 and uses SharpCorePDF only for column-width measurement (`MeasureFonts` measures `PdfTypeface` at 11 pt,
96 dpi). It references no ClosedXML and no SixLabors.

Evidence (2026-12-13):

- **Same contract**: `docs/tools/validate-xlsx.py` reads the prototype's workbooks with openpyxl; all 23 checks
  pass (sheet names, typed values, number/date formats, styled headers, borders, tables, bounds, widths and the
  skipped demo auto-fit).
- **Clean graph**: `check-xlsx-dependencies.py --m2` passes: the prototype's restore graph contains
  `DocumentFormat.OpenXml/3.1.1`, `DocumentFormat.OpenXml.Framework/3.1.1` and `System.IO.Packaging/8.0.1`, and no
  `ClosedXML`/`SixLabors.*`; the five shipped packages are clean too.
- **Clean publish**: `dotnet publish examples/SharpCorePDF.XlsxOpenXmlPrototype -c Release` writes no
  `SixLabors`/`ClosedXML` file and no such entry in `.deps.json`.
- **Cap retained**: the demo sheet (5,400 cells) skips the widths; the two below-cap workbooks get them.

**Decision gate (T023)**: M2a is unavailable upstream, and the M2b prototype shows that a clean consumer graph
is achievable with the same observable contract for the three shapes. **M2b is the recommended removal path**;
a production migration of the consumer is real regression work (the full XLSX feature set, not only these
three shapes) and stays outside this spec. No production removal claim is made here: the ClosedXML adapter
example still brings `SixLabors.Fonts` (M1), and the OpenXML prototype is an example, not a published package.

## Claim status

| Claim | Status |
| --- | --- |
| M1: the adapter measures with SharpCorePDF over caller-supplied fonts; the shipped packages stay dependency-free | **Demonstrated** (`Verify`, `measurements.md`, this report, CI green). |
| M1: ClosedXML still brings `SixLabors.Fonts` | **Reported above**; the restore graph is the evidence. |
| M2: no `SixLabors.*` in the consumer's restore/publish/SBOM | **Prototype evidence only**: M2a is unavailable upstream (tracked as [#2921](https://github.com/ClosedXML/ClosedXML/issues/2921)); the M2b prototype passes `--m2` and publishes clean. Production migration is not part of this spec. |

## Follow-ups outside this spec (2026-12-14)

The assessment closes with three items that are external work or decisions rather than code in this repository:

| Follow-up | Status | Trigger and acceptance |
| --- | --- | --- |
| M2a upstream issue | **Filed** — [ClosedXML/ClosedXML#2921](https://github.com/ClosedXML/ClosedXML/issues/2921) | Closes when upstream answers; a positive answer needs a PR against ClosedXML `develop` and a new restore/publish/SBOM reading. M2b remains the recommended path meanwhile. |
| Production migration of the consumer to the M2b OpenXML route | **Open — outside this repository** | The consumer is a separate application (the three XLSX export paths the issue names); no consumer code lives here. Done when its exports write with `DocumentFormat.OpenXml` and SharpCorePDF measurement, the same 23 `validate-xlsx.py` checks pass, the 5,000-cell cap is kept, fonts stay caller-supplied TTF bytes, and the consumer's restore/publish/SBOM contain no `ClosedXML` or `SixLabors.*` without `ExcludeAssets` or suppressed checks. `examples/SharpCorePDF.XlsxOpenXmlPrototype` is the contract. |
| `CHANGELOG.md` entry | **Not due** | The proof is example-only and changes no shipped package, public API or default behaviour. An `[Unreleased]` entry is added only when the proof ships as a feature (for example a shipped XLSX capability or package); T024 states the same condition. |
