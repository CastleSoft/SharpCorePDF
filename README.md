<!--
  The logo and the badges are absolute URLs on purpose: nuget.org refuses to render a relative image
  path, and this README is packed into every package (PackageReadmeFile in src/Directory.Build.props).
  Logo.jpg is the 2048 x 2048 source; Logo-256.png is the icon the packages carry. Both image hosts
  are on nuget.org's trusted list (raw.githubusercontent.com and img.shields.io), and its renderer
  keeps <p align>, the <img> tag and the align/width/src/alt attributes.

  Every badge is an img.shields.io URL for that same reason: a workflow badge served from
  github.com/.../badge.svg is not on nuget.org's trusted list, while shields.io answers the same
  question from a host that is. Read them as:

    nuget.org version  the vpre endpoint for the entry-point id, which read "unknown" until 1.0.0 was
                       pushed on 2026-10-17, and reads 1.14.0 now (published 2027-01-01); 1.15.0 is
                       prepared locally in this tree and is not published yet; the four layer ids
                       resolve at 1.14.0 too
    tests              the ci.yml runs: the build, both test legs and the SonarCloud analysis
    PDF/A              the compliance.yml runs: veraPDF 1.30.4, PDFBox preflight and Ghostscript
                       over the archival documents the archive-pdfa example writes
    quality gate       the SonarCloud project MPCoreDeveloper_SharpCorePDF, which is also where the
                       coverage number is read; it reads "unknown" until the first analysis lands, the way
                       the version badge did before the first push
    licence            LICENSE, MIT
    Sponsor            the funding page, which .github/FUNDING.yml puts on the repository page too
-->
<p align="center">
  <img src="https://raw.githubusercontent.com/MPCoreDeveloper/SharpCorePDF/main/Logo.jpg" alt="SharpCorePDF" width="260" />
</p>
<p align="center">
  <a href="https://www.nuget.org/packages/SharpCorePDF">
    <img src="https://img.shields.io/nuget/vpre/SharpCorePDF?label=nuget.org" alt="nuget.org version" />
  </a>
  <a href="https://github.com/MPCoreDeveloper/SharpCorePDF/actions/workflows/ci.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/MPCoreDeveloper/SharpCorePDF/ci.yml?label=tests&amp;logo=githubactions&amp;logoColor=white" alt="tests" />
  </a>
  <a href="https://github.com/MPCoreDeveloper/SharpCorePDF/actions/workflows/compliance.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/MPCoreDeveloper/SharpCorePDF/compliance.yml?label=pdf%2Fa&amp;logo=githubactions&amp;logoColor=white" alt="PDF/A conformance" />
  </a>
  <a href="https://sonarcloud.io/dashboard?id=MPCoreDeveloper_SharpCorePDF">
    <img src="https://img.shields.io/sonar/quality_gate/MPCoreDeveloper_SharpCorePDF?server=https%3A%2F%2Fsonarcloud.io&amp;logo=sonarcloud&amp;logoColor=white" alt="SonarCloud quality gate" />
  </a>
  <a href="https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/LICENSE">
    <img src="https://img.shields.io/badge/licence-MIT-blue" alt="licence: MIT" />
  </a>
  <a href="https://github.com/sponsors/MPCoreDeveloper">
    <img src="https://img.shields.io/badge/Sponsor-%E2%9D%A4-ff69b4" alt="Sponsor" />
  </a>
</p>

# SharpCorePDF

A dependency-injection first, domain-driven **PDF creation, editing and reading library** for .NET 10
and .NET 11. The merge story comes first: **merge, inspect and edit existing PDF files** — select,
reorder, rotate, duplicate and delete pages, override document information, and record a stationery or
watermark layer over or under a page — plus the bounded authoring a merge often needs: a cover page
written from nothing.

Every PDF byte is read and written by this library. There is no dependency on a third-party PDF
engine, no native binary and no licence to accept: the reader, the writer and the merge engine are
part of the package, and they are covered by tests against real-world documents and validated with
independent implementations (`qpdf` via `pikepdf`, and `pypdf`).

**What it saves you:** the measured allocation and wall time, the half-width working set, and an
illustrative cloud-cost model are on [`docs/cloud-savings.md`](docs/cloud-savings.md).

