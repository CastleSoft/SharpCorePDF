# 29. Quickstarts

Four task-focused paths with runnable examples. The full code and reproducible measurement links are in
[`docs/quickstarts.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/quickstarts.md);
run an example with `dotnet run --project .\examples\SharpCorePDF.Examples -c Release -- <name>`.

## Merge PDFs with a logo cover page

`SharpCorePDF.Facade.PdfTasks` (also available through the `SharpCorePDF` meta package and the
zero-`Microsoft.Extensions` `SharpCorePDF.Infrastructure` package) merges files behind an optional
cover in one call. The default `MaxFiles` limit is 100 input documents (the generated cover does not
count); fixed identity makes the output reproducible; cancellation stays `OperationCanceledException`.

```csharp
using SharpCorePDF.Facade;

var options = PdfFacadeOptions.Default.WithFixedIdentity(
    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
    "00112233445566778899AABBCCDDEEFF");

var result = await PdfTasks.MergeFilesAsync(
    ["summary.pdf", "appendix.pdf", "annex.pdf"],
    "combined.pdf",
    new PdfCoverPage
    {
        Title = "Monthly report",
        Body = "Merged with SharpCorePDF",
        LogoPath = "logo.png",
        Author = "Contoso",
    },
    options,
    cancellationToken);
```

The cover uses standard Helvetica faces (Windows-1252 text) and PNG, JPEG, BMP or GIF logos. Limits are
`MaxFiles = 100`, `MaxTotalPages = 100_000` and `MaxTotalInputBytes = 2 GiB` by default; raise one with
`options with { MaxFiles = 250 }`. Every refusal keeps its existing exception type and carries
`PdfLimitInfo` metadata (`LimitName`, `Stage`, actual/configured values, `Remedy`). The `facade-merge`
example demonstrates the workflow, reading the result back and a limit refusal. Chapter 9 covers the
metadata; [`docs/facade.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/facade.md)
explains when to move to the layered DI API.

## Read a large PDF with low memory

On this branch the seek-based reader is an explicit engine option (`PdfEngineOptions.UseSeekBasedRead =
true`); the facade enables it by default for `PdfTasks.InspectAsync` and `ReadTextAsync`
(`PdfFacadeOptions.LowMemoryReads = true`) and stays supported as an explicit override if a later
update makes the lazy path automatic.

```csharp
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure;

var options = PdfFacadeOptions.Default with
{
    EngineOptions = PdfEngineOptions.Default with
    {
        UseSeekBasedRead = true,
        MaxSourceBytes = 1024L * 1024 * 1024,
        MaxSeekReadBytes = 2L * 1024 * 1024 * 1024,
        SeekReadTimeout = TimeSpan.FromMinutes(2),
    },
};

var info = await PdfTasks.InspectAsync("large.pdf", options: options, cancellationToken: cancellationToken);
var text = await PdfTasks.ReadTextAsync("large.pdf", pages: "1", options: options, cancellationToken: cancellationToken);
```

Defaults: the full-read path refuses a source above 512 MiB `MaxSourceBytes`; the seek path bounds its
cache at 4 MiB, positioned reads at 1 GiB `MaxSeekReadBytes` and the read at 10 minutes
`SeekReadTimeout`, and is not bounded by `MaxSourceBytes`. Encrypted documents are refused by the seek
path (`PdfUnsupportedFeatureException`; the facade retries the full-read path automatically); non-seekable
streams and recovery-damaged tables fall back to the full-read path. Measured on .NET 11.0.1 (Arm64, 18
cores, workstation GC): a 600 MiB padded fixture inspects in 0.2 MB allocated / 7.0 ms and reads page
text in 0.3 MB / 8.1 ms, live heap 0.3 MB (`docs/measurements.md` §15). The `large-pdf` example shows
the options in code.

## Generate a large report

