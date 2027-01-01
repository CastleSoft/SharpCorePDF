# Package, dependency and API footprint

This page records the measured footprint of the five packages alongside the performance numbers in
[`docs/measurements.md`](measurements.md), so growth is visible rather than accidental (epic #72,
issues #83 and #85). The values below were measured on 2027-01-01 for the 1.15.0 release with
`dotnet pack .\SharpCorePDF.slnx -c Release -o .\artifacts\packages`
on Windows/.NET SDK 11.0.101 (net10.0 and net11.0 legs), then read back from the packed `.nupkg` files
and the public API snapshots by [`docs/tools/footprint.py`](tools/footprint.py). The SonarCloud
code-quality refactoring folded into 1.15.0 leaves package IDs, target frameworks, runtime dependencies
and public API snapshot counts unchanged.

## Five packages, measured

| Package | `.nupkg` bytes | `lib` net10.0 bytes | `lib` net11.0 bytes | NuGet dependencies (net10.0) | NuGet dependencies (net11.0) | Project dependencies | Public types | API snapshot entries |
| --- | ---: | ---: | ---: | --- | --- | --- | ---: | ---: |
| `SharpCorePDF` (meta) | 91,497 | 0 | 0 | none | none | Domain, Application, Infrastructure, DependencyInjection | 0 | 0 |
| `SharpCorePDF.Application` | 169,661 | 93,184 | 50,688 | none | none | Domain | 26 | 150 |
| `SharpCorePDF.DependencyInjection` | 105,987 | 14,336 | 14,336 | `Microsoft.Extensions.Configuration.Abstractions` 11.0.1, `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.1, `Microsoft.Extensions.Options` 11.0.1 | none | Domain, Application, Infrastructure | 1 | 5 |
| `SharpCorePDF.Domain` | 568,288 | 394,240 | 394,240 | none | none | none | 192 | 2,842 |
| `SharpCorePDF.Infrastructure` | 2,011,309 | 2,079,232 | 1,951,232 | none | none | Domain, Application | 106 | 1,363 |
| **Total** | **2,946,742** | — | — | **3 direct NuGet ids** | **0** | — | **325** | **4,360** |

Notes:

- The meta package carries no assembly of its own (0 `lib` bytes); it is a dependency group only.
- `SharpCorePDF.Domain`, `.Application` and `.Infrastructure` have **zero NuGet package dependencies**
  on both target frameworks. The three `Microsoft.Extensions.*` references are confined to
  `SharpCorePDF.DependencyInjection`, and the net11.0 leg compiles against the shared framework, so
  NuGet prunes them from the packed net11.0 dependency group (the nuspec above is the packed truth).
- The `.nupkg` sizes include the embedded README and package icon and are the package sizes a feed
  serves; `.snupkg` symbol packages are separate and are not included in the total.
- "API snapshot entries" counts distinct lines in `PublicAPI.Shipped.txt` plus
  `PublicAPI.Unshipped.txt` across the four assembly packages; it includes every public type, member,
  constructor, operator and enum member frozen by the public-API analyzer. "Public types" counts the
  type declaration lines in those snapshots. The facade from issue #82 adds 3 public types
  (`PdfTasks`, `PdfFacadeOptions`, `PdfCoverPage`) and 78 public API entries; the uniform limit metadata
  from issue #84 adds 3 Domain types (`PdfLimitInfo`, `PdfLimitNames`, `PdfLimitStages`) and 68 entries; the large-file reader additions add 5 Infrastructure entries (automatic seek selection and threshold/preference APIs) and 1 Application interface entry (`IPdfDocumentReader.PrefersSeekBasedReadFor`).

## Transitive dependency graph of a consumer

Measured by restoring a fresh `net10.0`/`net11.0` console project that references only the packed
`SharpCorePDF` 1.15.0 package from the local package folder (`dotnet list <probe>.csproj package
--include-transitive`):

| Consumer install | TFM | Transitive packages |
| --- | --- | --- |
| `SharpCorePDF` (meta) | net10.0 | 4 `Microsoft.Extensions.*` packages: `Configuration.Abstractions` 11.0.1, `DependencyInjection.Abstractions` 11.0.1, `Options` 11.0.1, `Primitives` 11.0.1 (transitive of the first two); plus the 4 SharpCorePDF layer packages |
| `SharpCorePDF` (meta) | net11.0 | 0 `Microsoft.Extensions.*` packages (framework-provided and pruned); plus the 4 SharpCorePDF layer packages |
| `SharpCorePDF.Infrastructure` (slim path, includes the facade) | net10.0 / net11.0 | 0 NuGet package dependencies; brings `SharpCorePDF.Application` and `SharpCorePDF.Domain` as project packages only |
| `SharpCorePDF.Domain` | net10.0 / net11.0 | 0 dependencies |

`SharpCorePDF.Infrastructure` is therefore the zero-`Microsoft.Extensions` path for simple consumers:
`PdfTasks` and the whole merge/read/authoring/report engine work with only the BCL and the two lower
SharpCorePDF assemblies. `SharpCorePDF.DependencyInjection` remains the package that wires
`AddSharpCorePDF()` for hosts that already use `Microsoft.Extensions.DependencyInjection`.

## SharpCorePDF vs OpenNetPDF

| Aspect | SharpCorePDF (measured here) | OpenNetPDF 0.1.0 (from the comparison report) |
| --- | --- | --- |
| Package IDs | 5: `SharpCorePDF` meta + Domain, Application, Infrastructure, DependencyInjection | 2: `OpenNetPdf`, `OpenNetPdf.Layout` |
| Target frameworks | `net10.0` and `net11.0` | `net10.0` |
| NuGet dependencies of the entry/Core package | meta: 0 direct, 4 transitive `Microsoft.Extensions.*` on net10.0 and 0 on net11.0; slim `SharpCorePDF.Infrastructure`: 0 on both | Core: 0 NuGet dependencies |
| Assembly packages | 4 (one per layer), separate public API snapshots | 2 |
| `.nupkg` size | 2,946,742 B across all 5 (largest `SharpCorePDF.Infrastructure` 2,011,309 B) | not measured in this run; see the comparison report for its feature scope |
| Public API snapshot entries / types | 4,360 / 325 | not measured here (its API is much smaller; see report §6–§7) |
| Trimming / AOT | `IsTrimmable=true`, `IsAotCompatible=true` on all four assemblies; `examples/SharpCorePDF.AotSmoke` published with `PublishAot` and run in CI | not measured here |
| Test/validator evidence | `dotnet test SharpCorePDF.slnx` on net10.0 and net11.0; qpdf/pikepdf, pypdf, pdfminer.six, MuPDF, PDFium, fontTools/OTS, veraPDF evidence in `docs/validation.md` | comparison report §"Project test evidence" (not re-run here) |

The honest reading: SharpCorePDF still has more packages (5 vs 2), two target frameworks rather than
one, and a larger public surface because it covers editing, signatures, forms, PDF/A, layout analysis
and rich reports. What this task improves is the entry experience without changing those package IDs:
the existing `SharpCorePDF` meta package is the one-install entry, and the existing
`SharpCorePDF.Infrastructure` package is now a true zero-`Microsoft.Extensions` slim path that also
carries the task facade. A single zero-dependency Core assembly like OpenNetPDF's would require
merging the four layer assemblies and breaking package/namespace/API compatibility, which is a major
version decision and was rejected for this minor release (see
[`docs/adr/0014-package-and-dependency-strategy.md`](adr/0014-package-and-dependency-strategy.md)).

## What to install for a common workflow

| Workflow | Install | API |
| --- | --- | --- |
| Merge PDFs + logo cover page (simple console/batch) | `SharpCorePDF` (one install) or `SharpCorePDF.Infrastructure` (slim, zero `Microsoft.Extensions`) | `SharpCorePDF.Facade.PdfTasks.MergeFilesAsync` with `PdfCoverPage` |
| Inspect metadata/page count or read selected-page text | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | `PdfTasks.InspectAsync` / `ReadTextAsync`, or the ports `IPdfInspector` / `IPdfContentReader` |
| Merge with per-source page selection, encryption, outlines or metadata policy | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | `MergePlan` + `IPdfMerger` |
| Register services in a host/DI container | `SharpCorePDF` (or `SharpCorePDF.DependencyInjection` with the layers) | `services.AddSharpCorePDF()` |
| Edit, sign, forms, PDF/A, layout analysis, rich report layout | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | Layer namespaces (`SharpCorePDF.Infrastructure.*`, ports) |
| Stream a large report to a stream or file | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | `PdfTasks.RenderReportAsync` / `RenderReportToFileAsync`, or `PdfReportLayout.RenderAsync` |
| Domain model only (no I/O, no engine) | `SharpCorePDF.Domain` | `MergePlan`, value objects, read models |

## Reproducible commands

```powershell
dotnet pack .\SharpCorePDF.slnx -c Release -o .\artifacts\packages
python .\docs\tools\footprint.py --packages .\artifacts\packages --markdown
```

The script reads the packed nuspec dependency groups, the `lib/` assembly sizes, the project
references and the public API snapshots; it fails when a package is missing. The transitive consumer
probe is a throwaway console project outside `src/` that references the packed `SharpCorePDF` package
from `artifacts\packages` and runs `dotnet list package --include-transitive` for both target
frameworks.

## Release and review guidance

- Re-run the commands above on every version bump and update this page (and the summary in
  [`docs/competitive-scoreboard.md`](competitive-scoreboard.md)) in the same commit as the version and
  `CHANGELOG.md`; record the version and date at the top of the table.
- A new public package ID, a new runtime dependency, a new target framework or a change to
  `IsTrimmable`/`IsAotCompatible` needs an issue and an ADR first, per `CONTRIBUTING.md` ("Changes that
  need an issue first") and the release checklist's footprint gate.
- The public API snapshots are the compile-time surface count; a large addition should be deliberate
  and listed in `PublicAPI.Unshipped.txt` in the same commit.
- Package IDs, namespaces and the five-package manifest in `publish.yml` stay unchanged for minor
  releases; see ADR-0014 before proposing a sixth package or a merged Core.