The product boundary is recorded in [ADR-001](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/adr/0001-pdf-platform-boundary.md).
The capability target is PDFsharp 6.5 for creation and processing and PdfPig 0.1.x for reading and layout
analysis; rendering, conversion, OCR, conformance validation, services and CLIs stay outside the product.
`1.15.0` ships that target for creation, editing and reading — authoring (including rich report flow,
styled visual tables, page templates and composition blocks with bounded-memory streaming), page editing,
over/under layers and stationery, reading with layout analysis, signatures and PDF/A — plus the task
facade, automatic seek-based reading for large files, uniform machine-readable limit metadata, task-focused
quickstarts and bounded memory budgets — with the exceptions [`docs/parity.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/parity.md)
still records; that file names the release of every row and the test and external command behind it.
Current capability is described below, not the target.

## What it does

```csharp
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Infrastructure.Extensions;

var plan = MergePlan.Create()
    .AddFile(@"C:\reports\summary.pdf")                // every page
    .AddFile(@"C:\reports\appendix.pdf", pages: "1-3") // one-based, "1,3-5,8-"
    .AddFile(@"C:\reports\annex.pdf", pages: "3,1");   // in this order

await merger.MergeToFileAsync(plan, @"C:\reports\combined.pdf");
```

* **Page selections** in the notation people write: `5`, `2-7`, `3-`, `-4`, comma separated, in the
  order they are given. Page numbers are always one-based.
* **Everything of every source travels with its pages**: content streams, images, fonts, resources,
  annotations, bookmarks and form widgets. Stream bytes are copied verbatim — nothing is re-compressed.
* **One flat page tree** in the result, with the inheritable page attributes (`Resources`, `MediaBox`,
  `CropBox`, `Rotate`) materialised onto each page, which is what makes partial selections and
  reordering possible.
* **Bookmarks of every source** are merged into one tree whose top level items follow the source order.
* **Document level features** — viewer preferences, page layout and mode, the interactive form, named
  destinations and embedded files — are carried over from the primary source, because they cannot
  sensibly exist twice in one document; page labels are dropped by default and XMP metadata is kept
  unless `MetadataPolicy` says otherwise.
* **Document information** is taken from the primary source, merged from all sources, or suppressed;
  an explicit `MetadataOverride` wins for the fields it can set. `Producer` and `ModificationDate` are
  output options, not override fields, and fixing the date makes the output reproducible byte for byte.
* **Encrypted sources are opened, not refused.** The standard security handler is implemented for
  revisions 2 to 6 — RC4, AES-128 and AES-256, including the hardened hash revision 6 introduced — so a
  source is merged with its user or owner password and every string and stream of it is read in the
  clear. A document that opens with no password at all, which is the shape of a file that is only
  protected against editing, needs to be told nothing.
* **The result can be encrypted, and is written in the clear unless you ask otherwise.** Supplying
  `MergeOutputOptions.Encryption` protects the merged document under passwords you choose — RC4-40,
  RC4-128, AES-128 or AES-256 (the default), with the permission bits the format defines — and the
  strings and streams of the result are sealed as they are written:

  ```csharp
  var plan = MergePlan.Create()
      .AddFile(@"C:\reports\summary.pdf")
      .AddFile(@"C:\reports\appendix.pdf")
      .WithOutput(options => options with
      {
          Encryption = new PdfEncryptionOptions
          {
              Algorithm = PdfEncryptionAlgorithm.AesWith256BitKey,
              UserPassword = "opens-it",
              OwnerPassword = "owns-it",
              Permissions = PdfPermissions.PrintOnly,
          },
      });
  ```

  A merge of encrypted sources under new passwords needs nothing from the old ones, and a source that was
  only protected against editing can be merged and re-protected in one step.
* **Diagnostics instead of surprises**: damaged cross-reference tables are rebuilt by scanning the
  file, unselected pages that something still points at are folded onto a page that exists, and
  anything the merge had to change is reported in `MergeResult.Warnings` as a `PdfWarning` whose
  `Kind` names the condition — the part a caller may match on, while its message is only text.
* **Large documents can opt into seek-based lazy reads, explicitly or automatically.**
  `PdfEngineOptions.UseSeekBasedRead` resolves a seekable source through positioned reads behind a bounded
  page cache instead of materialising it into one `byte[]`, with `SeekCacheBytes`, `MaxSeekReadBytes` and
  `SeekReadTimeout` limits. The additive `UseAutomaticSeekBasedRead` option selects that path by source
  length for large seekable sources (64 MiB by default), with transparent full-read fallback for encrypted
  documents and damaged tables within `MaxSourceBytes`; explicit selection still refuses encrypted
  documents. The default stays the `byte[]` path, and inspection, selected-page text/glyph extraction,
  merge and edit outputs match the full-read path. Full reads of known length allocate one exact array,
  unknown-length streams gather in bounded 1 MiB chunks, limit refusals carry uniform `PdfLimitInfo` metadata with legacy
  `LimitName`/`LimitValue` keys, and incremental edits can stream prior bytes through the lazy cache. Chapter 8 states the
  limits.
* **The fonts a document depends on can be read without opening them.** `IPdfFontInspector.ReadFontsAsync`
  answers which fonts a file uses and whether each program travels with it — one entry per font with its
  kind, where the program lives (`/FontFile`, `/FontFile2`, `/FontFile3`), the encoding the document
  states, whether a `/ToUnicode` map is present, whether the name carries a subset tag, and the pages that
  select it. A standard font that relies on the one the reader already has is reported as carrying no
  program rather than as a defect, and a resource that does not resolve is a `FontUnreadable` warning
  beside the fonts that were read. Chapter 26 has the whole answer.
* **One call can describe the whole file.** `IPdfDiagnoser.DiagnoseAsync` returns a
  `PdfDiagnosticsReport` — the document, its fonts, its signatures, an optional PDF/A pre-flight and the
  merged, de-duplicated warnings — assembled from the same use cases the rest of the library uses, so it
  cannot disagree with them. The report is read-only and never returns stream contents; a document that
  stays closed is reported with `IsReadable`/`RequiresPassword` instead of throwing. The
  `tools/SharpCorePDF.Diagnostics` console prints it as text or JSON.
* **A cover page can be written from nothing and merged in front.** `PdfDocumentBuilder` adds pages of
  a chosen size, draws lines of text with one of the twelve standard fonts or a TrueType program you
  supply, and places PNG, JPEG, BMP and GIF images at fixed positions — a top-left origin, `y`
  downwards, and the text at a baseline. An embedded font is subsetted, carries a `ToUnicode` map and
  needs no system font; an RGBA PNG gets a soft mask, a JPEG is passed through untouched and a BMP or a
  GIF is decoded to its first frame. The document can also carry an XMP packet, a bookmark tree, and
  pages copied out of another file, so a cover and the chapters it binds come from one builder. The
  result is a `PdfByteArraySource`, so it merges without a temp file:

  ```csharp
  var cover = PdfDocumentBuilder.Create()
      .AddPage(PdfPageSize.A4, page => page
          .DrawImage(logoPng, x: 40, y: 30, width: 152, height: 87)
          .DrawText("Veuillez trouver ci-joint le décompte", 150, 400,
              PdfTypeface.Standard(StandardFont.Helvetica), 12))
      .Build("cover.pdf");

  var plan = MergePlan.Create()
      .AddSource(PdfSource.Create(cover))
      .AddFile(@"C:\reports\statement.pdf");
  ```

  The builder itself is authoring for fixed-position content: vector drawing is shapes placed at
  coordinates rather than a scene graph, images are PNG, JPEG, BMP and GIF (with the refusals
  `docs/parity.md` names), and a paragraph wraps and aligns inside a fixed box — `PdfTextLayouter.Layout`
  measures with the face's own data and hands `DrawTextLayout` the lines to draw. `PdfAuthoringOptions.ContentCompression`
  can Flate-compress the authored page content streams (the default stays `None`, byte-identical to earlier
  output), and `PdfStreamingDocumentWriter` writes very large fixed-position reports forward-only with a
  bounded buffer and writes each page once, with links, outlines and XMP metadata resolved at completion. Chapter 15 covers the
  shape surface — paths, fill and stroke, dashes, clipping, transforms, the saved graphics state and the
  opacity and blend mode a page selects with `SetAlpha` — and Chapter 16 covers measuring and wrapping.
  For a report that flows across pages, the optional `PdfReportLayout` layer in
  `SharpCorePDF.Infrastructure.Authoring.Reports` places paragraphs and simple or styled visual tables,
  repeats header and footer rows, applies first/odd/even/default page templates with per-template margins,
  header/footer bands, shared-surface background/watermark painters and `{page}`/`{pages}`/`{section}`/`{title}`
  numbering, adds report-local sections, a flowing closing block and heading/rule/spacer/figure/callout
  composition blocks with keep and break constraints, and supports rich flowable content: inline styled runs
  and images, nested lists, multi-column sections, callouts, block quotes, summary panels, footnotes, links,
  anchors, heading bookmarks and a two-pass table of contents. Styled tables add fills, per-edge borders,
  rounded corners, padding, images, spans and auto/fixed/weighted sizing. It emits pages through the same
  builder or, with `RenderAsync`/`RenderToWriterAsync`, through the bounded-memory streaming writer with
  deterministic two-pass page numbers and byte-identical output where both backends apply; it is a
  deliberately narrow report profile, not an HTML/CSS layout engine, and Chapter 28 documents the
  templates, rich flow, visual tables, policies for widows/orphans and unbreakable rows, and streaming
  quotas while existing 1.13.0 reports stay byte-identical when the new options are unused, apart from the
  default `/Producer` version string that follows the release version. Its honest limits are measured,
  not implied: rich flow allocates about 100 KB per page and styled visual tables about 450 KB per page
  of transient working allocation in the streaming benchmark (`docs/measurements.md` §18–§21), the
  in-memory builder retains the whole report until output is written, and total-dependent features
  (`{pages}`, custom bands or template painters, tables of contents and internal anchor links) require
  two-pass streaming — `SinglePass` refuses them before touching the destination. Streaming output is
  byte-identical to the builder where both backends apply, with link annotations, bookmarks and resolved
  destinations emitted at completion; custom cell painters run only during emission, tables cannot nest,
  and a paragraph or table crossing onto a differently sized template keeps its initial wrap width. The
  `author-page` and `draw-shapes`
  scenarios in `examples/` show the fixed-position builder: one writes a cover and merges it in front of a
  document, the other draws a clipped, dashed, rotated page from nothing.
* **An existing document can be edited into a new one.** `IPdfDocumentEditor` applies an immutable
  `PdfEditPlan` to a source: rotate a page, delete it, move it, duplicate it, and override document
  information. Page numbers are one-based and refer to the document state produced by the preceding
  operations, so a plan reads from top to bottom. The pages that survive are copied verbatim into a
  fresh document; the source is never modified and no temporary file is created beside it.

  ```csharp
  using SharpCorePDF.Domain.Aggregates;
  using SharpCorePDF.Domain.ValueObjects;
  using SharpCorePDF.Infrastructure.Sources;

  var edit = PdfEditPlan.Create()
      .RotatePage(1, PageRotation.Clockwise90)   // add a quarter turn
      .DeletePage(4)
      .MovePage(3, 1)
      .DuplicatePage(2, 4)                        // append the copy
      .SetMetadata(new PdfMetadata { Title = "Revised statement" });

  await using var output = File.Create(@"C:\reports\statement-edited.pdf");
  var result = await editor.ApplyAsync(
      new PdfFileSource(@"C:\reports\statement.pdf"), edit, output);
  ```

  Bookmarks and named destinations are redirected to the first surviving page they named, or to the
  first page of the result when the named page was removed; page labels are dropped when the page order
  changes, and XMP is dropped when the information dictionary is overridden. Both decisions are reported
  in `PdfEditResult.Warnings`. Chapter 14 of the manual covers the operations, the ordering rules and the
  boundary of the feature.
* **A page can be composed from another document's page.** `PdfEditPlan.Overlay` and `.Underlay` record
  one page of another PDF over or under a page, and `PdfStationery` maps a background template to a
  `PageRange`, with a default for the pages no assignment covers:

  ```csharp
  var stationery = PdfStationery.Create()
      .Assign(new PdfFileSource(@"C:\stationery\letterhead.pdf"), PageRange.Single(1))
      .AssignDefault(new PdfFileSource(@"C:\stationery\footer.pdf"));

  var plan = PdfEditPlan.Create().ApplyStationery(stationery);
  ```

  The layer is a form XObject that keeps the resources of the document it came from, so a name it uses
  for a font or an image cannot collide with the page's own; the page's content streams are copied
  unchanged, so vector graphics and selectable text survive and nothing is rasterized. Assignments are
  tried last first, `AssignNone` opts a range out, and a one-page template repeats while a multi-page one
  maps page for page. Chapter 14 of the manual covers the placement, opacity, blend and PDF/A rules.

## Getting it into a project

The dependency injection package wires everything behind its ports:

```csharp
using SharpCorePDF.DependencyInjection;
using SharpCorePDF.Domain.Ports;

services.AddSharpCorePDF();                                      // default engine options
services.AddSharpCorePDF(PdfEngineOptions.Default with { ... });  // explicit options
services.AddSharpCorePDF(configuration);                         // from the "SharpCorePDF" section
services.AddSharpCorePDF(configuration, "My:Pdf:Section");       // from a section of your choosing

var merger = provider.GetRequiredService<IPdfMerger>();
var inspector = provider.GetRequiredService<IPdfInspector>();
var reader = provider.GetRequiredService<IPdfContentReader>();
```

Every package targets `net10.0` and `net11.0` and carries both legs: NuGet hands a `net10.0` app the
`lib/net10.0` assembly and a `net11.0` app the `lib/net11.0` one, with exactly the same API on both.
Nothing else is supported yet — there is no `netstandard2.0` or `net8.0` leg, so a project that targets
.NET 8 or .NET 9 cannot install these packages.

`IPdfInspector.InspectAsync` describes a document — version, page count and sizes, rotation, metadata,
bookmarks, embedded files, form presence, warnings — and opens an encrypted one with the password it is
given instead of throwing. A document whose encryption stays closed is reported with
`PdfDocumentInfo.IsReadable` cleared and `PdfDocumentInfo.RequiresPassword` set when a password is what
stands in the way, so a caller can ask for one instead of being told the document is simply unusable.

`IPdfContentReader` reads what the document already contains, without changing it. `ReadImagesAsync`
returns every distinct image a page range paints, naming every page that draws it and the position of its
first draw; `ReadAnnotationsAsync` returns comments, highlights, stamps and links with their geometry, text
and resolved target; `ReadFormFieldsAsync` returns the interactive form with fully-qualified field names;
`ReadOutlineAsync` returns the bookmark tree; `ReadEmbeddedFilesAsync` returns the attachments with a
distinct identifier each; `ReadMetadataAsync` returns the XMP packet byte-exact beside the values parsed
from it; `ReadTextAsync` returns the text the pages draw as blocks of words of glyphs, ordered the way a
reader takes them, with the coordinates and the font each glyph was drawn in; and `ReadPageDetailsAsync`
yields one page at a time, so a 200-page index never holds a report for the whole document. Every read is a
`PdfReadResult<T>` — the records plus the warnings that name what could not be read, instead of an
exception. Bytes travel inside a record only within
`PdfEngineOptions.MaxInlineContentBytes` (256 KiB by default); above that the record says so, `ByteLength`
stays truthful, and `CopyImageDataAsync` / `CopyImageMaskDataAsync` / `CopyEmbeddedFileDataAsync` write the
payload to a stream you supply, with `ReadImageDataAsync`, `SaveImageDataAsync`, `ReadEmbeddedFileDataAsync`
and `SaveEmbeddedFileAsync` as the byte helpers beside them.

The package to install is `SharpCorePDF`. It is the product name and the only name to remember: it
carries no code of its own and depends on the four layers below, so one `dotnet add package` pulls in the
whole library:

```powershell
dotnet add package SharpCorePDF
```

If you would rather take one layer on its own — `SharpCorePDF.Domain` has no dependency at all — the four
are published separately under the same version, so they install the same way and stay in step with the
entry point. Before 1.0.0 the only ids on the feed were the layers, at `1.0.0-preview.1`; that is why an
older instruction may tell you to add `SharpCorePDF.DependencyInjection` by name, and why `--prerelease`
was needed then. `dotnet add package SharpCorePDF` replaces both.


The XML documentation ships inside the packages, so every public type and member is described in
IntelliSense without leaving the editor.

To work against this source tree instead of the feed, reference the project
(`dotnet add reference .\src\SharpCorePDF.DependencyInjection\SharpCorePDF.DependencyInjection.csproj`),
or pack all five into a local feed and install them from there:

```powershell
dotnet pack .\SharpCorePDF.slnx -c Release -o $env:TEMP\SharpCorePDF-feed
dotnet nuget add source $env:TEMP\SharpCorePDF-feed --name SharpCorePDF
dotnet add package SharpCorePDF --version 1.15.0
```

Every package carries the logo as its package icon and embeds this README, so the page a feed shows for
it is the introduction you are reading. nuget.org renders images only from a list of trusted hosts and
cannot resolve relative paths, which is why the logo and the links in this file are absolute URLs.

## Quickstarts

The task-focused quickstarts live in
[docs/quickstarts.md](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/quickstarts.md):
merge PDFs with a logo cover page (up to 100 files per session by default), read a large PDF with low
memory, generate a large report (in-memory versus bounded-memory streaming), and choose the right
package and API. Each is backed by a runnable example (`facade-merge`, `large-pdf`,
`streaming-report`). Resource limits and their machine-readable metadata are in
[docs/limits.md](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/limits.md), and the
measured package/dependency/API footprint is in
[docs/footprint.md](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/footprint.md).

```csharp
using SharpCorePDF.Facade;

var options = PdfFacadeOptions.Default.WithFixedIdentity(
    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
    "00112233445566778899AABBCCDDEEFF");

var result = await PdfTasks.MergeFilesAsync(
    ["summary.pdf", "appendix.pdf"],
    "combined.pdf",
    new PdfCoverPage { Title = "Monthly report", LogoPath = "logo.png", Author = "Contoso" },
    options,
    cancellationToken);
```

## Examples

[`examples/SharpCorePDF.Examples`](https://github.com/MPCoreDeveloper/SharpCorePDF/tree/main/examples/SharpCorePDF.Examples)
is a console app with twenty-five runnable examples. Every snippet on this page is code that compiles and
executes there:

```powershell
dotnet run --project .\examples\SharpCorePDF.Examples -c Release          # all of them
dotnet run --project .\examples\SharpCorePDF.Examples -- select-pages    # one of them
dotnet run --project .\examples\SharpCorePDF.Examples -- errors options  # several, in this order
```

| Example | Shows |
| --- | --- |
| `facade-merge` | The task facade: three files merged behind a generated logo cover in one call, then inspected and read back, with a limit refusal shown. |
| `large-pdf` | Reading with the seek-based low-memory path enabled and explicit `MaxSourceBytes`, `MaxSeekReadBytes` and `SeekReadTimeout` budgets. |
| `streaming-report` | A multi-page statement (120 page groups) streamed to a file with `PdfTasks.RenderReportToFileAsync`, Flate compression, explicit report quotas and a two-pass `{page} of {pages}` footer. |
| `merge-files` | Three documents from disk into one file, and what each source contributed. |
| `select-pages` | `3,1`, `2-`, `-2` and `2,2,1`: a selection is an order rather than a set, and it can be built in code too. |
| `merge-streams` | A source that is an upload stream, and one that is already a `byte[]`. |
| `author-page` | A cover page written from nothing — logo, standard font, embedded font and accents — merged in front of a document and read back. |
| `creator-parity` | A whole document written from nothing: two page sizes, a JPEG, bookmarks, metadata and a page imported from another file. |
| `draw-shapes` | The shape surface of an authored page: paths, fills, clipping and a transformed group. |
| `edit-pages` | An existing document edited in one pass: insert, rotate, delete and crop. |
| `watermark` | A watermark written from nothing and placed over every page at 18% opacity in `Multiply`. |
| `stationery` | A letterhead behind the first page and a footer behind the rest through the stationery plan. |
| `annotate` | A highlight, note, free text, stamp and links added, updated and read back without touching content. |
| `fill-form` | A form written from nothing, filled by name and flattened so the values become page content. |
| `no-container` | The same merge without a container, and the proof that both routes write the same bytes. |
| `inspect-first` | Describing a folder of documents before merging: a file that is unusable, or encrypted and waiting for its password, is reported, not thrown. |
| `read-content` | Every image, text block, annotation, form field, bookmark, attachment and metadata packet a document carries. |
| `extract-layout` | Letters, blocks and reading order of a page, exported as ALTO, PAGE XML, hOCR and SVG. |
| `inspect-objects` | The object graph of a document and the operators of a content stream. |
| `options` | Metadata policy and override, outline and page-label policy, the target version, reproducible output. |
| `archive-pdfa` | One authored page written for PDF/A-1b, -2b and -3b, and the refusal of a standard-font page. |
| `sign-and-archive` | A PDF/A-3b page signed with a per-run certificate and validated with integrity and trust reported apart. |
| `protect-result` | A result that needs a password: AES-256, a user and an owner password, the permission bits, and a merge of an encrypted source into a document sealed again under new passwords. |
| `warnings` | What inspection reports about a document, versus what a merge reports about its own work. |
| `errors` | Every refusal a caller can meet, with the exception type and the message the library produces. |

The examples generate the documents they merge, so nothing else is needed to run them, and they leave the
results in a folder under the temporary directory for you to open.
[`examples/README.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/examples/README.md)
walks through each one.

