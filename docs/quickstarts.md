# Task-focused quickstarts

Four short paths for the workflows most callers actually start with. Every code snippet is backed by a
runnable example in [`examples/SharpCorePDF.Examples`](../examples/SharpCorePDF.Examples) — run one with
`dotnet run --project .\examples\SharpCorePDF.Examples -c Release -- <name>`.

- [1. Merge PDFs with a logo cover page](#1-merge-pdfs-with-a-logo-cover-page)
- [2. Read a large PDF with low memory](#2-read-a-large-pdf-with-low-memory)
- [3. Generate a large report](#3-generate-a-large-report)
- [4. Choose the right package and API](#4-choose-the-right-package-and-api)

## 1. Merge PDFs with a logo cover page

Backed by the `facade-merge` example. The task facade from issue #82 merges any number of files behind
an optional generated cover page in one call; the default limit is **100 input documents** per merge
(the generated cover does not count) and the workflow was tested at the 100-file boundary.

```csharp
using SharpCorePDF.Facade;

var options = PdfFacadeOptions.Default.WithFixedIdentity(
    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
    "00112233445566778899AABBCCDDEEFF");

var cover = new PdfCoverPage
{
    Title = "Monthly report",
    Subtitle = "Summary, appendix and annex",
    Body = "Merged with SharpCorePDF",
    LogoPath = "logo.png",
    Author = "Contoso",
};

var result = await PdfTasks.MergeFilesAsync(
    ["summary.pdf", "appendix.pdf", "annex.pdf"],
    "combined.pdf",
    cover,
    options,
    cancellationToken);

Console.WriteLine($"{result.PageCount} pages, {result.OutputBytes} bytes, {result.Warnings.Count} warning(s)");
```

- **Deterministic metadata.** `WithFixedIdentity(creationDate, documentId)` sets `CreationDate` and
  `DocumentId` for the generated cover and supplies the merge's `ModificationDate` when
  `PdfFacadeOptions.MergeOutput.ModificationDate` is unset, so repeated runs produce identical bytes.
  Without a fixed date the current time is used. The merged document takes its document information from
  the cover because the cover is the first source.
- **Cancellation.** Pass a `CancellationToken` as the last argument (the example runs under Ctrl+C in
  `Program.cs`). Cancellation surfaces as `OperationCanceledException` and carries no limit metadata;
  partial output must be discarded, so write to a temporary file and move it into place for an atomic
  publish (Chapter 9 of the manual).
- **Limits.** `PdfFacadeOptions` defaults to `MaxFiles = 100`, `MaxTotalPages = 100_000` and
  `MaxTotalInputBytes = 2 GiB`; the page and byte limits include the generated cover. Raise one with a
  `with` expression, for example `PdfFacadeOptions.Default with { MaxFiles = 250 }`. A refusal keeps
  `InvalidOperationException` and carries `PdfLimitInfo` metadata:

```csharp
try
{
    await PdfTasks.MergeFilesAsync(paths, destination, cover, options, cancellationToken);
}
catch (Exception exception) when (PdfLimitInfo.TryGet(exception, out var limit))
{
    Console.Error.WriteLine($"{limit!.LimitName} ({limit.Stage}): {limit}");
    Console.Error.WriteLine(limit.Remedy);
}
```

- **Cover content.** The cover is written with `PdfDocumentBuilder` using the standard Helvetica faces
  (Windows-1252 text) and supports PNG, JPEG, BMP or GIF logos via `LogoPath` or `LogoBytes`; set
  `LogoX`/`LogoY`/`LogoWidth`/`LogoHeight` for placement. For embedded fonts, custom drawing or a cover
  built with the layered API, build it with `PdfDocumentBuilder` and merge it as the first source of a
  `MergePlan` or `PdfTasks.MergeSourcesAsync`.
- **Errors.** Missing files surface as `IOException`, unreadable sources as `PdfSourceFormatException`,
  encrypted sources as `PdfEncryptionException` (merge with `MergePlan` and a password if needed), plan
  errors as `MergePlanValidationException`, all with the existing exception compatibility. The full
  budget list is in [`docs/limits.md`](limits.md).
- **Full API guide.** [`docs/facade.md`](facade.md) explains when to stay on the facade and when to use
  the layered DI API.

## 2. Read a large PDF with low memory

Backed by the `large-pdf` example. On this branch the seek-based reader is an explicit opt-in on the
engine (`PdfEngineOptions.UseSeekBasedRead = true`); the task facade enables it by default
(`PdfFacadeOptions.LowMemoryReads = true`) for `InspectAsync` and `ReadTextAsync`. The explicit option
remains supported as an override, including when a later update makes the automatic lazy path the
default.

```csharp
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure;

var options = PdfFacadeOptions.Default with
{
    LowMemoryReads = true,
    EngineOptions = PdfEngineOptions.Default with
    {
        UseSeekBasedRead = true,
        MaxSourceBytes = 1024L * 1024 * 1024,     // full-read fallback budget
        MaxSeekReadBytes = 2L * 1024 * 1024 * 1024, // positioned-read budget
        SeekReadTimeout = TimeSpan.FromMinutes(2),
    },
};

var info = await PdfTasks.InspectAsync("large.pdf", options: options, cancellationToken: cancellationToken);
var text = await PdfTasks.ReadTextAsync("large.pdf", pages: "1", options: options, cancellationToken: cancellationToken);
```

Without the facade, construct the reader with the same options:

```csharp
var reader = new PdfDocumentReader(PdfEngineOptions.Default with { UseSeekBasedRead = true });
var info = await reader.ReadAsync("large.pdf", File.OpenRead("large.pdf"), null, cancellationToken);
```

- **Default limits and how to raise them.**
  - Full-read path: `MaxSourceBytes` defaults to **512 MiB** and refuses a larger source before parsing
    (`PdfSourceFormatException`, `LimitName = MaxSourceBytes`). Raise it or use the seek path.
  - Seek path: `SeekCacheBytes` defaults to **4 MiB** (bounded 64 KiB page cache, independent of file
    size); `MaxSeekReadBytes` defaults to **1 GiB** of positioned reads and `SeekReadTimeout` to
    **10 minutes**. Exceeding either throws `PdfReadLimitException` with `LimitName =
    MaxSeekReadBytes` or `SeekReadTimeout`; raise the option or read through the full path.
  - No `MaxSourceBytes` cap applies while the seek path serves the document: it reads the trailer, page
    tree and requested objects through positioned reads, not the whole file.
- **Measured behaviour** ([`docs/measurements.md`](measurements.md) §15, .NET 11.0.1, Arm64 18 cores,
  workstation GC, one process, median of three rounds):
  - 100 MiB padded `SafeWebCore.pdf`: open + inspect allocated **0.9 MB** in 8.3 ms on the seek path
    versus 100.1 MB in 284.4 ms on the default byte-array path; seek text of page 1 allocated 2.6 MB vs
    103.7 MB.
  - 600 MiB padded text fixture (larger than the default 512 MiB `MaxSourceBytes`, so the default path
    refuses it): seek open + inspect **0.2 MB** in 7.0 ms; seek text of page 1 **0.3 MB** in 8.1 ms and
    last page 0.3 MB in 6.8 ms; live heap after GC 0.3 MB, peak working set 37.2 MB including the
    runtime and harness.
- **Caveats.** Timings are same-machine evidence, not a cross-machine benchmark; managed allocation is not
  RSS. The seek path needs a readable, seekable stream; a non-seekable stream and a recovery-damaged
  cross-reference fall back to the full-read path when it fits `MaxSourceBytes`. Encrypted documents are
  refused by the seek path with `PdfUnsupportedFeatureException` (the facade retries the full-read path
  automatically); construct the reader without `UseSeekBasedRead` for them. The full-read path remains
  the default for merges unless `EngineOptions.UseSeekBasedRead` is set, and the reader's own budgets
  still apply.

## 3. Generate a large report

Backed by the `streaming-report` example. `PdfReportLayout` has two backends that share the same report
model and produce byte-identical output where both support the feature set.

| You need… | Use | Memory and behaviour |
| --- | --- | --- |
| A small/medium report, or post-processing of the builder (XMP, outline edits, imported pages, direct canvas work) | `report.Render(PdfDocumentBuilder.Create(...))` / `PdfDocumentBuilder` | In-memory: the builder holds every page and its drawing operations. Measured for the 1,000-page statement: about 117 MB builder allocation (`docs/measurements.md` §8/§16) and 135.20 MB median report-layout allocation (comparison report); rich flow and styled visual tables cost more. |
| A large report to a file or stream with bounded memory | `PdfReportLayout.RenderAsync(stream, options, ct)` or `PdfTasks.RenderReportToFileAsync(report, path, options, ct)` | Forward-only `PdfStreamingDocumentWriter`; bounded buffers, backpressure, quotas and deadline. Measured two-pass Flate: 1,000-page statement **775 KB** handler allocation in 230.39 ms, 741,626 B output; 2,000 pages 1,439 KB in 469.42 ms. The 1,000-page mixed rich-flow report allocated 102,468 KB (~100 KB/page, live 5.11 MB); a 100-page styled visual table allocated 45,953 KB (~450 KB/page, live 2.52 MB) (`docs/measurements.md` §16, §18, §19). |
| Total-page-dependent footer/band/template or a table of contents/anchors | Streaming with `Mode = Auto` (default) | `Auto` runs a counting pass and then an emission pass when `{pages}`, a custom band callback, a template painter, a TOC or an anchor needs the final page count. The counting pass emits nothing and invokes no painters. The emission must be deterministic and replayable; a mismatch fails. |
| A report known to need no total page count and the least work | Streaming with `Mode = SinglePass` | One pass; `SinglePass` refuses a total-dependent band/template/TOC/anchor **before touching the destination**. On a destination that fails or is cancelled mid-emission, partial bytes must be discarded. |

```csharp
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

var body = new PdfTextStyle(PdfTypeface.Standard(StandardFont.Helvetica), 9, leading: 12);
var heading = new PdfTextStyle(PdfTypeface.Standard(StandardFont.Helvetica), 14, leading: 18);

var report = new PdfReportLayout(new PdfReportLayoutOptions
{
    PageSize = PdfPageSize.A4,
    Margins = PdfReportMargins.Uniform(36),
    Header = PdfReportBand.Text("Monthly statement", heading),
    Footer = PdfReportBand.Text("Page {page} of {pages}", body, PdfReportBandAlignment.Center),
});

for (var page = 1; page <= 120; page++)
{
    report.AddParagraph($"Statement page {page}", heading);
    report.AddParagraph(
        string.Join("\n", Enumerable.Range(1, 35).Select(line => $"Line {line:00} of account 1234567890 amount {line * 1.25:0.00}")),
        body);
}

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
        MaxPageContentBytes = 16 * 1024 * 1024,
    },
    Mode = PdfReportStreamingMode.Auto, // two-pass because the footer uses {pages}
    Metadata = new PdfMetadata { Title = "Streaming report quickstart", Author = "Contoso" },
    MaxPlanBytes = 16 * 1024 * 1024,
    MaxWork = 10_000_000,
    MaxResources = 1_024,
    Deadline = TimeSpan.FromSeconds(30),
};

await PdfTasks.RenderReportToFileAsync(report, "statement.pdf", streaming, cancellationToken);
```

- **Compression versus CPU.** Flate shrinks the 1,000-page streaming statement from **11,029,008 B** to
  **715,315 B** (report layout output 741,626 B), at the cost of slower writes: the writer row measured
  81.50 ms/285 KB handler allocation uncompressed versus 171.10 ms/512 KB with Flate
  (`docs/measurements.md` §14, §16). Compression does not change the page model or determinism when
  `CreationDate` and `DocumentId` are fixed.
- **Quotas and memory caveats.** Defaults: `MaxPages = 100_000`, `MaxPageContentBytes = 16 MiB`,
  `MaxLinks = 100_000`, `MaxOutlines = 10_000`, `MaxOutlineDepth = 8`, `MaxXmpBytes = 16 MiB` on the
  writer; `MaxPages = null`, `MaxNestingDepth = 16`, `MaxListItems = 100_000`, `MaxFootnotes = 1_000`,
  `MaxFootnotesPerPage = 50`, `MaxTocEntries = 10_000`, `MaxColumns = 16` on the layout; `MaxPlanBytes =
  16 MiB`, `MaxWork = 10_000_000` placed lines, `MaxResources = 1_024`, `Deadline = null` on the
  streaming report. Rich flow (~100 KB/page) and styled visual tables (~450 KB/page) still allocate
  per-page working garbage even though retained state is bounded; `MaxPlanBytes` bounds plan state, not
  transient page work. Links, bookmarks and XMP retain navigation state until completion (about 2.83 MB
  live for 1,000 links, 11 bookmarks and XMP; `docs/measurements.md` §17).
- **Ownership and failure.** `RenderAsync` leaves the destination open only with
  `WriterOptions.LeaveOpen = true`; the output is not a valid PDF until the call completes successfully.
  `PdfTasks.RenderReportToFileAsync` owns the file stream, flushes it and keeps the writer's
  `LeaveOpen` behaviour internal. Cancellation surfaces as `OperationCanceledException` (no limit
  metadata); the deadline surfaces as `TimeoutException` with `LimitName = Deadline` metadata; a quota
  refusal keeps `InvalidOperationException` with its `PdfLimitInfo` (see [`docs/limits.md`](limits.md)).
- **Visual/rich flows.** Styled tables, templates, composition blocks, rich flow, links, outlines and XMP
  are supported by both backends and are byte-identical where both support the feature set (rich flow
  with navigation is semantically equal rather than byte-identical because of navigation object order).
  The complete model is in Chapter 28 of the manual and [`docs/measurements.md`](measurements.md)
  §18–§21.

## 4. Choose the right package and API

| What you are building | Install | API |
| --- | --- | --- |
| Simple console/batch merge with optional logo cover, inspect, selected-page text, or streaming report | `SharpCorePDF` (one install) or `SharpCorePDF.Infrastructure` (slim path with **zero NuGet dependencies** and no `Microsoft.Extensions.*`) | `SharpCorePDF.Facade.PdfTasks` (`MergeFilesAsync`, `InspectAsync`, `ReadTextAsync`, `RenderReportToFileAsync`) |
| Merge with per-source page selection, passwords, encryption, outlines, page labels or metadata policy | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | `MergePlan` + `IPdfMerger`, or `PdfTasks.MergeSourcesAsync` |
| Register in a host/DI container and resolve ports | `SharpCorePDF` (or `SharpCorePDF.DependencyInjection` plus layers) | `services.AddSharpCorePDF(...)`, `IPdfMerger`, `IPdfInspector`, `IPdfContentReader`, … |
| Edit, sign, forms, annotations, drawing, layout analysis, PDF/A, rich report authoring | `SharpCorePDF` or `SharpCorePDF.Infrastructure` | The layered `SharpCorePDF.Infrastructure.*` and port APIs (see `docs/api-map.md`) |
| Domain model only, no I/O and no engine | `SharpCorePDF.Domain` | `MergePlan`, `PdfMetadata`, value objects, read models |

- **Facade or DI?** The facade delegates every call to the same merger, inspector, reader, authoring
  builder and streaming writer; it never forks the engine. Use it for the four simple workflows; move to
  the layered API (in the same process if you like) when you need options it does not expose. There is
  no need to choose one for the whole application. See [`docs/facade.md`](facade.md).
- **When streaming is needed.** Stream when the report or input is large enough that materialising it
  would dominate memory, when the destination is a response/pipe that should receive bytes
  incrementally, or when you need explicit quotas/deadline on generation. For a large existing PDF, use
  the seek-based read path (`UseSeekBasedRead`, facade low-memory default) rather than the full-read
  default. Streaming does not replace the builder when you need to post-process a builder or draw on
  its canvas directly.
- **Packages and footprint.** Five package IDs stay supported: `SharpCorePDF` (meta, one install),
  `SharpCorePDF.Domain`, `.Application`, `.Infrastructure` (engine + facade, zero NuGet dependencies) and
  `.DependencyInjection` (the only package with `Microsoft.Extensions.*` references; none on net11.0
  after framework pruning). Measured sizes, dependency graph, public API counts and reproducible
  commands are in [`docs/footprint.md`](footprint.md); the decision is
  [`docs/adr/0014-package-and-dependency-strategy.md`](adr/0014-package-and-dependency-strategy.md).
