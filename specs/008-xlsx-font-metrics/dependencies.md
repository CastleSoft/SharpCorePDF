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

## M2b — `DocumentFormat.OpenXml` replacement (not started)

The second path replaces the bounded ClosedXML XLSX writer with `DocumentFormat.OpenXml`, keeping SharpCorePDF
only for measurement. It needs its own prototype of the three export shapes, the independent reader and the
5,000-cell cap, and is T022/T023 in [tasks.md](./tasks.md), still open. Until one path is proven, no removal
claim is made.

## Claim status

| Claim | Status |
| --- | --- |
| M1: the adapter measures with SharpCorePDF over caller-supplied fonts; the shipped packages stay dependency-free | **Demonstrated** (`Verify`, `measurements.md`, this report, CI green). |
| M1: ClosedXML still brings `SixLabors.Fonts` | **Reported above**; the restore graph is the evidence. |
| M2: no `SixLabors.*` in the consumer's restore/publish/SBOM | **Not claimed**; M2a is unavailable upstream, M2b is not prototyped. |
