<!--
  The logo is an absolute URL on purpose, exactly as in the repository README: nuget.org refuses to
  render relative image paths, and the same file is packed into every package.
-->
<p align="center">
  <img src="https://raw.githubusercontent.com/MPCoreDeveloper/SharpCorePDF/main/Logo.jpg" alt="SharpCorePDF" width="220" />
</p>

# SharpCorePDF examples

Twenty-five runnable examples that show how the library is used, and the console app that runs them. Everything
here is code that compiles and executes against the package, so nothing in the documentation is a
snippet that was never run.

```powershell
# every example
dotnet run --project .\examples\SharpCorePDF.Examples -c Release

# what there is to run
dotnet run --project .\examples\SharpCorePDF.Examples -- list

# one example, or several, by name
dotnet run --project .\examples\SharpCorePDF.Examples -- select-pages
dotnet run --project .\examples\SharpCorePDF.Examples -- errors options
```

The examples write their documents to `%TEMP%\SharpCorePDF.Examples\output` (printed at the start of every
run) and leave them there, so the merged files can be opened in a viewer afterwards. The exit code is `0`
when every example ran, `1` when one failed, and `2` when a name on the command line matched no example.

## What each example shows

| Name | Shows |
| --- | --- |
| `facade-merge` | The task-oriented facade: three files merged behind a generated logo cover in one call, then inspected and read back, with a limit refusal shown. |
| `large-pdf` | Reading with the seek-based low-memory path enabled and explicit `MaxSourceBytes`, `MaxSeekReadBytes` and `SeekReadTimeout` budgets. |
| `streaming-report` | A multi-page statement (120 page groups) streamed to a file with `PdfTasks.RenderReportToFileAsync`, Flate compression, explicit report quotas and a two-pass `{page} of {pages}` footer. |
| `merge-files` | Three documents from disk into one file, and what the merge result says about each source. |
| `select-pages` | The page selection notation (`3,1`, `2-`, `-2`, `2,2,1`), that it is an order and not a set, and how to build a selection in code. |
| `merge-streams` | A source that is an upload stream and a source that is already a `byte[]`, with the merged document handed back as bytes. |
| `author-page` | A cover page written from nothing — a PNG logo with transparency, a standard font for the address and an embedded TrueType subset for accented text — merged in front of a document and read back through the inspector and the text reader. |
| `creator-parity` | A whole document written from nothing: an A4 cover with a JPEG that keeps its own bytes, an A5 page with a PNG that states its own ICC profile, bookmarks with nesting and a URL, a metadata packet, and a third page imported from another file — read back with the inspector, the content reader and the metadata reader. |
| `draw-shapes` | The shape surface of an authored page: a round-capped dashed rule with a phase, a path whose even-odd fill leaves a hole, a clipped column of stripes, and a group of shapes moved and turned by one transform. |
| `edit-pages` | A document that already exists, edited in one pass: an authored page put in front of it — a stroked frame, a dashed rule, a translucent band and an ellipse, all drawn by the library — then a rotation, a deletion and a crop, with the operations and the warnings the edit reports, and the result read back to prove page 2 really is rotated. |
| `watermark` | A stamp written from nothing and placed over every page of a document: one authored page with the word turned forty-five degrees, applied as an overlay at 18 % opacity in `Multiply`, with the operations the plan reports and the stamp read back through the text reader as text of the pages it landed on. |
| `stationery` | A letterhead template mapped to the first page and a footer template as the default for the rest, applied through `PdfEditPlan.ApplyStationery`. |
| `annotate` | A document commented on without touching a byte of its content: a highlight over a phrase, a sticky note, free text in the margin, an `Approved` stamp, a link to a URL and a link to another page, with the highlight then updated by identifier — and every annotation read back with its rectangle, its identifier and its appearance. |
| `fill-form` | A form written from nothing — two text fields, a check box, a choice and a push button — then filled by name in a second pass over the result, then flattened so the values become page content: each step is read back through the form reader, and the flattened file is what docs/tools/validate-pdf.py, pypdf and PyMuPDF are run against. |
| `no-container` | The same merge without a dependency injection container, and the proof that the result is the same. |
| `inspect-first` | Describing a folder of documents before merging, which is how a file that is unusable, or encrypted and waiting for its password, is found without an exception. |
| `read-content` | Reading what a document already contains: the image a page paints, the text both pages draw as blocks of words, the comment and the link with its resolved target, the form field, the bookmark, the attachment extracted to disk, and the XMP packet with the values parsed beside it, then the same pages one at a time. |
| `extract-layout` | Reading the layout of a page: the block of every paragraph in reading order with the segmentation and the order that produced them, the box and baseline of every letter, and the same reading written as ALTO, PAGE XML, hOCR and SVG. |
| `inspect-objects` | Walking a document as the object graph it is — every object, its dangling references and the warnings — and the operators of page 1's content stream with the offset each one starts at. |
| `options` | Metadata policy and override, outline and page-label policy, the target version, and a reproducible result (byte for byte). |
| `archive-pdfa` | One authored page written for PDF/A-1b, -2b and -3b — the version, the XMP packet and the output intent each profile requires — and the refusal of a page set in a standard font, with the destination left empty. |
| `sign-and-archive` | A page archived for PDF/A-3b and then signed — the certificate is made for the run and never written down, the timestamp token is the caller's if one is supplied — with the integrity and the trust of the result reported separately. |
| `protect-result` | A result written with AES-256, a user and an owner password and a permission set: what a reader is asked for, what it is allowed to do, and how an encrypted source is merged into a document that is sealed again under new passwords. |
| `warnings` | The two channels: what inspection reports about a document, and what the merge reports about its own work. |
| `errors` | Every refusal a caller can meet, with the exception type and the message the library produces, and the merge that succeeds once the encrypted sample is given its password. |

