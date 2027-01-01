# API map — which entry point does what

`SharpCorePDF` is a set of ports wired behind one `services.AddSharpCorePDF()`. This page is the one-screen
index: for each thing you want to do, the port, the manual chapter that explains it, and a runnable example. It
is maintained by hand beside the code; the XML docs on each port remain the source of truth.

Chapters are files under [`manual/src`](manual/src); the numbers are their order, not the file names. Every
example runs with `dotnet run --project examples/SharpCorePDF.Examples -- <name>`, and the whole set with no name.

## Merging

| To… | Use | Manual | Example |
| --- | --- | --- | --- |
| Merge files, streams or bytes into one document | `IPdfMerger` + `MergePlan` | [04](manual/src/04-mergeplan-basics.md), [05](manual/src/05-page-selection.md) | `merge-files`, `select-pages` |
| Merge files with an optional generated logo cover page in one call | `PdfTasks.MergeFilesAsync` + `PdfCoverPage`, `PdfFacadeOptions` | [29](manual/src/29-quickstarts.md) | `facade-merge` |
| Make a source from a file, a stream or a byte array | `IPdfContentSource` / `PdfSource` | [04](manual/src/04-mergeplan-basics.md) | `merge-streams` |
| Control metadata, bookmarks, version, reproducibility, output encryption | `MergeOutputOptions`, `MergePlan.WithOutput` | [06](manual/src/06-output-options.md), [07](manual/src/07-encryption-permissions.md) | `options`, `protect-result` |

## Inspecting and reading

| To… | Use | Manual | Example |
| --- | --- | --- | --- |
| Describe a document before opening it | `IPdfInspector` | [08](manual/src/08-inspection.md) | `inspect-first` |
| Read images, text, annotations, forms, bookmarks, attachments, metadata | `IPdfContentReader` | [08](manual/src/08-inspection.md), [18](manual/src/18-annotations.md), [19](manual/src/19-forms.md), [20](manual/src/20-extraction.md) | `read-content` |
| One call that reports the whole file | `IPdfDiagnoser` | [08](manual/src/08-inspection.md) | `tools/SharpCorePDF.Diagnostics` |
| Letters, words, blocks, reading order; export to ALTO / PAGE / hOCR / SVG | `IPdfLayoutReader` / `IPdfLayoutSession` | [21](manual/src/21-layout-analysis.md) | `extract-layout` |
| Walk the object graph and the content operators | `IPdfObjectInspector` | [22](manual/src/22-object-graph.md) | `inspect-objects` |
| List the fonts a document uses and whether each is embedded | `IPdfFontInspector` | [26](manual/src/26-fonts.md) | — |
| Inspect metadata/page count or extract selected-page text through the task facade | `PdfTasks.InspectAsync` / `ReadTextAsync` | [29](manual/src/29-quickstarts.md) | `large-pdf` |
| Read large seekable files automatically through the bounded lazy path | `PdfEngineOptions.UseAutomaticSeekBasedRead` + `AutomaticSeekBasedReadThresholdBytes` | [08](manual/src/08-inspection.md), [10](manual/src/10-dependency-injection.md), [11](manual/src/11-architecture.md) | `large-pdf` |

## Editing and authoring

