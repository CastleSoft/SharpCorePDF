# SharpCorePDF 1.14.0 vs OpenNetPDF 0.1.0: a same-machine comparison

Both SharpCorePDF and OpenNetPDF are MIT-licensed .NET libraries that read and write PDF without wrapping a native PDF engine. The author of OpenNetPDF has been clear about the project's focus: large reports, large files and low memory use. That is a legitimate and useful design goal, and many applications really do need only a simple operation such as merging a report with a cover page. This report takes that focus seriously. It compares the published packages on the same machine, on common workloads where a fair comparison exists, and states plainly where one library is stronger, where the other is stronger, and where the comparison is only about capability.

SharpCorePDF 1.14.0 adds a streaming report layout, visual report tables, page templates and composition blocks, rich flow content, and links/outlines/XMP in the streaming writer. OpenNetPDF 0.1.0 is the first stable release candidate of a deliberately smaller, bounded core and layout package. The numbers below are local measurements unless explicitly marked as project documentation or publication context.

## At a glance

- **SharpCorePDF's streaming report layout works and is deterministic.** A 1,000-page statement rendered through `PdfReportLayout` uses 440.36 ms and 1,117,608 B managed handler allocation without compression, or 680.99 ms and 1,352,472 B with Flate. The in-memory builder for the same report uses 368.17 ms and 135,204,168 B. Streaming is 19.6% slower on wall time without compression, but allocates **121x less** (100x less with Flate), and its output is byte-identical to the builder with the same fixed identity.
- **Compared with OpenNetPDF Layout, SharpCorePDF's streaming report is in a different memory class.** OpenNetPDF `PdfTableReportLayout` produces the same 1,000-page statement in 1,400.93 ms with 166,704,384 B allocation and 13,227,801 B output. SharpCorePDF streaming is 3.18x faster and allocates 149x less without compression (8.2% larger output), or 2.06x faster, allocates 123x less and writes 90.9% smaller output with Flate. SharpCorePDF's own in-memory report builder is also 3.81x faster than OpenNetPDF Layout and allocates 18.9% less, but it still allocates 135.2 MB for a 14.3 MB file.
- **OpenNetPDF remains stronger at opening and inspecting very large files.** With its limits raised, it opens the 500 MiB and 560 MiB fixtures in 0.18-0.19 ms with 85,304 B (preview), 0.118-0.131 ms with 82,720 B (lazy inspect), and 0.519-0.786 ms with 147,856 B (full `Open`). SharpCorePDF's lazy inspect takes 0.427-0.550 ms with 216,104 B, so OpenNetPDF is 2.3-4.2x faster and uses 2.5-2.6x less managed memory there. For text extraction the order reverses: SharpCorePDF's lazy path is 2.0-4.3x faster than OpenNetPDF's lazy text extraction, at about 18.4% more allocation (281 KB vs 237 KB).
- **Default limits matter on both sides.** OpenNetPDF's default `MaxInputBytes` of 256 MiB refuses even preview and lazy open on both large fixtures; it works only after the limit is raised. SharpCorePDF's non-lazy read path refuses the 560 MiB fixture by default (512 MiB limit) and materialises the 500 MiB fixture in about 524 MB of managed allocation over about 100-106 ms; its opt-in lazy path handles both sizes.
- **SharpCorePDF's new visual and template APIs win on the overlapping subset.** An 8-page table with borders, image cells and fixed/weighted columns: 12.23 ms, 2.49 MB and 23,919 B vs 51.26 ms, 7.64 MB and 45,195 B (4.19x faster, 67.4% less allocation, 47.1% smaller output). A 7-page template report with first/running header, closing block and page numbers: 7.17 ms, 0.83 MB and 18,010 B vs 22.20 ms, 3.24 MB and 25,954 B (3.10x faster, 74.4% less allocation, 30.6% smaller). The template documents are not identical: pagination and row breaks differ.
- **Rich flow is a capability difference, not a speed comparison.** SharpCorePDF produces the same-content one-page report in 3.44 ms with 552,904 B allocation and 14,256 B output. OpenNetPDF's stable Layout has no rich flow; its experimental `PdfFlowLayout` failed on that same content with `ResourceLimitExceeded (MaxWork)` (ABeeZee) and, in a second probe with another font, with `MaxAccountedStorageBytes`. There is no working OpenNetPDF output to time.
- **Streaming links/outlines/XMP is bounded but not free.** A 1,000-page statement with 1,000 external links, one internal link, 11 outline entries and a 341 B XMP packet is deterministic: 144.65 ms, 3,192,456 B and 15,405,816 B output (None), or 297.16 ms, 3,428,328 B and 1,449,990 B (Flate). Navigation adds 2,834,096 B (None) or 2,835,152 B (Flate) of handler allocation and 245,153 B of output on top of the plain streaming statement: 8.9x the baseline allocation for None and 5.8x for Flate, still far below the in-memory builder.
- **Independent validation passed.** All 32 PDFs in the validation manifest passed qpdf via pikepdf 10.19.0 (syntax check and every stream decoded), pypdf 7.4.2 with `strict=True`, and PyMuPDF 1.28.2, including the 500 MiB and 560 MiB fixtures. All 27 embedded TrueType programs in 30 scanned PDFs passed fontTools 4.69.1 and OTS 9.2.0. SharpCorePDF 1.14.0 output with the 1.13.0 Producer pinned is byte-identical to the actual 1.13.0 statement and report files.

## Versions

| Component | SharpCorePDF | OpenNetPDF |
|---|---|---|
| Published packages | `SharpCorePDF` 1.14.0 plus `SharpCorePDF.Domain`, `.Application`, `.Infrastructure`, `.DependencyInjection` 1.14.0 | `OpenNetPdf` 0.1.0 and `OpenNetPdf.Layout` 0.1.0 |
| Source in harness | NuGet packages only, no project references | NuGet packages only, no project references |
| Assembly informational version | `1.14.0+bb2281ed0d23549f02bb6f32976d923b4aab65e2` | Core and Layout: `0.1.0+f678cb35991fa00094b807d7b281a7b67a7ccc9e` |
| Publication | 2027-01-01 00:57 UTC | 2026-12-30 |
| Commit | `bb2281e` (1.14.0) | tag `v0.1.0`, commit `f678cb3`; changelog calls 0.1.0 a stable release candidate |
| Target frameworks | `net10.0` and `net11.0` | `net10.0` |
| License | MIT | MIT |