| Need | Backend | Evidence |
| --- | --- | --- |
| Builder post-processing, small/medium reports | `PdfReportLayout.Render(PdfDocumentBuilder)` | In-memory; 1,000-page statement ~117 MB builder allocation and 135.20 MB report-layout allocation |
| Large report to file/stream with bounded memory | `RenderAsync` / `PdfTasks.RenderReportToFileAsync` | Two-pass Flate 1,000-page statement: 775 KB handler allocation, 230.39 ms, 741,626 B output; 2,000 pages: 1,439 KB, 469.42 ms (`docs/measurements.md` §16) |
| `{pages}`, custom band/template painter, TOC or anchors | Streaming `Mode = Auto` (default) | Counting pass then emission pass; counting emits nothing and invokes no painter; single-pass refuses these before touching the destination |

```csharp
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
var headerStyle = new PdfTextStyle(helvetica, 14, leading: 18);
var bodyStyle = new PdfTextStyle(helvetica, 9, leading: 12);

var report = new PdfReportLayout(new PdfReportLayoutOptions
{
    PageSize = PdfPageSize.A4,
    Margins = PdfReportMargins.Uniform(36),
    Header = PdfReportBand.Text("Monthly statement", headerStyle),
    Footer = PdfReportBand.Text("Page {page} of {pages}", bodyStyle, PdfReportBandAlignment.Center),
});
report.AddParagraph("Statement of account", headerStyle);
report.AddParagraph("Line 1\\nLine 2", bodyStyle);
// Add more paragraphs, tables, rich flow or visual tables...
var streaming = new PdfReportStreamingOptions
{
    WriterOptions = new PdfStreamingWriterOptions
    {
        Authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = PdfContentCompression.Flate,
        },
        MaxPages = 10_000,
    },
    Mode = PdfReportStreamingMode.Auto,
    MaxPlanBytes = 16 * 1024 * 1024,
    MaxWork = 10_000_000,
    MaxResources = 1_024,
    Deadline = TimeSpan.FromSeconds(30),
};
await PdfTasks.RenderReportToFileAsync(report, "statement.pdf", streaming, cancellationToken);
```

Default report budgets are listed in [`docs/limits.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/limits.md).
Rich flow still allocates about 100 KB per page (102,468 KB handler allocation, 5.11 MB live for 1,000
pages) and styled visual tables about 450 KB per page (45,953 KB for 100 pages, 2.52 MB live) because
of transient per-page work; retained state is bounded by `MaxPlanBytes`, `MaxWork`, `MaxResources`,
`MaxPages`, the layout quotas and `MaxOutlines`. Navigation state (links, bookmarks, XMP) is retained
until completion (about 2.83 MB live for 1,000 links, 11 bookmarks and XMP). Flate trades CPU for smaller
output: the writer measured 81.50 ms / 285 KB handler allocation and 11,029,008 B uncompressed versus
171.10 ms / 512 KB and 715,315 B with Flate (`docs/measurements.md` §14, §16–§19). The
`streaming-report` example streams a multi-page statement (120 page groups) with a two-pass `{pages}`
footer.

## Choose the right package and API

| Workflow | Install | API |
| --- | --- | --- |
| Simple merge with logo cover, inspect, selected-page text, streaming report | `SharpCorePDF` (one install) or `SharpCorePDF.Infrastructure` (slim, zero NuGet dependencies) | `PdfTasks` facade |
| Merge with page selections, encryption, outlines, metadata policies | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | `MergePlan` + `IPdfMerger` |
| Host/DI registration | `SharpCorePDF` (or `SharpCorePDF.DependencyInjection` + layers) | `services.AddSharpCorePDF()` and ports |
| Edit, sign, forms, annotations, drawing, layout analysis, PDF/A, rich report authoring | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | Layered APIs |
| Domain model only | `SharpCorePDF.Domain` | `MergePlan`, value objects, read models |

Five package IDs stay supported; `SharpCorePDF.Infrastructure` has zero NuGet dependencies and carries the
facade, while `SharpCorePDF.DependencyInjection` is the only package with `Microsoft.Extensions.*`
references (none on net11.0 once the framework prunes them). Measured sizes, dependency graph and public
API counts are in [`docs/footprint.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/footprint.md).
