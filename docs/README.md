# SharpCorePDF documentation

This directory holds the SharpCorePDF manual, the measurement record and the project's release and
governance documents. The [repository README](../README.md) is the short tour; the manual is the
long-form reference for the API.

## Where to start

- **[API map](api-map.md)** — one screen, from "what you want to do" to the port, the chapter and a runnable example.
- **[Task facade](facade.md)** — the small `PdfTasks` API for merge-with-cover, inspect, selected-page text and streaming reports, and when to use the layered DI API instead.
- **[Task-focused quickstarts](quickstarts.md)** — merge PDFs with a logo cover page, read a large PDF with low memory, generate a large report (in-memory vs streaming) and choose the right package/API, each backed by a runnable example.
- **[Package, dependency and API footprint](footprint.md)** — measured package sizes, NuGet dependency graph, public API surface counts and what to install for each workflow.
- **[Resource limits and quota metadata](limits.md)** — complete inventory of read, streaming, report and facade limits, their defaults, exception types and machine-readable `PdfLimitInfo` contract.
- **[Capability scorecard](parity.md)** — what ships versus PDFsharp and PdfPig, row by row.
- **[Workflows](workflows.md)** — what each CI workflow proves, and what a red run means.
- **[Test inventory](test-inventory.md)** — what the 2,072 tests cover and why the repeated names are not duplicates.
- **[Competitive scoreboard](competitive-scoreboard.md)** — the pinned same-machine harness, the current four-engine run (SharpCorePDF, PdfPig, PDFsharp, OpenNetPDF), and the 1.15.0-engine OpenNetPDF 0.1.0 large-file head-to-head.
- **[SharpCorePDF 1.14.0 vs OpenNetPDF 0.1.0](comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md)** — the public same-machine comparison report for the 1.14.0 release (historical), including capability, memory and reproducibility evidence; the renewed OpenNetPDF comparison for 1.15.0 is in [`measurements.md`](measurements.md) §24 and the scoreboard.
- **[Roadmap and feature history](history/roadmap.md)** — the feature workstreams and what each left behind.
- The [manual](#the-manual) below is the long-form reference; the [ADRs](adr/README.md) record the decisions.

## The manual

The [cloud-cost page](cloud-savings.md) states what the measured allocation and CPU time mean for a cloud
bill, with the tariff left as a value to replace.

- **[Read or download the manual as a PDF](SharpCorePDF-Manual-1.15.0.pdf)** — 157 pages, A4, the 1.15.0 edition, with a
  linked contents page and PDF bookmarks.
- **Read the chapters as Markdown** in [`manual/src`](manual/src). Each file is one chapter, and the
  file-name order is the chapter order. This edition describes `1.15.0`. Chapters 16 to 19 were written
  while `1.1.0` was the package on the feed, and their heads used to say which part of their surface it
  already carried — the annotation writer and the form model shipped there, while the form writer, the
  text layouter and the JPEG, BMP and GIF readers are what `1.2.0` added. They now describe the surface as
  it stands. Earlier editions (`1.14.0` back to `1.0.0`) were removed from the tree to keep it small — they
  were tens of megabytes of binaries that change nothing — and remain in the repository history at the commit that
  shipped each one. Only the current edition ships in `docs/`, and the chapter numbers are kept so a
  cross-reference survives across editions. The PDF and the Markdown are in step: this edition includes the
  diagnostics report, the seek-based lazy read path and automatic selection in Chapter 8 — where `JPXDecode` and `JBIG2Decode`
  decode to pixels — uniform resource-limit metadata in Chapter 9, the stationery section in Chapter 14, the PDF/A preflight followed to the end of the
  reference validator's corpus in Chapter 24, Chapter 26 (fonts), Chapter 27 (the image decoders and the
  bounds for untrusted input), content-stream compression and the forward-only streaming writer in
  Chapter 12, Chapter 28 (the paginated report flow layout, rich flow, styled visual tables and page
  templates/composition blocks with bounded-memory streaming) and Chapter 29 (task-focused quickstarts);
  it is rebuilt before a release with (`dotnet run --project .\tools\SharpCorePDF.Manual`).