Every official 1.14.0 JSON artifact records those exact informational versions in its `Environment` block. A stale display label in the harness still says `SharpCorePDF 1.13.0` on carried-over workloads; the loaded assemblies reported by `Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()` are 1.14.0+bb2281e. The summary labels were corrected; the raw measurements were not altered.

## Method and fairness boundaries

**Machine.** Windows 11 Home 10.0.28000, ARM64; Snapdragon X2 Elite Extreme X2E94100 (Qualcomm Oryon), 18 cores and 18 logical processors; 49,928,812 KB visible memory; .NET SDK 11.0.101; application target `net10.0`, runtime .NET 10.0.16 Arm64; workstation GC, Interactive latency mode, no CPU affinity and no manual `GC.Collect`.

**Harness.** One Release `dotnet run` process per workload, published packages only. Time is `Stopwatch.GetTimestamp()`/`Stopwatch.GetElapsedTime()` in milliseconds. Allocation is `GC.GetTotalAllocatedBytes(precise: true)` around the measured operation. Allocations are managed only; there are no RSS, peak-working-set, native-heap or global-heap measurements.

**Protocols.**

| Workload | Protocol |
|---|---|
| Small vector/image open | SharpCorePDF: 5 warmups + 31 timings (vector), 2 + 7 (image). OpenNetPDF: same counts, preview and strict open, fresh `FileStream` per call |
| 2-page vector create | 5 warmups + 31 timings, save to a fresh `MemoryStream` |
| 1,000-page statement in-memory | 1 warmup + 3 timings, font parsing and string construction inside the measured window |
| Streaming writer | 1 warmup + 3 timings; prepared `PdfTypeface`, reusable `char[256]` with `ReadOnlySpan<char>` overload, `CountingStream` destination that counts and discards bytes |
| Large PDFs | 1 warmup + 3 timings per operation; fresh `FileStream` and reader per call |
| Report layout in-memory | 1 warmup + 3 timings for the 1,000-page statement; 1 warmup + 5 timings for the 5-page table |
| Streaming report layout | 1 warmup + 3 timings; `CountingStream`, prepared typeface, fixed identity, `PdfReportStreamingOptions{Mode=Auto}` |
| Comparable visual table and template | 1 warmup + 5 timings; Flate, prepared font/image, fixed identity for SharpCorePDF; raised limits for OpenNetPDF |
| Rich-flow comparable | 1 warmup + 5 timings on SharpCorePDF; OpenNetPDF failed before producing a PDF |
| Showcases (template, visual, rich flow) | 1 warmup + 3 timings each for builder and streaming; separate capture for determinism and validation |
| Streaming navigation | 1 warmup + 5 timings; 1,000 external links, 1 internal link, bookmarks on page 1 and every 100th page, XMP; `CountingStream` |
| Independent validation | qpdf via pikepdf 10.19.0, pypdf 7.4.2 strict, PyMuPDF 1.28.2; fontTools 4.69.1 and OTS 9.2.0 for embedded TrueType |

**Fairness notes.**

- OpenNetPDF's default limits are part of its product behaviour, but they are also often below whole-report workloads. For the report, visual, template, rich-flow and large-file workloads its builder/layout/open limits were raised explicitly (`MaxInputBytes=1 GiB`, `MaxAccountedStorageBytes=1 GiB`, `MaxWorkPerOperation=500M`, `MaxLifetimeWork=5B`, `Deadline=5m` for reading; builder and layout limits raised similarly for reports). Results therefore show what OpenNetPDF 0.1.0 can do when configured for the task, not its default-limit behaviour.
- The 1,000-page SharpCorePDF report uses one large paragraph; the OpenNetPDF report uses `PdfTableReportLayout` with 1,000 single-cell rows because `PdfParagraphLayout` has no report bands. The OpenNetPDF statement embeds the full ABeeZee font (46,016 B); the SharpCorePDF statement embeds a subset (15,168 B). Output byte sizes therefore include different font and footer choices, not only layout efficiency.
- SharpCorePDF's inspector reads structure, geometry and metadata but not page content. OpenNetPDF's `OpenPreview` defers content validation; its strict `Open` validates more at open time. The fairest large-file comparison is lazy/preview against lazy/preview, and text extraction against text extraction.
- Short operations are sensitive to run-to-run and machine-load noise. The CPU was not pinned. For this report, single-run 1.14.0 comparisons are used; allocation, output bytes, page counts, determinism and validation are more stable than the sub-millisecond timings. Cross-version timings are not used to claim a regression or improvement.
- No pixel rendering was performed in this harness: no PDFium/MuPDF render comparison and no veraPDF/PDF/A conversion. Text, page counts, links, outlines, XMP, image counts, stream decoding and embedded fonts were validated. SharpCorePDF's project documentation describes such render and PDF/A checks for its own corpus; those are cited as project evidence, not repeated here.

## Large-file reading: OpenNetPDF's home ground

Fixtures: a valid 2-page PDF of 12,549 B with ABeeZee and first/last-page sentinels, padded with a comment block and shifted xref offsets to 524,287,994 B (500 MiB) and 587,202,554 B (560 MiB). Both are validated by qpdf, pypdf and MuPDF; the first and last sentinels were read by both libraries' text extraction.

| Operation (local, 1 warmup + 3 timings) | 500 MiB median ms / allocated B | 560 MiB median ms / allocated B |
|---|---:|---:|
| SharpCorePDF lazy inspect (`UseSeekBasedRead=True`) | 0.5495 / 216,104 | 0.4271 / 216,104 |
| OpenNetPDF `OpenPreview` (raised limits) | 0.1883 / 85,304 | 0.1830 / 85,304 |
| OpenNetPDF `OpenLazy` inspect (raised limits) | 0.1310 / 82,720 | 0.1178 / 82,720 |
| OpenNetPDF full `Open` (raised limits) | 0.5190 / 147,856 | 0.7855 / 147,856 |
| SharpCorePDF lazy text, page 1 | 0.5238 / 281,200 | 0.8410 / 281,064 |
| OpenNetPDF lazy text, page 1 | 2.2592 / 237,320 | 2.0638 / 237,320 |
| SharpCorePDF lazy text, page 2 | 0.8760 / 280,896 | 0.8400 / 280,896 |
| OpenNetPDF lazy text, page 2 | 1.7844 / 237,152 | 2.6253 / 237,152 |

