# Upstream ClosedXML issue — optional font backend (M2a follow-up)

Filed 2026-12-14 as [ClosedXML/ClosedXML#2921](https://github.com/ClosedXML/ClosedXML/issues/2921):
*"Make the SixLabors.Fonts font backend optional, so a custom IXLGraphicEngine does not pull it in"*.

The investigation behind it is the M2a section of [dependencies.md](./dependencies.md). The issue was opened
after the M2 decision gate (T023) so the upstream option is a real thread rather than a paragraph; it does not
change the decision: M2b (`DocumentFormat.OpenXml`) remains the recommended path until upstream answers. The
filed text is kept here so the proposal can be re-read without depending on GitHub.

## Filed text

**Do you want to request a *feature* or report a *bug*?**

- [ ] Bug
- [x] Feature
- [ ] Question

**Did you test against the latest CI build?**

- [x] Yes — against the latest NuGet release, 0.105.1, and `develop`'s `ClosedXML/ClosedXML.csproj`

**Version of ClosedXML**

0.105.1

**What is the current behavior?**

`ClosedXML.csproj` declares `SixLabors.Fonts` unconditionally (`<PackageReference Include="SixLabors.Fonts"
Version="1.0.0" />` on `develop`; the 0.105.1 package constrains it to `[1.0.0,3.0.0)`). `DefaultGraphicEngine`
uses it for every measurement (`GetTextWidth`, `GetTextHeight`, `GetMaxDigitWidth`, `GetDescent`, `GetGlyphBox`)
and for the embedded Carlito faces.

`LoadOptions.GraphicEngine` lets a consumer replace the engine at run time, but the package reference stays: a
consumer that implements its own `IXLGraphicEngine` (for example over a font stack it already ships) still
restores, publishes and lists `SixLabors.Fonts` in its SBOM. The only ways to remove it today are `ExcludeAssets`
tricks or a fork, neither of which is a supported answer.

**What is the expected behavior or new feature?**

An opt-out for the default font backend, so a consumer that supplies its own `IXLGraphicEngine` neither
restores nor publishes `SixLabors.Fonts`. Possible shapes, for maintainers to choose:

1. Move the SixLabors-backed engine (and its embedded Carlito faces) into a companion package — for example
   `ClosedXML.GraphicEngine.SixLabors` — and let the core `ClosedXML` package depend only on
   `IXLGraphicEngine`. Consumers who want the default engine add the companion package; nothing changes for them
   beyond one package reference.
2. Keep a single package but make the dependency optional. A lazy engine would not remove the NuGet dependency,
   so the package graph itself has to lose it for this to answer the request.
3. Any other packaging you prefer that keeps restore/publish/SBOM clean when a custom engine is supplied.

I can prepare a PR for option 1 if you are open to it; per CONTRIBUTING I am starting with this issue before a
large packaging change.

**Is this a regression from the previous version?**

No — a packaging change request. Related: #2210 (transitive references / `PrivateAssets`), #2844
(SixLabors.Fonts 3.0.0 breaking change).

## Reproducibility

**Code to reproduce problem:**

```csharp
// .NET 10/11 console app with ClosedXML 0.105.1
// dotnet list package --include-transitive
//   ClosedXML 0.105.1
//   └─ SixLabors.Fonts 1.0.0
var options = new LoadOptions
{
    GraphicEngine = new MyGraphicEngine(), // implements IXLGraphicEngine without SixLabors.Fonts
};
using var workbook = new XLWorkbook(options);
// the restore graph and `dotnet publish` output still contain SixLabors.Fonts
```

- [ ] I attached a sample spreadsheet. (not applicable — this is about the dependency graph)