| Chapter | What it covers |
| --- | --- |
| [Preface](manual/src/00-preface.md) | Who the manual is for, how it is organised, and the conventions every chapter uses. |
| [1. What SharpCorePDF Is](manual/src/01-what-it-is.md) | The six questions the library answers — merging, inspection, authoring, editing, reading and trust — what a merge guarantees, and what "no third-party engine" means. |
| [2. What SharpCorePDF Is Not](manual/src/02-what-it-is-not.md) | The deliberate boundary: a narrow report profile rather than an HTML/CSS layout engine, no page-content rewriting yet, rendering, conversion, OCR or PDF/A validation. |
| [3. Installation and First Merge](manual/src/03-installation.md) | Install the package, register the services, merge two files, and read the result. |
| [4. The Merge Plan](manual/src/04-mergeplan-basics.md) | How a plan is built, why source order is the merge order, and how validation and reuse work. |
| [5. Page Selection](manual/src/05-page-selection.md) | The one-based selection notation, building selections in code, and preflighting a range. |
| [6. Output Options](manual/src/06-output-options.md) | Target version, primary source, metadata policies and overrides, outlines, page labels and reproducible output. |
| [7. Encryption and Permissions](manual/src/07-encryption-permissions.md) | Algorithms, passwords, permission bits, encrypted sources, and what encryption does to reproducibility. |
| [8. Inspection](manual/src/08-inspection.md) | The document model, what inspection reports, the content reader (images, text, annotations, form, bookmarks, attachments, XMP and the inline budget), encrypted and damaged documents, the opt-in seek-based lazy read path, preflight and the one-call diagnostics report. |
| [9. Errors, Exceptions and Warnings](manual/src/09-error-handling.md) | The exception family, what throws when, writing files safely, and warnings versus errors. |
| [10. Dependency Injection](manual/src/10-dependency-injection.md) | `AddSharpCorePDF`, engine options including the seek-based read limits, configuration binding, logging and testing with the container. |
| [11. Architecture](manual/src/11-architecture.md) | The layers, the life of a merge, immutability, the memory model and the seek-based read path, extension points and concurrency. |
| [12. Authoring a Page](manual/src/12-authoring.md) | Writing a page from nothing: coordinates, standard and embedded fonts, PNG, JPEG, BMP and GIF images, content-stream compression, the forward-only streaming writer with links, outlines and XMP (including streamed reports), determinism, and the boundary of the feature. |
| [13. Cookbook](manual/src/13-cookbook.md) | Complete recipes for folder merges, password prompts, extraction, encryption, uploads, logging, batching, preflight gates and cover pages. |
| [14. Editing an Existing Document](manual/src/14-editing.md) | Rotating, deleting, moving and duplicating pages, over/under layers and the stationery plan, ordering rules, metadata overrides, warnings, reproducible output and what an edit cannot change. |
| [15. Drawing](manual/src/15-drawing.md) | Coordinates and the rectangle names, lines, rectangles, ellipses, paths and fill rules, paint and stroke style in a device or a named colour space, dashes, clipping, transforms, the saved graphics state, and what the surface deliberately does not do. |
| [16. Text Layout](manual/src/16-text-layout.md) | Measuring a line, the metrics a face reports, wrapping a paragraph into a column, alignment, justification and overflow, drawing the result, and what a layout deliberately does not do. |
| [17. Image Formats](manual/src/17-image-formats.md) | What is read out of a PNG, a JPEG, a BMP and a GIF, the colour profile a PNG states, natural size and stretching, refusals by name, and what the surface deliberately does not do. |
| [18. Annotations](manual/src/18-annotations.md) | The kinds and their factories, appearance streams, updating and removing by identifier, clipping, the warnings, and what an annotation is not. |
| [19. Forms](manual/src/19-forms.md) | The field model and its factories, writing a form, filling by name, reset, flatten, appearance generation, the refusals, XFA, and reading the result back. |
| [20. Extraction](manual/src/20-extraction.md) | `PdfReadResult<T>`, letters, words, blocks, the four export formats, the session that keeps one parse open, the coordinate flip, reproducible export bytes, and what extraction is not. |
| [21. Layout Analysis](manual/src/21-layout-analysis.md) | Segmentation and reading-order strategies including row bands for tables, the em-based word rules, decorations versus prose, comparing two readings, and where the analysis stops. |
| [22. The Object Graph](manual/src/22-object-graph.md) | One node per listed object, references reported rather than followed, dangling references, streams without bytes, and the operators of a page. |
| [23. Digital Signatures](manual/src/23-signatures.md) | Appending a revision, detached CMS, the integrity/trust split, multiple signatures, and what a signature does not promise. |
| [24. Archival PDF (PDF/A)](manual/src/24-pdf-a.md) | The profiles, what is removed versus refused, archival edits, output intents, and the veraPDF evidence. |
| [25. How This Manual Is Built](manual/src/25-how-this-manual-is-built.md) | The four build stages, the Markdown subset, the browser as a layout engine, the two passes that measure the contents, and the footer, bookmarks and metadata written with SharpCorePDF. |
| [26. Fonts](manual/src/26-fonts.md) | Which fonts a document uses, whether each program travels with it, which pages select it, what a subset and a missing `/ToUnicode` mean, and what the read does not open. |
| [27. Reading Images and Untrusted Input](manual/src/27-reading-images-and-untrusted-input.md) | The filters that turn a payload into pixels (RunLength, CCITT, JPEG, JPEG 2000 and JBIG2 beside Flate and LZW), the pixel formats they yield, the forms named `ImageFilterVariantUnsupported`, and the bounds and hardening that make an untrusted file safe. |
| [28. Paginated Report Layout](manual/src/28-report-layout.md) | The additive `PdfReportLayout` flow profile: paragraphs and simple tables across pages, first/odd/even/default page templates with per-template margins/bands and shared-surface background/watermark painters, page-number formats/restarts/suppression for sections, a closing block, headings/rules/spacers/figures/callouts with keep and break policies, styled visual tables (fills, borders, spans, images, custom cells and auto/fixed/weighted columns), rich flowable content (inline styled runs, lists, columns, boxes, figures, summary panels, rules, footnotes, links, anchors, heading bookmarks and two-pass table of contents), and bounded-memory streaming with deterministic page numbers, quotas and parity. |
| [29. Quickstarts](manual/src/29-quickstarts.md) | Task-focused quickstarts backed by runnable examples: merge PDFs with a logo cover page, read a large PDF with low memory, generate a large report in-memory versus streaming, and choose the right package and API. |