Reference points for the guarded full path:

| Operation (500 MiB unless noted) | Median ms | Median allocated B |
|---|---:|---:|
| SharpCorePDF full inspect (`UseSeekBasedRead=False`) | 104.8939 | 524,309,136 |
| SharpCorePDF full text, page 1 | 105.5212 | 524,371,112 |
| SharpCorePDF full text, page 2 | 101.1949 | 524,373,312 |
| SharpCorePDF full inspect on 560 MiB | refused by default | `PdfSourceFormatException`: 587,202,554 B exceeds the 512 MiB (536,870,912 B) limit |
| OpenNetPDF default options on 500 MiB and 560 MiB | refused in 16.8-17.6 ms | `PdfException` `ResourceLimitExceeded (MaxInputBytes)` for full, preview, lazy and lazy-text modes |

What this shows:

- OpenNetPDF's design delivers what it promises on large existing files: roughly flat 83-148 KB managed allocation whether the file is 500 MiB or 560 MiB, including full `Open` after the input limit is raised. It is 2.3-4.2x faster than SharpCorePDF's lazy path at opening/inspecting and uses 2.5-2.6x less managed memory.
- SharpCorePDF's lazy path is still small (216 KB for inspect, 281 KB for text) and works on the 560 MiB fixture without raising anything. Its full path is the explicit opposite: it materialises the whole source (524 MB managed allocation on the 500 MiB fixture) and refuses the 560 MiB file by default. For large-file reading, the lazy option is mandatory in SharpCorePDF, not optional in practice.
- For text extraction, SharpCorePDF lazy is 2.04x to 4.31x faster on the four page/size combinations (2.04x, 2.45x, 3.13x and 4.31x), but allocates 18.4% more managed memory (281,200/281,064 vs 237,320 B for page 1; 280,896 vs 237,152 B for page 2). A classic speed-versus-memory trade-off, not a one-sided win.
- Both libraries protect themselves with default limits. OpenNetPDF's 256 MiB default refuses even preview/lazy on both fixtures; SharpCorePDF's full mode refuses above 512 MiB. OpenNetPDF needs an explicit limit raise on anything above 256 MiB; SharpCorePDF needs its lazy path above 512 MiB for full-file operations.
- Caveats: the harness preloads the fixture once to compute SHA-256 before timing, so the OS page cache is warm and the measured calls start with a fresh stream on cached bytes. Timing excludes that preload. OpenNetPDF's `Open` and SharpCorePDF's inspector validate different things; compare lazy with lazy or preview with preview.

### Keeping these rows current (issue #76)

The table above is the 1.14.0 release record on its ABeeZee fixture; it is not reused as the current
number in a later release. Each release refreshes the large-file rows with the deterministic Lato
sentinel harness (`benchmarks/SharpCorePDF.Competitive -- --large-files --large-file-sizes 100,500,560`)
and records the current same-machine rows, exact pinned versions, fixture SHA-256, OS/architecture,
runtime/GC, warmups/iterations, warm-cache caveat and command lines in
[`docs/competitive-scoreboard.md`](../competitive-scoreboard.md) and
[`docs/measurements.md`](../measurements.md). Default-limit refusals and raised-limit comparisons are
always separate rows; results from different fixtures (ABeeZee vs Lato) or different machines are not
mixed into one ranking. The procedure and output files (`large-files.json`/`large-files.md`) are in
[`benchmarks/README.md`](../../benchmarks/README.md).

## Report generation: statements, tables and streaming

### Plain report baseline

| Workload (local, same machine) | Median ms | Median allocated B | Output B | Pages |
|---|---:|---:|---:|---:|
| SharpCorePDF `PdfReportLayout` 1,000-page statement, in-memory, None | **368.1708** | **135,204,168** | 14,316,799 | 1,000 |
| OpenNetPDF `PdfTableReportLayout` 1,000-page statement, in-memory | 1,400.9264 | 166,704,384 | 13,227,801 | 1,000 |
| SharpCorePDF `PdfReportLayout` 5-page plain table, 200 rows | **12.5017** | **2,468,616** | **118,547** | 5 |
| OpenNetPDF `PdfTableReportLayout` 5-page plain table, 200 rows | 15.9673 | 2,794,928 | 126,937 | 5 |

SharpCorePDF is 3.81x faster, allocates 18.9% less and writes 8.2% larger output on the 1,000-page statement. On the 5-page table it is 1.28x faster, allocates 11.7% less and writes 6.6% smaller output. Both workloads have identical expected text and page counts on both libraries, validated by qpdf, pypdf and MuPDF.

SharpCorePDF's own 1.13.0 to 1.14.0 progression is worth noting because it shows what changed in the new release without changing output bytes: the in-memory 1,000-page statement used 124,946,000 B in 1.13.0 and a median of 128,769,880 B in 1.14.0 (+3.1%; the minimum sample stayed at 124,957,896 B), and the report layout's allocation fell from 188,021,528 B to 135,204,168 B (-28.1%, 52.8 MB less) at identical 14,316,799 B output.

### Streaming report layout: the 1.14 headline

SharpCorePDF 1.14.0 adds `PdfReportLayout.RenderAsync(Stream, PdfReportStreamingOptions?)` and `RenderToWriterAsync(PdfStreamingDocumentWriter, ...)`. In `Auto` mode the layout performs a pure counting/validation pass first when `{pages}` or a custom band needs the final page count, then emits through the streaming writer. The destination is a `CountingStream` that counts bytes and discards them, so handler allocation excludes caller buffering.

| 1,000-page report (1 warmup + 3 timings) | Median ms | Median allocated B | Output B | Builder byte-identical | Deterministic |
|---|---:|---:|---:|---|---|
| SharpCorePDF in-memory `PdfReportLayout`, None (reference) | 368.1708 | 135,204,168 | 14,316,799 | reference | n/a |
| SharpCorePDF streaming report, None | **440.3610** | **1,117,608** | 14,316,799 | yes, SHA-256 `4afe1afe54720952021f1b6140e665e2454e33e8cbcc738c84c79d04c4d5b4f0` | yes |
| SharpCorePDF streaming report, Flate | **680.9940** | **1,352,472** | 1,207,147 | yes, SHA-256 `58e9847c08bba83b7f93499e0f8a2c0d7b3d6cb2ebba982f164faca13d861c65` | yes |
| OpenNetPDF Layout, in-memory | 1,400.9264 | 166,704,384 | 13,227,801 | n/a | n/a |

