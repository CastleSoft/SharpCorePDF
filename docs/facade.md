# Task facade and the layered API

SharpCorePDF ships two ways to call the same engine:

- the **task facade** (`SharpCorePDF.Facade.PdfTasks`) for the common workflows — merge files with an
  optional generated cover page, inspect a document, extract selected-page text, and stream a large
  report;
- the **layered, dependency-injection-first API** (`MergePlan`, `IPdfMerger`, `IPdfInspector`,
  `IPdfContentReader`, `PdfDocumentBuilder`, `PdfReportLayout`, `IPdfDocumentEditor`, signing, PDF/A,
  forms, layout analysis and the rest).

The facade is additive and delegates every call to the existing services and engine. It does not
replace or simplify away the layered API, and installing it needs no new package: it lives in
`SharpCorePDF.Infrastructure` and is also available through the `SharpCorePDF` meta package.

## Choose in one minute

| You want to… | Use |
| --- | --- |
| Merge files or streams with an optional logo/text cover page | `PdfTasks.MergeFilesAsync`, `MergeFiles`, `MergeFilesToBytesAsync`, `MergeSourcesAsync` |
| Inspect metadata, page count and warnings of a PDF | `PdfTasks.InspectAsync` / `Inspect` |
| Extract text from selected pages | `PdfTasks.ReadTextAsync` / `ReadText` |
| Render a large report to a stream or file with bounded memory | `PdfTasks.RenderReportAsync` / `RenderReportToFileAsync` |
| Select pages per source, set encryption, outlines, page labels, metadata policy or a custom producer | `MergePlan` + `IPdfMerger` |
| Write bespoke pages or a cover with embedded fonts and custom drawing | `PdfDocumentBuilder` (then merge it) |
| Edit, sign, fill forms, archive to PDF/A, inspect layout/objects/fonts, or apply rich report layout | The layered API (`docs/api-map.md`) |
| Configure services once in a host/DI container | `AddSharpCorePDF()` and the ports (`docs/manual/src/10-dependency-injection.md`) |
| Use no `Microsoft.Extensions.*` packages at all | Install `SharpCorePDF.Infrastructure` and call `PdfTasks`, or construct the service classes directly |

## Merge files with a logo cover page

```csharp
using SharpCorePDF.Facade;

var options = PdfFacadeOptions.Default.WithFixedIdentity(
    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
    "00112233445566778899AABBCCDDEEFF");

var result = await PdfTasks.MergeFilesAsync(
    ["summary.pdf", "appendix.pdf", "annex.pdf"],
    "combined.pdf",
    cover: new PdfCoverPage
    {
        Title = "Monthly report",
        Subtitle = "Summary, appendix and annex",
        LogoPath = "logo.png",
        Author = "Contoso",
    },
    options: options,
    cancellationToken: cancellationToken);

Console.WriteLine($"{result.PageCount} pages, {result.OutputBytes} bytes, {result.Warnings.Count} warning(s)");
```

The generated cover is the first source, so the merged document takes its metadata (title, author,
subject) from the cover and its modification date from `PdfFacadeOptions.Authoring.CreationDate` when
`MergeOutput.ModificationDate` is unset. With a fixed creation date and document id the output is
reproducible byte for byte. The runnable version is the `facade-merge` example in
[`examples/SharpCorePDF.Examples/FacadeExamples.cs`](../examples/SharpCorePDF.Examples/FacadeExamples.cs).

The cover uses the standard Helvetica faces, so its text must be expressible in Windows-1252; a logo
is PNG, JPEG, BMP or GIF, supplied by path or bytes. For anything richer, build the cover with
`PdfDocumentBuilder` and add it as the first source of a `MergePlan` or `PdfTasks.MergeSourcesAsync`.

## Inspect and read selected pages

```csharp
var info = await PdfTasks.InspectAsync("report.pdf", cancellationToken: cancellationToken);
Console.WriteLine($"{info.PageCount} pages, title \"{info.Metadata.Title}\"");

var text = await PdfTasks.ReadTextAsync(
    "report.pdf",
    pages: "1-2",
    cancellationToken: cancellationToken);

foreach (var block in text.Items)
{
    Console.WriteLine($"page {block.PageNumber}: {block.Text}");
}
```

`InspectAsync` and `ReadTextAsync` enable the seek-based reader by default (`LowMemoryReads = true`),
so opening a large seekable file does not materialise it in memory. Set
`PdfFacadeOptions.LowMemoryReads = false` or pass `EngineOptions` to control the reader yourself. An
encrypted file read through the seek-based default falls back to the full-read path automatically; a
missing or wrong password is still reported by inspection (`IsReadable == false`,
`RequiresPassword == true`) and by the merge as `PdfEncryptionException`.

## Limits and errors

| Limit | Default | Applies to | Refusal |
| --- | --- | --- | --- |
| `PdfFacadeOptions.MaxFiles` | 100 input documents | Merge (the generated cover does not count) | `InvalidOperationException` naming the limit |
| `PdfFacadeOptions.MaxTotalPages` | 100,000 pages | Merge (including cover) and single-document inspect | `InvalidOperationException` naming the limit |
| `PdfFacadeOptions.MaxTotalInputBytes` | 2 GiB | Merge (including cover) and single-document inspect | `InvalidOperationException` naming the limit |
| `PdfEngineOptions.*` | see [`docs/limits.md`](limits.md) | Every operation | Existing engine exceptions (`PdfSourceFormatException`, `PdfReadLimitException`, …) |

Cumulative merge limits are checked while the sources are read, before any output is written. Raise
a limit with a `with` expression, for example
`PdfFacadeOptions.Default with { MaxFiles = 250 }`. A cancelled caller token surfaces as
`OperationCanceledException`, not as a limit refusal. Every quota refusal, including the facade limits,
carries machine-readable `PdfLimitInfo` metadata (`docs/limits.md`).

## When to move from the facade to the layered API

Move to the layered API when you need any of the following; the two styles can be mixed in one process
because both use the same engine and options:

- per-source page selection (`MergePlan.AddFile(path, pages: "2-4")`), passwords per source, primary
  source control, metadata policy, encryption, page labels or outline policy;
- editing an existing document, signing, PDF/A, forms, annotations, drawing, layout analysis or rich
  report authoring;
- registering services in an application host: `services.AddSharpCorePDF()` exposes the same merger,
  inspector and reader as DI ports;
- custom engine budgets or verifying output (`PdfEngineOptions`).

## Backwards compatibility

The facade adds types only. No existing package ID, namespace, type or member changes, and no runtime
dependency is added. `docs/adr/0013-task-oriented-facade.md` records the design and the alternatives;
`docs/footprint.md` records the package, dependency and API-surface measurements.