The first four chapters are the shortest path to a working merge. Chapters 5 to 10 cover one part of the
API each, chapters 11 to 14 are for design context, authoring, ready-to-adapt recipes and editing, chapters
15 to 19 continue the authoring surface — drawing, text layout, images, annotations and forms — chapters 20
to 22 cover the reading surface, chapters 23 and 24 cover signatures and archival output, chapter 25
describes how the manual itself is built, chapter 26 reads the fonts a document depends on, chapter 27 turns image payloads into pixels under the bounds that keep a hostile file from reading as an instruction to allocate, chapter 28 covers the paginated report flow layout and its documented break policies, and chapter 29 gives the four task-focused quickstarts.
`Chapter 3` is the place to start if you only want to see a document merged.

### Building the PDF

The PDF is generated from the Markdown chapters; do not edit it by hand.

```powershell
dotnet run --project .\tools\SharpCorePDF.Manual                     # write docs/SharpCorePDF-Manual-<version>.pdf
dotnet run --project .\tools\SharpCorePDF.Manual -- --keep-html      # also keep docs/manual/build/manual.html
dotnet run --project .\tools\SharpCorePDF.Manual -- --no-stamp       # skip the footer, bookmarks and metadata
```

The build needs the .NET 11 SDK and Chrome or Edge for the headless print — the browser is only the
layout engine. The Markdown, the syntax highlighting, the contents page, the footer, the bookmarks and
the document metadata all come from [`tools/SharpCorePDF.Manual`](../tools/SharpCorePDF.Manual), which
uses SharpCorePDF itself to finish the document. It lays the book out twice: the first pass measures the
heading positions in the produced PDF, and the second writes the measured page numbers into the
contents, re-rendering if a measured number moved a heading. The stylesheet is
[`manual/manual.css`](manual/manual.css); the chapter sources are the files in
[`manual/src`](manual/src), ordered by file name. `SHARPCOREPDF_CHROME` points the printer at a browser
that is not in the place it looks first. Chapter 25 of the manual describes the same pipeline for the
reader of the PDF.

When adding or renaming a chapter, keep the two-digit numeric prefix and rebuild the PDF so the contents
page, running footer and bookmarks stay in step.

## Other documents