- Streaming is 19.6% slower than SharpCorePDF's own in-memory builder without compression, because of the layout planning and the two-pass page count. It allocates **121x less** (135.20 MB to 1.12 MB). With Flate it is 680.99 ms and 1,352,472 B, **100x less** than the 135.20 MB in-memory builder; the workload's parity check confirms byte-identical output to the builder for both modes.
- Flate adds 54.6% time and 21.0% allocation to the streaming report, and shrinks output by 91.57% (14,316,799 to 1,207,147 B).
- Against OpenNetPDF Layout, SharpCorePDF streaming is 3.18x faster and allocates 149x less without compression, but writes 8.2% more bytes. With Flate it is 2.06x faster, allocates 123x less and writes 90.9% smaller output than OpenNetPDF's 13,227,801 B.
- Compared with the low-level streaming statement (154.54 ms, 358,360 B, 15,160,663 B in None), the full report layout with header/footer and `{pages}` costs 2.85x more time and 3.12x more allocation (None), or 2.28x more time and 2.28x more allocation (Flate). The high-level layout is more expensive than the direct writer, but its handler allocation remains in the 1.1-1.4 MB range.
- Output is validated by qpdf, pypdf and MuPDF at 1,000 pages; SharpCorePDF's content reader confirmed the expected 42 lines on pages 1 and 1000.

## Visual tables and page templates

**Comparable visual table.** Eight pages, 105 rows, columns Code, Description, Qty, Amount and Logo (a 16x16 PNG repeated in every row), borders, repeating header, `Page n of 8` footer, ABeeZee, Flate, 420 x 320 pt. SharpCorePDF uses its visual table route but deliberately omits Sharp-only styling; OpenNetPDF uses `PdfTableReportLayout.Plan/Emit` with borders, image cells, fixed column widths, and raised builder/layout limits.

| Implementation | Median ms | Median allocated B | Output B | Pages | Images first 25 pages |
|---|---:|---:|---:|---:|---:|
| SharpCorePDF 1.14.0 visual table | **12.2339** | **2,489,112** | **23,919** | 8 | 8 |
| OpenNetPDF 0.1.0 Layout | 51.2580 | 7,641,248 | 45,195 | 8 | 8 |

SharpCorePDF is 4.19x faster, allocates 67.4% less (3.07x less) and writes 47.1% smaller output. Both files passed qpdf, pypdf and MuPDF, both have 8 pages and 8 image objects, and both contain the expected headers, row texts and page numbers on pages 1 and 8. OpenNetPDF has no fills, alternating row styles, rounded corners, spans, automatic column sizing, repeating footer rows or custom cell painters, so this is the overlapping subset only.

**Comparable template report.** Seven pages, 102 rows, first-page header `Annual report - first page`, running header `Annual report - continued`, footer `Page n of 7`, closing block `Closing summary: 102 items processed`, ABeeZee, Flate. SharpCorePDF uses `FirstPageTemplate`, a default running header, footer band and `PdfReportClosingBlock`; OpenNetPDF uses `PdfTableReportLayout` with `FirstPageBlock`, `RunningHeader`, `ClosingBlock` and automatic `Page X of Y`.

| Implementation | Median ms | Median allocated B | Output B | Pages |
|---|---:|---:|---:|---:|
| SharpCorePDF 1.14.0 templates | **7.1690** | **828,616** | **18,010** | 7 |
| OpenNetPDF 0.1.0 Layout | 22.2033 | 3,237,296 | 25,954 | 7 |

SharpCorePDF is 3.10x faster, allocates 74.4% less (3.91x less) and writes 30.6% smaller output. **The documents are not paginated identically:** SharpCorePDF starts page 2 with SKU-0018 and has only the running header and closing block on page 7 (no table rows); OpenNetPDF starts page 2 with SKU-0017 and still has six table rows (SKU-0097 to SKU-0102) on page 7 plus the closing block. Both process 102 items, but row packing and therefore output size differ. OpenNetPDF has no odd/even templates, background/watermark painters, sections, page-number styles/restarts or callout/figure blocks.

**SharpCorePDF-only showcases.** These prove capability and parity, not speed against OpenNetPDF, because OpenNetPDF's stable Layout lacks the features.

| Showcase (SharpCorePDF 1.14.0) | Builder median ms / B | Streaming median ms / B | Output B | Builder/streaming bytes | Independent validation |
|---|---:|---:|---:|---|---|
| Templates: first/odd/even, background/watermark painters, three sections with Decimal/LowerRoman/UpperAlphabetic labels, closing heading/callout | 1.9552 / 312,792 | 1.5163 / 192,528 | 14,099 | byte-identical, SHA-256 `a7f769d3a1eb0801f0b8639e4478158304ad3e10c741c917265f7393654ad52c` | 3 pages; text `Page 1 of 3`, `Page i of iii`, `Page A of C`, FIRST/EVEN/ODD headers, DRAFT, closing summary; qpdf/pypdf/MuPDF/fontTools/OTS passed |
| Visual table: two repeating header rows, alternating fills, rounded corners, 0.75 pt borders, image cells, colspan, rowspan, fixed/weighted/auto columns, repeating footer row | 8.1391 / 1,661,048 | 9.0268 / 1,395,032 | 26,098 | byte-identical, SHA-256 `5c59de7065a57b5e1875c7c3d5697e77d826577c11c9b25ca887bc2ea6610373` | 3 pages, 3 images, all expected texts; qpdf/pypdf/MuPDF/fontTools/OTS passed |
| Rich flow: TOC with dot leaders, anchors, styled runs, URL and anchor links, inline image, super/subscript, footnotes, nested list, two columns, callout, figure, horizontal rule, block quote, bookmarks/outlines, XMP | 7.1455 / 976,096 | 6.2789 / 750,152 | 19,396 | deterministic in both; not byte-identical because navigation objects are written at completion; text length 1,884 both | builder and streaming each: 2 external links (1 unique URI), 6 internal links, 4 outline titles, 329 B XMP, 1 image; qpdf/pypdf/MuPDF/fontTools/OTS passed |