## Documentation

The [manual](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/README.md) is the long-form
guide to the API: thirty chapters, from the first merge to encryption, inspection, dependency
injection, the architecture, authoring a page with content-stream compression and the forward-only streaming
writer, a cookbook of complete recipes, editing an existing document (including over/under layers and the
stationery plan), extraction, layout analysis, the object graph, digital signatures, archival output, the
fonts a document uses, the seek-based lazy read path, paginated report layout with rich flow, styled tables
and page templates, and how the manual itself is built. Read it as
[a PDF](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/SharpCorePDF-Manual-1.15.0.pdf)
(the 1.15.0 edition) or chapter by chapter as Markdown, starting with
[Installation and First Merge](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/manual/src/03-installation.md).
The [documentation index](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/README.md)
links every chapter and the supporting measurement, release and governance documents. The
[cloud-cost page](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/cloud-savings.md)
turns the measured allocation and CPU time into a bill, with the tariff left as a value to replace. The
[competitive scoreboard](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/competitive-scoreboard.md)
records the pinned head-to-head harness against PdfPig, PDFsharp and OpenNetPDF, and the
[SharpCorePDF 1.14.0 vs OpenNetPDF 0.1.0 comparison report](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md)
records how SharpCorePDF 1.14.0 and OpenNetPDF 0.1.0 compare on shared workloads, where each is stronger,
and the same-machine evidence, caveats and reproducible sources in one place. The scoreboard's large-file
section and `docs/measurements.md` §24 add the renewed 2027-01-01 OpenNetPDF 0.1.0 head-to-head on the
1.15.0 development tree, on deterministic 100/500/560 MiB fixtures, including automatic seek and raised
and default limits.