| Document | What it records |
| --- | --- |
| [`migration/pdfsharp.md`](migration/pdfsharp.md) | Moving from PDFsharp/PdfSharpCore: the substitution table, what does not survive the move, and the parity rows that are not covered yet. |
| [`migration/pdfpig.md`](migration/pdfpig.md) | Moving from PdfPig/UglyToad: pages are selected rather than enumerated, `password:` on every call, and a refused resource is a warning rather than a throw. |
| [`parity.md`](parity.md) | The capability scorecard: the 1.1/1.2 reference rows plus the additive 1.14 report surface (visual tables, templates/composition, rich flow, streaming report rendering, links/outlines/XMP), each with its named tests and recorded evidence. |
| [`competitive-scoreboard.md`](competitive-scoreboard.md) | How to measure against pinned PdfPig, PDFsharp and OpenNetPDF builds without shipping them: harness boundary, scenarios, label conventions, n/a rules and the current four-engine baseline. |
| [`comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md`](comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md) | The public same-machine comparison report of SharpCorePDF 1.14.0 and OpenNetPDF 0.1.0 (historical): report/layout memory, streaming determinism, large-file reading, independent validation, where each library is stronger and stated fairness boundaries. The 1.15.0-engine comparison is recorded in the scoreboard and [`measurements.md`](measurements.md) §24. |
| [`parity/README.md`](parity/README.md) | The fixture corpus: manifest, provenance, licence, regeneration command and the integrity test. |
| [`api/1.1-api-review.md`](api/1.1-api-review.md) | The Phase 0 API review: placement, immutability, naming, dependency and platform rules for the 1.1 surface. |
| [`measurements.md`](measurements.md) | The recorded cost of a merge, of a content read and of writing a page - allocations, wall time, throughput, retained heap and output bytes - and the performance and memory budgets they are read against, §10 on what a 100 MB document costs, §14 on content compression and the streaming writer, §15 on the opt-in seek-based lazy read path, §16 on bounded-memory streaming report rendering, §17 on streaming links/outlines/XMP, §18 on rich flow report streaming, §19 on styled visual report tables, §20 on page templates and composition blocks, §21 on combined visual report benchmarks and OpenNetPDF comparison, §22 on streaming memory budget scenarios and the scheduled regression gate, §23 on full-read materialization and bounded backing, and §24 on large-file head-to-head and lazy allocation gates. |
| [`roadmap-gap-analysis.md`](roadmap-gap-analysis.md) | The roadmap feedback read against this tree: which of its nine items had already shipped, which were the same capability under another name, what was genuinely missing, and the command output behind every claim (build, both test legs, the AOT publish and its measured start-up, the external validators, the mutation readings). |
| [`validation.md`](validation.md) | The twenty validation checks: which readers that share no code with this library read its output (and which corpora and fuzzers its input), how each check was shown to fail before it was trusted, how to run them locally, and the defects they found that are not fixed yet. |
| [`mutation-testing.md`](mutation-testing.md) | What the suite would notice changing: the Stryker configuration, how to read a report, the statuses that count toward the score, and the recorded runs — what each survivor says about the tests, what moved between two readings, and the one assertion that was withdrawn after `1.4.0` and what it cost. |
| [`aot.md`](aot.md) | The Native AOT and trimming claim: what the packages declare, the one overload that is outside it, the smoke app that proves it on win-x64 and linux-x64, and what AOT changes. |
| [`release-checklist.md`](release-checklist.md) | The gates a version has to clear before it reaches nuget.org: version, packages, tests, coverage, changelog, symbols and the dry run. |
| [`adr/`](adr/) | Architecture decision records. ADR-001 records the creation, editing and reading product boundary and the PDFsharp/PdfPig parity target; ADR-002 records the new-code coverage figure `1.1.0` ships with and the `1.2` task that closes it; ADR-003 records why the per-letter read model stays a record graph until 2.0, with the measurement that decided it; ADR-004 records the buffer-model decision - one `byte[]`, no pipelines, and the second read in a merge that is left open for approval; ADR-005 records the in-house image filter decoders and their independent-decoder acceptance; ADR-006 records the consumer-side font metrics adapter boundary; ADR-007 records the additive paginated report layout profile and its narrow scope and policies; ADR-008 records the opt-in seek-based lazy read path that supersedes part of ADR-004, including automatic selection for large seekable sources; ADR-009 records bounded-memory streaming report rendering with deterministic two-pass page numbers; ADR-010 records rich flowable report content (inline runs, lists, columns, blocks, links, footnotes and table of contents) and its quotas and boundaries; ADR-011 records styled visual report tables; ADR-012 records report page templates, sections, closing blocks and composition blocks with streaming parity; ADR-013 records the task-oriented facade; ADR-014 records the package and dependency strategy; ADR-015 records uniform resource-limit metadata; ADR-016 records streaming memory budgets and compact navigation state; ADR-017 records full-read materialization, bounded backing and lazy incremental edits. |
| [`foundation-readiness.md`](foundation-readiness.md) | Every .NET Foundation eligibility criterion mapped to a repository artifact, with the remaining gaps named. |
| [`foundation-application.md`](foundation-application.md) | The eight conditions that decide when the Foundation application is filed, and the answers it will contain. |

## Tools