The template and visual showcases are byte-identical between backends. The rich-flow showcase is semantically identical but not byte-identical: links and bookmarks are emitted at completion after page object numbers are known, so object order differs. Its independently validated navigation counts are identical in both backends.

## Rich flow: capability, not an apples-to-apples timing

SharpCorePDF 1.14.0 adds `AddRichParagraph`, `AddHeading`/`AddRichHeading`, `AddAnchor`, `AddList`, `AddColumns`, `AddCallout`/`AddRichCallout`, `AddBlockQuote`/`AddRichBlockQuote`, `AddFigure`, `AddSummaryPanel`, `AddHorizontalRule` and `AddTableOfContents`, plus styled inline runs, inline images, footnote references, external URL and internal anchor links, nested lists, balanced columns, footnotes per page and clickable TOC entries with page numbers resolved in a counting pass. Quotas bound nesting, list items, footnotes, TOC entries and columns.

The comparable one-page workload contains a TOC, headings, a rich paragraph with footnote, a bullet list, a two-column block, a callout, a figure, a block quote, a horizontal rule and closing notes, using an ABeeZee subset, Flate, fixed identity and headings without bookmarks.

| Implementation | Result | Median ms | Median allocated B | Output B |
|---|---|---:|---:|---:|
| SharpCorePDF 1.14.0 rich flow | **succeeded** | **3.4368** | **552,904** | **14,256** |
| OpenNetPDF 0.1.0 `PdfFlowLayout` (experimental) | **failed** with ABeeZee: `ShapeParagraph failed (PDF-013): ResourceLimitExceeded (MaxWork)` | n/a | n/a | no PDF |
| OpenNetPDF 0.1.0 `PdfFlowLayout` probe with AMFormText | **failed**: `ShapeParagraph failed (PDF-013): ResourceLimitExceeded (MaxAccountedStorageBytes)` | n/a | n/a | no PDF |

SharpCorePDF's page is validated: one page, text length 1,070, no missing snippets, qpdf/pypdf/MuPDF/fontTools/OTS passed. OpenNetPDF's stable Layout has no rich flow; its `PdfFlowLayout` is explicitly documented as experimental and exposes only a subset (TOC, headings, paragraphs, footnote references, lists, columns, footnotes), without styled inline runs, link annotations, outlines/bookmarks, XMP, callouts, figures or block quotes. Even with raised builder limits (`MaxLifetimeTextCodeUnits=50M`, `MaxLifetimeWork=50B`, `MaxWorkPerOperation=10B`, `MaxAccountedStorageBytes=4GiB`) and flow limits (`MaxPages=20`, `MaxFootnotes=100`, `MaxLines=10,000`), the same content failed under `MaxWork`; flow has hard API ceilings (`MaxWork <= 100M`, `MaxAccountedStorageBytes <= 128 MiB`) that cannot be raised. A second probe with a different font failed under `MaxAccountedStorageBytes`.

This is therefore a capability outcome, not a fair speed comparison: SharpCorePDF's 3.44 ms is the cost of a working one-page rich report, while OpenNetPDF produced no output to compare. SharpCorePDF's own project documentation reports a different, larger shape: a 1,000-page mixed rich-flow report streams at about 102,468 KB handler allocation, 449.76 ms wall time and 1,417,702 B output on .NET 11.0.1, with a 2,000-page control at 204,580 KB. Those are project figures, not re-measured in this harness; they also show that SharpCorePDF's rich flow is not free memory: roughly 100 KB per page.

## Links, outlines and XMP in the streaming writer

SharpCorePDF 1.14.0 adds `PdfStreamingPage.AddLink` (external URI and internal GoTo), `WithOutline`/`AddOutlineItem`/`AddBookmark` and `WithXmp`. `MaxLinks` (100,000), `MaxOutlines` (10,000), `MaxOutlineDepth` (8) and `MaxXmpBytes` (16 MiB) bound retained state. Existing streaming output without these features is byte-identical.

The workload writes 1,000 pages, each with an external URL link `https://example.com/statement/page-{n}` and statement text, plus one internal link to page 500 on page 1, bookmarks on page 1 and every 100th page (11 total) and one XMP packet.

| Variant (1 warmup + 5 timings) | Median ms | Median allocated B | Output B | Deterministic | Validated navigation |
|---|---:|---:|---:|---|---|
| Navigation statement, None | 144.6523 | 3,192,456 | 15,405,816 | yes, SHA-256 `59f2dc9cb6b4e4b4766e9726ff395502ad50aa2610965b93d93290b8b4820a4f` | 1,000 external links with 1,000 unique URIs, 1 internal link, 11 outline titles, 341 B XMP, 0 images |
| Navigation statement, Flate | 297.1633 | 3,428,328 | 1,449,990 | yes, SHA-256 `b847eed074331a91748aa4f15f59236043186a38fbc3c2d498bc543dae8450be` | identical: 1,000 external links with 1,000 unique URIs, 1 internal link, 11 outline titles, 341 B XMP |

Outline titles validated: `Statement page 1`, `Statement page 100`, `Statement page 200` through `Statement page 1000` (11 entries). The navigation adds 2,834,096 B (None) and 2,835,152 B (Flate) allocation and 245,153 B output to the plain streaming statement: 8.9x the baseline allocation for None and 5.8x for Flate. Wall time is comparable: 144.65 vs 154.54 ms for None (-6.4%) and 297.16 vs 298.59 ms for Flate (-0.5%), within run noise. Flate adds 105.4% time and 7.4% allocation to the navigation statement, while shrinking output by 90.59%.

SharpCorePDF's project documentation reports a heavier variant with 1,000 links and 1,000 bookmarks (one per page) on .NET 11.0.1: 5,153 KB allocation without compression and 5,381 KB with Flate, against a 303 KB/521 KB baseline. Our workload uses 11 bookmarks instead of 1,000 and lands at 3.19/3.43 MB. Both show the same pattern: navigation state is bounded but not free.

## Byte compatibility with SharpCorePDF 1.13.0

`compat-113` builds the 1.14.0 documents with the Producer pinned to `SharpCorePDF 1.13.0`. The bytes match the real 1.13.0 files exactly:

