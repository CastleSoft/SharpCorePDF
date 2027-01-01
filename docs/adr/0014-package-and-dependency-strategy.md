# 0014. Package and dependency simplification strategy

- **Status:** Accepted
- **Recorded:** 2027-01-01

## Context

Issue #83 asks whether SharpCorePDF can simplify its package and dependency footprint without breaking
anything. The library ships five package IDs (`SharpCorePDF` meta, `.Domain`, `.Application`,
`.Infrastructure`, `.DependencyInjection`) on `net10.0` and `net11.0`. OpenNetPDF ships two packages
with a zero-NuGet-dependency Core on `net10.0`. The 1.14.0 comparison report (§6–§7) identified the
five-package + transitive `Microsoft.Extensions.*` install as adoption friction for small consumers.

The constraints for this release are hard: no package removals or renames, no breaking changes to the
existing five package IDs, namespaces or public APIs, no new runtime dependencies, and the DI-first API
stays first-class.

## Inventory and measurements

Measured on 2027-01-01 from `dotnet pack .\SharpCorePDF.slnx -c Release -o .\artifacts\packages` and
`docs/tools/footprint.py`; the full tables are in [`docs/footprint.md`](../footprint.md).

| Package | NuGet dependencies net10.0 | NuGet dependencies net11.0 | Consequence |
| --- | --- | --- | --- |
| `SharpCorePDF` (meta) | 0 direct; 4 transitive `Microsoft.Extensions.*` via DependencyInjection | 0 (framework-pruned) | one-install entry; transitive `Microsoft.Extensions.*` cost only on net10.0 |
| `SharpCorePDF.Domain` | 0 | 0 | zero-dependency domain model |
| `SharpCorePDF.Application` | 0 | 0 | depends on Domain only |
| `SharpCorePDF.Infrastructure` | 0 | 0 | zero-`Microsoft.Extensions` engine; now also carries the `SharpCorePDF.Facade` namespace (`PdfTasks`, `PdfCoverPage`, `PdfFacadeOptions`) |
| `SharpCorePDF.DependencyInjection` | 3 direct (`Configuration.Abstractions`, `DependencyInjection.Abstractions`, `Options` 11.0.1; `Primitives` transitive) | 0 | the only package with `Microsoft.Extensions.*` references; only needed for `AddSharpCorePDF()` |

Totals: 5 packages; 4 assembly packages with separate public API snapshots; 2,738,662 bytes of
`.nupkg` across the five; 3 distinct direct NuGet dependency ids (4 including `Primitives`) all on the
net10.0 leg of DependencyInjection; 322 public types and 4,286 public API snapshot entries. All four
assemblies set `IsTrimmable` and `IsAotCompatible`; `examples/SharpCorePDF.AotSmoke` proves Native AOT
publish in CI.

## Options evaluated

1. **Keep the five package IDs and boundaries; make the existing packages the simple path (chosen).**
   The `SharpCorePDF` meta package is already a one-install entry, and `SharpCorePDF.Infrastructure`
   already has zero NuGet dependencies and transitively brings only Domain and Application. Adding
   the task facade (ADR-0013) to `SharpCorePDF.Infrastructure` gives a zero-`Microsoft.Extensions`
   simple API with no new package ID, assembly, publication entry or package-validation baseline.
   Callers who want the facade install `SharpCorePDF` (one line) or `SharpCorePDF.Infrastructure`
   (slim); callers who use DI still install `SharpCorePDF` and call `AddSharpCorePDF()`.
2. **Add a sixth `SharpCorePDF.Facade` / `SharpCorePDF.Tasks` package (rejected).** It would raise the
   package count to six (moving away from OpenNetPDF's two) and add a new package ID to the trusted
   publishing policy, `publish.yml`, symbol package list, release checklist and package-validation
   baseline. The slim dependency graph it offers is already available from
   `SharpCorePDF.Infrastructure`, so the extra package buys nothing.
3. **Create a zero-dependency single Core package and merge the layers (rejected for this release).**
   That is the closest match to OpenNetPDF's two-package layout, but it would remove or rename
   existing package IDs/assemblies, break `AddSharpCorePDF()` and the public API snapshots, and erase
   the layering that lets Domain stay dependency-free and Application stay engine-agnostic. It needs a
   major version and a separate migration plan, not a minor-release simplification.
4. **A configuration-free path without `Microsoft.Extensions.*` (accepted additively).** The facade in
   `SharpCorePDF.Infrastructure` and direct construction of the service classes already provide a
   configuration-free path with zero `Microsoft.Extensions.*` transitive dependencies; no new package is
   needed. Consumers using `SharpCorePDF` on net11.0 already get 0 `Microsoft.Extensions.*` transitive
   packages because the framework provides them.
5. **Move `Microsoft.Extensions.*` out of DependencyInjection or remove the package (rejected).** The
   three abstractions are what `AddSharpCorePDF()` and configuration binding are built on; removing
   them breaks the DI contract. They are confined to one package and one target framework's dependency
   group, and callers who do not use DI do not need that package.

## Decision

Keep the five package IDs, namespaces, assemblies and existing public APIs unchanged. Adopt option 1:
the `SharpCorePDF` meta package stays the one-install entry; `SharpCorePDF.Infrastructure` is the
documented zero-`Microsoft.Extensions` slim path and now carries the task facade; the
`DependencyInjection` package remains the only package with `Microsoft.Extensions.*` references. No
new package, no new runtime dependency and no move of existing types between assemblies.

Measure the footprint with `docs/tools/footprint.py` on every release and in review when a dependency
or public API changes, and update `docs/footprint.md` and the scoreboard summary.

## Consequences

- Backward compatibility: all five package IDs, namespaces, public API snapshots and
  `AddSharpCorePDF()` are preserved; every change is additive and listed in `PublicAPI.Unshipped.txt`.
- Package selection is documented in `docs/footprint.md` and [`docs/facade.md`](../facade.md):
  `SharpCorePDF` for a single install, `SharpCorePDF.Infrastructure` for a slim facade/engine without
  `Microsoft.Extensions.*`, `SharpCorePDF.Domain` for the model only, and `SharpCorePDF.DependencyInjection`
  only when the host uses DI/configuration.
- A single zero-dependency Core assembly remains a possible major-version direction; it is not done
  here, and the measurement script makes the cost of any future package/API growth visible first.