| Tool | What it does |
| --- | --- |
| [`tools/validate-pdf.py`](tools/validate-pdf.py) | Runs `qpdf --check`, decodes every stream, and prints the geometry, rotation and annotations of every page; `--password` does the same for an encrypted document. |
| [`tools/validate-report-navigation.py`](tools/validate-report-navigation.py) | Reads the streamed navigation report through qpdf/pikepdf, pypdf strict and MuPDF and checks links, destinations, nested outline and XMP. |
| [`tools/validate-report-tables.py`](tools/validate-report-tables.py) | Checks the styled visual-table corpus: embedded image object, MediaBox, text, PDFium/MuPDF solid pixel agreement and sampled golden RGB fills, borders and spans. |
| [`tools/validate-flow-report.py`](tools/validate-flow-report.py) | Reads the rich flow corpus pair through qpdf/pikepdf, pypdf strict, pdfminer.six, MuPDF and PDFium, checks tokens, links, outline and TOC page numbers, renders both pages with MuPDF and PDFium, compares the in-memory and streaming renders, and writes golden PNGs with `--report-dir`. |
| [`tools/make-fixtures.py`](tools/make-fixtures.py) | Regenerates the PDF fixtures the test suite uses; `--parity` regenerates the checked-in parity corpus through [`tools/make_parity_fixtures.py`](tools/make_parity_fixtures.py). |
| [`tools/validate-text.py`](tools/validate-text.py), [`validate-encryption.py`](tools/validate-encryption.py), [`validate-encryption-pdfjs.mjs`](tools/validate-encryption-pdfjs.mjs), [`validate-fonts.py`](tools/validate-fonts.py), [`render-compare.py`](tools/render-compare.py), [`validate-incremental.py`](tools/validate-incremental.py), [`validate-arlington.py`](tools/validate-arlington.py), [`validate-preflight-corpus.py`](tools/validate-preflight-corpus.py), [`corpus-robustness.py`](tools/corpus-robustness.py) | The independent validation checks [`validation.md`](validation.md) describes; their pinned dependencies are in [`tools/validation-requirements.txt`](tools/validation-requirements.txt). |
| [`tools/compare-measurements.py`](tools/compare-measurements.py) | Compares two `SharpCorePDF.Measure` runs (`--json` or captured text) and fails when the output bytes change or the allocation ratio regresses by more than ten percent; the workflow is in [`measurements.md`](measurements.md) → How the numbers were taken. |
| [`tools/test-inventory.py`](tools/test-inventory.py) | Prints the test tree's files, families and duplication candidates (a repeated `[InlineData]`, two identical bodies, a test without an assertion); [`test-inventory.md`](test-inventory.md) records the run and the decision. |
| [`tools/check-memory-budgets.py`](tools/check-memory-budgets.py) | Enforces the streaming and in-memory report allocation/live ceilings, output sizes, determinism and validation status from a `--memory-budgets --json` run; `--budget-factor` proves the gate fails on a lifted budget. |
| [`tools/check-large-file-budgets.py`](tools/check-large-file-budgets.py) | Enforces the 100/500/560 MiB lazy large-file allocation budgets, sentinels, metadata and raised/default OpenNetPDF rows from the competitive `--large-files` JSON; `--self-test` proves the gate catches regressions. |
| [`tools/footprint.py`](tools/footprint.py) | Measures packed `.nupkg` sizes, dependency groups, library bytes and public API snapshot counts from `artifacts/packages` and prints the table used in [`footprint.md`](footprint.md). |
| [`tools/validate-xlsx.py`](tools/validate-xlsx.py) | openpyxl reads the three workbooks written by `examples/SharpCorePDF.XlsxFontAdapter` and checks sheet names, typed values, formats, header styling, tables, bounds and widths (run with `uv run --with openpyxl`). |
| [`tools/check-xlsx-dependencies.py`](tools/check-xlsx-dependencies.py) | Reads the restore graphs and project files: the five shipped packages must name no `ClosedXML` or `SixLabors` (guard), and the XLSX example reports its graph (M1) or proves it clean under `--m2`. |
| [`tools/verify-reproducible.ps1`](tools/verify-reproducible.ps1) | Packs the solution twice with the CI build property and fails when any entry of any package differs, and checks that every package has a symbol package beside it; the `reproducible` CI job runs it and the release checklist's G4 cites it. |

Both tools run through `uv`, as shown in the repository README:

```powershell
uv run --with pikepdf python .\docs\tools\validate-pdf.py <file.pdf>
uv run --with pikepdf python .\docs\tools\make-fixtures.py .\tests\SharpCorePDF.Tests\Assets
```