| Document | Bytes | SHA-256 (1.14.0 with 1.13 Producer) | Equals 1.13.0 file |
|---|---:|---|---|
| Streaming statement, None | 15,160,663 | `9678f3bd64aa30477bfe15acaa2d7ed8c2cdbec96985a466a32d7a1cacf6b023` | yes |
| Streaming statement, Flate | 1,204,837 | `a59276bd42525ca6ff535db5e9c1ed2a59ca28e72fa49b428a8e556616b6da44` | yes |
| Report statement | 14,316,799 | `42f83a52021799ab07ac2b982d6eccac8e8bd79a5529b8a1a8f0d6d689a858f5` | yes |
| Report table | 118,547 | `8997eacf9fa6f95e606a22409922c4ff6ffcb9f0fd864928376fea64cce3e433` | yes |

Without pinning, 1.14.0 writes the default Producer `SharpCorePDF 1.14.0`, which changes the hash but not length or content (for example the report statement remains 14,316,799 B with SHA-256 `4afe1afe...`). All four compatibility files passed qpdf, pypdf, MuPDF and fontTools/OTS.

## Where SharpCorePDF is stronger

1. **Streaming report generation with byte parity and bounded managed allocation.** The 1,000-page report streams at 1.12 MB (None) or 1.35 MB (Flate) instead of 135.20 MB in memory. It is a published, general API with two-pass `{pages}` support, deterministic output and full validation. OpenNetPDF 0.1.0 has no equivalent streaming report layout; its Layout renders in memory and allocates 166.70 MB for the same statement.
2. **Performance and allocation on report workloads.** In the same run SharpCorePDF is faster on the 1,000-page statement (3.81x in-memory, 3.18x streaming None, 2.06x streaming Flate), the 5-page plain table (1.28x), the visual table (4.19x) and the template workload (3.10x). It allocates less managed memory in all four and writes smaller output for the plain table, visual table and template. Only the uncompressed statement is 8.2% larger; with Flate it is 90.9% smaller.
3. **Visual report tables.** Fills, alternating rows, rounded corners, per-edge borders, image cells with fit modes and alt text, colspan/rowspan, fixed/weighted/auto columns, multiple header rows, repeating footer rows and custom painters are in the published package and work in both backends. OpenNetPDF's stable Layout supports text/image cells and uniform borders but not the richer styling, spans, auto widths, repeating footer rows or custom painters.
4. **Page templates, sections and composition.** First/odd/even/default templates, per-template margins and bands, background/watermark painters, sections with Roman/Alphabetic labels and restarts, closing blocks, headings, figures, callouts, block quotes and horizontal rules. OpenNetPDF has first-page/running headers, footer and closing block, but not the templates, painters, sections, numbering styles or composition blocks.
5. **Rich flow.** Styled inline runs, inline images, footnotes, nested lists, columns, callouts, figures, block quotes, TOC with page numbers, anchors, links, outlines and XMP form a complete report layer. OpenNetPDF's stable Layout has no rich flow; its experimental `PdfFlowLayout` failed on the same content and lacks styled runs, links, outlines, XMP, callouts, figures and block quotes.
6. **Streaming navigation and metadata.** Links, bookmarks/outlines and XMP work in the forward-only writer with explicit quotas and validated counts on 1,000 pages. OpenNetPDF's stable packages have no comparable streaming report writer; its research streaming handler is outside the 0.1.0 NuGet packages.
7. **Breadth of the PDF contract.** Encryption, forms, annotations, signatures, redaction, PDF/A preflight/conversion, XMP, incremental updates, object graph and layout analysis are core or supported areas in SharpCorePDF. Many of these are outside OpenNetPDF's stable 0.1.0 contract or are preview/experimental. This point is based partly on project documentation and earlier validation, not all re-measured in this harness.
8. **Platform reach and API governance.** SharpCorePDF targets `net10.0` and `net11.0`, uses `PublicAPI.Shipped/Unshipped` analyzers and package validation against the previous version. OpenNetPDF 0.1.0 targets `net10.0` and uses public API inventories; its audit and package documentation still contain alpha/preview wording in places.
9. **Demonstrated byte compatibility.** SharpCorePDF 1.14.0 with the 1.13 Producer is byte-identical to the real 1.13.0 files for statement streaming, report statement and report table. Upgrades are predictable for teams that compare bytes.

## Where OpenNetPDF is stronger

1. **Opening and inspecting very large files with minimal managed memory.** At 500 and 560 MiB OpenNetPDF stays around 82.7 KB for lazy inspect, 85.3 KB for preview and 147.9 KB for full `Open`. SharpCorePDF's lazy path uses 216.1 KB for inspect and 280.9-281.1 KB for text extraction: still small, but 2.5-2.6x more for opening/inspecting. OpenNetPDF is also 2.3-4.2x faster in those modes. This is the core of its design and it works.
2. **Full `Open` remains memory-light.** Even full `PdfDocument.Open` on the 560 MiB file uses 147,856 B and 0.79 ms after raising the input limit (0.52 ms on 500 MiB). SharpCorePDF's non-lazy path builds a `byte[]` of about the file's size: 524,309,136 B for inspect and 524.37 MB for text extraction on the 500 MiB fixture, in 101-106 ms, and refuses the 560 MiB fixture by default because of its 512 MiB limit. SharpCorePDF needs the lazy path to stay in the same memory class; OpenNetPDF does it on its full read path too.
3. **Simpler, smaller API and dependencies.** OpenNetPDF Core has zero NuGet dependencies and Layout references only Core. SharpCorePDF is DI-first with five packages and transitive Microsoft.Extensions dependencies. For a small application that only needs to read, inspect or merge a cover page, OpenNetPDF is easier to learn and integrate.
4. **Explicit, documented resource limits with predictable error codes.** OpenNetPDF refuses oversized or overly complex input with `PdfException` and a concrete `LimitName` such as `MaxInputBytes`, `MaxWork` or `MaxAccountedStorageBytes`. That discipline protects processes from accidental memory growth. SharpCorePDF has quotas too (including the 512 MiB full-read limit and streaming `MaxLinks`/`MaxOutlines`), but its full read path still falls back to holding the whole file and the quota experience is less uniform.
5. **A deliberate narrow scope is an advantage for simple work.** OpenNetPDF does a small number of things (reading, preview, lazy selected pages, text extraction, drawing, importing, pagination) and documents the boundaries. Someone who only needs a low-memory large report pipeline or a simple cover-page merge does not have to navigate a large feature matrix. The author's focus on low-memory large reports is confirmed for reading and inspection by these measurements.
6. **What SharpCorePDF can learn:** reduce lazy open/inspect allocation further toward OpenNetPDF's 80-150 KB range, avoid materialising whole files on the full read path or bound it more transparently, and make quotas and error codes more uniform. SharpCorePDF's 1.14 API is powerful but large; OpenNetPDF shows the value of a small surface.