## The documents the examples merge

The samples are built byte by byte by [`SampleDocuments.cs`](SharpCorePDF.Examples/SampleDocuments.cs),
including a correct cross-reference table, so the examples need no fixture files and run from any folder.
They are not part of the library; they exist so that running the examples has something to merge.

| File | What it is |
| --- | --- |
| `Summary.pdf` | Two portrait pages (595 x 842 pt). |
| `Appendix.pdf` | Three landscape pages (842 x 595 pt), an author and a creation date. |
| `Annex.pdf` | One portrait page. |
| `Broken.pdf` | A text file that someone renamed to `.pdf`. |
| `Encrypted.pdf` | One page, encrypted with the standard security handler (AES-128, revision 4) and the user password `user-password`. |
| `NamedDests.pdf` | A first page with no declared page size, and named destinations in its catalog. |

One more sample, `RichContent.pdf`, is written to `%TEMP%\SharpCorePDF.Examples\content` rather than to the
merge folder, so that `inspect-first` keeps describing exactly the six files above. It is the document
`read-content` reads: two pages, an image and a line of text on the first, a two-line block of text on the
second, a comment, a link, a form field, a bookmark, an attachment and an XMP packet.

`Encrypted.pdf` is the one sample that is not generated: writing it would mean implementing a security
handler inside an example, and what the example has to show is that the library opens a document somebody
else encrypted. Its bytes are the base64 of the fixture that
[`docs/tools/make-fixtures.py`](../docs/tools/make-fixtures.py) writes with `pikepdf`. Without the password
the library reports that one is needed; with it, the document is described and merged like any other, and
the merged page is in the clear.

Every page of a document is ten points narrower than the one before it. That is what lets an example name a
page by printing its size, which is how `select-pages` shows that `3,1` really did put page 3 first:

```text
--- Appendix, page 3 before page 1: "3,1"  ->  2 page(s)
    page 1: 822 x 595 pt      <- page 3 of the appendix
    page 2: 842 x 595 pt      <- page 1 of the appendix
```

## The five moves the examples are built from

```csharp
// 1. Build a plan: which pages, from which documents, in which order.
var plan = MergePlan.Create()
    .AddFile(@"C:\reports\summary.pdf")                  // every page
    .AddFile(@"C:\reports\appendix.pdf", pages: "1-3")   // one-based: "5", "2-7", "3-", "-4", comma separated
    .AddFile(@"C:\reports\annex.pdf", pages: "3,1");     // in this order

// 2. Merge it, to a file, to a stream or to bytes.
var result = await merger.MergeToFileAsync(plan, @"C:\reports\combined.pdf");
var bytes  = await merger.MergeToBytesAsync(plan);

// 3. Find out what a document contains before merging it. An encrypted document that cannot be opened is
//    reported, not thrown: IsReadable is false, and RequiresPassword says whether a password is the obstacle.
var info = await inspector.InspectAsync(PdfFileSource.From(path));

if (!info.IsReadable) { /* unusable as it stands, and the merge would say so too */ }

// An encrypted document is opened with its user or owner password, and merged in the clear.
plan = plan.AddFile(@"C:\reports\sealed.pdf", password: "user-password");

// 4. Control what the result carries besides the pages.
var report = plan.WithOutput(options => options with
{
    TargetVersion = PdfVersion.V2_0,
    MetadataPolicy = MetadataPolicy.Merge,
    MetadataOverride = new PdfMetadata { Title = "Quarterly report 2026" },
    OutlinePolicy = OutlinePolicy.Drop,
    ModificationDate = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero),   // reproducible output
});

// ... including whether it needs a password at all, which it does not unless you ask for one.
var sealed = plan.WithOutput(options => options with
{
    Encryption = new PdfEncryptionOptions
    {
        Algorithm = PdfEncryptionAlgorithm.AesWith256BitKey,   // RC4-40, RC4-128, AES-128 or AES-256
        UserPassword = "opens-it",
        OwnerPassword = "owns-it",
        Permissions = PdfPermissions.PrintOnly,
    },
});

// 5. Register it once, in a container, and inject the two ports.
services.AddSharpCorePDF();          // default engine options
services.AddSharpCorePDF(config);    // or from the "SharpCorePDF" configuration section
```

## How the examples are put together