This README remains the short tour: what the library does, how to install it, and how the repository is
built, tested and published. The manual is where the behaviour of each option, the warning kinds and the
recipes live.

## How it is put together

Five packages: one to install, and four that do the work, one per layer. Each name links to its page on
nuget.org.

| Package | Contents |
| --- | --- |
| [`SharpCorePDF`](https://www.nuget.org/packages/SharpCorePDF) | The one to install. Carries no assembly of its own: its only content is a dependency on the four below, so `dotnet add package SharpCorePDF` is the whole install. |
| [`SharpCorePDF.Domain`](https://www.nuget.org/packages/SharpCorePDF.Domain) | The `MergePlan` aggregate, the `PdfSource` entity, value objects (`PageSelection`, `PageRange`, `PdfMetadata`, `PdfVersion`, `PdfPageSize`, `PageRotation`, `PdfColor`, `StandardFont`, the policies), the read models (document and page info, `PdfReadResult<T>`, image, mask, annotation, destination, form field, widget, bookmark, embedded file, text block, word, glyph, page detail and XMP) and the ports (`IPdfMerger`, `IPdfInspector`, `IPdfContentReader`, `IPdfDiagnoser`, `IPdfContentSource`). No I/O, no third-party code. |
| [`SharpCorePDF.Application`](https://www.nuget.org/packages/SharpCorePDF.Application) | The use cases: `PdfMergerService` (validate, open, inspect, resolve selections, hand over to the engine, release every stream), `PdfInspectorService`, `PdfContentReaderService` and `PdfDiagnoserService` (resolve the source, open it once, call the engine's page-content port), plus the extension methods callers use (`PdfMergerExtensions`, `PdfContentReaderExtensions`). |
| [`SharpCorePDF.Infrastructure`](https://www.nuget.org/packages/SharpCorePDF.Infrastructure) | The engine: the object model, the lexer, the object parser, the filter decoders, cross-reference tables, cross-reference streams, object streams, the page tree walk, the object copier, `PdfMergeEngine`, `PdfDocumentReader`, `PdfPageContentReader` (one partial file per capability, with `PdfTextCollector` for the glyphs), the content scanner, the writer, the content sources, and the authoring path (`PdfDocumentBuilder`, `PdfPageCanvas`, `PdfTypeface`, with the TrueType subset writer and the PNG reader). |
| [`SharpCorePDF.DependencyInjection`](https://www.nuget.org/packages/SharpCorePDF.DependencyInjection) | `AddSharpCorePDF()` registration. |

The domain and the application layer know nothing about PDF syntax; the engine implements their ports.
That is what keeps the merge rules testable without a single PDF file, and what would let a different
engine be swapped in.

### Why the engine looks the way it does

* A source is read into memory once and its objects are resolved on demand, so a damaged object that no
  page needs never stops a merge.
* Objects are copied in two phases: first every reachable object is *reserved* a target number, then
  the bodies are written. That is what makes the cyclic graphs real files contain — a form field that
  points at its widget which points back at the field — terminate.
* Only objects reachable from the kept pages and features are copied, so the result does not inherit
  the dead weight of its sources.
* Object streams and cross-reference streams are decoded (their contents have to be understood); every
  other stream is copied byte for byte. The result uses a classic cross-reference table, which every
  reader in existence supports.

### Native AOT and trimming

The packages declare `IsTrimmable` and `IsAotCompatible`, and the build is clean under the trim, AOT and
single-file analyzers: the reader, the writer and the merge engine use no reflection, no dynamic code and
no serialization of their own types. `examples/SharpCorePDF.AotSmoke` proves it — it authors a page, merges
two documents through the container (including configuration-bound registration) and reads the text back,
and it is published with `PublishAot` for win-x64 and in `ci.yml` for linux-x64; its `expect-aot` switch
fails the run when the published binary still supports dynamic code.
[`docs/aot.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/aot.md) records the evidence
and what AOT does and does not change.

## Known limits (deliberate, for version 1)

* **Encryption covers the standard security handler, revisions 2 to 6.** A document that uses a public
  key handler, or a crypt filter that is not `RC4`, `AESV2`, `AESV3` or `None`, stays closed: inspection
  reports it with `PdfDocumentInfo.IsReadable` cleared and `PdfDocumentInfo.RequiresPassword` still
  `false`, because no password would help, and a merge refuses it with `PdfEncryptionException`.
* **The merged document is written in the clear unless `MergeOutputOptions.Encryption` asks for more.**
  Encryption is opt in, and a result has its own passwords and permissions: what a source declared is
  never carried into it.
* **Passwords are taken exactly as they are given**, without SASLprep normalization, so a password whose
  normalized form differs from the form its producer used must be supplied as the producer wrote it.
  Revisions 2 to 4 predate any agreement on how the characters of one become bytes — Adobe, qpdf and
  pypdf all hash the Latin-1 bytes of the text, which is what the engine reads and writes, and text with
  no Latin-1 form is hashed as UTF-8 — while revisions 5 and 6 are UTF-8 by definition and use at most
  127 bytes.
* **An encrypted result is reproducible byte for byte only when it is written with RC4.** AES seals every
  value with a fresh initialization vector and AES-256 draws a random file key, so two runs of the same
  merge differ; RC4 keeps no such state, so fixing `ModificationDate` fixes the output.
* **Named destinations are merged from the primary source only.** A bookmark of another source that
  used a named destination keeps its title and loses its destination, and the merge says so in its
  warnings.
* **The result is written as PDF 1.4 – 2.0 with a classic cross-reference table** and no object
  streams; `MergeOutputOptions.TargetVersion` (default PDF 1.7) decides the header.
* A reference to a page that was **not selected** is folded onto the first page that source
  contributed, so a link stays valid instead of dangling.
* A bookmark that is stored inline in the page tree (not as an indirect object) cannot be referenced
  and is skipped, with a warning.

## Building and testing

```powershell
# Everything at once, through the solution: the five packages, the tests,
# the examples and the measurement harness.
dotnet build .\SharpCorePDF.slnx -c Release
dotnet test  .\SharpCorePDF.slnx                      # 2,072 tests on each of net10.0 and net11.0
dotnet run --project .\examples\SharpCorePDF.Examples -c Release

# Or one project at a time:
dotnet build .\src\SharpCorePDF.DependencyInjection\SharpCorePDF.DependencyInjection.csproj

# The test project must build an app host, which the RID-less net10.0 leg of some SDK builds skips:
dotnet test .\tests\SharpCorePDF.Tests\SharpCorePDF.Tests.csproj -p:TargetFramework=net11.0
dotnet test .\tests\SharpCorePDF.Tests\SharpCorePDF.Tests.csproj -p:TargetFramework=net10.0 -r win-x64
```

The gate is one command: `./build.ps1` builds with zero warnings, runs both test legs and the examples, and
`./build.ps1 -Target Mutate -Scope '<glob>'` runs a changed-only Stryker reading. It runs the same commands
`ci.yml` runs, so a local run and a workflow cannot drift (see [`docs/workflows.md`](docs/workflows.md)).

The tests cover the domain invariants, the serialisation details, the reader against a real-world
document, a document that uses object streams and cross-reference streams, a document with bookmarks,
page labels, annotations and a rotated page, one encrypted document per revision of the standard
security handler — including one whose password is not ASCII — the merge path through the container,
and the encryption of a merged result, which every algorithm is checked against by reading the document
back with the password it was written with.

### Measuring what a merge costs

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --single large

# GC mode is part of the measurement, and server mode is the deployment envelope:
$env:DOTNET_gcServer = "1"; dotnet run -c Release --project .\tools\SharpCorePDF.Measure

# Before and after a change, on one machine:
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --json artifacts\before.json
# ... make the change ...
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --json artifacts\after.json
python .\docs\tools\compare-measurements.py artifacts\before.json artifacts\after.json
```

The harness reports the bytes a merge allocates, its wall time, the same allocations as a multiple of
the input, throughput, the heap still held after a full collection, and the bytes the merge wrote — that
last column is a fingerprint, because two runs that write the same bytes ran the same merge.
`--single <all|large|one|half>` samples the managed heap during one isolated merge, which is what "peak"
means. The recorded numbers, and what they say about the performance and memory budgets, are in
[`docs/measurements.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/measurements.md).
`--json` writes the same table, and `compare-measurements.py` fails the comparison when the output bytes
change or allocations grow by more than ten percent; the workflow is in the same record.

### Validating the output with an independent implementation

```powershell
uv run --with pikepdf python .\docs\tools\validate-pdf.py <file.pdf>
uv run --with pikepdf python .\docs\tools\validate-pdf.py --password <password> <encrypted.pdf>
uv run --with pikepdf python .\docs\tools\make-fixtures.py .\tests\SharpCorePDF.Tests\Assets
```

`validate-pdf.py` runs `qpdf --check`, decodes every stream in the file, and prints the geometry,
rotation and annotations of every page; with `--password` it does the same for an encrypted document and
prints what qpdf makes of its encryption dictionary. It is the check that caught the one bug this library
has had so far: a hexadecimal string written with name escapes, which `qpdf` rejected as damage. The
encrypted documents the merge engine writes were checked the same way with qpdf, pikepdf and pypdf.

It is one of twenty such checks, and all of them now run in `validation.yml` and `robustness.yml` against
the example output and a validation corpus whose manifest says what each document has to say.
[`docs/validation.md`](docs/validation.md) lists them, how each was shown to fail before it was trusted, how
to run them locally, and the defects they have found that are not fixed yet.

### Asking whether the tests would notice

```powershell
dotnet tool restore                     # Stryker is a local tool: .config\dotnet-tools.json states the version

# One layer of the four under src/ -- the SharpCorePDF project itself is a meta package with no code:
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx --mutate "src/SharpCorePDF.Domain/**/*.cs" --output artifacts/mutation/Domain

# One file, when one change is the question:
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx --mutate "**/ImagePixels.cs"

# The reading, out of the report it leaves behind:
python .\docs\tools\mutation-summary.py .\artifacts\mutation\Domain\reports\mutation-report.json --detail
```

Coverage says a line ran; mutation testing says whether the suite would have noticed that line changing.
Stryker changes one thing at a time — an operator, a boundary, a returned constant, a removed statement —
rebuilds, and reports what no test caught; `mutation-report.html` opens each mutated line with the mutation
in place. The first scoped run, the two tests it produced, what the six survivors left say about the tests, and
the two readings of the extension conveniences — the one that found the gaps and the one that closed them — are
recorded in
[`docs/mutation-testing.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/mutation-testing.md),
which also records the one local wrinkle: on a machine with Visual Studio installed, Stryker can pick Visual
Studio's MSBuild and compile mutants with no framework references.

## Continuous integration

[`ci.yml`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/.github/workflows/ci.yml) runs on
every push to `main` and on every pull request: it builds the solution, runs both test legs under the
coverage collector, scans with SonarCloud, and fails the run when the quality gate fails. It is
deliberately not the publishing workflow, so a pull request is checked without anything reaching a feed.

| What | Workflow | When |
| --- | --- | --- |
| Build, both test legs, coverage, static analysis, the gate | `ci.yml` | a push to `main`, a pull request, a manual dispatch |
| The gate read for the tagged commit, the pack, the package check, the push to nuget.org | `publish.yml` | a `v*` tag, a manual dispatch with `publish: true` |
| The 1.14.0 publication guard: merge the reviewed release PR after 2027-01-01 00:00 CET, wait for CI and Sonar, tag `v1.14.0`, dispatch `publish.yml`, verify the five NuGet indexes | `scheduled-release.yml` | cron on 2026-12-31 23:00 UTC, or a manual dispatch |
| A second static-analysis engine over the parser and decoders | `codeql.yml` | a push to `main`, a pull request, Mondays, a manual dispatch |
| Mutation testing: what the suite would notice changing, reported and not gated | `mutation.yml` | Mondays, a manual dispatch |
| PDF/A conformance: veraPDF 1.30.4 plus PDFBox preflight and Ghostscript over the archival documents the example writes, versions pinned | `compliance.yml` | a push to `main`, a pull request, Mondays, a manual dispatch |
| Independent readers: qpdf, three text extractors, four readers over the encryption matrix, fontTools and OTS, PDFium against MuPDF, pyHanko, the incremental-update invariants and the hostile documents ([`docs/validation.md`](docs/validation.md)) | `validation.yml` | a push to `main`, a pull request, a manual dispatch |
| Robustness: libFuzzer over the parser and every decoder, the veraPDF and pdf.js corpora, and the PDF/A writer judged by veraPDF over the veraPDF corpus | `robustness.yml` | Tuesdays, a manual dispatch |

The analysis runs in the runner rather than on SonarCloud's side, which is what lets it carry coverage:
the scanner session opens before the build, the measured test leg runs inside it, and it closes after it,
so the report describes the assemblies that run produced. Coverage comes from `dotnet-coverage collect`,
because `global.json` pins Microsoft.Testing.Platform as the test runner and the VSTest-only switches
(`--collect "XPlat Code Coverage"`) are rejected there. The collector's binary report is converted once, to
the Visual Studio XML the scanner reads; the same file is kept as a build artifact, so the number can be
read without opening SonarCloud.

What the scan reports on is `src/` and `tests/`, with the Spec Kit tooling (`.specify`, `.clinerules`),
the Python tooling under `docs/`, the examples and the measurement harness excluded, because the
gate is about what the packages ship rather than about everything in the tree. The coverage condition
counts the four layered assemblies and the entry point only: test code contributes no lines to it, so the
number describes the shipped surface. It was 92% when this paragraph was written; the suite that measures
it sits at 99%, and a suite covering itself is not coverage of anything.

The gate fails the run:

| Gate | Where its rules live | What a red run means |
| --- | --- | --- |
| SonarCloud quality gate | the project on sonarcloud.io: the conditions are entered there — the coverage floor this repository wants on new code is 90%, above Sonar's 80% default — plus the exclusions in `sonar.exclusions` | the analysis was uploaded and the gate failed |

`sonar.qualitygate.wait`, passed to the scanner's `begin` step, is what turns it from a badge into a gate:
the scan waits for the analysis to be processed and fails when the gate fails, so a green badge is a run
that passed rather than a run that is not finished yet. It goes on `begin` because the `end` phase rejects
every property but the token. The 90% is a setting on that gate, not a property of this tree:
until it is entered there, the step enforces Sonar's 80% and is telling the truth about the wrong number.

`publish.yml` does not take that verdict on trust, and a green badge is not enough to publish with. Before it
builds or packs anything, a `sonar-gate` job asks SonarCloud three questions about the commit the tag names:
whether Automatic Analysis is off, whether the newest analysis of `main` is of that commit, and whether the
gate is green with a `new_coverage` condition among the ones it judged. The middle question is the one this
repository learned the hard way — an Automatic Analysis run replaced a CI analysis that carried coverage, and
the gate went red again on a finding that had already been fixed, because the snapshot it judged was a tree
without its tests.

Two things switch the analysis on, and both live outside this repository:

1. **A project on SonarCloud** under the key `MPCoreDeveloper_SharpCorePDF` in the organisation
   `mpcoredeveloper`, with **Automatic Analysis switched off** (Administration → Analysis Method). A
   repository cannot be analysed both ways at once: with it on, the scanner's `end` step fails with "You
   are running CI analysis while Automatic Analysis is enabled", and Automatic Analysis cannot import a
   coverage report anyway — it never sees the test run.
2. **The repository secret `SONAR_TOKEN`** (settings → Secrets and variables → Actions), a token from
   that SonarCloud account.

Until the secret exists, the scanning steps are skipped and the workflow still builds, tests and measures
coverage, because the presence of the token is decided in a small first job — a job-level `if` cannot read
a secret itself. That is what keeps a fork, or this repository before the project was created, from showing
a red run that says nothing about the code.

### The same rules, locally

`src/Directory.Build.props` references `SonarAnalyzer.CSharp`, so `dotnet build` runs the rules the
SonarCloud profile runs and reports a finding at the line that causes it instead of after a push. The
build is clean on both legs with the analyzer enabled. Three findings this repository answers with a
decision rather than a change — `S101` for the product's capitalised name, `S1694` for the closed
`PdfObject` hierarchy, `S4790` for the MD5 that the PDF encryption algorithms specify — are silenced per
file in `src/.editorconfig`, each with the reason, and the affected lines carry `// NOSONAR` so the server
reaches the same conclusion. Everything else the analyzer reports is meant to be fixed.

## Publishing

Packages go to nuget.org from
[`.github/workflows/publish.yml`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/.github/workflows/publish.yml),
and no API key is stored anywhere. The workflow asks GitHub for an OIDC token, exchanges it with
nuget.org for a temporary API key that lives for one hour, and pushes. nuget.org performs that
exchange only when the token matches a **trusted publishing policy** for this repository, so the
workflow can publish nothing until that policy exists.

A tag publishes nothing before SonarCloud says the quality gate is green for the commit it names either:
`publish.yml` reads that verdict in a `sonar-gate` job that runs before the build, before the pack and before
the OIDC exchange. See [Continuous integration](#continuous-integration) above and G9 in
[`docs/release-checklist.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/release-checklist.md).

The policy lives at nuget.org → your username → **Trusted Publishing**, and its fields are the ones
the workflow's header comment records:

| Field | Value |
| --- | --- |
| Repository Owner | `MPCoreDeveloper` |
| Repository | `SharpCorePDF` |
| Workflow File | `publish.yml` — the file name only, not the `.github/workflows/` path |
| Environment | empty, because the job declares no environment |

The Create form then asks which scopes the policy grants — pushing new packages, pushing new versions
of existing packages and unlisting are offered separately — and which packages those scopes apply to.
That box is the one the portal labels *Glob Patterns and Packages (Separate by a new line)*, and it
takes one glob or exact package ID per line:

```
SharpCorePDF
SharpCorePDF.*
```

An empty box is refused with *At least one valid glob pattern or package must be specified*. A line may
hold only `*`, letters, digits, `_`, `.` and `-`, which is why both lines are accepted — and both are
needed. `SharpCorePDF.*` matches the four layers, which all have a dot after the product name, and does
not match `SharpCorePDF` itself, which has not. A policy holding only the glob publishes four packages and
refuses the entry point with 403 Forbidden; five lines holding the five IDs cover the same ground. The
temporary API key is scoped to the subjects written there, so a package that no subject matches cannot be
pushed.

The policy is owned by a nuget.org user or organization and applies to every package that owner owns;
its scopes decide whether it may publish new packages, new versions of existing ones, or both. The
`user:` input the workflow passes to `NuGet/login` is that account's username, kept as the repository
secret `NUGET_USERNAME` (settings → Secrets and variables → Actions).

Publishing then happens one of two ways:

* **Actions → publish → Run workflow.** With `publish` left false it stops after packing: both test
  legs run, every package is checked, and the packages are pushed into a throwaway local feed as a
  handshake. Set `publish` to true to carry on to nuget.org.
* **Push a `v*` tag** —
  `git tag v1.0.0 && git push origin v1.0.0`. The tag is a `v` followed by the exact `<Version>` in
  [`src/Directory.Build.props`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/src/Directory.Build.props),
  because a tagged run refuses to publish a version the tag does not name: `v1.0.0-preview.1` against a
  `<Version>` of `1.0.0` fails the check instead of publishing. `v1.0.0-preview.1` put the four layers on
  the feed on 2026-10-15; `v1.0.0` added the entry point on 2026-10-17, in the same push as the layers'
  first stable version.

Nothing reaches a feed until the packages pass that check: every `.nupkg` must carry both `lib/net10.0`
and `lib/net11.0`, which is the promise made in `src/Directory.Build.props`.

A version on nuget.org is immutable, so bump `<Version>` before publishing; `--skip-duplicate` makes a
re-run of an already-published version a no-op instead of an error. Publishing from a workstation still
means a long-lived API key, because the temporary ones exist only inside a CI run. GitHub Packages is a
separate mechanism that does not use any of this: it wants a token with `packages: write`, either
`GITHUB_TOKEN` inside a workflow or a personal access token from a workstation.

What has to be true *before* any of that is spent on a version number — the package id, the settled
surface, the single target framework, the changelog, the symbols, and the dry run — is written down as a
gate list in
[`docs/release-checklist.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/release-checklist.md).
The [.NET Foundation's eligibility criteria](https://github.com/dotnet-foundation/projects#eligibility-criteria),
adopted here as the project's public bar rather than as an application tactic, are mapped criterion by
criterion in
[`docs/foundation-readiness.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/foundation-readiness.md).
The eight conditions that decide *when* an application is filed, and the answers it will contain, are in
[`docs/foundation-application.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/docs/foundation-application.md).

## Contributing

Read
[`CONTRIBUTING.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/CONTRIBUTING.md) before the
first pull request: it names the two SDKs the build needs, the per-framework test invocations, the bar a
change has to clear, and what a merge buys you in rights. Participation falls under the
[Code of Conduct](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/CODE_OF_CONDUCT.md), and a
suspected vulnerability goes through
[`SECURITY.md`](https://github.com/MPCoreDeveloper/SharpCorePDF/blob/main/SECURITY.md) rather than through
the issue tracker — a public issue describing a crash in a PDF parser is a working exploit by the time it
is indexed. Everyone who has improved the project, with code, reports or ideas, is acknowledged in [`CONTRIBUTORS.md`](CONTRIBUTORS.md).

## Feedback

Bugs, questions and feature requests go to the
[issue tracker](https://github.com/MPCoreDeveloper/SharpCorePDF/issues). The most valuable report of
all is a merge that produced a file something else cannot open: attach the sources if you can, and the
warning list the merge returned, and it becomes a test.