For completeness: OpenNetPDF's published alpha.1 research artifacts mention about 34 KB handler allocation for a specialised streaming handler and about 110 MB for a full alpha builder pipeline (SQLite/HTML/HTTP). Those figures are **cited, not locally measured**, and do not belong to the 0.1.0 NuGet packages. They are not used in the tables. Our local measurements confirm the direction for large files: OpenNetPDF 0.1.0 is very strong on low-memory reading.

## How the libraries compare as products

| Aspect | SharpCorePDF 1.14.0 | OpenNetPDF 0.1.0 |
|---|---|---|
| Packages and targets | 5 packages; `net10.0` and `net11.0`; transitive Microsoft.Extensions dependencies | 2 packages; `net10.0`; Core has zero NuGet dependencies |
| API style | DI-first layered Domain/Application/Infrastructure with extensible authoring and reporting | Plain Core/Layout API with explicit options and quotas |
| Reading | Broad: inspector, content reader, layout analysis, object graph, metadata, attachments, forms, annotations, XMP; opt-in lazy reader | Stable contract: strict open, preview, lazy selected pages, content-order extraction and search on selected unencrypted profiles |
| Large-file reading | Lazy: 0.43-0.55 ms/216 KB inspect and 0.52-0.88 ms/281 KB text on 500-560 MiB; full path 524 MB on 500 MiB in 101-106 ms and refuses 560 MiB by default | Preview 0.18-0.19 ms/85 KB; lazy 0.12-0.13 ms/83 KB; full `Open` 0.52-0.79 ms/148 KB after raising limits; default 256 MiB limit refuses larger files |
| Authoring and compression | Builder with text, standard/TrueType fonts, PNG/JPEG/BMP/GIF, paths, transforms, clipping, alpha, metadata, XMP, outlines, import; `None` default or opt-in Flate (vector -80.0%, statement -92.05%) | Builder for text, paths, lines, JPEG/PNG (partly preview scope), page edits, stamps, page import; compressed by default |
| Streaming writer | Published `PdfStreamingDocumentWriter` since 1.13; 1.14 adds streaming report layout and links/outlines/XMP; bounded buffers, backpressure, cancellation, quotas | No equivalent streaming report API in published 0.1.0 packages; research handler and native companion are separate |
| Report layout | `PdfReportLayout`: paragraphs, tables, repeating headers, bands, `{page}`/`{pages}`, `MaxPages`, widow/orphan and row-split policy, two-pass planning, streaming in 1.14 | `PdfParagraphLayout` and `PdfTableReportLayout`: paragraphs, tables, repeating header, borders, image cells, first/running header, closing block, automatic `Page X of Y`; in-memory `Plan`/`Emit` |
| Visual tables | 1.14: fills, borders, rounded corners, images, spans, auto/weighted/fixed widths, repeating headers/footers, custom painters; byte-identical builder/streaming | Text/image cells and uniform borders; no fills, rounded corners, spans, auto sizing, repeating footer rows or custom painters in the stable contract |
| Templates and composition | 1.14: first/odd/even/default templates, margins, bands, background/watermark painters, sections, page-number styles, closing blocks, headings, rules, figures, callouts, block quotes | First-page block, running header, footer, closing block and automatic `Page X of Y`; no templates, painters, sections, numbering styles or composition blocks |
| Rich flow | 1.14: styled runs, inline images, sub/superscript, footnotes, nested lists, columns, callouts, figures, block quotes, TOC, anchors, links, outlines, XMP; quotas | Stable Layout: none. Experimental `PdfFlowLayout`: subset (TOC, headings, paragraphs, footnote references, lists, columns, footnotes); failed on our same content |
| Links, outlines, XMP in streaming | 1.14: `AddLink`, `AddBookmark`/`WithOutline`, `WithXmp`, bounded state; validated on 1,000 pages | No equivalent streaming report API; broader annotation/outline functionality is preview/experimental or outside the stable 0.1.0 contract |
| Encryption, forms, signatures, redaction, PDF/A, incremental updates | Broadly supported and validated per project documentation and earlier validation | Largely outside the stable 0.1.0 contract or preview/experimental; recovery, signing and tagged structure editing are explicitly experimental |
| Determinism and byte parity | `compat-113` byte-identical to 1.13.0; builder/streaming byte-identical for the statement, report streaming, template showcase and visual-table showcase; rich-flow showcase semantically equal but not byte-identical because of navigation object order | Project documents its own determinism and quota behavior; builder/streaming parity could not be tested because no streaming report API exists |
| Project test evidence (not re-run here) | `docs/test-inventory.md` on the 1.14.0 release branch: 2,009 tests per target framework (`net10.0` and `net11.0`) | Support matrix: 2,397 Core and 2,322 Web tests passed on Windows and Linux for the candidate commit, 204 reviewed skips, zero failures; final tag `f678cb3` not re-tested by us |
| Our independent validation | 32 PDFs pass qpdf/pikepdf 10.19.0, pypdf 7.4.2 strict and PyMuPDF 1.28.2; 27 embedded TrueType programs pass fontTools 4.69.1 and OTS 9.2.0; 4 compatibility files byte-identical | OpenNetPDF outputs are included in the same 32 PDFs (vector, statement, table, visual table, template) and also passed; OpenNetPDF's own test suite was not re-run |

## What both projects can learn

- **For SharpCorePDF:** keep the streaming report and byte-parity strengths, but treat low memory as a first-class metric rather than a feature checklist item. Our own numbers show the cost: in-memory builders still allocate 128.8-135.2 MB median for the 1,000-page statement, streaming navigation adds 2.83 MB of retained state, and SharpCorePDF's project documentation reports about 100 KB per page for rich flow and 446 MB total allocation for a 1,000-page styled visual statement (streaming, two-pass). SharpCorePDF can also simplify the package footprint and quota/error experience, and make the lazy path the obvious default for large inputs.
- **For OpenNetPDF:** the bounded, predictable reader is excellent and should be preserved. The clear gap is report generation under those same memory principles: a streaming layout backend, richer visual tables/templates and rich flow that stay inside explicit budgets. OpenNetPDF's experimental `PdfFlowLayout` already aims there; our same-content test failing under its own caps shows there is room to grow before it matches SharpCorePDF's published feature set.

