# Resource limits, quota errors and metadata

SharpCorePDF refuses work past a configured resource limit with the same exception type, base class
and message it always used, and now attaches machine-readable `PdfLimitInfo` metadata to every quota
refusal. This page is the complete inventory (epic #72, issue #84); [`docs/adr/0015-uniform-resource-limit-metadata.md`](adr/0015-uniform-resource-limit-metadata.md)
records the design decision.

## Reading the metadata

```csharp
using SharpCorePDF.Domain.Exceptions;

try
{
    await merger.MergeToFileAsync(plan, destination, cancellationToken);
}
catch (PdfException exception) when (exception.Limit is { } limit)
{
    // LimitName matches a PdfLimitNames constant, for example MaxSourceBytes or MaxPages.
    Console.Error.WriteLine(
        $"{limit.LimitName} at {limit.Stage}: actual {limit.ActualValue} {limit.Unit}, limit {limit.ConfiguredLimit} {limit.Unit}");
    Console.Error.WriteLine(limit.Remedy);
}
```

For any exception, including the `InvalidOperationException` and `TimeoutException` thrown by the
streaming writer, report renderer and facade:

```csharp
try
{
    await layout.RenderAsync(destination, streamingOptions, cancellationToken);
}
catch (Exception exception) when (PdfLimitInfo.TryGet(exception, out var limit))
{
    Console.WriteLine($"{limit!.LimitName} refused at {limit.Stage} (operation: {limit.Operation})");
    Console.WriteLine(limit); // e.g. "MaxResources (report.stream): actual 2 resources, limit 1 resources"
}
```

- `LimitName` is a constant in `PdfLimitNames` and equals the configuring option name.
- `Stage` is a constant in `PdfLimitStages` and says which path enforced it. Two option names are shared
  by different paths (`MaxPages` and `MaxNestingDepth`); `Stage` disambiguates them.
- `ActualValue` and `ConfiguredLimit` are in `Unit` when known (`bytes`, `pages`, `items`, `levels`,
  `links`, `bookmarks`, `entries`, `footnotes`, `columns`, `resources`, `files`, `milliseconds`);
  values that are not known are `null`.
- `Operation`, `SourceName` and `Remedy` add context and a suggested way to raise or avoid the limit.
- `PdfLimitInfo.Attach(exception, info)` attaches metadata in place. `PdfLimitInfo.Get(exception)` and
  `PdfLimitInfo.TryGet(exception, out info)` retrieve it for any exception.
- For compatibility, `Attach` also populates the legacy `Exception.Data["LimitName"]` and
  `Exception.Data["LimitValue"]` keys (when a configured limit is present). Refusals of the runtime
  array cap keep the documented `LimitName = "Array.MaxLength"` rather than a `PdfLimitNames` constant.

**Cancellation, deadline and quota are distinct.** A cancelled `CancellationToken` surfaces as
`OperationCanceledException` with no limit metadata. The streaming report `Deadline` is a timeout: it
surfaces as `TimeoutException` with `LimitName = Deadline`, `Stage = report.stream`, `Unit =
milliseconds`, `ActualValue` = elapsed milliseconds and `ConfiguredLimit` = deadline milliseconds.
Quota refusals keep their existing exception types: `PdfSourceFormatException` for read limits,
`PdfReadLimitException` for seek budgets, `InvalidOperationException` for writer/report/facade limits.

## Inventory: read path (`PdfEngineOptions`)

| LimitName | Option / default | Unit | Enforced at | Stage | Exception | Metadata values |
| --- | --- | --- | --- | --- | --- | --- |
| `MaxSourceBytes` | `PdfEngineOptions.MaxSourceBytes`, 512 MiB (536,870,912 bytes) | bytes | `PdfByteReader.ReadAllAsync` (known length, owned array, unknown-length stream) and `PdfDocumentOpener` full-read fallback | `read.source` | `PdfSourceFormatException` | `ActualValue` = document or observed stream bytes; `ConfiguredLimit` = limit; `Operation` = `open document`, `read document` or `open document through the full-read fallback`; `SourceName`; `Remedy` suggests raising the limit or enabling `UseSeekBasedRead` |
| `MaxDecodedStreamBytes` | `PdfEngineOptions.MaxDecodedStreamBytes`, 128 MiB (134,217,728 bytes) | bytes | `PdfFilters.DecodedTooLarge` for Flate, LZW and RunLength stream decode (content, forms, object streams, xref streams, font programs) | `read.decode` | `PdfSourceFormatException` | `ActualValue` = decoded bytes observed when the stream crossed the limit; `ConfiguredLimit`; `Operation` = `decode a Flate stream`, `decode an LZW stream` or `decode a RunLength stream`; `SourceName` |
| `MaxNestingDepth` | `PdfEngineOptions.MaxNestingDepth`, 64 | levels | `PdfObjectParser.ParseObject` when parsing arrays/dictionaries | `read.parse` | `PdfSourceFormatException` | `ActualValue` = depth reached; `ConfiguredLimit` = limit; `Operation` = `parse object`; `SourceName` |
| `MaxPagesPerSource` | `PdfEngineOptions.MaxPagesPerSource`, 100,000 | pages | `PdfPageTree` page tree walk (enforced since issue #84; previously only validated) | `read.pages` | `PdfSourceFormatException` | `ActualValue` = page count that would exceed the limit; `ConfiguredLimit` = limit; `Operation` = `walk page tree`; `SourceName` |
| `MaxSeekReadBytes` | `PdfEngineOptions.MaxSeekReadBytes`, 1 GiB (1,073,741,824 bytes) | bytes | `PdfSeekSource.CheckLimits` positioned reads | `read.seek` | `PdfReadLimitException` | `ActualValue` = bytes read + requested; `ConfiguredLimit`; `Operation` = `read positioned range`; `SourceName`; existing `Detail` unchanged |
| `SeekReadTimeout` | `PdfEngineOptions.SeekReadTimeout`, 10 minutes (600,000 ms) | milliseconds | `PdfSeekSource.CheckLimits` wall-clock deadline | `read.seek` | `PdfReadLimitException` | `ActualValue` = elapsed milliseconds (rounded up); `ConfiguredLimit` = timeout milliseconds; `Operation` = `read positioned range`; `SourceName`; existing `Detail` unchanged |
| `MaxFormPaintsPerPage` | `PdfEngineOptions.MaxFormPaintsPerPage`, 100,000; fixed form content budget 256 MiB (268,435,456 bytes) per page and 16 MiB form cache | paints / bytes | `PdfFormBudget` while reading content and images | — | **No exception**: page read stops and adds `PdfWarningKind.FormPaintLimitExceeded`; `PdfLimitNames.MaxFormPaintsPerPage` is available for matching | Warning has no `PdfLimitInfo`; the page content read before the limit is returned |
| `MaxInlineContentBytes` | `PdfEngineOptions.MaxInlineContentBytes`, 256 KiB (262,144 bytes; 0 = metadata only) | bytes | `ImageWalker` / image/embedded-file read model payloads | — | **No exception**: `Data` is `null`, `IsBuffered` is `false`, `ByteLength` stays truthful and the copy route retrieves the payload | `PdfLimitNames.MaxInlineContentBytes` is available; this is a budget, not a refusal |
| `SeekCacheBytes` | `PdfEngineOptions.SeekCacheBytes`, 4 MiB (4,194,304 bytes) | bytes | `PdfDocumentBuffer` bounded page cache (64 KiB pages) | — | None; it bounds cache memory, not accepted input | Not a quota refusal; validated between 64 KiB and 256 MiB |

Warning-only depth limits that are not refusals: the page tree deeper than `MaxNestingDepth`
(`PdfWarningKind.PageTreeTooDeep`), content operands nested past `MaxNestingDepth`
(`PdfWarningKind.ContentNestingTooDeep`), form field trees past `MaxNestingDepth`
(`PdfWarningKind.FormFieldTreeTooDeep` / `PdfSignatureProblemKind.FormFieldTreeTooDeep`) and merge
bookmark guards (`PdfWarningKind.BookmarksTruncated`, 100,000 items / 256 levels in
`PdfMergeEngine.Outlines`). They are documented here so the inventory is complete; none throws.

## Inventory: write and streaming path (`PdfStreamingWriterOptions`)

| LimitName | Option / default | Unit | Enforced at | Stage | Exception | Metadata values |
| --- | --- | --- | --- | --- | --- | --- |
| `MaxPages` | `PdfStreamingWriterOptions.MaxPages`, 100,000 | pages | `PdfStreamingDocumentWriter.BeginPage` | `write.stream` | `InvalidOperationException` | `ActualValue` = next page count; `ConfiguredLimit`; `Operation` = `begin page`; message unchanged |
| `MaxPageContentBytes` | `PdfStreamingWriterOptions.MaxPageContentBytes`, 16 MiB (16,777,216 bytes) | bytes | `ContentStreamBuilder.GetSpan` while drawing a streamed page | `write.stream` | `InvalidOperationException` | `ActualValue` = bytes written + requested write; `ConfiguredLimit`; `Operation` = `write page content`; message unchanged |
| `MaxLinks` | `PdfStreamingWriterOptions.MaxLinks`, 100,000 | links | `PdfStreamingDocumentWriter.AddLink` | `write.stream` | `InvalidOperationException` | `ActualValue` = link count that would be added; `ConfiguredLimit`; `Operation` = `add link annotation`; message unchanged |
| `MaxOutlines` | `PdfStreamingWriterOptions.MaxOutlines`, 10,000 | bookmarks | `AddBookmark` and outline flattening (`WithOutline` / `AddOutlineItem`) | `write.stream` | `InvalidOperationException` | `ActualValue` = bookmark count; `ConfiguredLimit`; `Operation` = `add bookmark` or `set outline`; message unchanged |
| `MaxOutlineDepth` | `PdfStreamingWriterOptions.MaxOutlineDepth`, 8 (validated 1–32) | levels | `CheckOutlineDepth` for bookmarks and outline items | `write.stream` | `InvalidOperationException` | `ActualValue` = level that crossed the limit (one-based); `ConfiguredLimit`; `Operation` = `set outline`; message unchanged |
| `MaxXmpBytes` | `PdfStreamingWriterOptions.MaxXmpBytes`, 16 MiB (16,777,216 bytes) | bytes | `PdfStreamingDocumentWriter.WithXmp` | `write.stream` | `InvalidOperationException` | `ActualValue` = packet bytes; `ConfiguredLimit`; `Operation` = `set XMP packet`; message unchanged |
| `BufferSize` | `PdfStreamingWriterOptions.BufferSize`, 64 KiB (validated 1 KiB–1 MiB) | bytes | Write buffer slice; configuration validation only | — | `InvalidOperationException` from `Validate()` for an invalid configuration | Not a quota refusal; no `PdfLimitInfo` |
| `MaxResources` | `PdfReportStreamingOptions.MaxResources`, 1,024 (nullable) | resources | `AuthoringResources.EnsureCapacity` during report streaming, and the renderer's pre-check for an existing writer | `report.stream` | `InvalidOperationException` | `ActualValue` = resource count that would be added (or existing count over the limit); `ConfiguredLimit`; `Operation` = `register font or image resource` or `render report`; message unchanged |

## Inventory: report layout and streaming (`PdfReportLayoutOptions`, `PdfReportStreamingOptions`)

| LimitName | Option / default | Unit | Enforced at | Stage | Exception | Metadata values |
| --- | --- | --- | --- | --- | --- | --- |
| `MaxPages` | `PdfReportLayoutOptions.MaxPages`, `null` (unlimited) | pages | `PdfReportPlanner.BreakPageAsync` / `EnforcePageLimit`; also bounded by `PdfStreamingWriterOptions.MaxPages` in streaming | `report.plan` (layout planner) or `report.stream` (existing writer already at `MaxPages`) | `InvalidOperationException` | `ActualValue` = page count that would be needed; `ConfiguredLimit` = effective limit; `Operation` = `plan report page`, `place report page` or `render report`; message unchanged |
| `MaxNestingDepth` | `PdfReportLayoutOptions.MaxNestingDepth`, 16 | levels | `PdfReportFlowAnalysis.ScanList` | `report.scan` | `InvalidOperationException` | `ActualValue` = list depth reached; `ConfiguredLimit`; `Operation` = `scan list`; message unchanged |
| `MaxListItems` | `PdfReportLayoutOptions.MaxListItems`, 100,000 | items | `PdfReportFlowAnalysis.ScanList` | `report.scan` | `InvalidOperationException` | `ActualValue` = total list items; `ConfiguredLimit`; `Operation` = `scan list`; message unchanged |
| `MaxFootnotes` | `PdfReportLayoutOptions.MaxFootnotes`, 1,000 | footnotes | `PdfReportFlowAnalysis.ScanInlines` | `report.scan` | `InvalidOperationException` | `ActualValue` = total footnote references; `ConfiguredLimit`; `Operation` = `scan footnotes`; message unchanged |
| `MaxFootnotesPerPage` | `PdfReportLayoutOptions.MaxFootnotesPerPage`, 50 | footnotes | `PdfReportPlanner` page footnote placement (`Rich.cs`) | `report.plan` | `InvalidOperationException` | `ActualValue` = footnote entries on the page; `ConfiguredLimit`; `Operation` = `plan page footnotes`; message unchanged |
| `MaxTocEntries` | `PdfReportLayoutOptions.MaxTocEntries`, 10,000 | entries | `PdfReportFlowAnalysis` (explicit and automatic TOC) and `PdfReportPlanner.Navigation` | `report.scan` or `report.plan` | `InvalidOperationException` | `ActualValue` = entry count; `ConfiguredLimit`; `Operation` = `scan table of contents` or `plan table of contents`; message unchanged |
| `MaxColumns` | `PdfReportLayoutOptions.MaxColumns`, 16 | columns | `PdfReportFlowAnalysis.ScanColumns` | `report.scan` | `InvalidOperationException` | `ActualValue` = columns in the section; `ConfiguredLimit`; `Operation` = `scan column section`; message unchanged |
| `MaxPlanBytes` | `PdfReportStreamingOptions.MaxPlanBytes`, 16 MiB (nullable) | bytes | `PdfReportPlanBudget.Reserve` for table, paragraph, rich, figure, callout, TOC and block state | `report.plan` | `InvalidOperationException` | `ActualValue` = plan state bytes that crossed the limit; `ConfiguredLimit`; `Operation` = `plan <state>` (for example `plan table header`); message unchanged |
| `MaxWork` | `PdfReportStreamingOptions.MaxWork`, 10,000,000 (nullable) | lines | `PdfReportPlanner.RecordWork` | `report.plan` | `InvalidOperationException` | `ActualValue` = placed line count; `ConfiguredLimit`; `Operation` = `plan report lines`; message unchanged |
| `MaxResources` | `PdfReportStreamingOptions.MaxResources`, 1,024 (nullable) | resources | `AuthoringResources` / streaming renderer | `report.stream` | `InvalidOperationException` | See streaming table; `Operation` = `register font or image resource` or `render report` |
| `Deadline` | `PdfReportStreamingOptions.Deadline`, `null` (no deadline) | milliseconds | `PdfReportRenderGuard` checks during planning/emission and on write | `report.stream` | `TimeoutException` | `ActualValue` = elapsed milliseconds (rounded up); `ConfiguredLimit` = deadline milliseconds; `Operation` = `render report`; existing message unchanged |

Report geometry and table sizing refusals (for example a fixed column wider than its `MaxWidth`, a
table wider than the content width, or single-pass refusal for a total-dependent band) are validation
or capability errors, not resource quotas; they keep their existing exception types and no
`PdfLimitInfo` metadata.

## Inventory: task facade (`PdfFacadeOptions`)

| LimitName | Option / default | Unit | Enforced at | Stage | Exception | Metadata values |
| --- | --- | --- | --- | --- | --- | --- |
| `MaxFiles` | `PdfFacadeOptions.MaxFiles`, 100 input documents (the generated cover does not count) | files | `PdfTasks` merge pre-check | `facade` | `InvalidOperationException` | `ActualValue` = input document count; `ConfiguredLimit`; `Operation` = `merge files` |
| `MaxTotalPages` | `PdfFacadeOptions.MaxTotalPages`, 100,000 pages (merge includes the generated cover) | pages | `PdfFacadeReader` during merge and `PdfTasks.InspectAsync` single-document check | `facade` | `InvalidOperationException` | `ActualValue` = cumulative or document page count; `ConfiguredLimit`; `Operation` = `merge sources` or `inspect document`; `SourceName` on inspect |
| `MaxTotalInputBytes` | `PdfFacadeOptions.MaxTotalInputBytes`, 2 GiB (2,147,483,648 bytes; merge includes cover) | bytes | `PdfFacadeReader` during merge and `PdfTasks.InspectAsync` single-document check | `facade` | `InvalidOperationException` | `ActualValue` = cumulative or document bytes; `ConfiguredLimit`; `Operation` = `merge sources` or `inspect document`; `SourceName` on inspect |

`PdfTasks.MergeFilesAsync` checks `MaxFiles` before opening any source; the cumulative page and byte
limits are checked while the existing merger reads the sources, before the engine writes the
destination. Cancellation through the facade still surfaces as `OperationCanceledException` without
limit metadata.

## Paths without their own quota options

- **Merge**: uses the read limits above for every source and the engine's options validation; bookmark
  copy guards are warnings (`BookmarksTruncated`, `BookmarkSkipped`), not exceptions.
- **Edit / incremental update**: uses `PdfEngineOptions` read limits (`MaxSourceBytes`,
  `MaxDecodedStreamBytes`, `MaxNestingDepth`, `MaxPagesPerSource`) and validates engine options; there is
  no edit-specific quota option.
- **Layout analysis, object graph, signatures and PDF/A writing**: reuse the read limits through the
  same reader/filter paths (`MaxSourceBytes`, `MaxDecodedStreamBytes`, `MaxNestingDepth`); signature and
  page-tree depth warnings above are non-fatal.
- **Configuration validation**: `PdfEngineOptions.Validate`, `PdfStreamingWriterOptions.Validate`,
  `PdfReportStreamingOptions.Validate`, `PdfReportFlowAnalysis.ValidateLimits` and report planner
  constructor checks refuse invalid option values (for example zero `MaxPages` or non-positive
  `MaxWork`). These are caller configuration errors (`ArgumentOutOfRangeException` or
  `InvalidOperationException`), not runtime quota refusals, and carry no `PdfLimitInfo`.

## Behavior consistency fix

`PdfEngineOptions.MaxPagesPerSource` was documented as "the maximum number of pages a single source may
contribute" and validated, but was not checked during reading. Issue #84 enforces it in the page tree
walk with the existing `PdfSourceFormatException` and the metadata above. The default (100,000) is
unchanged, so ordinary documents behave exactly as before; a caller who deliberately lowers the option
now gets the refusal the option promises. `PdfEngineOptions.MaxPagesPerSource = 0` remains an invalid
configuration error from `Validate()`.

## Tests

`tests/SharpCorePDF.Tests/PdfLimitMetadataTests*.cs` covers every quota family above: refusal metadata
and boundary success, unchanged exception types/messages, cancellation without metadata, deadline as
`TimeoutException` with `Deadline` metadata, and the facade limits. Existing quota tests in
`PdfReportStreamingTests.Quotas`, `PdfReportFlowTests.Quotas`, `PdfStreamingDocumentWriterTests` and
`PdfSeekBasedReaderTests` continue to pass unchanged.
