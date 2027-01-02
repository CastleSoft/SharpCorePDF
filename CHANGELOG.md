# Changelog

What changed, from the point of view of someone who has to decide whether to install this version.

## [Unreleased]

### Fixed

- **A large timestamp token no longer stops a signature (issue #88).** A token of about 8 KB or more ended in
  an `IndexOutOfRangeException`, because the signature value was written before its length was checked. The
  signer now reserves more space and signs again, as it was meant to, which asks the timestamp provider for a
  second token.
- **A signature no longer takes a field name the document already uses (issue #89).** Signing twice with the
  same `FieldName`, which includes signing twice with the default, added a second field with the same name.
  **It is now refused with an `ArgumentException`**, as is the name of any other form field; give each
  signature its own name.
- **The manual says that an encrypted document cannot be signed (issue #90).** Chapter 23 said that it could
  be with its password, which the signer has always refused.

## [1.15.0] - 2027-01-01

### Added

- **1.15.0 release: low-memory reading, streaming memory budgets, packages, facade and uniform limit
  metadata (epics #70–#72, issues #73–#85).** This release integrates automatic seek-based reading and
  bounded full-read materialization for large files, streaming navigation/report allocation reductions
  and the scheduled memory-budget regression gate, the task-oriented `PdfTasks` facade, uniform
  `PdfLimitInfo` metadata on quota refusals, package/dependency/API footprint tracking and task-focused
  quickstarts. All public API additions are additive and move from `PublicAPI.Unshipped.txt` to
  `PublicAPI.Shipped.txt` in this release (Application 1, Domain 68, Infrastructure 83 entries; 152
  total), while every prior shipped line stays unchanged. Existing 1.14.0 output remains byte-identical
  for fixed metadata apart from the default `/Producer` string, which follows `SharpCorePDF 1.15.0`; the
  1.14.0 navigation byte-hash regression pins the earlier producer explicitly. The manual is rebuilt as
  `docs/SharpCorePDF-Manual-1.15.0.pdf`, and measurements, scoreboard, footprint, test inventory, API map,
  ADR index and release checklist are refreshed for 1.15.0.

- **Workflow quickstarts and footprint tracking (issue #85).** `docs/quickstarts.md` and manual
  chapter 29 give task-focused guides for merging PDFs with a logo cover page, reading a large PDF with
  low memory, generating a large report (in-memory versus bounded-memory streaming, `{pages}` two-pass
  behavior, memory caveats and report budgets) and choosing the right package/API; the runnable examples
  `facade-merge`, `large-pdf` and `streaming-report` back the snippets. The measured
  package/dependency/API footprint is recorded in `docs/footprint.md`, summarized on the competitive
  scoreboard, reproducible with `docs/tools/footprint.py`, and tied into the release checklist as gate
  G10 and the contribution guidance. The manual is rebuilt with the new chapter and resource-limit
  section.
- **Uniform resource-limit metadata and errors (issue #84).** Every quota refusal now carries
  machine-readable `PdfLimitInfo` metadata (`LimitName` from `PdfLimitNames`, `Stage` from
  `PdfLimitStages`, `Operation`, `SourceName`, actual and configured values with unit, and `Remedy`)
  through `Exception.Data`, retrievable with `PdfLimitInfo.TryGet`/`Get` for any exception and through
  the additive `PdfException.Limit` property. Existing exception types, base classes and message text
  are unchanged, including `InvalidOperationException` for writer/report/facade quotas and
  `TimeoutException` for the report `Deadline`. `PdfEngineOptions.MaxPagesPerSource` is now enforced
  during page tree walking as documented. Cancellation remains `OperationCanceledException` with no
  limit metadata. The complete inventory is in `docs/limits.md` and
  `docs/adr/0015-uniform-resource-limit-metadata.md`.
- **Package and dependency strategy (issue #83).** The five package IDs and layer boundaries stay
  unchanged (see `docs/adr/0014-package-and-dependency-strategy.md`). `SharpCorePDF` remains the
  one-install meta package; `SharpCorePDF.Infrastructure` is documented and tested as the zero-NuGet
  dependency slim path (including the task facade), while `SharpCorePDF.DependencyInjection` remains
  the only package with `Microsoft.Extensions.*` references (net10.0 only; pruned on net11.0).
  `docs/footprint.md` and `docs/competitive-scoreboard.md` record the measured package sizes,
  transitive dependency graph, public API surface counts and workflow-to-package guidance, with
  `docs/tools/footprint.py` as the reproducible measurement.
- **Task-oriented facade (issue #82).** `SharpCorePDF.Facade.PdfTasks` adds a small additive API for
  common workflows: merge files or content sources with an optional generated `PdfCoverPage` (title,
  subtitle, body and logo), inspect metadata/page counts, extract selected-page text, and render a
  report to a stream or file with the bounded-memory streaming renderer. `PdfFacadeOptions` states
  explicit limits (`MaxFiles = 100`, `MaxTotalPages = 100_000`, `MaxTotalInputBytes = 2 GiB`),
  deterministic fixed identity and low-memory read defaults; every call delegates to the existing
  services and engine. The facade lives in `SharpCorePDF.Infrastructure` (the zero-`Microsoft.Extensions`
  slim path) and is also available through the `SharpCorePDF` meta package, so no package ID, existing
  public API or runtime dependency changes. See `docs/facade.md` and `docs/adr/0013-task-oriented-facade.md`.

- **OpenNetPDF head-to-head large-file benchmarks and allocation regression gates (issue #76, epic #70).**
  The isolated `benchmarks/SharpCorePDF.Competitive` harness gains `--large-files`/`--large-file-sizes`
  on deterministic 2-page Lato sentinel PDFs padded to 100/500/560 MiB, measuring SharpCorePDF full, lazy
  and automatic paths and OpenNetPDF preview, lazy and full paths with default-limit refusals kept separate
  from raised-limit comparisons. Reports (`large-files.json`/`large-files.md`) carry exact pins, fixture
  SHA-256, OS/runtime/GC, warmups/iterations and command lines. `docs/tools/check-large-file-budgets.py`
  gates the lazy allocation budgets (150 KiB inspect, 250 KiB selected-page text) from the JSON and has a
  self-test for intentional regressions; the weekly `perf` workflow runs the 100 MiB row with least
  privilege. The 500/560 MiB budgets stay enforced in `PdfSeekBasedReaderTests.Budgets.cs`; scoreboard,
  measurements §24 and the comparison-report refresh process record the same-machine rows and caveats. No
  product API, runtime dependency or competitor reference was added to shipped packages or tests.

- **Automatic seek-based reading for large seekable sources (issue #74, epic #70).** Additive
  `PdfEngineOptions.UseAutomaticSeekBasedRead` (default `false`) and
  `AutomaticSeekBasedReadThresholdBytes` (default 64 MiB) select the bounded lazy path for seekable
  sources at or above the threshold without setting `UseSeekBasedRead`; small seekable sources and
  non-seekable streams keep the full-read path. Automatic selection falls back transparently to full-read
  for encrypted documents and recovery-damaged tables within `MaxSourceBytes`, refuses them with existing
  limit diagnostics past it, and honours `MaxSeekReadBytes`, `SeekReadTimeout` and cancellation. Explicit
  `UseSeekBasedRead` semantics (including encrypted refusal) and the all-off default are unchanged.
  `IPdfDocumentReader.PrefersSeekBasedReadFor(long)` adds a default-implemented size-aware preference so
  merge/edit keep the single-materialisation path for small sources. Snapshots are additive in
  `PublicAPI.Unshipped.txt`; manual Chapters 8/10/11 and ADR-0008 document the policy and migration.

- **Bounded full-read materialization and limit metadata (issue #75, epic #70).** `PdfByteReader` now reads
  a known-length source directly into one exact `byte[]` instead of renting a pooled buffer and copying it
  into a second array (cold 500 MiB allocation 1,061,195,856 B -> 524,315,944 B; no 512 MiB buffer retained
  in `ArrayPool`), and gathers unknown-length streams in bounded 1 MiB pooled chunks before one exact copy.
  `MaxSourceBytes`/`MaxSeekReadBytes`/`SeekReadTimeout`/`Array.MaxLength` refusals keep their existing
  exception types and messages and add `LimitName`/`LimitValue` to `Exception.Data`. Incremental edits of
  seekable sources now use the lazy reader when selected, streaming prior bytes through the bounded cache
  with byte-identical output (encrypted and rebuilt-table plan-validation refusals preserved). ADR-0017
  documents the spike (windowed, segmented pooled and BCL memory-mapped backing), measurements §23 and the
  scoreboard record the evidence; no public API or runtime dependency was added.

### Changed

- **Compact streaming navigation state (epic #71, issue #77).** `PdfStreamingDocumentWriter` now stores
  links, page link ranges and bookmarks in chunked struct storage and serializes annotation arrays,
  outline entries, the outline root and XMP directly into reusable byte buffers, with batched raw object
  writes and chunked offset tables. The 1,000-page workload with 1,000 links, 11 bookmarks and XMP drops
  from 3.19–3.43 MB total allocation (2.83 MB navigation state) to 541–769 KiB total and about
  261–270 KiB of navigation state, enforced by an allocation regression test (1,536,000 B total, 512 KiB
  navigation delta). Fixed-metadata bytes, quotas, validation and public APIs are unchanged. See
  `docs/measurements.md` section 17 update and ADR-0016.

- **Bounded rich-flow report streaming memory (epic #71, issue #78).** Rich-text layout now reuses pooled
  line/word/fragment workspaces and style caches across paragraphs and pages, removes per-line/per-run
  object and string allocations from list markers, headings, callouts and footnotes, skips unused anchor
  state and closure/LINQ allocations, caches image resource keys, and serializes streaming canvas lines,
  rectangles, paths and clips directly without converted path objects. The 1,000-page mixed rich-flow
  workload drops from 102,468 KB to 9,571 KB of handler allocation (about 9.6 KB/page; 2,000-page control
  204,580 KB to 19,004 KB) with byte-identical output (same 1,417,702 B stream and fixed-identity SHA-256)
  and unchanged public APIs. Hard 10 MiB/20 MiB allocation regression budgets, two-thousand-page scaling
  and byte-parity tests are added; see `docs/measurements.md` section 18 update and ADR-0016.

- **Bounded styled visual-table streaming memory (epic #71, issue #79).** Styled visual tables now
  precompute resolved cell text styles, measure intrinsic text without per-line arrays, reuse pooled
  page-cell snapshots, fill/stroke and border-collapse buffers, keep graphics state in struct snapshots
  and serialize cell rectangles, border lines, text spans and rectangular clips directly through the
  streaming page without per-cell path or wrapper objects. The 100-page styled statement drops from
  34,208 KB to 7,071 KB allocation on this branch (328,238 KB to 67,957 KB for 1,000 pages; 135,698 KB
  for the 2,000-page control, about 66–83 KiB/page), with identical output bytes/hashes, builder/streaming
  parity and a new hard 100 KiB/page allocation budget checked at 100, 1,000 and 2,000 pages. Public APIs,
  visual output, quotas and deterministic hashes are unchanged; see `docs/measurements.md` sections 19
  and 21 and ADR-0016.

- **Lower in-memory builder and report-layout allocation (epic #71, issue #80).** Authored documents now
  reuse one `ContentStreamBuilder` across pages, write each content stream directly as a PDF stream object
  without per-page byte arrays, collect output in 64 KiB segments for a single exact materialization in
  `ToArray`, and have `SaveAsync` write those segments without the duplicate full-output array. The
  1,000-page in-memory statement drops from 94,167 KB to 34,686 KB uncompressed (-63.2%) and 60,462 KB to
  14,931 KB Flate (-75.3%); the 1,000-page 42-line report layout drops from 71,584 KB to 40,092 KB
  (-44.0%); `SaveAsync` of a prebuilt statement allocates 13,939 KB. Output bytes, deterministic hashes,
  PDF/A conversions, live-after-GC figures and public APIs are unchanged, with new hard budgets (40/24/48/
  16 MiB) in `PdfDocumentBuilderTests.Memory.cs`. In-memory mode still retains all page canvases and is not
  bounded; streaming remains recommended for large reports. See `docs/measurements.md` section 14 update
  and ADR-0016.

- **Streaming memory budget scenarios and scheduled CI regression gate (epic #71, issue #81).**
  `tools/SharpCorePDF.Measure -- --memory-budgets --json <path>` now runs 16 release-mode scenarios covering
  text streaming (None/Flate), two-pass text report streaming (1,000/2,000 pages), compact navigation
  (None/Flate), styled visual tables (100/1,000/2,000 pages), mixed rich flow (1,000/2,000 pages),
  template/composition reporting and the in-memory baselines (statement None/Flate, report layout and
  `SaveAsync`). Each scenario records environment/package/GC metadata, allocation, wall time, output size,
  SHA-256, live heap, determinism (capture vs measured hash) and in-process validation status.
  `docs/tools/check-memory-budgets.py` enforces the agreed ceilings plus live/output/determinism/validation
  checks, with `--budget-factor` for controlled failure proof (0.5 reports 14 failed gates). The scheduled
  `perf.yml` workflow runs the gate weekly and on dispatch as `streaming-memory-budgets`, uploads
  `perf-streaming-memory`, stays off pull requests and adds no package/runtime dependency. ADR-0016,
  `docs/measurements.md` section 22, the scoreboard and `docs/workflows.md` document ceilings, caveats and
  the reviewed update process; no public API changes.

### Changed

- **SonarCloud code-quality pass folded into 1.15.0.** High-complexity methods in the report layout
  (paragraph walker, table planning/validation, visual tables, bands, rich flow, navigation, blocks and
  composition), the PDF decoders and scanners (JPEG, JPEG 2000, JBIG2, CCITT and LZW filters,
  content/text scanners, cross-reference and page-tree reading), the authoring/PDF-A/drawing/forms/export/
  signature/facade paths and the domain validation paths were split into cohesive private helpers. Internal
  parameter lists were grouped into stack-only parameter records or private state objects, repeated message
  literals were centralized into constants, and an always-true navigation condition was removed. The few
  published signatures whose optional parameters are part of the frozen API (`PdfReportColumns.AddHeading`/
  `AddRichHeading`, `PdfReportLayout.AddHeading`/`AddRichHeading`/`AddFigure`, `PdfReportFigure`,
  `PdfReportListOptions`, `PdfReportTableCell.Image`/`Custom`, `PdfTextStyle`, `PdfStroke`,
  `IPdfPageLayoutReader.ExportAsync` and the internal contracts recorded in `src/.editorconfig`) keep
  their shape and are documented per file with `// NOSONAR` on the line. No public API changed — every
  `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` snapshot stays as shipped — and the refactoring
  is behaviour-preserving: layout output, pagination, links, outlines and deterministic bytes are
  unchanged. Validated with a Release build at 0 warnings and 0 errors, the full 2,072-test suite on
  `net10.0` and `net11.0` including the report streaming memory-budget tests, all 25 examples and the
  rebuilt `docs/SharpCorePDF-Manual-1.15.0.pdf` verifier.

### Fixed

- **Lazy read page cache is returned to the pool (issue #73, epic #70).** `PdfFileReader` is disposable and
  every read, merge and edit disposes it (or the source set that owns it) at the end of the operation, so
  the 64 KiB pages a seek-based `PdfDocumentBuffer` rents from `ArrayPool<byte>.Shared` are reused instead
  of being rented fresh on every open. On deterministic 500/560 MiB fixtures, steady-state lazy allocations
  fall from 217,416 B to 20,760 B for open + inspect and from 273,080/272,944 B to 76,288-76,424 B for
  first/last-page text. Behaviour, warnings, limits and output bytes are unchanged; budgets and parity are
  pinned in `PdfSeekBasedReaderTests.Budgets.cs`, and the stage profile is in `docs/measurements.md` §15.

## [1.14.0] - 2027-01-01

### Added

- **Integrated report validation, deterministic parity and benchmark evidence (issue #67).** A combined
  integration suite verifies that rich flow content, styled visual tables, page templates, composition
  blocks, links, outlines and XMP compose together with byte-identical builder and streaming output, and
  that the combined report exposes the same text, annotations and outline in both backends. The
  validation workflow now runs the flow, navigation and visual-table validators plus the composition
  corpus through qpdf/pikepdf, pypdf strict, pdfminer.six, MuPDF/PDFium rendering and fontTools/OTS. The
  new `--report-visual` measurement mode records 5-page styled invoices, a mixed visual report and a
  1,000-page styled statement with streaming/in-memory allocations and deterministic hashes, and a
  same-machine OpenNetPDF 0.1.0 comparison is recorded with explicit profile and font caveats in
  `docs/measurements.md` section 21. Documentation, API map, ADR index, validation matrix and test
  inventory were refreshed for 1.14.0; all additions from this release now live in
  `PublicAPI.Shipped.txt`. Existing 1.13.0 report bytes stay identical when the new options are unused,
  apart from the default `/Producer` version string, which follows the 1.14.0 release version; the 1.13.0
  byte-hash regression test pins that producer string explicitly.

- **Rich flowable report content: inline runs, lists, columns, blocks, links, footnotes and table of
  contents.** `PdfReportLayout` in `SharpCorePDF.Infrastructure.Authoring.Reports` gains additive
  `AddRichParagraph`, `AddHeading`/`AddRichHeading`, `AddAnchor`, `AddList`, `AddColumns`,
  `AddCallout`/`AddRichCallout`, `AddBlockQuote`/`AddRichBlockQuote`, `AddFigure`, `AddSummaryPanel`,
  `AddHorizontalRule` and `AddTableOfContents`. `PdfReportInline` composes styled runs (face, size,
  colour, background, underline, strike, superscript/subscript), hard breaks, inline images, footnote
  references and external URL or internal anchor links; `PdfReportTextStyle` styling wraps greedily
  across run boundaries. Nested `PdfReportListOptions` lists (bullet or decimal/alphabetic/roman) use
  hanging indents and item break policies; `PdfReportColumns` flows tables, images, boxes, lists and
  blocks in explicit sequential or balanced multi-column sections with spill to the next page.
  `PdfReportBlockStyle` presets cover callouts, block quotes and summary panels; captioned figures,
  horizontal rules, per-page numbered footnotes with a separator line, anchors/cross-references, heading
  outline entries and clickable table-of-contents entries with page numbers resolved in a counting pass
  complete the set. Links and outline entries paint through the shared report page surface: builder
  annotations are written by `PdfAuthoringWriter`, streaming annotations go through
  `PdfStreamingPage.AddLink`/`AddBookmark` and resolve at completion, and annotations other than links
  are refused. Six new `PdfReportLayoutOptions` quotas bound nesting depth, list items, total and
  per-page footnotes, TOC entries and columns; nested columns, footnotes in columns/boxes, duplicate or
  missing anchors and unsupported single-pass TOC/anchor resolution fail early with explicit errors
  before the destination is touched. Existing 1.13.0 report output and APIs are unchanged; all additions are additive and now live in
  `PublicAPI.Shipped.txt`. A 1,000-page mixed rich-flow report streams with about 100 KB of
  per-page allocation (102,468 KB total, 5.11 MB live after GC, deterministic SHA-256
  `C59C415D…E78C24`; 2,000-page control 204,580 KB) as recorded in `docs/measurements.md` section 18;
  the validation corpus adds `report-flow-builder.pdf` and `report-flow-streaming.pdf` checked by qpdf,
  pypdf, pdfminer.six, MuPDF, PDFium and fontTools/OTS in `validate-flow-report.py`. Manual Chapter 28,
  Chapter 12 and ADR-0010 document the model, policies and boundaries (no HTML/CSS, shaping/bidi,
  hyphenation, nested columns or footnotes in boxes/columns).
- **Visual report tables with fills, borders, images, spans and auto column sizing.** `PdfReportTable`
  gains additive `FromRows` construction with rich `PdfReportTableRow`/`PdfReportTableCell` values:
  text, prepared `PdfImage` cells with `Natural`/`Contain`/`Cover`/`Stretch` fit, alt text and one-time
  image embedding, custom painters through the shared `PdfReportPageSurface`, `ColumnSpan`/`RowSpan`
  rectangles validated at construction, and row/column/cell alignment and style overrides. Columns gain
  `Weighted`/`Fixed`/`Auto` width modes with min/max constraints and deterministic overflow diagnostics;
  options gain table/column/row/cell style inheritance, per-edge borders with collapse/separate painting,
  fills, rounded corners, opacity, per-side padding, minimum row heights, multiple repeating header rows
  and optional repeating footer rows. Atomic image/custom/rowspan rows are refused rather than split, while
  text-only styled rows split across pages with repeated fills/borders. Every visual feature paints
  through the shared page surface and streams byte-identically to the builder; existing 1.13.0 tables
  without new styling keep their exact bytes and all additions are additive and now live in `PublicAPI.Shipped.txt`. Adds
  model/rendering/streaming/golden regression tests, a 100/200-page measurement scenario (`--report-tables`,
  `docs/measurements.md` §19), ADR-0011, the rewritten manual Chapter 28 and validation corpus
  `report-visual-table.pdf`/`report-visual-table-streaming.pdf` with PDFium/MuPDF visual checks.
- **Report page templates, sections, closing blocks and composition blocks.** `PdfReportLayout` gains
  additive page composition that renders identically through `PdfDocumentBuilder` and the bounded-memory
  streaming writer: `PdfReportPageTemplate` with per-template margins, header/footer bands and
  shared-surface background/watermark painters; first, odd, even and default template selection by
  report-local physical page number with `PdfReportBand.None` suppression and a `{section}`/`{title}`
  placeholder extension to `PdfReportBand.Text`; `PdfReportSection` with `PdfReportPageNumberStyle`
  (`Decimal`, `LowerRoman`, `UpperRoman`, `LowerAlphabetic`, `UpperAlphabetic`), page start, restart and
  suppression; `PdfReportClosingBlock` that flows after the final content (including empty and
  page-boundary reports); and `PdfReportHeading`, `PdfReportHorizontalRule`, `PdfReportSpacer`,
  `PdfReportTextBlock`, `PdfReportFigure` and `PdfReportCallout` composition blocks with before/after
  spacing, keep-with-next/previous, `Auto`/`Avoid`/`Force` breaks, figure fit/aspect/caption/clipping,
  callout background/border/padding/corner radius and an `OutlineHintHandler` hook for the later
  links/TOC/outlines work. `PdfReportLayoutOptions` adds `Title`, numbering defaults, the four templates,
  `ClosingBlock` and `OutlineHintHandler`; `PdfReportBandContext` and the new `PdfReportPageContext` expose
  display labels, template kind, section and title while keeping 1.13.0 band semantics and byte-identical
  output when the features are unused. The 1,000-page templated statement streams at 1,267 KB handler
  allocation with Flate (`docs/measurements.md` section 20, ADR-0012); the validation corpus adds
  byte-identical `report-composition.pdf`/`report-composition-streaming.pdf` read by qpdf, pypdf,
  pdfminer.six, MuPDF, fontTools/OTS and PDFium/MuPDF render comparison.
- **Bounded-memory streaming report rendering with deterministic page numbers.** `PdfReportLayout` gains
  `RenderAsync(Stream, PdfReportStreamingOptions?, CancellationToken)` and
  `RenderToWriterAsync(PdfStreamingDocumentWriter, PdfReportStreamingOptions?, CancellationToken)`, both
  additive and backed by `PdfStreamingDocumentWriter` without falling back to `PdfDocumentBuilder`.
  `PdfReportStreamingOptions` wraps `PdfStreamingWriterOptions` (identity, compression, `LeaveOpen`, buffer,
  page and page-content limits) and adds metadata, `Mode` (`Auto`/`TwoPass`/`SinglePass`), `MaxPlanBytes`,
  `MaxWork`, `MaxResources` and a wall-clock `Deadline`; `PdfReportStreamingMode` is the pass-mode enum.
  `Auto` runs a pure counting/validation pass before emission when `{pages}` or a custom band needs the
  final page count, and single-pass otherwise; single-pass refuses total-dependent bands before touching the
  destination. The planner walks paragraphs lazily with reusable buffers and paints plain lines through a
  span fast path, reuses fonts/images across pages, honours backpressure, cancellation and deadlines, and
  leaves destination ownership to `LeaveOpen`. For the existing text report profile streaming output is
  byte-identical to `PdfDocumentBuilder` (uncompressed and Flate) and repeatable with fixed identity; the
  1,000-page statement allocates 775 KB in the handler with Flate (544 KB uncompressed, 117,241 KB in the
  builder) and the 2,000-page control stays bounded in `docs/measurements.md` section 16 (ADR-0009). The
  validation corpus adds `report-streaming.pdf`, byte-identical to `report-layout.pdf`, read back by qpdf,
  pypdf, pdfminer.six and PDFium.
- **Report visual style primitives and theme tokens.** `SharpCorePDF.Infrastructure.Authoring.Reports`
  gains immutable, validated style values reusable by every report backend: solid fills (`PdfReportFill`),
  per-edge borders with deterministic collapse and paint order (`PdfReportBorder`, `PdfReportBorderSide`,
  `PdfReportBorderStyle`, `PdfReportBorderEdge`), per-side thickness (`PdfReportThickness`), corner
  radius (`PdfReportCornerRadius`), extended text style with colour, background, underline, strike-through
  and alignment (`PdfReportTextStyle`), image fit/DPI/max-size helpers (`PdfReportImageStyle`), and an
  immutable `PdfReportTheme` with named style tokens and layered `PdfReportStyleOverride` precedence.
  Existing report output is unchanged when no new style value is used.
- **Backend-neutral report page surface and separated planning.** `PdfReportPageSurface` is a shared
  drawing contract independent of `PdfDocumentBuilder`, `PdfPageCanvas`, `PdfStreamingDocumentWriter` and
  `PdfStreamingPage`, with builder and streaming adapters, resource registration deduplication and
  deterministic paint order. `PdfReportBand.CustomSurface` lets a band paint through the shared surface
  in both backends while legacy `PdfReportBand.Custom` callbacks are replayed onto it; report planning is
  pure, deterministic and forwards pages through an internal page target without touching a builder.
  Existing 1.13.0 report rendering remains unchanged.
- **Forward-only links, outlines and XMP in the streaming writer.** `PdfStreamingPage.AddLink` writes
  external URI and internal GoTo page/coordinate link annotations, `PdfStreamingDocumentWriter.WithOutline`,
  `AddOutlineItem` and `AddBookmark` collect a bounded nested bookmark tree, and `WithXmp` carries an XMP
  packet byte-exact, all resolved and written at completion after the page object numbers are known. New
  `PdfStreamingWriterOptions` limits (`MaxLinks` 100,000, `MaxOutlines` 10,000, `MaxOutlineDepth` 8,
  `MaxXmpBytes` 16 MiB) bound the collected state; existing output without these features is byte-identical.
  Independent qpdf/pypdf/MuPDF checks confirm links, destinations, outline and XMP, and a streamed report
  with all three converts to PDF/A-2b and passes veraPDF 1.30.4; see `docs/measurements.md` section 17 and
  `docs/validation.md`.
## [1.13.0] - 2026-12-31

### Added

- **Compress authored page content streams.** `PdfAuthoringOptions.ContentCompression` selects
  `PdfContentCompression.None` (the default, so existing documents keep their exact bytes) or
  `PdfContentCompression.Flate`, which writes drawn page content with `/Filter /FlateDecode`. XMP
  metadata and imported pages stay uncompressed; Flate content converts to every PDF/A profile the writer
  supports. Measured on the repository's 1,000-page statement: 11,029,008 -> 715,315 B (15.42x) and
  2-page vector: 16,352 -> 3,267 B (5.01x); see `docs/measurements.md` section 14.
- **Forward-only streaming authoring writer.** `PdfStreamingDocumentWriter` and `PdfStreamingPage`
  (configured by `PdfStreamingWriterOptions`) write each completed fixed-position page once to a
  caller-owned stream with bounded buffers, async backpressure and cancellation, explicit page and content
  limits, and a failure contract that says partial output is not publishable. A 1,000-page statement
  allocated 285 KB uncompressed and 512 KB with Flate in the handler (excluding the destination), and its
  output was byte-identical to `PdfDocumentBuilder`'s for the same fixed identity.
- **A narrow paginated report flow layer beside the fixed-position builder.** `PdfReportLayout` in
  `SharpCorePDF.Infrastructure.Authoring.Reports` places paragraphs and simple fixed-column tables across
  pages through `PdfDocumentBuilder`, with a page size and margins, repeated table header rows, header and
  footer bands, `{page}`/`{pages}` numbering, a `MaxPages` limit, and documented widow/orphan and
  unbreakable-row policies (ADR-0007, manual Chapter 28). A 1,000-page statement with 42 lines per page is
  built by the layout API and measured in `docs/measurements.md`; the validation corpus adds a three-page
  table report read back by qpdf, pypdf, pdfminer.six and MuPDF.
- **An opt-in seek-based lazy read path.** `PdfEngineOptions.UseSeekBasedRead` reads a seekable source
  through positioned reads behind a bounded 64 KiB page cache instead of materialising one `byte[]`, with
  `SeekCacheBytes`, `MaxSeekReadBytes` and `SeekReadTimeout` limits recorded in ADR-0008 and §15 of
  `docs/measurements.md`. The `byte[]` path stays the default and fallback; encrypted documents are refused
  on the seek path, recovery-damaged tables fall back when they fit `MaxSourceBytes`, and one-shot
  inspection, text/glyph extraction, merge and edit outputs match the full-read path.

The format follows [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/), and the version numbers
follow [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html). A version gets an entry here
before it is tagged, not after: `docs/release-checklist.md` G3 refuses a release whose notes do not exist,
and a version with no notes is a version a consumer cannot evaluate.

**`1.0.0-preview.1` was published to nuget.org on 2026-10-15**, as four packages — `SharpCorePDF.Domain`,
`.Application`, `.Infrastructure` and `.DependencyInjection` — pushed by `publish.yml` from tag
`v1.0.0-preview.1`. The `SharpCorePDF` entry point did not exist in that tree, so the only id on the feed
that a consumer could have installed was a layer. `1.0.0-preview.2` and `1.0.0-preview.3` were bumped here
and never pushed, which is why this file keeps no entries for them: there is no consumer of a version no
feed ever served.

`1.0.0` is therefore the first version that changes the *shape* of the install rather than only the
contents of the layers, and the entry below is written against the published `preview.1` rather than
against an empty feed.

**`1.9.0` was prepared, cut in `CHANGELOG.md` and tagged, and it was never pushed.** The tag `v1.9.0` was
created on 2026-12-10 and stayed local, and `publish.yml` runs on a tag push or on a manual dispatch, so
nothing ran for it and the feed stayed at `1.8.0`. The entry below is kept because the change it describes
is real and it is what the tree held that day; the content reaches the feed inside `1.10.0`, which is the
version that was published on 2026-12-11.

## [1.12.0] - 2026-12-25

### Fixed

- **The PDF/A preflight refuses what the reference validator refuses, and stops refusing documents that
  conform.** Measured with veraPDF 1.30.4 over the pinned corpus (`bb75f4f`, 2,074 files, five profiles) on
  2026-12-25: false successes 148 → **0** and over-refusals 32 → **15** (1b 4, 2b 3, 2u 0, 3b 0, 4 8), with no
  fault, crash or timeout. The `--max-false-success` ratchet in `robustness.yml` is 0; `docs/validation.md`
  records the table and what the analysis still leaves unread.
  - **The rules the analysis did not read** took 98 to 23, each one measured against the reference validator
    and its corpus:
    - the **embedding requirement** (6.2.11.4.1-1, part 1's 6.3.4-1) now follows the text-showing operators:
      only a font a page or form *paints* with must carry its program, a program painted in rendering mode 3
      needs none (the corpus carries the pair), and a `/FontFile3` that resolves to `null` carries none;
    - a **form XObject that states `/Subtype2 /PS` or `/PS`** is refused where the content *paints* it — the
      part 1 corpus carries the same form unpainted in a conforming file and painted in the failing one;
    - **named resources** (6.2.2-2/-3): every name a content stream or a Type 3 glyph procedure uses must be
      defined in the resources that apply, and a form that names one without `/Resources` of its own is
      refused;
    - the **output intent's profile** must be a printer or monitor profile in DeviceGray, DeviceRGB or
      DeviceCMYK, version 4 or earlier (6.2.3-1, part 1's 6.2.2-1), an `ICCBased` stream's `/N` must agree with
      the profile's data colour space (6.2.3.2-2), and part 4 refuses an ICCBased CMYK space that is a copy of
      the output intent's or the blending space's profile (6.2.4.2-3) — the profile identifier at offset 84 is
      compared only when both profiles state one;
    - a **rendering intent** on an image or an inline image (6.2.6-1, part 1's 6.2.9-1);
    - **overprint mode 1** painted in an ICCBased CMYK space (6.2.4.2-2), tracked through `q`/`Q` and the
      graphics state and judged on what an operator paints, since the corpus's conforming files set the same
      state and paint with the component that does not overprint;
    - **DeviceRGB and DeviceCMYK inside Type 3 glyph procedures** (6.2.4.3-2/-3), judged as a page's content
      is;
    - part 1's **subset** rules: a Type 1 subset needs a `/CharSet` (6.3.5-2), and a `/CIDSet` has to name every
      CID a page paints (6.3.5-3, part 2's 6.2.11.4.2-2);
    - **font and colorant names** must be valid UTF-8 (6.1.8-1, part 4's 6.1.7-1);
    - **embedded CMaps** are read (`PdfCidMap`): the CID limit (6.1.13-10, part 1's 6.1.12-10) and the CID of
      every code, which the CIDSet and glyph rules need;
    - the **JPEG 2000 header boxes** (6.2.8.3-1..5): channel count and bit depth of `ihdr`/`bpcc`, the method
      and approximation of every `colr` box, and the enumerated space CIEJab;
    - a **`ToUnicode` value** of zero or a byte order mark (6.2.11.7.2-2, part 4's 6.2.10.7-2), read by
      `PdfToUnicodeMap`;
    - **syntax inside content streams**: a real beyond part 1's ±32767, a string beyond the profile's limit,
      and a hexadecimal string with an odd count or a non-hex character — the content scanner now states them;
    - part 4's own clauses: `/PresSteps` on a page (6.11-2), `/HTO` in a graphics state (6.2.5-3), the keys an
      additional-actions dictionary may state (6.6.3-1), `LZWDecode` as a filter (6.1.6.2-1), and the `/F`,
      `/UF` and MIME type of an embedded file (6.9-1/-2), which also let part 4 keep its embedded files.
    - `PdfAArchivalChecksTests` grows from 84 to 93 tests: a PostScript form painted and unpainted, a name the
      resources do not define, a page's presentation step list, the keys of an additional-actions dictionary,
      an output intent whose profile is not one, overprint mode one, a `ToUnicode` value of zero and a JPEG
      2000 image of five channels.
  - **A second pass over the same corpus** took 23 to **13** (1b 1, 2b 5, 2u 5, 3b 0, 4 2) at the same 15
    over-refusals, each clause again measured against the reference validator's own answer for its file:
    - a **Type 3 glyph procedure uses the resources of its font** — a `/Resources` on the procedure stream
      itself counts, the page's never does (6.2.2-2/-3): the corpus carries `6-2-2-t02-pass-e` and `-fail-a`,
      whose pages are alike and whose procedures differ in exactly that;
    - a **page's own output intent** is the one its content is judged by, where part 4 lets a page state one
      (6.2.4.3-2 against `6-2-4-3-t04-fail-n`, whose page states a CMYK intent while the document states none);
    - an **ICCBased CMYK space inside the alternate of a `Separation` or `DeviceN`** is judged as the space the
      content paints in (6.2.4.2-3 on `6-2-4-4-t01-fail-i/-j`);
    - an **`ActualText` value** may not state a Private Use Area code point (part 4's 6.2.10.8-1), read from the
      property list a `BDC` writes into the stream or names in the resources;
    - an **embedded file of part 4** has to be a document of ISO 19005-1, -2 or -4 itself (6.9-3), which the
      analysis decides by reading the bytes the file holds: a text file conforms to none of the parts, and
      neither does a PDF whose header states four letters instead of four bytes above 127;
    - a **code a non-symbolic TrueType font's encoding leaves unmapped** reaches `.notdef` (6.2.11.8-1, part 4's
      6.2.10.9-1), where a symbolic font's code is left to its program's own character map.
    - `PdfAArchivalChecksTests` grows from 93 to 103 tests: a Type 3 procedure with and without resources of its
      own, a page's own CMYK intent under DeviceRGB, a `Separation` alternate that copies the blending profile,
      an `ActualText` in and out of the Private Use Area, an embedded text file and an embedded PDF with no
      binary comment against one of the part, and a TrueType code the encoding leaves unmapped.
  - **The Adobe Glyph List** came in (`PdfGlyphList`, generated from `glyphlist.txt` and `zapfdingbats.txt` of
    `adobe-type-tools/agl-aglfn`, BSD-3-Clause, whose notice and licence text sit in `NOTICE`), and with it the
    clauses that read a glyph name took the last 13 to **4** (1b 0, 2b 3, 2u 0, 3b 0, 4 1) at the same 15
    over-refusals:
    - **Level U's mapping half** (6.2.11.7.2-1, the five files in 2u): a font without a /ToUnicode map still has
      to give every code a Unicode value, through the glyph names its encoding, its differences or the
      clear-text header of a Type 1 program state, read as the characters the list says they stand for. An
      `Identity-H` font with no map has nothing, and neither has a symbolic TrueType program, whose codes its
      own character map names by glyph and not by character. What this library cannot read is not refused: a
      named encoding it does not carry (`MacExpertEncoding`), a code its program leaves unnamed, and a composite
      font whose CMap names a character collection;
    - the **/CharSet of a Type 1 subset** (part 1's 6.3.5-2, part 2's 6.2.11.4.2-1) has to list the glyphs its
      page paints: the reference validator reads the glyphs the content uses, which the corpus states with a
      conforming subset whose entry omits a glyph its program carries and its page does not paint;
    - a non-symbolic TrueType font's **/Differences names** have to be ones the list holds (6.2.11.6-2, part
      4's 6.2.10.6-2) — the corpus carries one whose single entry is `/grav` — and the glyph names a simple
      font resolves now go through the same list, so a name that used to read as nothing (`parenlefttp`,
      `eacute.sc`) reads as the character it states.
    - `PdfAArchivalChecksTests` grows from 103 to 110 tests: a subset's /CharSet complete and short, a TrueType
      differences array with `/A` and with `/grav`, a Type 3 font whose glyph names are and are not in the
      list under Level U, and an Identity-H font with no map in a Level U document.
  - **The last four** took 4 to **0**, at the same 15 over-refusals:
    - a **string that stops inside a two-byte code** reads as the reference validator reads it — the byte the
      string does not state is `0xFF`, so `(#)` under `Identity-H` is the code `0x23FF` and its CID, width and
      `.notdef` reference follow from that reading (2b `6-2-11-4-1-t02-fail-e` and its part 4 twin);
    - an **extension schema** a source's XMP packet declares is carried into the packet a profile writes when a
      packet the writer keeps — a page's own — states a property of it (6.6.2.3.1-1 on `6-6-2-3-2-t01-pass-b/-d`),
      written fresh around the schema entries that are kept. A declaration nothing else uses is dropped and
      parts 1 and 4 carry none, which leaves `6-6-2-3-3-t01..t04-fail-*` and `6-7-8-t05..t07-fail-a` conforming
      on their own terms.
    - `PdfAArchivalChecksTests` grows from 110 to 113 tests: a string that stops inside a two-byte code, and a
      page that does and does not state a property of the declared schema.
  - **Two over-refusals of part 4 went with that**: a bookmark's `JavaScript` action and the embedded files a
    part 4 document is allowed to carry were both refused, because the analysis tested the list of actions
    parts 1 to 3 forbid where the clause is the whitelist each part states.
  - **The Compact Font Format and Type 3 programs** took 120 to 98. `CffFont` reads a `Type1C` or
    `CIDFontType0C` program: the charstrings INDEX, the charset (a name for a simple font, a CID for a
    `CIDFontType0`), the private dictionaries with their default and nominal advance, and the one operator of a
    charstring that states an advance — the first stack-clearing one, whose subroutines are followed because a
    stem may live in one. A Type 3 glyph states its width in the `d0` or `d1` its procedure opens with. The same
    three clauses are then judged over them: widths (6.2.11.5-1), `.notdef` (6.2.11.8-1) and glyph coverage
    (6.2.11.4.1-2). A code whose encoding names no glyph at all is read as the `.notdef` a renderer paints, which
    is what the reference validator reads it as. Type 1, `MMType1` and Type 3 fonts are now read by the glyph
    walk, which used to pass over them. An attempt at the `/CharSet` completeness rule was reverted: the
    reference validator accepts a subset whose entry omits a glyph the charset names, so the rule refused a
    conforming file.
  - **The font-program rules over TrueType programs** took 128 to 120. The preflight walks the text-showing
    operators of every page and form XObject, maps each code to a glyph through the encoding and the embedded
    program, and judges what it reaches against the program: the widths the font dictionary states against the
    advances the program carries (6.2.11.5-1, one thousandth of an em of tolerance), a text-showing operator
    that reaches `.notdef` (6.2.11.8-1, in every rendering mode), and a glyph the program does not carry
    (6.2.11.4.1-2, which exempts rendering mode 3). Read over `FontFile2` (TrueType and `CIDFontType2`) programs
    in that slice; the CFF and Type 3 programs followed in the one above. A glyph the program carries with an
    empty outline is present: the reference validator accepts a subset whose space glyph has no outline.
  - **Three per-part differences** took the count from 139 to 128: a part 1 **widget** must carry an appearance
    (6.9-2) even though no other part 1 annotation must (part 2's 6.3.3-1 covers them, with its own
    exceptions); part 1 fixes the **DeviceN** colorant limit at eight where part 2 allows thirty-two (6.1.12-9
    against 6.1.13-9); and an **inline image** states a filter from ISO 32000-1 Table 6 — LZW, Crypt, JPX and
    JBIG2 are outside the list (6.1.10-1).
  - **Refusals added**, six rules the analysis did not test: a document that carries a **digital signature**
    (ISO 19005-2 6.4.3-1 requires the digest to cover the whole file, and a rewrite changes those bytes); an
    **action type the part does not list** (the rule is a whitelist — the corpus carries `/NOP`); an
    **additional-actions dictionary** on the catalog or a page (6.5.2-1/-2); an **appearance dictionary with a
    `/D` or `/R` entry** (6.3.3-2); a **button whose normal appearance is one stream** (6.3.3-3); and the 6.1.13
    bounds of object streams and content streams.
  - **Refusals removed**, each read against the rule text and the corpus file that passes: part 1 states no
    appearance requirement (6.5.3), and part 2's 6.3.3-1 exempts a zero-size rectangle, a Popup, a Link and —
    part 4 — a Projection; **part 1's implementation limits are its own** (reals ±32767, strings 65535 bytes, no
    floor on a non-zero real); an alpha within one part in a million of 1 is opaque (part 1's 6.4-5/-6); a part 1
    CIDFontType2 may omit `/CIDToGIDMap`; `/Subtype2 /PS` on a form is a part 2 rule (6.2.9.1-1); and an image or
    form without `/Resources` is painted under the page's, so a `/DefaultCMYK` that the page's resources state
    counts.
  - `docs/tools/validate-preflight-corpus.py` grows `--judge-batch` (one veraPDF process per 25 files) and
    `--match` (a path filter), which is what makes the 2,074-file measurement take minutes instead of hours; the
    verdict of a file does not depend on what else is in its batch. `PdfAArchivalChecksTests` grows from 63 to
    73 tests.
- **The 6.1.13 bounds now reach the numbers inside streams.** `PdfASyntaxChecks` scans the decoded payload of
  every object stream: the byte scan skips everything behind a `stream` keyword, and the writer flattens an
  object stream into ordinary objects, so an integer outside the signed 32-bit range used to travel from a
  compressed object into the result unchecked. `PdfAContentChecks` bounds the numbers of every content stream it
  already walks — page, form XObject, appearance and Type 3 glyph procedure — so a page that paints with a
  number outside the bounds is refused before a byte is written instead of being written and rejected by a
  validator afterwards. No public member changes. `docs/validation.md` records that the `--max-false-success`
  ratchet stays at 148 until the weekly robustness run measures the new count, because a count this page states
  is a measurement and this slice has not been measured.
- **`PdfSignatureProblemKind.TimestampTrustUnsupported`, so a caller who asks for a timestamp to be checked
  is told that it was not.** `PdfTrustOptions.CheckTimestampTrust` defaulted to `true` while nothing read
  it: a signature carrying a token was reported as time-stamped, and a reader of the options could believe
  the authority's signature and its anchors had been verified. Asking for that check now yields one
  `TimestampTrustUnsupported` problem per signature that carries a token, and no check is made — the same
  shape `AllowOnlineRevocationCheck` already has, so the boundary is named instead of assumed. The member is
  appended as value 14, so no existing member changes its number.

### Changed

- **A weekly job now checks the merge budgets instead of leaving them to whoever reads the table.**
  `perf.yml` runs `tools/SharpCorePDF.Measure --json` on a Monday and hands the reading to the new
  `docs/tools/check-perf-budget.py`, which answers on the two gates `docs/measurements.md` restated — at most
  1 ms per extra source and allocations at most 2.5× the input bytes — plus the throughput budget. The
  allocation gate is asked of the rows whose input is at least 50 MB: on the 1 MB rows the ratio is the
  per-source floor at work (`150 sources x 6.7 KB` allocates about nine times its input), so a ratio gate over
  every row would gate the wrong quantity. A run on this workstation reads 0.58 ms per extra source over 150,
  0.36 ms over ten, 1.11–1.28× allocated on the large rows and 511 MB/s, and every gate holds. The workflow
  runs weekly rather than per pull request because the numbers are wall-clock on a shared runner;
  `docs/workflows.md` indexes it as the eighth workflow.
- **The mutation sweep can now fail below an agreed floor, and the WordExtractor fixtures that named its
  survivors are in the suite.** `mutation.yml` passes `mutation-summary.py --threshold` the
  `MUTATION_FLOOR` repository variable when it is set (with `pipefail`, so a lower score is a red run rather
  than `tee`'s exit code), and reports only while it is unset — a floor has to come from a recorded sweep,
  which is the rule `docs/adr/0002` sets. `WordExtractorTests` adds six tests over the three shapes the scoped
  reading recorded as survivors: two glyph sizes on one baseline, a baseline drift that equals the tolerance
  and one that passes it, in both the raw and the page order, where the bound also decides whether a
  right-to-left pair is reversed.
- **A pack now checks itself against the package nuget.org last served.** `EnablePackageValidation` with
  `PackageValidationBaselineVersion 1.11.0` is on for the four layers (`src/Directory.Build.props`), so
  `dotnet pack` compares the assemblies, their target frameworks, the dependency groups and the contents with
  the published package and fails on a break that is not a line in the API text — a leg that disappears, a
  dependency that moves, an assembly that leaves a package. `PublicAPI.Shipped.txt` still freezes the surface
  as text; this is the other half. Both pack runs of the current tree pass against 1.11.0, and a deliberately
  wrong baseline fails at restore (`NU1102`), which is what shows the check is engaged rather than skipped.
  Raising the baseline belongs in the change that publishes the next version.
- **The two options that did nothing no longer read like promises.** `PdfTrustOptions.CheckTimestampTrust`
  and `PdfLayoutOptions.IncludeImages` both defaulted to `true` and both had no effect. They now default to
  `false`, which is the state the engine is in: image regions are still not part of a block or of an export,
  and a timestamp's time is still not verified here. Both keep their place on their records so the shape does
  not change when the behaviour arrives; chapter 21 and chapter 23 of the manual say the same.
- **The independent validators move to their current releases, and Dependabot now watches the manifest.**
  `docs/tools/validation-requirements.txt` pins `pikepdf 10.19.0`, `pyhanko 0.38.2`,
  `pyhanko-certvalidator 0.33.2`, `pypdf 7.4.2`, `pymupdf 2.3`, `pypdfium2 5.16.0` and `fonttools 4.69.1`;
  the other five pins were already current. Re-run against the regenerated corpus with the new versions:
  `validate-text.py`, `validate-encryption.py`, `validate-incremental.py`, `validate-signatures.py` and
  `validate-pdf.py` all pass, and `validate-xlsx.py` passes on both XLSX examples. `.github/dependabot.yml`
  gains a `pip` entry for `/docs/tools`: Dependabot's pip fetcher matches a file whose name contains
  "requirements" and ends in `.txt`, so the pins get a weekly pull request instead of going stale in a folder
  nobody schedules.
- **A warning is an error, and the SDK this repository builds with is stated.** `TreatWarningsAsErrors` is
  on for the four packages (`src/Directory.Build.props`) and repeated on the solution build in `ci.yml`,
  `publish.yml` and `codeql.yml`, so a warning added in `tests/`, `examples/` or `tools/` fails the run the
  same way one in `src/` does. The tree builds with 0 warnings today, which is what makes the gate free to
  hold. `global.json` pins SDK `11.0.101` with `rollForward: latestFeature` instead of leaving the version
  to whichever SDK a runner or a workstation happens to have installed; the 10.0 band stays installed
  because the net10.0 app host comes from it, not from the SDK that drives the build.
- **The two XLSX examples stop resolving their transitive packages at a floor.** ClosedXML 0.105.1 states
  `DocumentFormat.OpenXml [3.1.1, 4.0.0)` and `ExcelNumberFormat 1.1.0` or later, and NuGet takes the
  lowest version a range allows, so both examples ran `DocumentFormat.OpenXml 3.1.1` and
  `ExcelNumberFormat 1.1.0` while the prototype beside them already named `3.5.1`. They now pin
  `DocumentFormat.OpenXml 3.5.1`, `ExcelNumberFormat 1.2.0` and `System.IO.Packaging 11.0.1`, which stays
  inside ClosedXML's own ranges. `SixLabors.Fonts` is left alone on purpose: ClosedXML caps it below
  3.0.0, so the 3.2.1 that `dotnet package list --outdated` reports would be a downgrade. Both examples
  still write their three workbooks and `docs/tools/validate-xlsx.py` passes on both. Nothing here ships:
  both projects are `IsPackable=false`, and the four packages keep their zero third-party runtime
  dependencies.

## [1.11.0] - 2026-12-15

### Added

- **A JBIG2 page now comes back as pixels, whether it is coded as an MMR generic region or an arithmetic one.**
  `JBIG2Decode` was the last filter handed back undecoded; the reader now walks the JBIG2 segment structure far
  enough to find the page information and the generic region a page is coded in, and reconstructs the shape a
  scanned page usually has — a single generic region covering the page — by two paths: an MMR (T.6 / CCITT
  Group 4) region through the CCITT decoder this library already has, and an arithmetic (MQ) region for templates
  0–3 through the entropy decoder written here against T.88 Annex E (it shares the JPEG 2000 MQ probability table
  but uses the JBIG2 initialization and byte-in the standard states), with or without typical prediction. The
  one-bit page reaches `DecodedPixels` as `Gray8`, and `Data` stays the stored payload. A page that needs a symbol
  dictionary, a text region, generic refinement, a `JBIG2Globals` stream or typical prediction over non-standard
  adaptive template pixels is reported with `ImageFilterVariantUnsupported` rather than half-decoded; a malformed or
  truncated stream is `ImageDataUnreadable`. The decoder is written here against ISO/IEC 14492-2 (T.88) with no
  package and no native library. Nine committed fixtures — the CCITT G4 strip, and the arithmetic streams written for
  templates 0–3 with and without typical prediction (`jbig2enc` for template 0, this repository's own encoder for
  templates 1–3) — are decoded by `jbig2dec` to the bitmaps committed beside them, byte for byte, and
  `docs/tools/validate-jbig2.py` repeats that reading on every push (`docs/validation.md` check 14). No public member
  is added; the samples land in the read model the other filters already fill.
- **A JPEG 2000 codestream with a wavelet decomposition now decodes to pixels, bit-exactly.** `JPXDecode`
  reconstructed the samples of a reversible codestream without a decomposition since `1.10.0`; the inverse 5/3
  lifting of ISO/IEC 15444-1 Annex F is now ported in `JpxWavelet` and runs over every decomposition level the
  `COD` marker states, including tiled codestreams and multi-component images, with the sub-band exponents `QCD`
  states for each band. The tier-1 decoder uses each sub-band's orientation (HL, LH, HH), and the packet walk
  follows LRCP across resolutions and components with the per-band bit-plane count. Three OpenJPEG-written
  fixtures are committed with the pixels Pillow decodes from them beside them — a 19 × 13 grayscale image at two
  levels, a 16 × 16 RGB image at two levels, and the same image in 8 × 8 tiles at one level — and decode byte for
  byte; `docs/tools/validate-jpx.py` names all eight fixtures. A lossy codestream, inverse quantization, the
  inverse 9/7 path and the inverse RCT/ICT were refused with `ImageFilterVariantUnsupported` until the slice
  below landed. No public member is added.
- **A JPEG 2000 codestream that states the reversible colour transform now decodes to RGB pixels, bit-exactly.**
  `JPXDecode` previously refused a `COD` component transform as a variant; `JpxColourTransform` now applies the
  inverse RCT of ISO/IEC 15444-1 Annex G (`G = Y - ((Cb + Cr) >> 2)`, `R = Cr + G`, `B = Cb + G`, with the
  arithmetic floor) over three same-length planes after the inverse wavelet and before the level shift. A
  component transform on anything other than three reversible components is still refused with
  `ImageFilterVariantUnsupported`, as is the irreversible colour transform until the 9/7 slice. An OpenJPEG-written
  `mct=1` fixture, `jpx-rgb-wavelet-rct.jp2`, is committed with Pillow's pixels beside it and decodes byte for
  byte; `docs/tools/validate-jpx.py` now names nine fixtures. No public member is added.
- **A lossy JPEG 2000 codestream now decodes, with or without the irreversible colour transform.** The reader
  reads the scalar-derived and scalar-expounded quantization tables `QCD` states (exponents and mantissas),
  computes each band's step, scales the tier-1 coefficients into floating point, runs the inverse 9/7 lifting of
  ISO/IEC 15444-1 Annex F in `JpxWavelet`, and applies the inverse ICT across three components in
  `JpxColourTransform` before rounding and the level shift. Both `jpx-rgb-lossy.jp2` (`mct=0`) and the new
  `jpx-rgb-lossy-rct.jp2` (`mct=1`) decode within the two sample levels ADR-005 allows; `docs/tools/validate-jpx.py`
  now names ten fixtures. A wavelet and quantization style that disagree, or a component transform over anything
  other than three components, remains refused with `ImageFilterVariantUnsupported`. No public member is added.
- **Every JPEG 2000 variant the decoder refuses is now pinned by a fixture and an external reading.** Ten
  OpenJPEG-written fixtures commit the code-block styles (bypass, reset, termination, vertical-causal,
  segmentation symbol), precincts, the `RLCP` progression order, component subsampling, a non-zero image/tile
  origin and a three-tile-part tile; each is reported with `ImageFilterVariantUnsupported`, and
  `docs/tools/validate-jpx.py` now names twenty fixtures. `docs/tools/make_jpx_variant_fixtures.py` regenerates
  them through `opj_compress`. No public member is added.
- **JBIG2 symbol dictionaries and text regions decode to `Gray8`.** Arithmetic symbol dictionaries (independent
  glyphs, height classes and exported-symbol runs) and arithmetic text regions (strips, symbol IDs, reference
  corners and combination operators) decode bit-exactly against `jbig2dec` on a committed 64 × 32 symbol page;
  the page's `/DecodeParms /JBIG2Globals` stream is resolved and decoded through its filters, and a missing globals
  stream is a variant rather than damage. No public member is added.
- **JBIG2 generic refinement and multi-region composition decode to `Gray8`.** Both refinement templates and
  `TPGRON` are decoded against the page or a referred intermediate region, regions compose with all five
  combination operators onto a page cleared to its default pixel, and segment type codes follow the standard
  (39 immediate lossless generic, 40/42/43 generic refinement, 50 end of stripe, 51 end of file). `jbig2dec`
  validates 14 committed JBIG2 fixtures. No public member is added.
- **PDF/A preflight reads the rendering-intent and core font rules.** Rendering intents selected by `ri` or an
  extended graphics state `/RI` must be one of the four ISO 19005 allows; composite fonts must state `/Encoding`
  as a name or CMap stream, have one CID descendant with `/CIDSystemInfo` (`Registry`, `Ordering`, `Supplement`),
  and a `CIDFontType2` descendant must state `/CIDToGIDMap` as `/Identity` or a stream; non-Type3 font descriptors
  must carry the required entries (`FontName`, `Flags`, `FontBBox`, `ItalicAngle`, `Ascent`, `Descent`, `CapHeight`,
  `StemV`). No public member is added.
- **The rest of the PDF/A preflight limits are checked.** Image and form XObjects are checked for `/Alternates`, `/OPI`, `/Interpolate`, bit-depth and reference/PostScript forms; halftone transfer functions follow the primary/custom colorant rule; `Separation`/`DeviceN` arrays are checked for colorant consistency, missing Colorants entries and the 32-colorant limit; fonts add `/Type`, subtype, `/BaseFont`, simple-font widths, `FontFile3` subtype, TrueType symbolic/non-symbolic encoding and embedded cmap presence, predefined/embedded CMaps with `UseCMap`/`WMode` and `CIDSystemInfo` agreement; Type 3 glyph procedures are scanned for undefined operators; and the raw syntax bounds cover odd-length hex strings, 32-bit integers, real/string/name limits, `q`/`Q` nesting and page-box sizes. No public member is added.

### Fixed

- **The tier-1 zero-coding context mapping had the HL and LH sub-band orientations swapped.** OpenJPEG's generated
  LUT gives orientation 1 (HL) the horizontal/vertical-swapped context and orientation 2 (LH) the unswapped one;
  `JpxContextLabels.ZeroCodingContext` did the opposite, which the committed wavelet fixtures happened not to
  distinguish and the new reversible-colour-transform fixture did, in the HL and LH bands only. The mapping now
  matches the reference and `JpxContextLabelsTests` pins asymmetric neighbour counts for both orientations.
- **A `JPXDecode` payload whose stored codestream length happened to equal `width × height` was exposed as raw
  pixels instead of being decoded.** `ImagePixels.Of` treated the compressed bytes as uncompressed eight-bit
  samples when their length matched the declared geometry; it now excludes `JPXDecode` the way it already
  excluded `DCTDecode`, so the samples the reader reconstructed are what a caller receives.
- Text and layout extraction stay fast on pages with very large numbers of lines. The lines found are unchanged.
- **The JPEG 2000 fixture validator compared a subsampled codestream on the wrong grid.** `validate-jpx.py` asked `opj_decompress` without `-upsample`, which writes the 16 × 16 component resolution of `jpx-variant-subsampling.jp2` rather than its 31 × 31 image grid, and the reference pixels committed beside it were Pillow's decode of the subsampled codestream — Pillow interleaves the component planes at the image size, which is not a reading of the fixture. The reference is the lossless input expanded to the grid by nearest neighbour, `opj_decompress` is now asked for `-upsample` (and agrees exactly), the generator reproduces that reference, and a Pillow-only run reports that fixture as skipped; `validation.yml`'s JPEG 2000 check failed on the comparison before. No public member is added.
- **Two lines that start on one baseline now read in a fixed order: top to bottom, then left to right.** `PdfPageContentReader` ordered the lines of a page with `List.Sort`, which is not stable, compared by the baseline of the first word; a heading whose code span is set in a smaller face splits into two lines that start on the same baseline ("What `JBIG2Decode`" and "answers today"), and their order then came from the sort's internal pivots rather than from the page — the manual builder's own check read one heading as "answers today What JBIG2Decode" and failed. A tie on the baseline is now broken by the left edge (`PdfPageContentReader.ReadingOrder`), pinned by `PdfContentReaderTests.Orders_lines_top_to_bottom_and_then_left_to_right`. No public member is added.

## [1.10.0] - 2026-12-11

### Added

- **A JPEG 2000 image now comes back as pixels, for the reversible codestream this build reconstructs.**
  `JPXDecode` was framed since `1.9.0` and handed back undecoded; the reader now runs the decoder over the
  payload and exposes the samples through the read model the way `DCTDecode` has since `1.2.0`: `Data` stays
  the stored codestream, `DecodedPixels` carries the samples and `PixelFormat` is `Gray8`, `Rgb24` or `Cmyk32`.
  The decoder is written here against ISO/IEC 15444-1 Annexes B.10, C and D — the MQ arithmetic coder, the
  tier-1 bit-plane passes, the packet headers and tag trees, the code-block walk and the level shift — with no
  package and no native library, and it is held to OpenJPEG's own `opj_decompress`: the four committed
  reversible fixtures decode to the pixels committed beside them **bit for bit**, and
  `docs/tools/validate-jpx.py` repeats that reading on every push (`docs/validation.md` check 13).
- **`PdfWarningKind.ImageFilterVariantUnsupported`**, so "this codestream is in a form this build does not
  reconstruct" is a different answer from "this file is damaged" and from "this library does not know this
  filter". It is one member added to the enum, snapshotted in `PublicAPI.Unshipped.txt` in the same commit, and
  a `switch` over `PdfWarningKind` already had to keep a `default` arm.

### Changed

- **A JPEG 2000 payload that identifies itself and cannot be read is now damage for the whole payload**, not
  only for its frame: a codestream whose main header reads but whose tile data is missing, broken or cut short
  is reported with `ImageDataUnreadable` and no pixels, where `1.9.0` reported it as an undecoded filter. The
  distinction a caller sees is unchanged in shape — damage, unsupported form, unknown filter — and is now made
  against the samples rather than against the main header alone.
- **The documented answers of `JPXDecode` narrowed and sharpened**: a codestream outside the subset that is
  ported (a wavelet decomposition, precincts, a progression order other than LRCP, a code-block style beyond the
  default, a component transform, subsampled components, a second tile-part for one tile) is refused with the
  new warning rather than the generic one. `docs/parity.md` row 14, the manual's chapters 8 and 27 and
  [`ADR-005`](docs/adr/0005-image-filter-decoders.md) state the subset and the remaining slices.

### Known limits at 1.10.0

- **The JPEG 2000 decoder reconstructs the reversible 5/3 codestream only.** Inverse quantization, the 5/3 and
  9/7 lifting steps and the RCT/ICT component transform are the next slice, so `jpx-rgb-lossy.jp2` and any
  codestream with a wavelet decomposition is refused with `ImageFilterVariantUnsupported` rather than decoded.
- **`JBIG2Decode` remains a pass-through.** Its payload is handed back with `IsDecodable` cleared, exactly as
  `1.9.0` did, and ADR-005 schedules it after the JPEG 2000 wavelet.
- The two limits `1.9.0` named are unchanged and unrelated: no symbol package signing, and the 90% new-code
  coverage floor is measured locally rather than entered on the SonarCloud gate.

## [1.9.0] - 2026-12-10

### Added

- **A JPEG 2000 payload is framed before it is decoded, so a broken one is damage rather than an unknown
  filter.** The reader reads the JP2 box structure (`jP  ` signature, `ftyp`, `jp2h`/`ihdr`, `jp2c`) and a raw
  codestream's main header (`SOC`, `SIZ`, `COD` up to `SOT`), which answers the image's width, height,
  component count, sample precision, wavelet (5/3 reversible or 9/7 irreversible), component transform and
  decomposition levels without decoding a sample. `JPXDecode` (and its `JPX` abbreviation) is therefore
  recognised: a well-formed payload still returns its stored bytes with `IsDecodable` cleared, because the
  samples are the next slice, but a codestream that identifies itself as JPEG 2000 and is broken is reported
  with `ImageDataUnreadable` instead of `ImageFilterUnsupported`. A blob that is not recognisably JPEG 2000
  keeps the old, safer answer. No public member is added and no existing contract changes; the parser is
  internal, and its tests build marker bytes by hand. Decoding the samples — tier-1, tier-2 and the wavelet —
  is [`ADR-005`](docs/adr/0005-image-filter-decoders.md)'s next slice and is not claimed here. The parser is
  validated against five real JP2/J2K files OpenJPEG wrote through Pillow 13.0.0 — grayscale, RGB, lossy,
  tiled and a bare codestream — whose reference pixels are committed beside them for the sample decoder that
  follows.

### Changed

- **Every external package moves to its current release.** `Microsoft.Extensions.*` goes from 10.0.12 to
  11.0.1 in the registration package, the examples, the test host and the validation harness;
  `SonarAnalyzer.CSharp` from 10.35.0.4138 to 10.38.0.16364 in the build; the test stack to xUnit v3 4.0.4 on
  Microsoft.Testing.Platform 2.5.3, Microsoft.NET.Test.Sdk 18.13.0 and coverlet.collector 10.1.1; and
  `System.Security.Cryptography.Pkcs` to 10.0.16 in the comparison harness, which stays on the net10 servicing
  line its comment asks for. The `Microsoft.Extensions.*` number is the one a consumer sees, so it is stated
  here rather than left to a lock file, and it differs per leg: a `net10.0` caller resolves 11.0.1, which
  ships `lib/net10.0` beside `lib/net11.0` and so keeps that caller on a `net10.0` assembly instead of the
  `netstandard2.0` fallback, while a `net11.0` caller takes the same assemblies from the
  `Microsoft.NETCore.App` shared framework — .NET 11 carries them in-box, .NET 10 does not — which is why the
  packed `net11.0` dependency group states no `Microsoft.Extensions.*` at all. No public member changes; both
  test legs pass (1,494 tests each), the Windows AOT publish still reports `aot=True pages=2 chars=26
  bytes=1348` with `AOT smoke: ok`, `dotnet pack` writes five `.nupkg` and four `.snupkg` at `1.9.0`, and the
  build stays at zero warnings.
- **The analyzer bump raised one new rule, and the answer is recorded rather than coded.** `S2365` asks for
  `PdfPageDetail.Links` to become a method so a property stops copying a collection. The copy *is* the answer
  for a filtered view, caching it in a record would survive a `with` expression that replaced `Annotations`,
  and the property has been public since 1.2.0 — so the decision is written in `src/.editorconfig` with the
  reason and `// NOSONAR` on the line, the mechanism `CONTRIBUTING.md` names for exactly this case. The
  scoped mutation reading this file took is in [`docs/mutation-testing.md`](docs/mutation-testing.md).

## [1.8.0] - 2026-11-28

### Added

- **Twelve independent validation checks, in CI.** `validation.yml` puts the example output and a new
  validation corpus — written by `tools/SharpCorePDF.Validation`, with a manifest of the text, passwords,
  permissions, revisions and signature coverage each document must have — through qpdf, three text
  extractors, four readers of the RC4/AES encryption matrix (qpdf, MuPDF, pypdf, pdf.js), fontTools and OTS,
  PDFium against MuPDF, pyHanko, the incremental-update invariants and four synthesized hostile documents.
  `robustness.yml` runs weekly: libFuzzer over the parser and the DCT, CCITT, LZW, Flate and RunLength
  decoders, the veraPDF and pdf.js corpora one process per file, and the PDF/A writer judged by veraPDF over
  the veraPDF corpus. `compliance.yml` cross-validates PDF/A-4 too. No shipped package changes; nothing new
  reaches a consumer. [`docs/validation.md`](docs/validation.md) records each check, how it was shown to fail
  before it was trusted, and the defects below.

- **`PdfEngineOptions.MaxDecodedStreamBytes`** (128 MiB by default) bounds what one stream may decode to.
  `MaxSourceBytes` bounds the input only, and Flate reaches about a thousand to one.
- **`PdfEngineOptions.MaxFormPaintsPerPage`** (100,000 by default) bounds how many times one page may paint a
  form XObject, across every level of forms inside forms; a page that reaches it is read as far as it got, with a
  `PdfWarningKind.FormPaintLimitExceeded` remark. `PdfWarningKind.PdfAFeatureRepaired` reports an entry a PDF/A
  conversion set right in the copy.

### Fixed

- **Looking for signatures in a form no longer takes exponential time.** The walk of the form's field tree was
  bounded in depth but followed every path, so a form whose levels each list the next level twice has two to the
  power of its depth paths: forty levels, a 2.6 KB file, and the validation never finished. The `document` fuzz
  target found it as a timeout. Each field is now read once, as the other field-tree walks already do.
- **A media box whose digits overflow a double no longer crashes a read or an edit.** A number too large for a
  double reads as infinite, and three readers passed it to a constructor that refuses it, so the `document` fuzz
  target found a 378-byte file that threw `ArgumentOutOfRangeException` from the inspection, the page reader and
  the edit engine. Such a box is now taken as unreadable, and the page is described as A4 with a remark, as one
  with no box is.
- **A hybrid-reference file is read.** Its classic table lists the objects it keeps in object streams as free, so
  a reader that knows no streams skips them, and describes them in the stream the trailer's `/XRefStm` names. The
  table kept the first entry it met, so the free entry hid the one in the stream, and such a file read as having
  no pages. The stream may now answer for the numbers its own section's table frees, and is read before the
  revision `/Prev` points at, as ISO 32000-1 7.5.8.4 orders them.
- **An object stream no longer answers for an object the table places elsewhere.** A stream still holds the
  copies it held when it was written, and loading it to resolve one object cached every object inside it: an
  object a later revision rewrote in the file body came back stale, and one a later revision freed came back
  from the dead, depending on which object was resolved first. Only the numbers the table places in a stream
  are taken from it, and the table is consulted before any cache.
- **A page that paints forms without end is read up to a budget.** A form that paints the next form forty times,
  six levels down, is under the depth limit and the guard against a form that paints itself, and asked a
  3.6 KB document for four billion paints: the read did not finish. Both the text walk and the image walk
  now count the paints of a page against `MaxFormPaintsPerPage`, and the form content of a page against 256 MiB, and
  keep a small per-page cache so a form painted again is not decoded again.
- **Form field appearances state `/Resources`.** A check box or radio button draws no text, names no font, and
  its appearance stream had no `/Resources`; the Arlington model of PDF 1.7 and later requires the entry.
- **The PDF/A conversion sets right, removes, or refuses more of what the profiles name.** The analysis
  never looked at a content stream, a bookmark, an annotation's flags or a form's actions; the veraPDF test
  corpus, converted and judged by veraPDF 1.30.4, showed it writing documents that still broke the rule. Now:
  an annotation's Print flag is set when it is missing (`PdfAFeatureRepaired`); a hidden annotation and a type the
  profile does not list are refused; a widget's and a field's actions, and an XFA form, are dropped; a forbidden
  action is found along `/Next` chains and on bookmarks, pages and the open action, and the forbidden set is the
  one the profiles list (`SubmitForm` is permitted, `ResetForm`, `Hide`, `SetOCGState`, `Trans`, `GoTo3DView`,
  `SetState` and `NoOp` are not; a named action must be one of four); content that paints in `DeviceCMYK`, through a
  `Separation` or `DeviceN` alternate included, under an RGB intent, an operator ISO 32000 does not define, and
  the graphics-state keys the profiles forbid are refused; and a source that already states a usable
  `GTS_PDFA1` output intent keeps it instead of being re-labelled sRGB. `docs/validation.md` has the measurement.

- **Security: signature wrapping.** The validator required only that the byte range start at 0 and end at the
  end of the file, so bytes written into the unsigned gap could close the signature value early and add
  entries while the digest still matched, and the signature was reported valid and covering the whole
  document. The gap must now be exactly one hexadecimal string equal to the dictionary's `/Contents`;
  anything else is `MalformedByteRange`, integrity `Unknown`, and `CoversWholeDocument` false.
- **Security: decompression bombs.** Flate, LZW and RunLength streams decoded without a limit, so a 1.1 MB
  document took the process past 1 GiB. They now stop at `MaxDecodedStreamBytes`; buffer growth no longer
  overflows past 1 GiB.
- **Security: stack overflow.** A chain of streams whose `/Length` is the next stream was resolved by
  recursion, and 60,000 links ended the process. The chain is followed no deeper than `MaxNestingDepth`;
  past it the stream is found by its `endstream` keyword, as for a `/Length` cycle.
- **Security: allocations sized by the file.** An object stream's `/N` sized two arrays before anything checked
  it (513 bytes asked for 16 GiB), and a JPEG frame's 16-bit width and height sized the sample planes before
  the caller's budget was consulted. `/N` is now bounded by what the stream can hold, a JPEG above the budget
  is measured from its header without being decoded — the same answer as before, without the allocation —
  and the working sizes are computed in 64 bits.

- **A JPEG scan header is checked before it is used.** A Huffman table selector above 3, and a progressive
  scan whose spectral selection runs past coefficient 63 or starts after it ends, indexed past the decoder's
  tables (`IndexOutOfRangeException`); such a scan is now refused and the image reported undecodable.
- **The empty name is a dictionary key like any other.** `/` on its own is a name PDF allows; four documents
  of the pdf.js test corpus use it as a key and did not open at all (`ArgumentException`).
- **A glyph drawn upside down has a box.** A negative font size made `PdfGlyph.BoundingBox` throw, so text
  extraction faulted on the page.
- **`PdfDate.TryParse` answers instead of throwing** for a time-zone offset beyond fourteen hours, which it
  now reads as no offset; one malformed `/CreationDate` no longer fails the inspection of the document.

- **An incremental update appends what changed, and only that.** `UseIncrementalUpdate` appended a copy of
  the whole document under new object numbers: the file grew by its own size per edit, and the signature
  dictionary of a signed source was written again after signing, so validators that look at what changed
  after a signature (pyHanko, Acrobat) saw the signed field as modified. The edited document's objects now
  keep their numbers and an object written exactly as the source already states it is left out — rotating a
  page of a signed document appends 716 bytes and three objects instead of 20,969 bytes and twelve.
- **An incremental update keeps the permanent identifier.** The first element of `/ID` is the source's in
  every revision, as ISO 32000-1 §14.4 requires; only the second element is new.

- **A merge writes a media box for a page that states none.** Every page of a PDF needs one; a source page
  with none, and none to inherit, was copied without it, and each reader assumed its own size. It is now
  written with the A4 box the inspection already describes it with, and `PageSizeAssumed` says so.
- **Copied real numbers keep their value.** A merge or an edit rewrote every real it copied to five decimals —
  a Type 3 font matrix of `0.000012` became `0.00001`, seventeen percent off, and `0.000004` became `0`. A real
  read from a document is now written back from its own text. A real too large for the formatter's buffer no
  longer fails the write of the whole document (found by the `document` fuzz target in its first run).
- **The image copy route refuses damaged Flate data with `PdfSourceFormatException`** instead of letting the
  decompressor's `InvalidDataException`, or the `ZLibException` it throws for some inputs, reach the caller
  (both found by the `flate` fuzz target).
- **An edit reads a page's rotation the way the inspection does.** A `/Rotate` that is not a multiple of 90
  made the edit engine throw `ArgumentOutOfRangeException` (found by the `document` fuzz target), and a real
  or indirect `/Rotate` was read as no rotation at all. Both now take the nearest quarter turn, the rotation
  the inspection already reported, and a value beyond the range of `int` is reduced instead of wrapped.
- **Annotations satisfy the Arlington model.** A free text annotation states the `/DA` ISO 32000-1 requires,
  and every annotation appearance states its `/Resources` (found by the Arlington check in its first run).
- **A cross-reference table whose offsets moved is rebuilt.** Bytes inserted or removed after a table was
  written — a converted line ending, a prepended byte order mark — leave a table that parses and offsets that
  land inside other objects. Reconstruction used to run only when no table or no catalog was found; it now
  also runs when the catalog's offset, or most of a sample of offsets, does not land on its own object.
- **Reconstruction looks inside object streams.** A PDF 1.5 file whose cross-reference stream is lost keeps
  its catalog and pages in object streams, which a scan for object headers cannot see; it was refused with
  "no document catalog". The objects of every object stream the scan finds are now indexed, and `/Root` is
  taken from the dictionary of the last cross-reference stream.
- **Hardening.** AESV2 always uses a sixteen-byte key, as AES-128 requires, so a file that declares a shorter
  one opens. A predicted row is sized in 64 bits on the whole-buffer path too: declared columns and colours
  whose product wrapped to zero looped forever, and to a negative number threw `ArgumentOutOfRangeException`.
  A stream whose length is wrong is cut where its compressed data is complete — where its Adler-32 matches —
  rather than at the first `endstream` whose bytes inflate, and at most sixteen candidates are inflated. A
  reference to a generation the table does not list resolves to null, as ISO 32000-1 reads it.
- **A revision appended to a file that uses cross-reference streams ends in one.** Edits and signatures
  appended a classic table chained to a stream; they now write the form the document uses.
- **Copying a listed attachment that embeds nothing writes nothing.** A file specification in the embedded
  files tree that only names an external file is listed, with a warning and a length of zero; copying it
  threw `ArgumentException` as if the caller had passed a file of another document (found by the veraPDF
  corpus run, `isartor-6-1-11-t01-fail-a.pdf`).
- **A merge walks a deep or looping outline without ending the process.** The outline was copied
  recursively, one stack frame per level, and a source nested about fifty thousand levels deep overflowed
  the stack. The walk stops at 256 levels with `BookmarksTruncated`, and a bookmark reached a second time
  — a `/First` or `/Next` that points back up the tree, or a child two parents share — is copied once and
  reported with `BookmarkSkipped` (found by the `document` fuzz target).
- **Rebuilding a table passes over the offsets it cannot read.** Reconstruction keeps the damaged table's
  entries beside the ones its scan finds, and the search for a cross-reference stream's trailer sliced the
  document at each of their offsets unchecked: one past the end of the file, or beyond the range of an
  index, threw `ArgumentOutOfRangeException` instead of letting the rebuild find the catalog (found by the
  `document` fuzz target).

- **Run-length images are decoded.** `RunLengthDecode` joins Flate, LZW and the two ASCII filters: a
  bilevel or scan-style image that declares it now yields its samples — and `Gray8`, `Rgb24` or `Cmyk32`
  pixels — rather than `ImageFilterUnsupported`, and a stream that ends without its end-of-data byte is
  decoded as far as it goes. [`ADR-005`](docs/adr/0005-image-filter-decoders.md) scopes the remaining four
  filters — `CCITTFaxDecode`, `DCTDecode`, `JPXDecode` and `JBIG2Decode` — with the evidence path each one
  has to meet.
- **CCITT fax images are decoded.** `CCITTFaxDecode` covers Group 3 (one- and two-dimensional) and Group 4
  for bilevel images — `K`, `Columns`, `Rows`, `BlackIs1`, `EncodedByteAlign` and `EndOfLine` are honoured —
  so a scanned page now yields its samples (and `Gray8` pixels) instead of `ImageFilterUnsupported`. The
  decoder is checked against Group 3 and Group 4 strips Pillow wrote through libtiff, with the bitmap
  Pillow decodes as the reference; [`ADR-005`](docs/adr/0005-image-filter-decoders.md) schedules
  `DCTDecode`, `JPXDecode` and `JBIG2Decode` next.
- **Baseline JPEG images are decoded.** `DCTDecode` now yields samples — `Gray8` for one component,
  `Rgb24` for three (YCbCr converted) and `Cmyk32` for four with the Adobe YCCK transform — while `Data`
  keeps the stored JPEG and `DecodedPixels` carries the samples, so a caller can have either. Baseline and
  extended sequential (SOF0/SOF1) are decoded, and a subsampled component is upsampled with libjpeg's
  3:1 fancy filter, so a 4:2:0 fixture matches a reference decoder within two levels. Progressive (SOF2)
  followed in the next entry.
- **Progressive JPEG images are decoded.** `DCTDecode` now reads the multi-scan form too: spectral
  selection and successive approximation accumulate in the quantised coefficient grids the scans share,
  and the inverse DCT runs once at the end, so a non-interleaved AC scan (one component) and an
  interleaved DC scan (every component, MCU order) land on the same blocks. Seven progressive fixtures —
  4:4:4, 4:2:0, grayscale, CMYK, a non-square 32 x 16 image, a sparse one that uses the EOB and zero runs,
  and one with 150 restart markers — each matches Pillow within two levels of every sample. The AC
  refinement's two conventions — the sign bit is read before the correction bits, and 1 means positive —
  are recorded in [`ADR-005`](docs/adr/0005-image-filter-decoders.md), because getting either backwards
  still decodes every scan and leaves a handful of coefficients a step or two out.

### Added (release prep, 2026-11-14)

- **One call reports the whole picture.** `IPdfDiagnoser.DiagnoseAsync` returns a `PdfDiagnosticsReport` —
  the document, its fonts, its signatures, an optional PDF/A pre-flight and the merged, de-duplicated
  warnings — assembled from the use cases the library already exposes, so it cannot disagree with them.
  The report is read-only and never returns stream contents; a document that stays closed is reported
  with `IsReadable`/`RequiresPassword` instead of throwing. `tools/SharpCorePDF.Diagnostics` prints it as
  text or JSON, with `--profile` for the archival pre-flight and `--json` for the whole report.
- **PDF/A-4 (ISO 19005-4) is written.** `PdfAProfile.PdfA4` writes a PDF 2.0 document with `pdfaid:part`
  4 and no conformance level — the base level — with the same embedded fonts and sRGB output intent as the
  other profiles, and transparency allowed. `compliance.yml` now validates `archive-4.pdf` and
  `archive-source-4.pdf` with veraPDF, and the `archive-pdfa` example writes both. PDF/A-4f/-4u and level A
  remain out of scope.

### Changed

- **The packages ship symbols, and the build is proven reproducible.** Every package that carries an assembly writes a
  `.snupkg` beside its `.nupkg` (the entry point, a meta-package, ships only the `.nupkg`); `publish.yml` pushes both, and a `reproducible` CI job packs the same
  commit twice and compares every entry of every package. The assembly and file versions follow
  `<Version>` again (the 1.7.0 bump had left them at 1.6.0.0).

## [1.7.0] - 2026-11-14

### Added

- **Stationery: a background template per page range, with a default.** `PdfStationery` maps a template
  to a `PageRange` and can name a default for the pages no assignment covers (`Assign`,
  `AssignDefault`, `AssignNone`), and `PdfEditPlan.ApplyStationery(...)` records the whole plan as one
  operation. The template is recorded as the underlay layer the editor already writes — a form
  XObject — so the page's own content streams keep their bytes, vector graphics and selectable text
  survive, and nothing is rasterized. Assignments are tried last first, a one-page template repeats
  across its range, a multi-page template maps one page for one page, and a range that reaches past it
  is refused. `PDF/A-1b` refuses a translucent or blended stationery. The manual's chapter 14 has the
  section and `PdfDocumentEditorTests.Stationery*` has the tests, including one per acceptance
  criterion of #6.

## [1.6.0] - 2026-11-14

### Added

- **The archival output is validated by CI, against a pinned validator.** `compliance.yml` installs veraPDF
  1.30.4, writes the `archive-pdfa` documents and validates each one against the profile it was written for —
  the authored page and, through `SCPDF_ARCHIVE_SOURCE`, the six-page `SafeWebCore.pdf` fixture — then uploads
  the machine-readable reports. A validator below the pin exits 2 through `--require-version` instead of
  answering, so a stale rule set cannot report a pass this repository no longer stands behind. The run is
  repeated weekly because a validator upgrade changes the answer without this library changing a byte.
- **`validate-pdfa.py` reads the report instead of the word PASS.** `--format xml` takes the verdict from the
  `isCompliant` attribute of veraPDF's machine-readable report, `--report-dir` keeps that report per document,
  and `--require-version` refuses a validator older than the one the repository ships against. The text mode a
  person runs by hand is unchanged.
- **The `archive-pdfa` example can archive a document it did not write.** `SCPDF_ARCHIVE_SOURCE` names a file,
  and the example converts it for all three profiles beside the authored page — the same environment-variable
  pattern the signature example uses for its timestamp token, because no redistributable real-world PDF belongs
  in the repository. On 2026-11-13 all six documents reported `PASS` under veraPDF 1.30.4.
- **Two more implementations read the same documents.** `validate-pdfa-cross.py` puts every archival file
  through Apache PDFBox preflight and Ghostscript beside veraPDF. PDFBox shares no code with veraPDF and
  validates PDF/A-1 on its own, so `1b` gets a second verdict while `2b` and `3b` are reported as `parsed`,
  never as judged — PDFBox 3.0 does not implement those profiles and the tool does not pretend it does.
  Ghostscript rewrites the document as archival output from what it understood, the evidence that the file is
  not readable only by the tool that wrote it. `compliance.yml` runs the cross-check with `--strict-tools`, so
  a missing implementation fails the run rather than narrowing it silently, and a `2b` file judged as `1b` is
  now rejected by two independent implementations.
- **The archival output intent can be the caller's own ICC profile.** `PdfAConversionOptions.OutputIntent`
  takes a `PdfOutputIntent` — the profile bytes, the number of components and the condition identifiers —
  and the writer states it instead of the built-in sRGB one. The bytes are written verbatim, and they are
  checked first as what they claim to be: the ICC header's declared length, the `acsp` signature at offset 36
  and a data colour space that agrees with the declared component count, so a caller who passes a JPEG or a
  CMYK profile labelled as RGB is refused before a byte of the result exists. The pages are not converted
  into that colour space; the intent states what they are meant to be read in. A 6-page real-world document
  written with the sRGB program from a Windows workstation, under its own condition identifier, reported
  `PASS` under veraPDF 1.30.4, and the bytes in the result are exactly the bytes that went in.
- **PDF/A-3b output associates its embedded files, as ISO 19005-3 requires.** The catalog gains an `/AF`
  array, each entry of the `EmbeddedFiles` name tree and its association name the same file specification
  object (the tree is flattened so both point at one object), and every specification states an
  `/AFRelationship`. A file that already states a relationship keeps it, because the source's claim is
  evidence this writer does not have; one that states none takes
  `PdfAConversionOptions.AssociatedFileRelationship`, which defaults to `/Unspecified` rather than inventing
  a meaning, and may be set to `/Data`, `/Source`, `/Alternative` or `/Supplement`. A relationship set beside
  any other profile is refused, because those profiles forbid embedded files. A one-page document carrying a
  `text/plain` attachment, written with `/Alternative`, reported `PASS` under veraPDF 1.30.4.
- **PDF/A-2u and PDF/A-3u output.** A level-U document is a level-B one whose every glyph has a Unicode
  equivalent, and the writer already states a `ToUnicode` map for every font it subsets — so the level is a
  statement in the packet, not a different file. A measurement came before the code: a 2b and a 3b result
  whose `pdfaid:conformance` said `U` both reported `PASS` under veraPDF 1.30.4, for an authored page and for
  a six-page document written by "Microsoft: Print To PDF", which is the case that would have failed if the
  copied fonts had no mapping. Both profiles are now written end to end, `ArchiveExamples` writes all five,
  and `compliance.yml` validates and cross-validates every one of them. Level A, which needs tagged
  structure, is still out of scope.

- **A page can state an opacity and a blend mode for what it paints next.** `PdfPageCanvas.SetAlpha(alpha,
  blendMode)` writes the pair as one `/ExtGState` (`/ca`, `/CA`, `/BM`) and selects it with `gs`, so a
  stretch of text, an image or a whole group of shapes can fade or blend without giving each one an opacity
  of its own. The state is written once per distinct pair and restored by `SaveState`/`RestoreState`; a paint
  that states an alpha of its own still wins over the selection, which is the rule an explicit paint already
  followed for colour. Ten tests in `PdfPageCanvasTransparencyTests` pin the operator, the deduplication,
  the blend name, the restore, the guards and the interaction with the archival profiles: PDF/A-1b has no
  transparency and the existing pre-flight refuses the page for that profile, while PDF/A-2b keeps it. The
  manual's drawing chapter gained *Transparency and blend modes*, the `draw-shapes` example paints one panel
  through a multiplied state (`qpdf check: no problems`, `/ExtGState` with one entry per distinct pair per
  `docs/parity.md` row 2), and the new measurement rows live in `docs/measurements.md` §10.

- **A document's fonts can be read without opening them.** `IPdfFontInspector.ReadFontsAsync` answers which
  fonts a file uses and whether each program travels with it: one entry per font, keyed by the object its
  resource names, carrying the kind (`Type1` … `CIDFontType2`), where the program lives (`/FontFile`,
  `/FontFile2`, `/FontFile3` or a Type 3 font's own streams), the encoding the document states, whether a
  `/ToUnicode` map is present, whether the name carries the six-letter subset tag, and the one-based pages
  that select it. A font selected by two hundred pages is one entry with two hundred page numbers. A resource
  that does not resolve is reported as `FontUnreadable` and a font that states no descriptor as
  `FontDescriptorMissing` — the second is not a defect, because a standard font may legally rely on the one
  the reader already has. The walk follows a form XObject's own resources at depth, honours
  `PdfEngineOptions.MaxNestingDepth` and opens an encrypted document with its password instead of reporting
  it closed. The descriptor, kind, encoding and subset rules moved into `PdfFontDescriptorLookup`, which the
  PDF/A pre-flight now shares with the new inspector rather than keeping a second copy. Twenty tests in
  `PdfFontInspectorTests` cover every shape, the form case, the real-world case and both encryption
  outcomes; the manual gained chapter 26.

### Changed

- **A merge and an edit read each source once instead of twice.** The application layer inspected a source to
  resolve the page selection and then handed the same stream to the engine, which read the whole document a
  second time; on a 100 MB file that was 100 MB of extra garbage per operation, and it is what
  `docs/measurements.md` §1 attributed to "the output copy" — an explanation that could not hold for a partial
  selection, whose output here is 0.9 MB. `IPdfDocumentBytesReader` hands the inspected bytes on, the use cases
  prefer it when their reader implements it, and the engine's existing owned-bytes fast path turns the second
  read into an aliasing read. Measured on the same 100 MB document: a merge of ten of its pages allocated
  **204.2 MB → 104.2 MB** (2.04× → 1.04× input) with the same 931 273 B of output, and the process peak
  working set fell from 955.6 to 856.3 MB. `IPdfDocumentReader` is unchanged, so a third-party reader still
  compiles and still pays the second read; `SourceReadOnceTests` pins both behaviours with a source whose
  stream can be drained only once. The decision and the options that were rejected are recorded in
  [`docs/adr/0004-buffer-model.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0004-buffer-model.md).
- **Configuration registration is trim- and Native AOT-compatible.** `AddSharpCorePDF(IConfiguration)`
  binds `PdfEngineOptions` with ordinary property reads instead of the framework binder's reflection and
  runtime-generated converters, so the overload no longer carries `[RequiresUnreferencedCode]` or
  `[RequiresDynamicCode]`. An absent section still keeps the defaults; an unparsable value keeps that
  member's default. `examples/SharpCorePDF.AotSmoke` now exercises default, explicit and configuration
  registration and publishes with zero IL2026/IL3050 warnings. `docs/aot.md` records the evidence.

### Not in this version

Named here so the next version starts from a list rather than from memory. Each one is a capability, not a
defect: nothing below is claimed by the packages above.

- **Level A, and PDF/UA.** PDF/A-1a, -2a and -3a need a tagged structure tree and the accessibility semantics
  that go with it; PDF/UA is a different standard again. The writer states level B or U; a caller who needs a
  tag tree has to add one, and no part of this release pretends otherwise.
- **A PDF/A target on the merge path.** `MergeOutputOptions` has no profile, so an archive that merges first
  and converts second reads every source twice — once to merge, once to convert. The conversion is the only
  entry point that writes archival structures (`IPdfAWriter`), and a merge-time profile is a design of its
  own: the merge engine and the conversion share the writer but not the analysis.
- **A caller-supplied output intent on an ordinary edit.** The intent is a conversion option. A
  `PdfEditOutputOptions.OutputIntent` with a PDF/A profile works, because that route goes through the same
  writer, but a plain edit copies whatever the source carried and adds none.
- **Colour conversion.** The writer states the intent a caller supplies and never converts a page into that
  colour space. A CMYK profile on pages painted in device RGB is a finding a validator reports, not something
  the library repairs — by design, because a silent conversion changes what the page looks like.
- **Per-page and per-object associations.** PDF/A-3 allows an embedded file to be associated with a page or a
  structure element, not only with the document. This release writes the catalog-level `/AF` array and only
  that.
- **A corpus of real files.** The gate runs two documents through three implementations on every push: an
  authored page and one file a producer wrote. The next step is breadth — customer files, one per profile and
  per producer — because a document that fails is worth more than a rule that passes.
- **PDF/X.** Prepress exchange is a separate standard with its own colour and box rules. It stays out.
- **Ghostscript locally.** `validate-pdfa-cross.py` reports it as `n/a` when it is not installed and only
  fails under `--strict-tools`, which is what CI passes. A workstation without it gets two implementations
  instead of three, and the run says so.

## [1.5.0] - 2026-11-06

### Performance

- **The scan allocates less per letter, and two more bulk scans are vectorised.** A word's text is built
  once at its final length with `string.Create` instead of a `StringBuilder` per word; the glyph list is
  sized from the first page's count so it stops doubling; the search for `endstream` walks the stream a
  vector at a time through the same `SimdByteScan` kernel the inline-image search uses; and the PNG `Up`
  predictor is a vector add. Measured on the 200-page fixture under server GC in an isolated process:
  warm extraction 58.8 → 38.3 ms and allocations 33 183 → 29 557 KiB; on the locked 13-document external
  corpus the median open+extract fell from 36.1 to 21.9 ms with the same 1 852 569 letters on both
  engines. A new `extract-1-inline-image-1mb` row — the first scenario that contains a `BI`/`EI` image —
  reads a 1 MiB inline image in 0.7 ms against PdfPig's 8.2 ms.

- **A session keeps the glyphs of its two most recent page ranges.** A caller that asks the letters and
  then the words of the same pages now walks the content once and groups it twice; the second answer costs
  a grouping pass instead of a page walk. On the new `text-200-two-questions` row a session reads in
  31.3 ms and allocates 41 MB against PdfPig's 89.3 ms and 109 MB, and the same build with the cache
  bypassed allocated 7.9 MB more — exactly one glyph list.

- **The scan allocates less and runs faster on the work a reader does.** Seven changes, each measured
  on the same 200-page fixture with `DOTNET_gcServer=1` in an isolated process: a number is parsed in
  place with `Utf8Parser` instead of being copied into a string first (the three scanners and the
  token lexer); a literal string that needs no decoding is a slice of the stream rather than a list and
  a copy, and one that does is decoded into a pooled buffer; a hexadecimal string is one array of the
  right size rather than a growing list and an array copied out of it; an operator keyword comes from a
  cached set keyed by its packed bytes instead of a fresh string per operator; a `TJ` item is a struct
  rather than a boxed `object`; the two base-encoding tables are built once and copied only by the one
  caller that changes them (`/Differences`); and the word grouping reads a range of the glyph list
  instead of copying a page at a time. Extract allocations fell from 35 028 to 33 183 KiB (−5.3 %),
  median cold extract from 75.2 to 57.8 ms (−23 %) and warm from 68.8 to 58.3 ms (−15 %) over five
  runs; the external corpus still reads **1 852 569 letters on both engines**, so none of it moved a
  byte of text.
- **The vector byte scan is used where a run is bulk, and was measured out of where it is not.** A new
  internal `SimdByteScan` finds a byte with AVX2 (32 bytes), SSE2/NEON (16 bytes) or a scalar loop, in
  the shape this team uses elsewhere: a platform check, one kernel per instruction set, a scalar tail.
  Applied to the whitespace and keyword scan that runs before every token it was **slower** — 75.2 to
  97.6 ms — because those runs are one to three bytes and a 32-byte compare of six to sixteen values
  costs more than the three byte branches it replaces. That use was reverted, the set-shaped kernels
  written for it lost their last caller and were removed with it, and the single-byte kernel stays for
  the inline-image `EI` search, where the run between `ID` and `EI` is hundreds of kilobytes. The lesson
  is recorded in `docs/mutation-testing.md` rather than remembered: vectorising a per-token decision is
  a loss.

### Changed

- **The external corpus the scoreboard cites is larger, and the numbers are fresh.** Two documents join it: a
  linearised copy of one arXiv paper (`qpdf --linearize` through `pikepdf`) and an image-only A4 page the
  library writes itself, standing in for a scan — the two shapes the earlier sample did not contain. Both
  engines read 13 of 13 files, the letters are still identical to the character (1 852 569 on each), the
  linearised copy reads the same 53 921 letters as its original with no warning, and the image-only page
  yields no text on either engine and raises nothing, so "this page has no text" stays distinct from "this
  page could not be read". `docs/competitive-scoreboard.md` carries the new lock hash
  (`fca6dd17…5dab5b`), the refreshed medians and the release-cite table re-measured with
  `DOTNET_gcServer=1` in isolated per-engine processes.

### Fixed

- **A font that states `MacRomanEncoding` is read.** The reader knew `WinAnsiEncoding` and
  `StandardEncoding` and reported any other set as unreadable rather than guess; a Mac-written PDF found by
  the wider external corpus therefore read as no text at all. The Mac OS Roman table is now built once
  beside the other two — including the `ﬁ`/`ﬂ` ligatures, the typographic quotes and the dashes — and the
  file that found the gap reads 2 432 letters, the same count PdfPig reports. `MacExpertEncoding` remains
  outside the claim and is still reported rather than approximated.

- **A PAGE XML export is schema-valid.** The first run of the schema check the parity matrix asks for
  (ALTO 4.2 and PAGE XML 2019-07-15 against the published `.xsd` files with `lxml`) rejected the PAGE
  document: its `<Metadata>` stated a creator and neither of the two times the schema requires. `Created`
  and `LastChange` are now written at a fixed instant - the export stays byte-for-byte reproducible, which
  another test already pins - and both documents validate. `docs/parity.md` row 16 moves to Evidenced with
  the run recorded and the new test named.

### Added

- **The packages are trim- and Native AOT-compatible, and one overload says when it is not.** Every
  assembly declares `IsTrimmable` and `IsAotCompatible`, and the build is clean under the trim, AOT and
  single-file analyzers: the reader, the writer and the merge engine use no reflection, no dynamic code
  and no serialization of their own types. `examples/SharpCorePDF.AotSmoke` proves it — it authors a page,
  merges two documents through the container and reads the text back, and its `expect-aot` switch fails the
  run when the published binary still supports dynamic code. The configuration-binding overload
  (`AddSharpCorePDF(IConfiguration)`) uses the framework binder and is annotated
  `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`, so a trimmed or AOT publish reports it at build
  time; an AOT application passes `PdfEngineOptions` in code. `docs/aot.md` records the evidence.

- **A page can paint in a colour space the caller names.** `PdfPageCanvas.SetFillColor` and `SetStrokeColor`
  write the selection set — `cs`/`CS` then `scn`/`SCN` — and `FillPath`/`StrokePath` paint with what they
  selected, writing no colour operator of their own; that pair is what makes a separation, a device-N space or
  a pattern reachable, because a `PdfPaint` carries a device colour and every other drawing call states its
  own paint. An explicit paint still wins over a selection, a name a PDF name cannot state (`#`, a delimiter,
  whitespace, or nothing after the slash) is refused at the call site, and so is a colour with no component
  or one that is not finite. This closes the last `Partial` row of the creation parity matrix: `docs/parity.md`
  row 2 is now Evidenced with six new tests and a `validate-pdf.py` run over a page whose content stream is
  `/DeviceCMYK cs`, `scn`, `f`, `/DeviceGray CS`, `SCN`, `S` (`qpdf check: no problems`).

- **The harness reports informational notes apart from warnings, so a decrypted document no longer looks
  damaged.** A file that is encrypted with an empty user password is read in full; the remark saying so was
  being counted as a warning, which put the external corpus's last remaining "warning" in the wrong column.
  `ExtractionObservation` and `RobustnessResult` now carry a note count (the encryption remark), perf rows
  print `notes=` when there are any, and the robustness table has its own Notes column. The eleven-document
  external leg therefore reads **0 warnings** for SharpCorePDF with one note, and 1 798 648 letters on both
  engines.

- **A Type1 font's own encoding is read when the document states none, so LaTeX formulas are no longer
  lost.** A pdfTeX subset of a Computer Modern math or symbol font states neither `/Encoding` nor
  `/ToUnicode`: what its codes mean exists only in the clear-text header of the embedded Type1 program, as
  a run of `dup <code> /<glyph> put` lines or a `StandardEncoding def` statement. That header is now read
  (the encrypted part of the program still never is), and the glyph table now knows the mathematical and
  Greek names these fonts use. The gap was found by the external-corpus leg — 16 glyphs and eight
  `TextUnreadable` warnings on one arXiv paper — and closed to zero: both engines now read 1 798 648
  letters on the same eleven documents. The manual's claim that the reader never consults an embedded font
  program is corrected accordingly, and a fixture pins the precedence: a dictionary that states an
  encoding keeps it.

- **The first external-corpus leg is recorded, not just the synthetic one.** Eleven public-domain documents
  (IRS forms and Publication 15, USCIS AcroForms, two arXiv LaTeX papers, NIST SP 800-53r5) were fetched
  locally, pinned by a SHA-256 manifest and scored through the hash-locked robustness leg by both engines:
  11/11 completed for each, no errors or timeouts, median open+extract 36.5 ms (SharpCorePDF) against
  157.2 ms (PdfPig), and identical letter counts on ten of eleven files — the exception being 16 glyphs
  of a 54 000-letter paper where SharpCorePDF reports 8 warnings. Word counts stay non-comparable across
  engines, as they are everywhere else. The corpus and its manifest live under gitignored `artifacts/`;
  the harness still downloads nothing.

- **Row-band order and the segmentation interplay it lives in are pinned by tests.** A three-row
  two-column fixture shows the row-band read (`Alpha, Beta` before `Delta, Charlie`), the same page read
  column by column under the default, and a raw segmentation that keeps each drawn string a block; a
  touching row whose left edge contradicts the row above proves the band comparison is strict. The
  fixture also documents that the default segmentation merges tightly-led rows of a column into one block
  by leading, which is why the boundary needs the raw segmentation to be observable at all.

- **A row-band reading order, for documents known to be tables.** `PdfReadingOrderStrategy.RowBands` reads
  a page as horizontal bands — the blocks that overlap vertically, left to right, before the band below
  them — which is the order a table's cells are read in. The labelled table now reads `Item, Quantity,
  Price` then `Widget, 2, 10.00` under it, and a corpus test pins that. The default stays `ColumnAware`:
  the same order applied to a two-column page would interleave its columns line by line, so the previous
  characterisation of the default remains correct and is kept as the record of what the default does.

- **Block segmentation is a measured row, and one engine per process is the cite recipe.** The harness now
  compares each engine's Docstrum as a block producer (`text-200-all-blocks-docstrum`: equal output of
  200 blocks and 16 400 words on the fixture) and accepts `--engine <name>` so a release-cite run puts one
  adapter in a process of its own. Under `DOTNET_gcServer=1` with that isolation the warm extraction rows
  sit within a few milliseconds of each other while cold extraction and block segmentation lead. A
  deterministic local robustness sample can be rebuilt from repository assets with
  `scripts/sample-corpus.ps1`, which writes its SHA-256 lock before scoring it (synthetic by design, never
  presented as an external corpus). Harness and docs only — no product package changed. See
  `docs/competitive-scoreboard.md`.

- **A convention-free box overlap column in the competitive scorer.** The labelled scoring now reports
  intersection-over-union per matched character beside the label-convention agreement, so a coordinate
  convention and a miss are distinguishable: on the current corpus PdfPig scores 0% against the label
  baseline boxes but 40.83% under IoU while SharpCorePDF scores 100% on both. Alternates are measurable
  too: `text-200-all-nearest-neighbour-alt` is a named opt-in row per adapter, and the external
  robustness leg accepts a SHA-256 manifest (`--robustness-lock`, written once with
  `--write-robustness-lock`) that reports a changed file as `LockMismatch` without opening it. Harness
  only — no product package changed. See `docs/competitive-scoreboard.md`.

- **A reusable layout session.** `IPdfLayoutReader.OpenAsync` returns an `IPdfLayoutSession` that keeps one
  parse open across letters, words, blocks, hyperlinks and exports. One-shot members are unchanged. The
  competitive harness measures cold extract and a named `text-200-all-warm` row so session reuse is visible
  beside PdfPig's single open.

- **A competitive measurement harness, outside the product packages.**
  `benchmarks/SharpCorePDF.Competitive` restores pinned PdfPig 0.1.16 and PDFsharp 6.5.0 behind a
  separate solution and lock file, never referenced by `SharpCorePDF.slnx`, `src/` or the unit tests.
  It scores labelled extraction, timed text/create/merge scenarios with equal-work summaries, optional
  local-corpus robustness, and captured writer output for `validate-pdf.py`. Methodology and the first
  local baseline live in `docs/competitive-scoreboard.md`; licence notes are in
  `benchmarks/SharpCorePDF.Competitive/THIRD-PARTY.md`. Reports are gitignored under
  `artifacts/competitive/`.

### Changed

- **The competitive harness measures steady state, and it now has a row for the vector scan.** Every
  scenario is executed once per engine before any warm-up is taken, because the first call of a method
  pays tiered compilation: PdfPig's cold and warm rows run the identical code path and read 181.6 and
  47.8 ms in the previous report. The per-letter observation the harness builds is a struct rather than a
  class, so the allocation column is closer to the engine's own number, and the report's method limits say
  what it still includes. `extract-1-inline-image-1mb` is the first scenario with a `BI`/`EI` image, so the
  vector byte scan is measured rather than assumed.

- **Text advance is computed once per glyph, and character/word spacing and Tz are now asserted.** The
  text walk derives the em-scaled width once and shares it between the glyph box and the advance, and
  tests a space without a string comparison; the measured effect is nil on the competitive fixture
  (allocation medians byte-identical, wall time inside its noise band), so this is a clarity change, not
  a speed one. What it surfaced is real: no test pinned <c>Tc</c>/<c>Tw</c>/<c>Tz</c>, so the collector
  scored 41.9% under mutation; a spacing fixture and test (`Moves_letters_by_the_character_word_spacing_and_scaling_it_is_drawn_with`)
  now pin the arithmetic at 100/104/110 points and the collector scores 46.6%.

- **The glyph walk no longer copies its own output.** Pages append straight into the read's glyph list
  (no per-page list plus `AddRange`), and the result of a glyph walk is handed over as built instead of
  being copied into a defensive list. Extract allocations fell again (36 → 34 MB on the competitive
  fixture, ~36% below PdfPig); warm full-document extract is within ~1.2× of PdfPig in the latest run —
  `docs/competitive-scoreboard.md` keeps the run-to-run variance note.

- **Word grouping no longer materialises a letter and a rectangle per glyph on the way to a word.**
  `WordExtractor` groups on glyph geometry and reads as a letter only what lands in a word; the word box
  comes straight off the baseline points. One-byte fonts resolve widths through a table lookup instead of
  a dictionary hit per code. Competitive cold extract: ~146 → ~110 ms median; allocations on extract are
  now ~33% below PdfPig while PdfPig still leads that wall-time row — see `docs/competitive-scoreboard.md`.

- **Font state and the text scan are no longer rebuilt per operator or per page.** The fonts a resource
  dictionary names are read once per read — a 200-page document with one shared resources entry decodes its
  /ToUnicode maps and width tables once instead of 200 times — and `PdfTextScanner` yields a single reused
  operation instance instead of allocating one object and three lists per operator. Median cold extract time
  on the competitive fixture moved again (467 → ~146 ms across slices); PdfPig still leads that row.

- **Cold text extraction no longer copies an in-memory source before the page walk.** When the stream is a
  `MemoryStream` that already owns the whole document array (the shape `PdfByteArraySource` hands in),
  `PdfByteReader` uses those bytes as they are. `WordExtractor` groups pages with a linear scan and an
  in-place page-order sort instead of LINQ `GroupBy`/`OrderBy`, and builds each word without per-glyph
  `Select` allocations. On the competitive 200-page cold extract (2 warm-ups / 5 iterations, this machine)
  median wall time dropped about 3× versus the prior smoke baseline while work counts stayed equal;
  PdfPig still leads that full-document row, and the warm session row still trails — see
  `docs/competitive-scoreboard.md`.

- **The README authoring summary no longer denies JPEG.** PNG, JPEG, BMP and GIF are the image formats
  the surface accepts, with the refusals already named in `docs/parity.md`.

## [1.4.0] - 2026-11-04


### Added

- **An image's colour space is read, not guessed from its name, so the spaces and bit depths that used to
  stay payloads now yield pixels.** `DecodedPixels` was `null` for every image whose samples were not already
  one byte per channel of `DeviceGray` or `DeviceRGB` — a bilevel scan, a palette image, a CMYK photograph,
  an `ICCBased` one — even though the payload had been decoded and nothing about it was unknown. The read
  now resolves `/ColorSpace` through the document (`PdfSampleSpaces`), following a resource name, an
  `[/Indexed base hival lookup]` array to the palette it points at — a stream or a string, decoded through
  the same filters as any payload — and an `[/ICCBased profile]` array to the component count its `/N`
  states, and a sample that is narrower than a byte is widened instead of a row being read as a continuous
  bit stream. `PixelFormat` gains a third value, `Cmyk32`: four device samples per pixel with no ink
  conversion, because turning cyan, magenta, yellow and black into light is a rendering decision rather
  than a fact of the file, and neither an ICC profile nor a tint transform is applied anywhere on this
  route. A `Separation`, `DeviceN` or `Lab` space, sixteen bits per sample, and a palette image whose
  indices run past its own table stay payloads, and the record states which one it is. The expansion is
  bounded by the same `MaxInlineContentBytes` budget that governs `Data`, so widening a large image cannot
  allocate past it.

- **An image compressed with LZW is decoded instead of being handed back compressed.** `LZWDecode` sat in
  the list of filters the reader named and passed through, so a scan stored the way TIFF stores one was
  reported with `IsDecodable` cleared and `DecodedPixels` `null` even though the library could already read
  everything about it but the samples. `PdfFilters` now carries a decoder for the coding PDF inherits from
  TIFF — nine-bit codes growing to twelve, the table built as the stream is read, `EarlyChange` honoured —
  so such an image yields its samples on both the read and the copy route, and the
  `ImageFilterUnsupported` warning it used to raise is gone. The same decoder serves object streams, so a
  document that stores one behind LZW now reads instead of raising `PdfUnsupportedFeatureException`, and
  the abbreviated name `/LZW` is accepted wherever `/LZWDecode` is — which it was not before. The one
  convention a decoder can get wrong on its own account is the code at which the field widens, so the tests
  decode a strip libtiff wrote as well as one this repository's own test encoder wrote: a round trip cannot
  catch a rule that is wrong on both sides, and `EarlyChange` exists precisely because a decoder's table is
  one entry behind an encoder's.

### Changed

- **A materialised payload is handed back as a view of the buffer the copy route filled, not as a second array
  of the same size.** `ReadImageDataAsync` and `ReadEmbeddedFileDataAsync` returned `ReadOnlyMemory<byte>` that
  already was the payload, and then copied it with `ToArray()`; both now return the stream's own buffer, sliced
  to its length, so reading a large attachment into memory costs one copy of it rather than two. Nothing
  observable changes but the allocation: the bytes, the length and the lifetime after the call are the same.
  `MergeToBytesAsync` keeps its copy — a `byte[]` of exactly the merged length cannot be the buffer of a stream
  that grew by doubling — and its documentation now says so, instead of leaving the copy to be found in a
  profiler. `ReadPageDetailAsync` is written with `await foreach` and reads exactly as it did. The same pass
  documents the destination path of `MergeToFileAsync`, `SaveImageDataAsync` and `SaveEmbeddedFileAsync`: it is
  used as given, no root is enforced, and confining a path that came from an untrusted source is the caller's
  job. That boundary is stated once in `SECURITY.md`, once in the manual's chapter on error handling, and in
  each member's XML documentation.


### Fixed

- **A filter name this library has never seen was reported as a damaged payload rather than as an
  unsupported filter.** `PdfImageFilters` recognised five names it does not decode — `JPXDecode`,
  `JBIG2Decode`, `CCITTFaxDecode`, `RunLengthDecode` and `Crypt` — and let every other name fall through to
  the arm that reports data a filter refused. A producer that invents a filter name therefore had its image
  reported as `ImageDataUnreadable` — "the payload could not be decoded" — while
  `docs/manual/src/08-inspection.md` and `specs/001-pdf-content-inspection/contracts/warnings.md` both describe
  such an image as `ImageFilterUnsupported`: nothing was decoded because the decoder is not there, not because
  the bytes are damaged, and the stored bytes are still what the read carries. The pass-through decision is
  now the complement of the four filters the library decodes, so the two cases stay apart however many names a
  document states.
- **An image with no filter never yielded pixels, so the simplest image of all was the one shape the read
  model could not state.** `ImagePixels` treated a `null` filter chain as "nothing here to widen" and
  returned before it looked at the samples, which meant an unfiltered image — and every inline image
  written without a filter — was reported with `DecodedPixels` `null` while the same bytes behind
  `/FlateDecode` were exposed, and `docs/manual/src/08-inspection.md` had always described the unfiltered
  image as the simplest case rather than an exception. The condition now asks whether the chain contains
  `DCTDecode` — the one payload whose samples are not bytes yet — instead of whether there is a chain at
  all.
- **A form whose field tree was too deep lost fields without saying so.** `ReadFormFieldsAsync` followed
  the tree to a hardcoded 32 levels and, past that point — or at a reference that repeated an object it
  had already read — returned without a word, so a truncated form read exactly like a shorter one. The
  walk now uses `PdfEngineOptions.MaxNestingDepth`, the same guard the page tree and the content reads
  already use, and reports the cut with the new `PdfWarningKind.FormFieldDepthExceeded`; a repeated
  object is reported as `FormFieldUnreadable`. The fields read above the cut are still returned, which is
  what makes "this form has five fields" and "this form was too deep to finish" two different answers.
  Adding the enum member is additive: the set is open, so an existing `switch` keeps working through its
  `default` arm.
- **The signature search had a depth of its own, and it was silent too.** `SignatureValidator` carried a
  private `MaxFieldDepth = 32` and returned past it without a word, so a document whose form nests deeper
  than that answered "these are its signatures" with nothing to suggest the list could be short. The walk
  now uses `PdfEngineOptions.MaxNestingDepth`, the same limit as everything else, and records
  `PdfWarningKind.FormFieldDepthExceeded` on the reader. A signature answer has no warnings channel, so the
  cut is also reported as the new `PdfSignatureProblemKind.FormFieldTreeTooDeep` on every validation that
  was returned: `Integrity` and `Trust` still describe the signature that is named, and the new problem says
  the answer is narrower than the document rather than that a signature is wrong. The page annotations are
  still scanned as well, which is where a signature a viewer shows carries its widget, so the cut costs the
  fields between the root and the widget and not the signature itself.

## [1.3.0] - 2026-10-24

`1.3.0` is on the feed: the five packages were pushed by `publish.yml` from tag `v1.3.0` on 2026-10-24.

### Added

- **Chapter 25 describes how this manual is built.** `docs/manual/src/25-how-this-manual-is-built.md`
  walks the four stages — Markdown to HTML, HTML to pages, measure, finish — and states what each one
  refuses: the converter's subset of Markdown (no raw HTML, no nested list, no image), the six class names
  the highlighter emits so that the stylesheet stays the contract, `--no-pdf-header-footer` and why the
  browser prints no header of its own, the forward search that locates a heading without pulling the
  cursor back into an earlier chapter, the second pass that replaces the placeholders with measured
  numbers and the re-render that follows a number which moved a heading, and the overlay, outline and
  metadata SharpCorePDF writes. It records the coordinate trap that put the footer at the top of the page,
  and the command line with its five switches. The preface no longer asks for Python to build the book.

### Changed

- **The manual is generated by the library it documents.** `tools/SharpCorePDF.Manual` replaces
  `docs/manual/build-manual.py`, and `dotnet run --project .\tools\SharpCorePDF.Manual` is the build: it
  writes `docs/SharpCorePDF-Manual-<version>.pdf` (the `1.3.0` edition unless `--version` says otherwise)
  and there is no second route. The tool is a console project in `SharpCorePDF.slnx` under `/tools/` and
  needs nothing beyond the .NET SDK and Chrome or Edge — `SHARPCOREPDF_CHROME` points it at a browser
  installed elsewhere, and a missing browser is an error message that says so rather than a stack trace.
  The Markdown conversion, the highlighting, the contents page, the two passes that measure the heading
  pages, the running footer, the bookmarks and the document metadata are all written with SharpCorePDF's
  own reader, authoring surface and edit plan, so no pypdf and no Pygments take part. The rebuilt edition
  is **26 chapters, 118 pages and 222 bookmarks**; the `1.2.0` entry below records the edition as it was
  first released, at 25 chapters and 113 pages.

### Fixed

- **The quickstart promised one package and then built a container.** `SharpCorePDF` brings every
  SharpCorePDF assembly, but `ServiceCollection` and `BuildServiceProvider()` live in
  `Microsoft.Extensions.DependencyInjection`, which the registration package does not reference — it takes
  `...Abstractions`, the assembly `AddSharpCorePDF()` extends. A project that followed Chapter 3 and
  Chapter 10 as they were written did not compile until it added that package itself. Both chapters now say
  so, where the first provider is built. G8 found it: the published `1.2.0` packages, installed into an empty
  `net11.0` console app, failed on the first build with `CS1061` on `IServiceCollection`.
- **The manual builder printed the running footer under the top edge.** The Python builder wrote the
  footer's text matrix 30 points above the bottom edge; the port passed the same 30 to a canvas that counts
  down from the top-left corner, so every page carried the footer in its top margin, where it reads as a
  header. `ManualFinisher` now converts the anchor (`page.HeightPoints - 30`, the rule 12 points closer to
  the text), which puts the footer back inside the 18mm bottom margin the stylesheet declares. Reading the
  printed page's content stream — `1 0 0 1 48.2 30 Tm` after the fix, `811.92` before it — is what caught
  it; a screenshot of the page did not.
- **A layer was drawn under the state the page left open.** The streams of a page reach a reader as one
  stream, so a producer that states a transform outside a `q` — Chromium's print output opens every page
  with `.24 0 0 -.24 0 841.92 cm` — had that transform still in force where `PdfEditPlan.Overlay` drew its
  form: the layer landed at a quarter of its size, in the corner of the page instead of where it was made.
  The plan now frames the original content in `q`/`Q` whenever it draws a layer, as it already did for a
  resized page, so what a page states cannot reach what the plan appends — which is what `docs/parity.md`
  row 6 asked for in the first place. The page's own bytes are still copied unchanged.
  `PdfDocumentEditorTests.Places_a_layer_where_it_was_made_when_the_page_leaves_its_state_open` is the test;
  the manual's footer is how the fault surfaced, as a short dash of purple above the first line of every page.

## [1.2.0] - 2026-10-24

### Added

- **A document is annotated without touching its content.** `PdfAnnotations` creates the ten kinds a
  viewer draws — a link to a URL or to a page, a sticky note, free text, a stamp, a highlight, an
  underline, a strike-out, a square, a circle, a line and ink — and `PdfEditPlan.AddAnnotation`,
  `UpdateAnnotation` and `RemoveAnnotation` write them through the same immutable plan as every other
  edit. The page's `/Annots` array is rebuilt and the page's content streams are never rewritten, so a
  page the plan does not name keeps every object it had; an annotation removed stops being reachable and
  is therefore not written at all. Every annotation the engine creates carries an appearance stream of
  its own — a note with a folded corner, free text auto-sized to its box, a centred stamp caption, filled
  quads, elliptical arcs, lines and ink — drawn in the annotation's own space and compressed, so a
  viewer that does not synthesise appearances and a printer, which never does, still show it; a caller
  that wants its own operators supplies `PdfAnnotationAppearance`. An annotation without an identifier
  is named `scpdf-N`, which is what a later operation of the same plan names it by. The refusals happen
  before a byte is written: a link with both a page and a URL, a markup without a quad, a line with the
  same point at both ends, an unknown flag bit, an opacity outside 0–1, a translucent annotation for
  PDF/A-1b and an identifier the page does not carry. A rectangle that reaches past the page is clipped
  with an `AnnotationClipped` warning, and a link to a page the same plan deletes is dropped with an
  `AnnotationDestinationUnresolved` warning.
- **A form is described, filled and flattened through the same plan.** `PdfFormFields` creates the five
  fields a form is built from — text, check box, radio button, choice (list box or combo box) and push
  button — and `PdfForm` groups them with the style a field that states none is drawn in.
  `PdfEditPlan.SetForm`, `SetFormField`, `ResetForm` and `FlattenForm` (whole document or one page) carry
  them, and a field is addressed by its name, dotted when it is a leaf of a tree: writing a name the
  document already has fills that field in place and leaves every other field alone. The flags a document
  stores are derived from the properties (`IsReadOnly`, `IsRequired`, `IsMultiline`, `IsCombo` and the
  rest), so no bit the editor cannot honour can be asked for. The refusals happen before a byte is
  written: a name with an empty part, a choice value that is not an option unless the combo box is
  editable, repeated or empty options, a button that states a value, a value longer than the maximum
  length, a text field that is multiline and a password field at once, options or a length on a kind that
  holds neither, two fields that share a name, and a plan that writes one name twice.
- **The form writer fills, resets and flattens.** `PdfEditEngine` now writes the fields a plan states, so
  `SetFormField` on a document that already carries the name fills that field where it stands — its
  rectangle, its ancestors and its widgets survive, and only `/V`, `/AS` and `/AP` change — while a name it
  does not carry becomes a new field, a dotted name written as a tree. Every widget gets an appearance the
  engine draws (a wrapped or shrunk value, a masked password, a highlighted list selection, a tick, a dot,
  a caption), `NeedAppearances` is written `false`, and the form carries a `/DR` with the fonts it names.
  `ResetForm` restores each field's `/DV`; `FlattenForm` draws the widgets into the page content so a reader
  without form support still shows the values, then takes them off the page and drops the form. A read-only
  field and a signature field are refused with the field's name, an XFA packet is removed with the new
  `XfaFormRemoved` warning, and an action on a field is copied inert with `FormFieldActionPreserved`. The
  `fill-form` example writes, fills and flattens a form, and the three files pass qpdf, pypdf and PyMuPDF.
- **An authored page draws a PNG, a JPEG, a BMP or a GIF image.** `PdfImage.Open` reads a file once —
  `FromPng`, `FromJpeg`, `FromBmp` and `FromGif` are the same read with the format stated, and refuse a
  file whose signature disagrees — and reports `Format`, `WidthPixels`, `HeightPixels`, `ColorSpace`,
  `BitsPerComponent`, `HasAlpha`, `NaturalWidth`, `NaturalHeight`, `FrameCount` and a `Key` that makes two
  opens of one file a single image object. `PdfPageCanvas.DrawImage` takes either the bytes or the
  `PdfImage`, at an explicit size or at the size the file's resolution states. A JPEG is passed through
  untouched under `DCTDecode`, with `DeviceGray`, `DeviceRGB` or — when an Adobe `APP14` segment states the
  transform — `DeviceCMYK` and the `/Decode` array that flips its inverted samples, and a file it cannot
  read (an EXIF orientation, arithmetic coding, a precision other than eight bits, four components with no
  transform) is refused by name. A BMP is decoded from its palette or its twenty-four and thirty-two bit
  pixels in either row order, and a GIF's first frame is LZW-decoded, de-interlaced, and given a soft mask
  from its transparent palette entry; the frames after the first are counted by `FrameCount` and not drawn,
  because PDF has no animation.
- **A PNG that states its own colour profile keeps it.** An `iCCP` chunk becomes an `/ICCBased` colour
  space with the profile in its own Flate stream — `/N` from the profile's signature, `/Alternate` the
  device space to fall back to — instead of being dropped, which would show the picture through whatever
  profile the viewer happens to use. `PdfImage.ColorSpace` reports `IccBased` for such a file, and a
  profile that does not describe the samples (a `GRAY` profile on an RGB image) is refused by name.
- **An authored document carries an XMP packet, bookmarks, and pages copied from another file.**
  `PdfDocumentBuilder.WithXmp` writes an XMP packet into the catalog exactly as it was given and
  uncompressed, from bytes or from the `PdfXmpMetadata` a reader returned. `WithOutline` writes the
  bookmark tree — nesting, open or closed state, page destinations, URLs, and the `/XYZ` corner a stated
  area names — and refuses a bookmark that points at a page the document does not have rather than writing
  a dangling one. `ImportPage` and `ImportPages` copy pages out of another document with the merge engine's
  own copier, so an imported page keeps its content, resources, annotations, rotation and geometry, and the
  attributes it inherited from its own page tree are stated on the copy.
- **A typeface says what its metrics are, and measures text without a page.** `PdfTypeface.Metrics` returns
  a `PdfTextMetrics` in the face's own font units — em size, ascent, descent, cap height, x-height and the
  line height `LineHeight(size)` derives from them — for a standard font out of metrics generated from the
  AFMs, and for an embedded TrueType face out of its `head`, `hhea`, `maxp`, `hmtx` and `cmap` tables, with
  the cap and x height falling back to the outline of `H` and `x` when `OS/2` states neither.
  `PdfTypeface.Measure(text, size)` returns the advance width of a string, with optional character and word
  spacing, so a caller can centre a title or size a column before anything is built. A standard font
  measures through WinAnsi and refuses with `ArgumentException` a character it cannot encode rather than
  guessing a width; an embedded face refuses a character its `cmap` does not map, and a size that is not a
  positive finite number is refused by both.
- **Text wraps into a box and is drawn line by line.** `PdfTextLayouter.Layout` takes a string, a
  `PdfTextStyle` and a `PdfTextLayoutOptions` — width, alignment, line height, `BreakWords`, `Overflow` and
  direction — and returns the `PdfTextLayout` that `PdfPageCanvas.DrawTextLayout` draws: a paragraph per
  line break, greedy wrapping at spaces by measured word width, `Left`, `Center`, `Right` and `Justify`
  placement (a justified line stretches the gaps between its words, not the words themselves), a leading
  that is the option, then the style's, then the typeface's own line height, and `Refuse`, `BreakWords`,
  `Clip` or `Continue` for a word that does not fit the width. The layout's coordinates are its own: the
  origin is the top-left corner of the box and y grows downwards, so the first baseline is one ascent below
  the point the layout is drawn at. A right-to-left paragraph is refused with
  `PdfUnsupportedFeatureException` rather than drawn backwards.
- **An edit records one page of another document over or under a page of the source.**
  `PdfEditPlan.Overlay` and `Underlay` take a one-page document, a page number and a `PdfOverlayOptions` —
  placement (`Fit`, `Stretch`, `OriginalSize`), opacity, `Clip` and the six separable blend modes — and write
  the layer as a form XObject that keeps the resources of the document it came from, so a font or image name
  in the layer cannot collide with a name the page already means something else by. The page's own streams
  are copied unchanged: an overlay appends a stream that draws the form, an underlay prepends one, and the
  opacity and blend mode of the layer travel in an `ExtGState` of its own. The layer follows its page through
  a move, a duplicate shares it, and a deletion removes it with the page. A translucent layer is refused on a
  PDF/A-1b output, whose format has no transparency.
- **An edit replaces the bookmarks, the page labels, the viewer preferences and the XMP packet.**
  `PdfEditPlan.SetOutline` writes the bookmark tree as stated, with page destinations numbered in the order
  the edit leaves the pages in, and `PdfOutline.Empty` removes the panel the source carried; `SetPageLabels`
  writes ranges in any of the six styles the standard names, and `PdfPageLabeling.None` removes the labels
  instead of reporting them as dropped; `SetViewerPreferences` writes the window, panel, layout, binding and
  print-scaling preferences in place of the ones the source had; and `SetXmp` writes the packet as given,
  uncompressed. A bookmark or a label range that names a page the result does not have is refused before the
  source is opened, and a later operation of the same kind replaces an earlier one.
- **An edit appends a revision to the source instead of rewriting it.** `PdfEditOutputOptions.UseIncrementalUpdate`
  copies the bytes of the source into the result unchanged and writes the edited objects, the pages and the
  catalog after them as one more revision, whose cross-reference section chains back to the one the source
  ended with through `/Prev`. That is what keeps a signature: the bytes it covers are still the bytes it
  covered, so the outcome reports `PriorSignaturePreserved` for the signature and `IncrementalUpdateAppended`
  for the revision, while the same edit as a complete rewrite reports `PriorSignatureInvalidated`. New objects
  are numbered above every object the source used, because a reused number would make an earlier revision
  ambiguous to a reader that resolves through the newest section first. The version of the source is kept —
  an appended revision cannot change the header it follows — and a plan that asks for another one is written
  anyway, with `IncrementalUpdateVersionKept`. The path refuses what it cannot honour: a source that cannot
  seek, an encrypted source, whose appended objects would need the file key of the revision they follow, a
  cross-reference table the reader had to rebuild by scanning, a destination that already holds bytes, and a
  plan that also asks for encryption or a PDF/A profile.
- **The examples draw a page of shapes.** The `draw-shapes` scenario
  (`examples/SharpCorePDF.Examples/DrawingExamples.cs`) writes one page of vector content with the authoring
  surface: a round-capped dashed rule with a dash phase, a two-subpath path whose even-odd fill leaves a hole,
  a clipped column of stripes drawn past its own clip, and a group of shapes turned and moved by a single
  `SetTransform`. It is the artifact the drawing row of `docs/parity.md` is validated against.
- **The examples watermark a document.** A new `watermark` scenario in
  `examples/SharpCorePDF.Examples/PdfEditExamples.cs` builds a stamp as a document of its own — one A4 page
  whose `DRAFT` is turned forty-five degrees — and places it on every page of an existing document as an
  overlay at 18 % opacity in `Multiply`, then prints the operations and the warnings the edit reports and
  reads its own output back, the page's sentence whole and the stamp a letter per block because each turned
  glyph has its own baseline. It is the artifact the overlay row of `docs/parity.md` is validated against,
  beside `edit-pages`, which `specs/003-pdf-platform-parity/quickstart.md` step 4 names.
- **An image read states its pixels, not only its bytes.** `PdfImageInfo` carries `DecodedPixels` and
  `PixelFormat`, so a caller that wants to look at a picture no longer writes a decoder first: the samples
  arrive tightly packed, top row first, one byte per sample, as `Gray8` or `Rgb24`, and their length is
  exactly the geometry times the channels. They are present only when nothing is left to interpret — the
  library decoded the payload itself, the width, height and bit depth are stated, every sample is eight bits,
  and the colour space is one whose samples are its channels (`DeviceGray`, `CalGray`, `G`, `DeviceRGB`,
  `CalRGB`, `RGB`) — so a palette image, a sixteen-bit image, a `CMYK` or `ICCBased` one, and any payload the
  reader passed through keep `null` and are described by `Filter`, `ColorSpace` and `IsDecodable` instead. A
  JPEG stays a JPEG: its bytes are already a format the caller can read, so `PixelFormat` is `null` for a
  `DCTDecode` image rather than a second decoder being shipped for it.
- **The examples archive a page and then sign it.** The `sign-and-archive` scenario
  (`examples/SharpCorePDF.Examples/ArchiveExamples.cs`) writes one authored page as PDF/A-3b, signs that file
  with a certificate it makes for the run and never writes down, and reports the integrity and the trust of
  what it produced as two separate verdicts — `integrity Valid, trust Trusted` with the run's own certificate
  as the anchor — with a timestamp token only when `SCPDF_TIMESTAMP_TOKEN` supplies one. The order is the
  promise: the conversion writes the archival bytes and the signer appends a revision, so the signature covers
  the whole file (coverage `ENTIRE_FILE`, as pyHanko reports it) while the structures the conversion wrote are
  still the ones a validator reads. Converting a signed file would be the reverse and is not offered, because
  it rewrites the bytes the signature covers.

### Fixed

- **A drawn text layout landed a box height above its origin.** `PdfPageCanvas.DrawTextLayout` took the top
  of `PdfTextLayout.Bounds` off every baseline, and that top is the height of the box, so a five-line block
  asked for at 100 points from the top of an A4 page was drawn at 37.5 — 71 points too high, with its first
  line almost off the page. Each run is now placed at its own start point added to the origin, and
  `PdfDocumentBuilderTests.Draws_the_layout_from_the_top_left_of_its_box` pins the result against the same
  baselines drawn one at a time with `DrawText`.
- **A caller-supplied annotation appearance is written, with the face it names.** `PdfAnnotationAppearance`
  was validated, its bounding box became the `/BBox` of the form XObject, its font decided that a `/Helv`
  resource was written — and its `Content`, the operator stream the record exists for, was dropped: the
  writer drew its own appearance and a caller who stated one got the engine's drawing instead. The operators
  are now the appearance, verbatim, wrapped in the same form XObject; and the face written as `/Helv` is the
  one the record names rather than the annotation's text style, which is what the record's own documentation
  promised. `PdfDocumentEditorTests.Writes_the_operators_of_a_supplied_annotation_appearance` writes a square
  with its own stream in `Courier-Bold` and asserts both.

### Changed

- **The manual is the `1.2.0` edition.** `docs/SharpCorePDF-Manual-1.2.0.pdf` is rebuilt from the sources —
  25 chapters, 113 pages, bookmarks and contents page numbers measured — and it is the first edition whose
  chapters describe the surface without dating it: the availability notes on chapters 16 to 19 used to say
  which part of their subject the `1.1.0` package did not carry, and they now say what `1.2` adds instead.
  The preface and the version note name `1.2.0`, the installation chapter installs `1.2.0`, and the
  `1.1.0` edition stays beside the new one as the record of what that release shipped. `docs/README.md` and
  the repository README point at the new file.
- **The manual documents the layers and the document-level edits.** `docs/manual/src/14-editing.md` gains
  the six operation rows, a section on overlays and underlays with every option they take, and a section on
  the four edits that state a value of the document; it now also states that a value the plan states
  replaces the one an edit would otherwise drop or report, and that PDF/A-1b refuses a translucent layer.
- **The manual documents text layout.** `docs/manual/src/16-text-layout.md` is new: measuring with
  `PdfTypeface.Measure` and the metrics in font units, `PdfTextLayouter.Layout` and every option it takes,
  the wrap rules, alignment and justification, the overflow policies, the `DrawTextLayout` coordinate space,
  the result records, determinism and what a layout deliberately does not do. Chapter 12 now points at it
  instead of stating that nothing measures or wraps, the cookbook gains a sub-recipe for a paragraph that
  comes from a template, and the preface explains why chapter 16 is no longer reserved.
  `docs/SharpCorePDF-Manual-1.1.0.pdf` was rebuilt from the sources — 21 chapters, 92 pages, bookmarks and
  contents page numbers measured. The chapter states at its head that the `1.1.0` package does not carry the
  surface it describes.
- **The manual documents drawing.** `docs/manual/src/15-drawing.md` is new and chapter 15 is no longer
  reserved: coordinates and the trap in `PdfRectangle`'s edge names, lines, rectangles, ellipses, paths and
  the two fill rules, `PdfPaint` and `PdfStroke` with the operator each member writes, alpha as an
  `/ExtGState`, dashes in points, clipping, transforms (including that a positive `Rotate` turns content
  clockwise on a canvas whose y axis points down, and how to compose a group so the rotation does not turn the
  placement), the saved graphics state, and what the surface deliberately does not do. Chapter 12 points at it
  for shapes, the preface reserves only chapters 17–19, and `docs/README.md` lists it.
- **Every `dotnet add package` line names the version that exists.** The installation chapter and the README
  asked for `1.1.0`'s predecessor — `--version 1.0.0` in three places — and the producer examples said a merged
  document is stamped `SharpCorePDF 1.0.0`. Both now say `1.1.0`, which is what the feed serves and what the
  domain assembly's version produces.

### Known limits at 1.2.0

- **PDF/A conformance is what a validator says it is, not what this library says.** `PdfAConversionResult`
  reports what a conversion could or could not meet; the verdict comes from running veraPDF against the
  output (chapter 24, `docs/tools/validate-pdfa.py`). The archival files this release is evidenced on were
  validated before the signature was appended, so a validator run on the signed copy is the caller's step —
  chapter 23 says why the order cannot be the other way round.
- **A timestamp is only as good as the token the caller supplies.** There is no network call: `PdfSignatureOptions.TimestampToken`
  signs what the caller hands over, and without one the signature states its own `signingTime` and nothing
  more. Revocation checking, trust lists and certificate chain building are a verifier's job here, which is
  why `PdfSignatureTrust` reports what the file carries rather than what a PKI would decide.
- **`PdfImageInfo.DecodedPixels` is present for the images whose samples need no interpretation.** A JPEG is
  a payload, a palette or sixteen-bit image is described but not expanded, and a `CMYK` or `ICCBased`
  image keeps its declared colour space — the reader states `Filter`, `ColorSpace` and `IsDecodable` for
  those rather than guessing at a conversion (chapter 8).
- **Layout analysis reports what it measured, not a guarantee.** Blocks, reading order and the extracted
  text are scored against `docs/tools/score-layout.py` and the fixture in `docs/measurements.md`; a table is
  a block of text with the rows the heuristics found, not a parsed table.
- **The remaining gates are the ones the release checklist still calls open.** There is no symbol package
  yet, so a debugger shows no source for a stack trace, and nothing is code-signed. The 90% new-code floor
  of G9 is enforced by `ci.yml` and read again by `publish.yml` for the tagged commit; the measurement for
  this version's code is in `docs/measurements.md`. Rendering, format conversion, OCR and conformance
  validation stay outside the product, as [ADR-001](docs/adr/0001-pdf-platform-boundary.md) states.

## [1.1.0] - 2026-10-23

### Added

- **An existing document can be edited into a new one.** `IPdfDocumentEditor`, resolved by
  `AddSharpCorePDF()`, applies an immutable `PdfEditPlan` to one source: `RotatePage` adds a quarter
  turn to a page, `DeletePage` removes it, `MovePage` changes its position, `DuplicatePage` copies it
  to another position, and `SetMetadata` overrides document information. Page numbers are one-based
  and are resolved against the state produced by the preceding operations, so a plan reads like a
  sequence of edits. Each operation is a value; the plan is validated before the source is read, and
  an operation that reaches past the last page fails with `PdfEditPlanValidationException` before any
  output is written. `PdfEditResult` reports the page count, bytes written, output version, elapsed
  time, the operations applied and the warnings the edit produced.
- **Pages can be cropped and resized without re-rendering their content.** `CropPage` sets an
  explicit `/CropBox` inside the media box: a box that reaches outside it is clamped and reported as
  `PdfWarningKind.PageGeometryNormalized`, and a box with no overlap is refused before any output is
  written. `ResizePage` changes `/MediaBox` and wraps the untouched original content streams in a
  graphics state (`q`, a `cm` transform, then `Q`), so `PdfPageResizeMode.Scale` scales the content
  to the new size and `PdfPageResizeMode.Preserve` keeps it at its original size and centres it. A
  crop box set before a resize is carried through the same transform.
- **Editing copies pages, it does not re-render them.** The engine writes a complete new document and
  copies every surviving page's content streams, resources, fonts, images and annotations verbatim;
  inherited `MediaBox`, `CropBox`, `Resources` and `Rotate` are materialised onto each page. Bookmarks,
  named destinations and form widgets that name a source page are redirected to the first surviving
  occurrence, or to the first page of the result when the named page did not survive. Page labels are
  dropped when an operation changes the page order or count, and an
  XMP packet is dropped when document information is overridden; both decisions are reported through
  `PdfWarningKind.PageLabelsDropped` and `PdfWarningKind.XmpPacketDropped` rather than silently
  producing a document whose metadata contradicts itself.
- **An edit is reproducible when its inputs are fixed.** `PdfEditOutputOptions` chooses the output
  version, metadata overrides, producer, modification date and document identifier. The file
  identifier is derived from the version, date, page count, identifier and applied operations, so a
  fixed `ModificationDate` and `DocumentId` make repeated edits of the same source byte-identical.
  The editing release reads encrypted sources through the existing standard security handler; the
  result is written in the clear unless `Encryption` is set (see below).
- **A page written from nothing.** `PdfDocumentBuilder` creates an in-memory document — one or more
  pages of any `PdfPageSize` — whose pages are drawn through `PdfPageCanvas`: `DrawText` sets a line in a
  standard or an embedded font at a baseline, in a top-left coordinate system with `y` downwards, and
  `DrawImage` places a PNG at an explicit size or at the size its `pHYs` chunk states. `Build()` returns
  a `PdfByteArraySource`, so the page can lead a `MergePlan` without a temporary file; `ToArray()` and
  `SaveAsync(Stream)` are the other two routes. `WithMetadata` writes the document information and
  `PdfAuthoringOptions` fixes the creation date and document identifier, which makes repeated builds
  byte-identical.
- **Two levels of font, neither of them a system font.** `PdfTypeface.Standard` selects one of the twelve
  standard PDF faces with `WinAnsiEncoding` and no font file; `PdfTypeface.FromTrueType` embeds a TrueType
  program the caller supplies, subsetted to the glyphs the pages draw, with a `/ToUnicode` map so the text
  — `é`, `è`, `à`, `ç`, `ô`, `ï` included — extracts again. Glyph numbers are preserved, unused outlines
  are left out, and the program is never looked up in the machine's font folder. A character the face
  cannot encode is refused with the character and code point in the message, rather than replaced.
- **PNG images without an imaging dependency.** Eight bit, non-interlaced PNGs of colour types 0, 2, 3,
  4 and 6 are embedded: an alpha channel becomes an `/SMask`, a palette with `tRNS` is expanded to RGB and
  a soft mask, a colour key becomes `/Mask`, and an opaque image keeps its original `IDAT` bytes with a
  PNG predictor instead of being recompressed. Interlaced and sixteen bit images are refused with an
  explanation; JPEG and other formats are out of scope. One image drawn on several pages is one object.
- **Reading what a document already contains.** `IPdfContentReader`, resolved by `AddSharpCorePDF()` and
  constructible by hand, answers the questions a caller asks before drawing anything: `ReadImagesAsync`
  returns every image a page range paints — one entry per object, carrying every page that draws it, with
  the bytes the file holds (a `DCTDecode` image is never re-encoded) and the area it occupies;
  `ReadAnnotationsAsync` returns comments, highlights, stamps and links with their geometry, their text
  and their target, resolving direct and named destinations; `ReadFormFieldsAsync` returns the field tree
  with fully-qualified names, types, values and every widget of each field; `ReadMetadataAsync` returns the
  XMP packet byte-exact with the `dc:`, `pdf:` and `xmp:` values parsed beside it; `ReadEmbeddedFilesAsync`
  returns the attachments with a distinct identifier per entry; `ReadOutlineAsync` returns the bookmark
  tree with its destinations resolved; and `ReadPageDetailsAsync` yields everything known about one page at
  a time, so a 200-page index never holds a report for the whole file.
- **One payload rule for every read.** A record carries its bytes inline only within
  `PdfEngineOptions.MaxInlineContentBytes` (new, default 256 KiB, `0` for metadata only); above it `Data`
  is `null`, `ByteLength` stays truthful and `IsBuffered` says so, with no warning because nothing failed.
  `CopyImageDataAsync`, `CopyImageMaskDataAsync` and `CopyEmbeddedFileDataAsync` write such a payload to a
  stream the caller supplies through a pooled 64 KiB buffer, and `ReadImageDataAsync` / `SaveImageDataAsync`
  and their embedded-file twins are the convenience members beside them. A `ReadOnlyMemory<byte>` that
  escapes a call never aliases a rented buffer.
- **Reading the text the pages draw.** `IPdfContentReader.ReadTextAsync` returns `PdfTextBlock` records in
  the order a reader would take them — down the page, then along the line — rather than in the order the
  content stream happens to draw them. A block carries its `Text`, `LineCount`, page and `BoundingBox`, and
  holds the `PdfWord` records it is built from, each with a baseline, a font size and a font name and the
  `PdfGlyph` records behind it, so a caller that needs a coordinate never parses the page a second time.
  Words end where the document draws a space and where a `TJ` adjustment is wide enough to stand in for
  one; `Tc`, `Tw`, `Tz`, `TL`, `Ts`, `Td`, `TD`, `Tm`, `T*` and `q`/`Q` are all honoured, so a line inside
  a scaled or rotated form lands where a viewer draws it. A simple font is read through its `/Encoding`,
  its `/Differences` and the standard glyph names, a composite font through its `/ToUnicode` map, and the
  width of a code comes from `/Widths` or `/W` with the fallbacks the specification states. One page
  overload, `ReadTextAsync(source, page)`, reads a single page without a range.
- **Text is read or reported, never guessed.** A glyph whose code no font entry maps is skipped and its
  font named in one `TextUnreadable` warning per page, so a document whose encoding this library cannot
  follow reads as fewer words plus a remark instead of a page of plausible nonsense, and a page whose font
  is unreadable still leaves the pages around it readable.
- **Eleven new `PdfWarningKind` members** — `ContentStreamUnreadable`, `ImageFilterUnsupported`,
  `ImageDataUnreadable`, `XObjectResourceMissing`, `NamedDestinationUnresolved`, `EmbeddedFileUnreadable`,
  `EmbeddedFileNameCollision`, `XmpPacketMalformed`, `FormFieldUnreadable`, `AnnotationUnreadable` and
  `TextUnreadable` — so a filter the library does not decode, a damaged image, a name that does not
  resolve, a malformed XMP packet or a font it cannot read is reported as data instead of being skipped in
  silence.
- **The layout comes out with the text.** `IPdfLayoutReader`, resolved by `AddSharpCorePDF()` and
  constructible by hand, reads a page the way a search or an analytics pipeline needs it:
  `ReadLettersAsync` returns one `PdfLetter` per glyph in content order, with its Unicode value, its font
  size, the font the document declares, its box, its baseline start and end and the direction that
  baseline runs in; `ReadWordsAsync` groups those letters into `PdfWord` records that keep the letters
  they were grouped from, with the order of the page as the default and `PdfWordExtractionStrategy.Raw`
  for a caller that needs the order of the producer; and `ReadHyperlinksAsync` returns the clickable area
  of every link with either the URI it opens or the destination it jumps to. `PdfWordExtractionOptions`
  states both rules in ems — a quarter em as a space, half an em as one line — and refuses a negative
  distance or a strategy this release does not implement when it is created, before a document is
  opened. Whitespace letters can be kept in the word they follow, so the words of a page concatenate back
  to the text it draws, and a letter whose baseline runs towards the left is read in its own direction
  with a box that covers the area between its two baseline points.
- **A page's blocks, and the order a reader takes them in.** `IPdfLayoutReader.ReadBlocksAsync` groups the
  words of a page into `PdfTextBlock` records — the text, the words it keeps, the area it covers and its
  one-based position on the page — by the segmentation `PdfLayoutOptions` selects: `Raw`, which reproduces
  the producer's drawing order and is the baseline a comparison starts from; `NearestNeighbour`, which
  groups the lines of a paragraph; `RecursiveXYCut`, the default, which splits a region along the widest
  vertical gutter and then the widest horizontal one, so two columns and a heading are found without
  knowing what a column is; and `Docstrum`, which measures the page's own leading instead of assuming it.
  The reading order is chosen separately, because a page can be segmented correctly and still be listed in
  the wrong order: `ColumnAware`, the default, reports the columns of a page left to right and the blocks
  of a column top to bottom, and `Raw` keeps the order the segmentation produced. The segmentation and the
  order travel with the result, so a page that yielded no block is not the same answer as a page that was
  never segmented; `PdfLayoutOptions.IncludeDecorations` decides whether a block that carries no letter and
  no digit — a rule drawn as a run of hyphens, a lone bullet — is reported; and a strategy only groups the
  letters and words a read produced, never changing what one of them says.
- **The reading of a page written down for another tool.** `IPdfLayoutReader.ExportAsync` writes what a block
  read produced as `PdfLayoutFormat.Alto`, `PageXml`, `Hocr` or `SvgText`, straight into a stream the caller
  supplies: ALTO 4 with a `Page` per page, a `TextBlock`, a `TextLine` and a `String` per word; PAGE XML with
  a `TextRegion` per block, a `TextLine` per line and the reading order that names them; hOCR as XHTML with
  `ocr_page`, `ocr_carea`, `ocr_par`, `ocr_line` and `ocrx_word` elements, each carrying its `bbox`; and SVG
  with one `text` element per word on the baseline it is drawn on. Coordinates are the page's own numbers
  with the origin moved to the top left corner and the y axis turned down, which is the convention of every
  one of the four formats; text is escaped for the document it lands in, and a character XML cannot carry
  becomes the replacement character instead of aborting the write. A page that draws no text still produces
  its page element, a range is written in ascending page order, and no document states a timestamp or a
  random identifier, so the same read produces the same bytes on every run. The call returns the blocks it
  wrote, with the segmentation and the order that produced them and the warnings the read made, so an export
  of a page whose font could not be mapped is not silent. A destination that cannot be written and a format
  this release does not produce are both refused before the document is opened, and the exports describe text
  only: `PdfLayoutOptions.IncludeImages` is reserved for the image regions a later release places beside it.
- **A document can be signed without rewriting a byte that is already signed.** `IPdfDocumentSigner` —
  resolved by `AddSharpCorePDF()` and constructible by hand like every other engine port — appends one
  revision to a source and returns a `PdfSignatureInfo` read back from the file it wrote: the field, the
  filter and sub-filter, the digest, the signer, the byte range and the revision the signature covers.
  The CMS is built here rather than by `SignedCms`, because a detached signature over a reserved byte
  range needs the digest of everything except its own placeholder, the signed attributes CAdES names, and
  a size known before the value exists: the writer reserves `ByteRange` and `Contents`, hashes the
  revision with the gap removed, patches the range, and only then writes the signature into it. The
  certificate's key decides the algorithm — RSA PKCS#1 v1.5 or ECDSA — and the options decide the digest.
  A certificate with no private key, an encrypted document and a revision too small for the chain are
  refused before anything is written, so a half-signed file cannot exist; a visible appearance writes a
  form XObject, a widget and an `/Annots` entry in that same revision, and `/AcroForm` is added when the
  document had none.
- **A signature can carry a timestamp the caller obtained.** `PdfSignatureOptions.TimestampProvider` is
  the whole of it: the library hands the caller's `IPdfTimestampProvider` the digest of the signature
  value and embeds the RFC 3161 token it answers with as the `signatureTimeStampToken` unsigned
  attribute. Nothing here opens a socket, and a provider that throws stops the signature instead of
  leaving a document that only looks signed. The token travels unverified, and says so: a token that
  cannot be read is a `TimestampInvalid` problem rather than a claim about its time, and
  `PdfTrustOptions.CheckTimestampTrust` is reserved for the release that checks the authority's own
  signature.
- **Every signature in a document is checked, and the two questions are answered apart.**
  `IPdfDocumentSignatureValidator` finds each signature field in the form tree and on the page widgets,
  reads its byte range and its CMS, and reports one `PdfSignatureValidation` per signature: `Integrity` —
  the digest the CMS carries matches the bytes the range covers — and, only when the caller names anchors
  through `PdfTrustOptions`, `Trust` — the chain leads to one of them. They are separate results because
  they are separate failures: a document changed after it was signed is not the same defect as a
  certificate that leads nowhere, and `IsValid` speaks only about integrity, which is the half this
  library can decide on its own. No machine trust store is consulted, no certificate is fetched and no
  authority is asked whether one was revoked; a placeholder signature, an unreadable structure or a range
  that does not reach the end of the file is `Unknown`, never `Valid`.
- **A document can be written for archival delivery.** `IPdfAWriter`, resolved by `AddSharpCorePDF()`
  and constructible by hand, writes a complete PDF/A-1b, -2b or -3b document: the version the profile
  names, an uncompressed UTF-8 XMP packet carrying `pdfaid:part` and `pdfaid:conformance` with the
  document information mirrored into it, an `/N 3` output intent built from a generated sRGB colour
  profile, and `/NeedAppearances false` on a form. `PdfEditOutputOptions.PdfAProfile` routes an ordinary
  edit through the same writer. The analysis runs before a byte is written: a font that is not embedded,
  a CID subset that states no `/CIDSet` for 1b, transparency, `JPXDecode`/`LZWDecode`, optional content or
  an attachment the profile forbids, an annotation without an appearance stream, a JavaScript/`Launch`
  and similar action, or an external file stream is refused with `IsWritten = false`, a named
  requirement and an untouched destination — never written with a label it does not deserve. What can be
  removed without changing a page is removed and reported as `PdfWarningKind.PdfAFeatureRemoved`.
  `docs/tools/validate-pdfa.py` wraps veraPDF; the release is recorded in `docs/parity.md` on veraPDF
  1.30.3 reporting `PASS` for all three profiles of both an authored page and a real
  "Microsoft: Print To PDF" document.
- **An edit can write an encrypted result.** `PdfEditOutputOptions.Encryption` applies the same standard
  security handler a merge uses — AES-256 by default, AES-128 and RC4 available — and the identifier of
  the result keys it. The engine refuses a plan that asks for a PDF/A profile and encryption together,
  before the source is read, and with `VerifyOutput` on it reads its own encrypted output back with the
  password it was written with.
- **Embedded TrueType subsets now state a `/CIDSet`.** ISO 19005-1 requires the set of CIDs a subset
  describes, and veraPDF failed a PDF/A-1b conversion without it. The writer emits one that names every
  CID the preserved numbering makes present, which also satisfies the PDF/A-2 rule for subsets that carry
  a set.

### Fixed

- **Images decode to the samples their filter names, and a mask can be fetched.** A `/Predictor` image is
  now inflated and undone one row at a time instead of into a single buffer, so an image whose stored form
  is small but whose samples are large is counted rather than materialised and the copy route writes rows
  as it produces them. An inline image's data ends where its header says it does — the separator after `ID`
  is consumed once and `EI` is found even when a delimiter follows it — so a sample stream containing a
  space followed by `EI` is no longer cut short, and an image with no `EI` at all keeps what it read and
  raises `ImageDataUnreadable` instead of ending in silence, and a page's streams are separated only
  *between* streams, so an unterminated image ends at the last byte the page holds. An inline dictionary
  whose value is a name (`/CS /G`) keeps its colour space instead of losing it and misreading the entry
  after it. Three smaller corrections ride with them: `CopyImageMaskDataAsync` fetches a soft or explicit
  mask by the `(ImageId, Kind)` its record carries and refuses a colour key mask, which has no payload, by
  name; `PdfImageInfo.IsInline` tells an inline image from an object; and every image warning names the
  source and the page, plus the image wherever the failure belongs to one, so a 200-page report can be
  triaged.
- **The examples no longer contain a password.** The encryption example in `examples/` wrote a literal user
  password and a literal owner password into the document it demonstrates — the kind of constant a static
  analysis scanner reports as a hardcoded credential, and the kind a reader copies into their own code. Both
  are now made per run, the user password is printed so the document can still be opened, and the example
  opens it with the value it just wrote. No package changes with this; the finding is what turned the
  project's security rating red.

### Changed

- **What 1.1 delivers, and what it defers to 1.2.** The capability described in this entry is what
  `1.1.0` ships: page creation with standard and embedded fonts, PNG images, the path writer, every page
  operation of the editor (rotate, delete, move, duplicate, reorder, crop, resize, extract, split, import,
  insert, append and metadata overrides), reading with layout analysis and the four text exporters,
  digital signatures and PDF/A-1b, -2b and -3b output. Text measurement and word wrap,
  JPEG/BMP/GIF, overlays, annotation and form authoring, and incremental updates are **not** in `1.1.0`.
  They stay in the parity matrix as `1.2` rows with a named task rather than disappearing, so a caller can
  see the gap instead of discovering it: [`docs/parity.md`](docs/parity.md) names the release of every
  row, and the specification carries the dated scope amendment behind that split.
- **The product boundary now includes creation and editing.** Constitution 2.0.0 and
  [ADR-001](docs/adr/0001-pdf-platform-boundary.md) define SharpCorePDF as a dependency-free PDF
  creation, editing and reading library. The 1.1 target is capability parity with PDFsharp 6.5 for
  creation and processing and PdfPig 0.1.x for reading and layout analysis; rendering, conversion,
  OCR, conformance validation, services and CLIs stay outside the product. This release implements
  page-assembly editing only — page content, annotations and forms are still copied, not rewritten.
- **A release waits for the quality gate, on the commit being released.** `publish.yml` reads the SonarCloud
  verdict in a `sonar-gate` job that runs before the build, before the pack and before the OIDC exchange, and
  stops when the gate is red, when the snapshot it judged carried no coverage report, or when the newest
  analysis of `main` is of a different commit than the tag. It changes when a version appears on the feed,
  not what is in it; the rule it adds is that a tag goes on the commit whose analysis is the newest on `main`.

### Known limits at 1.1.0

One shortfall is stated rather than left for a reader to find: **77.76% of the executable lines this version
adds are covered by the suite, against the 90% new-code floor** in `docs/release-checklist.md` G9 —
[ADR-002](docs/adr/0002-new-code-coverage-1.1.0.md) records the measurement, the eight parser and validator
files the uncovered lines sit in, and the decision to ship with the number stated rather than to move it with
tests that only execute lines. The floor itself is unchanged and is re-measured on 1.2's new code. What the
suite does instead is evidence behaviour: 748 tests on both legs, 21 parity rows each naming a test and an
external command, and pyHanko, qpdf, veraPDF 1.30.3, pypdf and PyMuPDF run against the output.

Two things are as they were at 1.0.0: there is no symbol package yet, so a debugger shows no source for a
stack trace, and nothing is code-signed. Both remain gates in the release checklist rather than intentions, and
neither changes what the packages contain.

## [1.0.0] - 2026-10-17

### Added

- **`SharpCorePDF`, the package to install.** The four layers stay separate assemblies with separate API
  snapshots, but a consumer no longer has to work out which of them to reference: `SharpCorePDF` is a
  meta-package whose only content is a dependency on `SharpCorePDF.Domain`, `.Application`,
  `.Infrastructure` and `.DependencyInjection`, and `dotnet add package SharpCorePDF` is the whole
  install. The four remain installable on their own.
- **`NOTICE`**, stating in one page who holds the copyright, what third-party material exists (no
  third-party source code; `Microsoft.Extensions.*` in `SharpCorePDF.DependencyInjection` only; test
  fixtures generated by `docs/tools/make-fixtures.py`) and what the name is not.
- **`SECURITY.md`**, `CODE_OF_CONDUCT.md` and `CONTRIBUTING.md` at the repository root: a private
  reporting route with a 7-day acknowledgement, Contributor Covenant 2.1 with two enforcement channels,
  and the build, test and review bar a change has to clear.
- **`.github/`**: issue forms for a defect and a feature request, a pull request template, and a
  Dependabot configuration for the NuGet packages and the workflow actions.
- **`SonarAnalyzer.CSharp` in the build** (`src/Directory.Build.props`, dev-time only). The rules
  SonarCloud applies now run in `dotnet build`, at the line that causes them. The three rules this
  repository answers with a decision rather than a change (`S101`, `S1694`, `S4790`) are silenced per file
  in `src/.editorconfig` with the reason, and their lines carry `// NOSONAR`.
- **The public surface is an approved snapshot** (`Microsoft.CodeAnalysis.PublicApiAnalyzers`, dev-time only).
  Each project declares what it exports in `PublicAPI.Shipped.txt` and queues additions in
  `PublicAPI.Unshipped.txt`, and RS0016/RS0017 are build errors: a public member the snapshot does not list,
  or an entry that outlives its member, stops the build rather than the next release.

### Changed

- **`publish.yml` checks the entry point differently from the layers.** Every package still has to carry
  `lib/net10.0` and `lib/net11.0` and the README nuget.org renders; `SharpCorePDF` carries no assemblies
  by design, so it is held to the opposite rule instead: it must depend on all four layers.
- **The trusted publishing policy needs two subjects, not one.** `SharpCorePDF.*` matches the four layers
  and does not match `SharpCorePDF` itself, which has no dot after the product name; a policy holding only
  the glob pushes four packages and refuses the fifth.
- **`ci.yml` enforces the SonarCloud quality gate instead of reporting it.** The scan passes
  `sonar.qualitygate.wait` to `begin` — the `end` phase rejects every property but the token — so a failing
  gate fails the run, and the gate's coverage condition reads the report this run produced:
  `dotnet-coverage collect` measures the net11.0 leg, and the Visual Studio XML
  it yields is named exactly (`artifacts/coverage/net11.0.xml`) instead of by a glob. Coverage is measured
  on every run rather than only when a SonarCloud token exists, and every action is pinned to a commit hash
  rather than a tag.
- **Codecov is gone, and with it the second coverage report.** One service measuring the number is the
  arrangement that cannot disagree with itself: `codecov.yml` asked for 90% on the project and on the
  change, while SonarCloud was already importing the same measurement, so the gate holds the number and
  the cobertura conversion that only Codecov read is no longer produced. The 90% is a condition to enter on
  the quality gate on sonarcloud.io — above Sonar's 80% default on new code, and the only place it can be
  enforced once the file that declared it is gone — and `README.md`, `CONTRIBUTING.md` and
  `docs/release-checklist.md` say so instead of pointing at a file in the tree.
- **The SonarCloud findings are fixed in the source, not silenced**: loops that read better as
  `Where`/`Select`/`Distinct`, a nested ternary in the AES object-key derivation, two helpers moved into
  the walker that uses them, and `PdfReference` now implements `IEquatable<PdfReference>`, so the
  `Equals` overload it already carried is the one a generic comparer calls.

### Known limits at 1.0.0

Two things are known and deliberately not promised: there is no symbol package yet, so a debugger shows no
source for a stack trace, and nothing is code-signed. Both are gates in the release checklist rather than
intentions. Neither affects what the packages contain or what the assemblies do.

The shipped leg is two, not one: `lib/net10.0` and `lib/net11.0` carry the same API, as `preview.1`
already advertised, because a 1.0.0 that narrowed to a single framework would withdraw a target the feed
has promised since 2026-10-15 (`docs/release-checklist.md` G2). The public surface is the one frozen by
`PublicAPI.Shipped.txt` — additions after this version go through `PublicAPI.Unshipped.txt` and a minor
version, not through a silent change to a shipped signature.

## [1.0.0-preview.3], [1.0.0-preview.2]

Never pushed. Both names exist only as values the repository's `<Version>` passed through, so no feed ever
served them, nothing was downloaded from them, and skipping them broke no promise to anyone.

## [1.0.0-preview.1] - 2026-10-15

The first and — until 1.0.0 — only published version: `SharpCorePDF.Domain`, `.Application`,
`.Infrastructure` and `.DependencyInjection` at `1.0.0-preview.1`, from tag `v1.0.0-preview.1`. No entry
was written here for it at the time, and this heading does not invent one after the fact; it records that
the four ids are live and immutable, which is why their next version is `1.0.0` and not a re-cut of
`preview.1`.