## Our own memory costs and caveats

- SharpCorePDF is not a universally low-memory library. Its in-memory 1,000-page statement allocates a median 128.77 MB (minimum sample 124.96 MB) and its in-memory report layout 135.20 MB. Its streaming report layout reduces that to 1.12-1.35 MB, but only because the destination is a counting stream that retains nothing; a real file or memory destination adds its own buffering.
- SharpCorePDF's streaming navigation statement allocates 3.19 MB (None) and 3.43 MB (Flate), of which 2.83 MB is navigation state for 1,000 links, 11 bookmarks and XMP. That is still far below the in-memory builder, but it is not in OpenNetPDF's 80-150 KB reader range.
- SharpCorePDF's project docs report roughly 102,468 KB handler allocation for a 1,000-page mixed rich-flow streaming report and 446,255 KB for a 1,000-page styled visual statement (streaming two-pass), with 5.11 MB and 22.45 MB live after GC respectively. Those are project figures on .NET 11.0.1, not re-measured here, but they are important context: rich flow and styled visual streaming scale with per-page working allocation, not with a tiny constant.
- Managed allocation is not total memory. There are no RSS, peak working set, native heap or global heap measurements. The large-file harness preloads each fixture once for hashing, so the page cache is warm; timing excludes that preload. Both libraries ran with workstation GC and no CPU pinning, and the core 1.14.0 run shared the machine with other test activity. Same-run comparisons, allocations, output bytes, determinism and validation are the reliable results; short timings carry noise.
- OpenNetPDF received raised limits for workloads that its defaults reject. Its results show configured capability, not default-limit behaviour. Conversely, OpenNetPDF's default 256 MiB `MaxInputBytes` is itself a product behaviour worth knowing: it refuses the 500 MiB and 560 MiB fixtures even for preview and lazy open until the caller raises it.
- API shapes are not identical. The SharpCorePDF statement uses one paragraph; OpenNetPDF uses single-cell table rows. The template comparison paginates differently. SharpCorePDF's statement embeds an ABeeZee subset while OpenNetPDF's embeds the full font on the statement/plain-table workloads. Playback/visual rendering checks were not part of this harness.
- The OpenNetPDF rich-flow comparison is capability-only: OpenNetPDF produced no PDF for the same content, so SharpCorePDF's 3.44 ms is not a head-to-head speed win. SharpCorePDF's rich-flow and styled-table 1,000-page figures in this report are cited from project documentation.
- OpenNetPDF's alpha.1 research figures (about 34 KB streaming handler, about 110 MB full alpha builder pipeline) are publication context only: they are not part of the 0.1.0 NuGet packages and were not re-measured locally.

## Reproducible sources

**Packages.**

- SharpCorePDF 1.14.0: [SharpCorePDF on NuGet](https://www.nuget.org/packages/SharpCorePDF/1.14.0), assembly informational version `1.14.0+bb2281ed0d23549f02bb6f32976d923b4aab65e2`, commit `bb2281e`.
- OpenNetPDF 0.1.0: [OpenNetPdf on NuGet](https://www.nuget.org/packages/OpenNetPdf/0.1.0) and [OpenNetPdf.Layout on NuGet](https://www.nuget.org/packages/OpenNetPdf.Layout/0.1.0), assembly informational version `0.1.0+f678cb35991fa00094b807d7b281a7b67a7ccc9e`, commit `f678cb3`, tag `v0.1.0`.

**Repository documentation.**

- SharpCorePDF: [repository](https://github.com/MPCoreDeveloper/SharpCorePDF), `CHANGELOG.md` (1.14.0), `docs/measurements.md` sections 14-21, `docs/validation.md`, `docs/test-inventory.md`, `docs/adr/0009` through `0012`, `docs/SharpCorePDF-Manual-1.14.0.pdf`.
- OpenNetPDF: [repository at v0.1.0](https://github.com/leonibr/OpenNetPDF/tree/f678cb35991fa00094b807d7b281a7b67a7ccc9e), `README.md`, `CHANGELOG.md`, `docs/milestone-4-support-matrix.md`, `docs/guides/r1-guide.md`, `docs/guides/common-workflows.md`, `docs/benchmarks/README.md`, `src/OpenNetPdf/Package.md`, `src/OpenNetPdf.Layout/Package.md`, `docs/large-document-autoresearch.md`.

**Local measurement artifacts.** The comparison harness is a separate .NET 10 release-mode console project that references only the published NuGet packages; it is not part of the SharpCorePDF repository. Raw per-workload JSON, generated PDFs, padded fixtures, qpdf/pypdf/MuPDF validation JSON/CSV, fontTools/OTS validation JSON/CSV and the summary CSV/JSON are retained alongside the investigation. The main official artifacts are the 61 per-workload JSON files, `pdf-validation.json` (32 PDFs, all passed), `font-validation.json` (30 scanned PDFs, 27 embedded TrueType programs, all passed) and the four `compat-113` PDFs.

**Reproduce.** With the same .NET 10 runtime and NuGet package versions, build the harness in Release and run one process per workload (`open-vector`, `open-image`, `create-vector`, `create-vector-flate`, `opennet-create-vector`, `streaming`, `statement`, `statement-flate`, `report-sharp-statement`, `report-opennet-statement`, `report-sharp-table`, `report-opennet-table`, `compat-113`, `report-streaming-114`, `visual-table-comparable-*`, `template-comparable-*`, `template-showcase-sharp`, `visual-showcase-sharp`, `rich-flow-comparable-*`, `rich-flow-showcase-sharp`, `streaming-nav`, `make-large-base`, `make-padded`, `large-refusal`, `large`). Validate the resulting PDFs with qpdf/pikepdf 10.19.0, pypdf 7.4.2 strict, PyMuPDF 1.28.2, fontTools 4.69.1 and OTS 9.2.0. The reported numbers come from the `results-1.14` run on the machine and runtime listed under Method.