| File | Contents |
| --- | --- |
| `Program.cs` | The runner: argument handling, Ctrl+C cancellation, and the exit code. |
| `Scenarios.cs` | The example registry and the command line handling. |
| `ExampleContext.cs` | The sample documents, the container (`AddSharpCorePDF` from `appsettings.json`), the ports, and the report helper. |
| `SampleDocuments.cs` | The fixture generator described above. |
| `ContentSampleDocument.cs` | The one sample with an image, text on both pages, a comment, a link, a form field, a bookmark, an attachment and an XMP packet, which is what `read-content` reads. |
| `MergeExamples.cs` | `merge-files`, `select-pages`. |
| `SourceExamples.cs` | `merge-streams`, `no-container`. |
| `AuthoringExamples.cs` | `author-page`. |
| `CreatorExamples.cs` | `creator-parity`. |
| `PdfEditExamples.cs` | `edit-pages`, `watermark`, `annotate`, `fill-form`. |
| `Assets/DejaVuSans-subset.ttf` | The embedded font of `author-page` and `creator-parity`, with its licence beside it, so the examples run without a system font. |
| `Assets/Logo.jpg` | The JPEG `creator-parity` passes through, 320 × 320 pixels, so the example shows a `DCTDecode` image without shipping a photograph. |
| `Assets/Logo-icc.png` | The PNG `creator-parity` draws with its colour profile: 152 × 87 pixels carrying the sRGB ICC profile, which the writer declares as `/ICCBased`. |
| `InspectionExamples.cs` | `inspect-first`. |
| `ContentInspectionExamples.cs` | `read-content`. |
| `LayoutExamples.cs` | `extract-layout`, `inspect-objects`. |
| `OptionExamples.cs` | `options`, `protect-result`, `warnings`. |
| `ErrorHandlingExamples.cs` | `errors`. |
| `appsettings.json` | The engine options the container binds, including `VerifyOutput`, so every example also proves its output can be read back. |

The app targets `net11.0`. The packages multi-target `net10.0;net11.0`, and changing `TargetFramework` in the
project file to `net10.0` runs exactly the same examples on the older target.

## The XLSX font adapter example

[`SharpCorePDF.XlsxFontAdapter`](SharpCorePDF.XlsxFontAdapter) is a separate, non-packed console project that
proves SharpCorePDF's managed font metrics can carry ClosedXML 0.105.1 XLSX auto-fit
([`specs/008-xlsx-font-metrics`](../specs/008-xlsx-font-metrics/spec.md),
[`ADR-006`](../docs/adr/0006-font-metrics-consumers.md)). It uses caller-supplied fonts only — Carlito and Lato,
OFL subsets under `Assets` with their licences and `NOTICE.md` — never a system font, and it is the only
project in the repository that references ClosedXML; no `src/` package does.

```powershell
dotnet run --project .\examples\SharpCorePDF.XlsxFontAdapter -c Release -- artifacts\xlsx
uv run --with openpyxl python .\docs\tools\validate-xlsx.py artifacts\xlsx
```

The run pins the measurement checks (exact max digit width, descent and height; width tolerances per style and
dpi; multiline; combining marks; named errors, CFF-outline and picture refusal; shared-font thread safety), then writes
three workbooks — a table download, a registration export and a demo export of 5,400 cells above the
5,000-cell auto-fit cap — for `openpyxl` to read independently. M1 reports that ClosedXML still brings
`SixLabors.Fonts`; the removal path (M2a upstream ClosedXML, M2b `DocumentFormat.OpenXml`) is recorded in the
spec.

The removal path's prototype is [`SharpCorePDF.XlsxOpenXmlPrototype`](SharpCorePDF.XlsxOpenXmlPrototype): the
same three workbooks written with `DocumentFormat.OpenXml` 3.5.1, using SharpCorePDF only for the column-width
measurements and referencing no ClosedXML or SixLabors.

```powershell
dotnet run --project .\examples\SharpCorePDF.XlsxOpenXmlPrototype -c Release -- artifacts\xlsx-openxml
uv run --with openpyxl python .\docs\tools\validate-xlsx.py artifacts\xlsx-openxml
python .\docs\tools\check-xlsx-dependencies.py --m2
```

## Where to go next

* [`docs/measurements.md`](../docs/measurements.md) — what a merge costs in time, allocations and peak memory,
  and the method behind those numbers.
* [`tests/SharpCorePDF.Tests`](../tests/SharpCorePDF.Tests) — the specification: domain invariants, the reader
  against real-world documents, the merge path through the container.
* [`docs/tools/validate-pdf.py`](../docs/tools/validate-pdf.py) — check any PDF (including one these examples
  wrote) with an independent implementation:

  ```powershell
  uv run --with pikepdf python .\docs\tools\validate-pdf.py "$env:TEMP\SharpCorePDF.Examples\output\combined.pdf"
  ```

* [`docs/tools/score-layout.py`](../docs/tools/score-layout.py) — score a layout read against human labels
  (character recall, box agreement and reading order), which is how `extract-layout`'s output is measured
  against the labelled corpus:

  ```powershell
  python .\docs\tools\score-layout.py artifacts\layout-exports --known-order-mismatch table
  ```