| To… | Use | Manual | Example |
| --- | --- | --- | --- |
| Rotate, delete, move, duplicate pages; override metadata | `IPdfDocumentEditor` + `PdfEditPlan` | [14](manual/src/14-editing.md) | `edit-pages` |
| Overlay, underlay, watermark, stationery | `PdfEditPlan.Overlay` / `.Underlay` / `.ApplyStationery` | [14](manual/src/14-editing.md) | `watermark`, `stationery` |
| Add, update or remove annotations and form fields | `PdfEditPlan` annotation and form operations | [18](manual/src/18-annotations.md), [19](manual/src/19-forms.md) | `annotate`, `fill-form` |
| Write a page from nothing: fixed position, images, shapes, text | `PdfDocumentBuilder`, `PdfPageCanvas`, `PdfTypeface` | [12](manual/src/12-authoring.md), [15](manual/src/15-drawing.md), [16](manual/src/16-text-layout.md) | `author-page`, `creator-parity`, `draw-shapes` |
| Compress authored page content streams | `PdfAuthoringOptions.ContentCompression` | [12](manual/src/12-authoring.md) | `author-page` |
| Stream a very large fixed-position report with bounded memory, links, bookmarks and XMP | `PdfStreamingDocumentWriter`, `PdfStreamingPage`, `PdfStreamingWriterOptions` | [12](manual/src/12-authoring.md) | n/a |
| Flow paragraphs and tables across pages with repeating headers, bands and page numbers | `PdfReportLayout`, `PdfReportTable`, `PdfReportBand` | [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-streaming`) |
| Flow rich report content: inline styled runs and images, lists, columns, callouts/quotes, figures, summary panels, rules, footnotes, links, anchors, bookmarks and table of contents | `PdfReportInline`, `PdfReportListOptions`, `PdfReportColumns`, `PdfReportBlockStyle`, `PdfReportTableOfContentsOptions`, `PdfReportLayout.Add*` | [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-flow`) |
| Style tables with fills, per-edge borders, rounded corners, padding, images, spans and auto/fixed/weighted columns | `PdfReportTable.FromRows`, `PdfReportTableRow`, `PdfReportTableCell`, `PdfReportStyleOverride` | [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-tables`) |
| Give pages first/odd/even/default templates, backgrounds, watermarks, sections and a closing block | `PdfReportPageTemplate`, `PdfReportPageContext`, `PdfReportSection`, `PdfReportClosingBlock`, `PdfReportPageNumberStyle`, `PdfReportBand.None` | [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-composition`) |
| Compose headings, rules, spacers, figures, callout panels and breaks with keep constraints | `PdfReportBlock`, `PdfReportHeading`, `PdfReportHorizontalRule`, `PdfReportSpacer`, `PdfReportTextBlock`, `PdfReportFigure`, `PdfReportCallout`, `PdfReportBlockOptions` | [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-composition`) |
| Stream a paginated report with bounded memory and deterministic page numbers | `PdfReportLayout.RenderAsync`, `PdfReportStreamingOptions`, `PdfReportStreamingMode` | [12](manual/src/12-authoring.md), [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-streaming`, `--report-composition`) |
| Combine rich flow, styled tables, templates/composition and streaming with byte parity and deterministic output | `PdfReportLayout`, `PdfReportStreamingOptions`, shared `PdfReportPageSurface` | [12](manual/src/12-authoring.md), [28](manual/src/28-report-layout.md) | — (benchmark: `tools/SharpCorePDF.Measure --report-visual`) |
| Render a streaming report to a stream or file through the task facade | `PdfTasks.RenderReportAsync` / `RenderReportToFileAsync` | [29](manual/src/29-quickstarts.md) | `streaming-report` |

## Trust and output

| To… | Use | Manual | Example |
| --- | --- | --- | --- |
| Write PDF/A-1b / 2b / 2u / 3b / 3u / 4 | `IPdfAWriter` | [24](manual/src/24-pdf-a.md) | `archive-pdfa`, `sign-and-archive` |
| Sign a document (detached CMS, optional RFC 3161 timestamp) | `IPdfSigner`, `IPdfTimestampProvider` | [23](manual/src/23-signatures.md) | `sign-and-archive` |
| Validate signatures — integrity and trust, separately | `IPdfSignatureValidator` | [23](manual/src/23-signatures.md) | `sign-and-archive` |

## Wiring and errors

| To… | Use | Manual | Example |
| --- | --- | --- | --- |
| Register every port behind its interface | `services.AddSharpCorePDF()` | [10](manual/src/10-dependency-injection.md) | — |
| Use the layers with no container | construct the services by hand | [10](manual/src/10-dependency-injection.md) | `no-container` |
| Recognise the ways a call is refused | the `Pdf*Exception` types and `PdfWarning.Kind` | [09](manual/src/09-error-handling.md) | `errors`, `warnings` |
| Read machine-readable quota metadata from any refusal | `PdfLimitInfo.TryGet` / `PdfException.Limit`, `PdfLimitNames`, `PdfLimitStages` | [09](manual/src/09-error-handling.md), [`limits.md`](limits.md) | `errors`, `facade-merge` |
