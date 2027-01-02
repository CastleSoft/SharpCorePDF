# Independent validation

What implementations that share no code with this library make of the documents it writes, and what the
engine does with documents it did not write. A writer that only reads its own output back cannot see the
mistakes it shares with itself; every check on this page asks someone else.

Two workflows run them. [`validation.yml`](../.github/workflows/validation.yml) runs on every push and pull
request and checks what the library writes. [`robustness.yml`](../.github/workflows/robustness.yml) runs
weekly and checks what it reads: fuzzing, public corpora, and the PDF/A conversion judged by veraPDF.
[`compliance.yml`](../.github/workflows/compliance.yml) remains the PDF/A gate.

## What is checked

| # | Check | Readers | Tool | Workflow |
| --- | --- | --- | --- | --- |
| 1 | Coverage-guided fuzzing of the document parser and of the DCT, CCITT, LZW, Flate and RunLength decoders | libFuzzer through SharpFuzz | `tools/SharpCorePDF.Validation` (`FuzzTargets.cs`) | `robustness.yml` weekly; the seeds of every target replay on every push |
| 2 | The file parses, every page reads, every stream decodes | qpdf (pikepdf) | `validate-pdf.py` | `validation.yml` |
| 3 | Signatures resist forged byte ranges, an emptied value and a wrapped gap; another validator agrees on integrity, trust and coverage | the library's own validator; pyHanko | `PdfSignatureAttackTests`; `validate-signatures.py --manifest` | test suite; `validation.yml` |
| 4 | Every dictionary holds only keys its type defines, with the right types, for the header's version | veraPDF's Arlington service | `validate-arlington.py` | `validation.yml`, report-only until its first run sets the baseline |
| 5 | Two engines paint the same pages | PDFium (Chrome) and MuPDF | `render-compare.py` | `validation.yml` |
| 6 | Every embedded font program reads cleanly and its widths match the PDF | fontTools and OTS | `validate-fonts.py` | `validation.yml` |
| 7 | When the PDF/A writer says it wrote a profile, the result conforms | veraPDF over the veraPDF test corpus | `validate-preflight-corpus.py` | `robustness.yml`, report-only until its first run sets the baseline |
| 8 | The text that was drawn is the text that is extracted | pypdf, pdfminer.six and MuPDF | `validate-text.py` | `validation.yml` |
| 9 | RC4-40, RC4-128, AES-128 and AES-256 open with the right password, refuse the wrong one, and state the revision and permissions that were asked for | qpdf, MuPDF, pypdf and pdf.js | `validate-encryption.py`, `validate-encryption-pdfjs.mjs` | `validation.yml` |
| 10 | Every revision of an incremental update stands alone, `/ID[0]` survives, and an update only appends what changed | qpdf; the library's own reader | `validate-incremental.py`; `PdfIncrementalInvariantTests` | `validation.yml`; test suite |
| 11 | The PDF/A-4 documents are read by a second and a third implementation too | PDFBox (parse) and Ghostscript (rewrite) | `validate-pdfa-cross.py --profile 4` | `compliance.yml` |
| 12 | Documents nobody here wrote are read, or refused with a `PdfException`, never broken on | the probe, one process per file, under a time and a managed-heap limit | `corpus-robustness.py` | `robustness.yml` (veraPDF and pdf.js corpora); `validation.yml` (four synthesized hostile documents) |
| 13 | Every committed JPEG 2000 fixture still decodes to the pixels committed beside it | OpenJPEG's own `opj_decompress` | `validate-jpx.py` | `validation.yml` |
| 14 | Every committed JBIG2 fixture still decodes to the bitmap committed beside it | `jbig2dec` | `validate-jbig2.py` | `validation.yml` |
| 15 | The three XLSX exports written with the SharpCorePDF font adapter (ClosedXML) and with the `DocumentFormat.OpenXml` prototype keep their contract | openpyxl | `validate-xlsx.py` | `validation.yml` |
| 16 | The links, destinations, nested outline and XMP of a streamed report are read back as written | pikepdf (qpdf), pypdf in strict mode and MuPDF | `validate-report-navigation.py` | `validation.yml` |
| 17 | The rich flow report's inline runs, lists, blocks, columns, footnotes, TOC page numbers, links and outline agree in the in-memory and streaming documents, and MuPDF and PDFium paint the same pages | qpdf (pikepdf), pypdf in strict mode, pdfminer.six, MuPDF and PDFium | `validate-flow-report.py` | `validation.yml` |
| 18 | A styled 5-column visual table with fills, borders, spans, a repeated image and a repeating footer paints the same fills, image, border and merged rectangles in both engines | PDFium and MuPDF, plus qpdf, pypdf and pikepdf | `validate-report-tables.py` | `validation.yml` |
| 19 | The templated composition report's bands, section page labels, background/watermark painters, figure, callout and closing block agree in the in-memory and streaming documents and render identically | qpdf (pikepdf), pypdf in strict mode, pdfminer.six, MuPDF, PDFium and fontTools/OTS | `validate-text.py`, `render-compare.py` | `validation.yml` |
| 20 | Rich flow, styled visual tables, page templates, composition blocks, links, outlines and XMP compose together with byte-identical builder/streaming output and matching text, annotations and outline | xUnit combined integration suite | `PdfReportIntegrationTests` | test suite on `net10.0` and `net11.0` |

The report layout corpus documents `report-layout.pdf` and `report-streaming.pdf` are checked by qpdf
through `validate-pdf.py` and by the text extractors through `validate-text.py`. They each carry 69 expected lines
across three pages, including the repeated table header and the `Page n of 3` footer. On 2026-12-31 pypdf
7.4.2, pdfminer.six 20260107 and MuPDF 1.28.2 read every expected line from both documents, and qpdf reported
no problems; `report-streaming.pdf` is written by `PdfReportLayout.RenderAsync` through the streaming writer
and is byte-identical to `report-layout.pdf` (6,834 bytes each). `report-composition.pdf` and
`report-composition-streaming.pdf` carry 15 expected lines across three pages each (first-page header,
odd/even running headers, heading, figure caption, callout, closing totals block and `Page n of 3` footers)
and are byte-identical (9,950 bytes each, SHA-256
`3AE608535534BBD43397D9116561C2CFB18F7B80C4AD5328596B17CF06A9B67B`); qpdf/pikepdf 10.19.0, pypdf 7.4.2
(`strict=True`), pdfminer.six 20260107 and MuPDF 1.28.2 read them cleanly, fontTools 4.69.1/OTS 9.2.0 accept
the embedded TrueType subset and PDFium/pypdfium2 5.16.0 versus MuPDF agree on every page (0 solid differing
pixels).

The streamed report corpus document `report-streaming-navigation.pdf` (two pages with a URL link, an internal
`/FitR` link, an internal `/Fit` link, a closed parent bookmark, an open child, a URL bookmark and an XMP
packet) is read by all three extractors through `validate-text.py`, by qpdf through `validate-pdf.py`, by
fontTools/OTS through `validate-fonts.py`, and by `validate-report-navigation.py` through pikepdf 10.19.0,
pypdf 7.4.2 (`strict=True`) and MuPDF 1.28.2, which agree on every checkbox, destination, outline entry and
XMP text on 2026-12-31. Its PDF/A-2b conversion written by `PdfAWriter` passes veraPDF 1.30.4.

The rich flow corpus documents `report-flow-builder.pdf` and `report-flow-streaming.pdf` (two pages carrying
inline styled runs, an inline image, nested lists, a callout, a captioned figure, a balanced two-column
section with a table, a block quote, a summary panel, a horizontal rule, footnotes, four table-of-contents
entries, one external URL link and five internal anchor/TOC links, and four nested outline bookmarks) are
checked by `validate-flow-report.py`. On 2026-12-31 the script passed with qpdf reporting no problems for
either file, pypdf 7.4.2 (`strict=True`), pdfminer.six 20260107, MuPDF and PDFium extracting every expected
token, the outline and link targets matching, the table-of-contents entries showing their resolved page
numbers, the MuPDF and PDFium renders of each page within 1.8/255 mean absolute difference of one another,
and the in-memory and streaming renders of every page pixel-identical in both engines (mean difference
0.0000/255). Both files were also accepted by `validate-pdf.py` and `validate-fonts.py` (fontTools 4.69.1 /
OTS 9.2.0 read the embedded DejaVuSans subset cleanly). The corpus keeps standard Helvetica faces beside the
embedded subset to exercise both font kinds, so it is not an all-embedded archival source; PDF/A conversion
is not claimed for it.

The visual-table corpus documents `report-visual-table.pdf` and `report-visual-table-streaming.pdf` are
byte-identical (32,443 bytes each, SHA-256
`22751927970695F67B814353B590E1DD10C98C6300D683135521A0815F3E1D57`) and each carry 73 expected lines
across two pages (two header rows, alternating filled body rows, a rowspan/colspan pair, a repeated table
footer, an image cell and `Page n of 2`). On 2026-12-31 qpdf reported no problems with one `/Subtype /Image`
object; pypdf 7.4.2, pdfminer.six 20260107 and MuPDF 1.28.2 read back every expected line; and
`validate-report-tables.py` rendered both pages with PDFium 5.16.0 and MuPDF 1.28.2, compared solid pixels
and darkness, and verified sampled RGB fills for the header, alternating rows, repeated footer, rowspan
cell, colspan cell, logo and border line within the 14-level renderer tolerance.


The composition corpus documents `report-composition.pdf` and `report-composition-streaming.pdf` carry 15
expected lines across three pages each (first-page header, odd/even running headers, heading, figure
caption, callout, closing totals block and `Page n of 3` footers) and are byte-identical (9,950 bytes
each, SHA-256 `3AE608535534BBD43397D9116561C2CFB18F7B80C4AD5328596B17CF06A9B67B`); qpdf/pikepdf
10.19.0, pypdf 7.4.2, pdfminer.six 20260107 and MuPDF 1.28.2 read them cleanly, fontTools 4.69.1/OTS
9.2.0 accept the embedded TrueType subset and PDFium/pypdfium2 5.16.0 versus MuPDF agree on every page.

Check 13 is the acceptance ADR-005 states for the `JPXDecode` slice, run against the fixtures rather than
against output this repository wrote. It requires `opj_decompress`; `--require-openjpeg` (or
`VALIDATION_REQUIRE_OPENJPEG=1`) is still accepted by the workflow and container, and a missing
`opj_decompress` fails the run rather than falling back to another decoder. The validator reads the PNM output
of `opj_decompress` with the Python standard library, so Pillow is not a validation dependency: Pillow
<= 13.0.0 is affected by CVE-2026-137940 / GHSA-rr9w-vmjp-9cg9, and the committed reference pixels remain the
bytes Pillow's OpenJPEG build wrote when the fixtures were generated. `opj_decompress` is asked for
`-upsample`, because without it a codestream whose components are subsampled is written at the component
resolution (16 × 16 for the 31 × 31 subsampling fixture) and not on the image grid the committed pixels hold;
that fixture's reference is the lossless input expanded to the grid by nearest neighbour, which is what
`-upsample` prints. **What it does not see:** it is a reading by a decoder that shares no code with
SharpCorePDF, but every reference except the subsampled one was produced by Pillow's build of the same
library, so the two are one implementation in two wrappers — an error *inside* OpenJPEG would agree with
itself. The check catches a damaged or replaced fixture, and it does not exercise this library's decoder at
all; that is `JpxSamplesTests`. A fixture set that is empty is a failure, and so is a codestream the script's
table does not name.

Check 14 is the same arrangement for the `JBIG2Decode` slices ADR-005 schedules after it: `jbig2dec` decodes the
committed fixtures — MMR and arithmetic generic regions (templates 0–3, with and without typical prediction), a
two-region composition and a default-pixel page, generic refinement with both templates, and a symbol dictionary
with its text region (combined and as separate globals/page streams) — to the bitmaps committed beside them, byte
for byte, and `--require-jbig2dec` (or `VALIDATION_REQUIRE_JBIG2DEC=1`) makes its absence a failure.
**What it does not see:** it is a reading of the fixture by an independent decoder, not of this library's
decoder; that is `PdfJbig2FilterTests`, which compares the same fixture through `PdfImageFilters`. The container
`Dockerfile.validation` installs `jbig2dec` beside `opj_decompress`, so a workstation without either can run
both readings there.

Every external input is pinned: the Python validators in
[`tools/validation-requirements.txt`](tools/validation-requirements.txt), pdfjs-dist and the libFuzzer driver
(by tag and SHA-256) in the workflows, SharpFuzz in `.config/dotnet-tools.json`, the veraPDF corpus and the
pdf.js corpus by commit, veraPDF by version. `opj_decompress` is the one exception and it is stated rather than
hidden: it is the runner's `libopenjp2-tools`, whose version its log prints, and a workstation can run the same
reading in the pinned container `Dockerfile.validation` (see below).

## The validation corpus

`dotnet run --project tools/SharpCorePDF.Validation -- corpus <dir>` writes the documents the checks read,
and a `manifest.json` that says what each one has to say. A validator that only reports "no problems" proves
a file is well formed, not that it carries what was written into it; the manifest is the other half.

| Documents | What the manifest states |
| --- | --- |
| `text-standard.pdf`, `text-embedded.pdf`, `text-compressed.pdf`, `text-streaming.pdf`, `text-merged.pdf`, `report-layout.pdf`, `report-streaming.pdf`, `report-composition.pdf`, `report-composition-streaming.pdf` | the lines of every page: WinAnsi punctuation and accents through the standard fonts, a TrueType subset, the same subset with Flate-compressed content, the same subset written by the streaming writer, both after a merge, and a three-page flow-layout table with a repeating header row, page bands and page numbers written through the builder and through the streaming report renderer, and a three-page templated composition report with first/odd/even headers, background and watermark painters, a figure caption, a callout and a closing totals block through the builder and the streaming renderer |
| `report-streaming-navigation.pdf` | the lines of both pages, every link's page and URL or target page and `/FitR` area, the nested outline with its open/closed state, and the XMP text, under the `navigation` manifest key |
| `report-flow-builder.pdf`, `report-flow-streaming.pdf` | the expected text tokens, the nested outline titles and levels, the external URL, the minimum count of internal links, and the table-of-contents titles whose resolved page numbers must follow them on page 1, under the `flow` manifest key |
| `report-visual-table.pdf`, `report-visual-table-streaming.pdf` | the lines of both pages: two header rows, alternating filled body rows, a rowspan/colspan pair, a repeated table footer, an image cell and `Page n of 2`, under the `manifest` text list |
| `encrypted-<algorithm>-<permissions>.pdf` (eight) and `encrypted-aes-256-owner-only.pdf` | the algorithm, `V`, `R` and key length, both passwords, the permissions, and the text |
| `incremental.pdf` over `incremental-source.pdf` | three revisions, the rotations each one gives the pages, and the source's identifier |
| `signed.pdf`, `signed-twice.pdf`, `signed-then-edited.pdf`, `signed-ecdsa.pdf`, `signed-cades.pdf`, `signer.pem` | each signature field and the coverage pyHanko must report for it; the last two are signed with an elliptic-curve key and as CAdES |

Passwords and the signing key are made for the run and exist only in the corpus directory, which is an
artifact of the run and never committed.

## Running the checks locally

```powershell
uv venv; uv pip install -r docs/tools/validation-requirements.txt
dotnet run --project .\examples\SharpCorePDF.Examples -c Release
dotnet run --project .\tools\SharpCorePDF.Validation -c Release -- corpus $env:TEMP\corpus

python docs/tools/validate-text.py $env:TEMP\corpus
python docs/tools/validate-report-navigation.py $env:TEMP\corpus
python docs/tools/validate-flow-report.py $env:TEMP\corpus --report-dir artifacts\flow-rendering
python docs/tools/validate-report-tables.py $env:TEMP\corpus
python docs/tools/validate-encryption.py $env:TEMP\corpus
python docs/tools/validate-incremental.py $env:TEMP\corpus
python docs/tools/validate-signatures.py --manifest $env:TEMP\corpus\manifest.json
python docs/tools/validate-fonts.py $env:TEMP\SharpCorePDF.Examples\output `
  $env:TEMP\corpus\text-embedded.pdf $env:TEMP\corpus\text-merged.pdf `
  $env:TEMP\corpus\report-flow-builder.pdf $env:TEMP\corpus\report-flow-streaming.pdf `
  $env:TEMP\corpus\report-composition.pdf $env:TEMP\corpus\report-composition-streaming.pdf
python docs/tools/render-compare.py --report-dir artifacts\rendering --exclude protected.pdf `
  $env:TEMP\SharpCorePDF.Examples\output $env:TEMP\corpus\report-visual-table.pdf `
  $env:TEMP\corpus\report-visual-table-streaming.pdf $env:TEMP\corpus\report-composition.pdf `
  $env:TEMP\corpus\report-composition-streaming.pdf

# PDF/A conformance with veraPDF 1.30.4 and a Java 17 runtime (see compliance.yml)
python docs/tools/validate-pdfa.py --require-version 1.30.4 --profile 2b `
  $env:TEMP\SharpCorePDF.Examples\output\archive-2b.pdf

npm install --prefix $env:TEMP\pdfjs pdfjs-dist@6.4.299
node docs/tools/validate-encryption-pdfjs.mjs $env:TEMP\corpus $env:TEMP\pdfjs\node_modules\pdfjs-dist\legacy\build\pdf.mjs

# The committed JPEG 2000 fixtures, read back by OpenJPEG's own command, in a container that holds it
docker compose -f docker-compose.validation.yml run --rm decoders

# The committed JBIG2 fixture, read back by jbig2dec (also in that container)
docker compose -f docker-compose.validation.yml run --rm --entrypoint python decoders `
  docs/tools/validate-jbig2.py --require-jbig2dec tests/SharpCorePDF.Tests/Assets/jbig2

# The three XLSX font-adapter workbooks, read back by openpyxl (specs/008-xlsx-font-metrics)
dotnet run --project .\examples\SharpCorePDF.XlsxFontAdapter -c Release -- artifacts\xlsx
uv run --with openpyxl python docs/tools/validate-xlsx.py artifacts\xlsx

# The same contract written with DocumentFormat.OpenXml, and the M2 dependency claim
dotnet run --project .\examples\SharpCorePDF.XlsxOpenXmlPrototype -c Release -- artifacts\xlsx-openxml
uv run --with openpyxl python docs/tools/validate-xlsx.py artifacts\xlsx-openxml
python docs/tools/check-xlsx-dependencies.py --m2

# One document, every read use case, then a merge and an edit read back: 0 read, 2 refused, 3 engine fault
dotnet run --project .\tools\SharpCorePDF.Validation -c Release -- probe <file.pdf>
python docs/tools/corpus-robustness.py --synthesize $env:TEMP\hostile
python docs/tools/corpus-robustness.py --probe .\tools\SharpCorePDF.Validation\bin\Release\net11.0\SharpCorePDF.Validation.dll <dir>
```

On 2026-12-31 the example archival documents (`archive-1b.pdf` through `archive-4.pdf`), their
`archive-source-*` conversions of `SafeWebCore.pdf`, the six compressed-content PDF/A conversions of the
authored page and the signed archival examples all passed veraPDF 1.30.4 for the profiles they declare;
fontTools 4.69.1 and OTS 9.2.0 also read every embedded program in the example output and validation
corpus cleanly. The same local run rechecked the 1.14.0 report corpus: qpdf/pikepdf 10.19.0 opened every
document with 0 failed streams; pypdf 7.4.2 strict, pdfminer.six and MuPDF 1.28.2 read every expected text
line; `validate-report-navigation.py` verified the streamed links, nested outline and XMP against pikepdf,
pypdf strict and MuPDF; `validate-flow-report.py` verified 2 pages, 6 links and 4 bookmarks in both rich-flow
documents with MuPDF/PDFium builder-vs-streaming mean difference 0.0000/255; `validate-report-tables.py`
passed all golden fills/borders/spans/image checks; `render-compare.py` reported 0 solid differing pixels
and agreement on every page of the example output plus both visual-table and both composition documents;
fontTools/OTS passed normal and `--strict-ots` on every embedded program including the rich-flow and
composition subsets; incremental, encryption and pyHanko signature checks passed. The converted
`report-streaming-navigation.pdf` passed veraPDF 1.30.4 PDF/A-2b (144 rules, 0 failed); the visual-table,
rich-flow and composition samples declare standard Helvetica/Helvetica-Bold and therefore are refused a
PDF/A-2b conversion when those fonts are not embedded, which is reported honestly rather than claimed as
archival output. `docs/measurements.md` records the exact rule counts, checked documents and section 21
benchmarks.

The 1.15.0 release validation run on 2027-01-01 repeated those checks on the rebuilt example output and
fresh validation corpus with the same pinned readers: qpdf/pikepdf, pypdf strict, pdfminer.six, MuPDF,
PDFium, fontTools/OTS, pyHanko and the XLSX openpyxl/dependency checks all passed; `render-compare.py`
reported 0 solid differing pixels and agreement on every page of the example output plus both
visual-table and both composition documents; veraPDF 1.30.4 passed every `archive-*` and
`archive-source-*` example output for its declared profile (1b/2b/2u/3b/3u/4) and both signed archive
examples as 3b; the five synthesized hostile documents were read with no fault, crash or timeout. The
workstation does not have `opj_decompress` or `jbig2dec` installed, so `validate-jpx.py` used Pillow's
OpenJPEG fallback (20 fixtures agreed, one subsampled fixture skipped) and the strict `jbig2dec` fixture
reading remained container/CI-only; the streaming memory-budget gate (16 scenarios) and the 100 MiB
both-engine large-file budget gate both passed.

The SonarCloud code-quality refactoring folded into 1.15.0 is behaviour-preserving: no output-producing
path changed, so the pinned reader and corpus evidence above remains the external validation baseline. On
the final 1.15.0 tree the Release solution build completed with 0 warnings and 0 errors, the full
2,072-test suite passed on both `net10.0` and `net11.0`, including the report streaming memory-budget
tests, all 25 examples ran and exited 0, and the manual verifier reported `check: ok` on the rebuilt
`docs/SharpCorePDF-Manual-1.15.0.pdf` (30 chapters, 157 pages, 285 bookmarks).

`docker-compose.validation.yml` exists because the JPEG 2000 reading is the one check whose tool a Windows
workstation does not usually have: the container installs `opj_decompress` and `jbig2dec`, mounts the tree
read-only and runs as an unprivileged user, so nothing is installed on the host and nothing in it needs to be
root. The container installs no pip package and no Pillow; `validate-jpx.py` reads the PNM output of
`opj_decompress` with the standard library. On the host without `opj_decompress`, `python
docs/tools/validate-jpx.py` fails and points at `libopenjp2-tools` or the container; there is no Pillow
fallback.

Fuzzing needs Linux: `robustness.yml` shows the whole sequence (publish twice, instrument the engine with
`dotnet sharpfuzz`, run `libfuzzer-dotnet` with `SCPDF_FUZZ_TARGET` naming the target). An input libFuzzer
saves reproduces on any platform with `-- replay <target> <file>` on a build that was not instrumented.

## Known defects

Each check that finds a defect which is recorded and not yet fixed names it with `--known-defect` (or
`--known`, or a skipped test whose reason names it). The flags are strict: when the defect is fixed the check
passes, the flag no longer matches, and the run fails until the flag is removed in the same change as the
fix. This is the list on 2026-11-16, every entry reproduced, not inferred:

| Defect | Found by | Evidence |
| --- | --- | --- |

Fixed since the list was first drawn up, each with the test that fails without its fix:

| Defect | Fixed by | Test |
| --- | --- | --- |
| The signature validator accepted a `/ByteRange` gap holding more than the `/Contents` string (signature wrapping) | the gap must be exactly one hex string, equal to the dictionary's `/Contents` | `PdfSignatureAttackTests.Does_not_report_a_gap_that_holds_more_than_the_signature_value_as_covering_the_document` |
| No limit on the decoded size of a Flate, LZW or RunLength stream | `PdfEngineOptions.MaxDecodedStreamBytes` (128 MiB) | `PdfFilterTests.Refuses_a_flate_stream_that_decodes_past_the_limit` and its LZW, RunLength and content-stream companions |
| A chain of indirect `/Length` references overflowed the stack | the chain is followed no deeper than `MaxNestingDepth`, then the stream is found by its `endstream` | `PdfReaderRecoveryTests.Reads_a_stream_whose_length_is_a_chain_of_sixty_thousand_streams` |
| An object stream's `/N`, and a JPEG frame's width and height, sized allocations unchecked | `/N` is bounded by what the stream can hold; a JPEG above the caller's budget is measured from its header, and working sizes are computed in 64 bits | `PdfReaderRecoveryTests.Reads_an_object_stream_whose_count_its_header_cannot_hold`, `PdfJpegFilterTests.Measures_a_frame_too_large_for_the_budget_without_allocating_it` |
| The JPEG decoder used a scan's 4-bit Huffman table selectors, and a progressive scan's spectral end, as indexes unchecked | `ParseScan` refuses a selector above 3, and a progressive scan whose selection is not `Ss ≤ Se ≤ 63` or whose approximation is above 13 | `PdfJpegFilterTests.Refuses_a_scan_that_selects_a_table_beyond_the_four_there_are`, `Refuses_a_progressive_scan_outside_the_block` |
| The empty name as a dictionary key (`/` alone, which PDF allows) stopped the document opening | `PdfDictionary.Set` accepts it; the entry is kept and written back as `/` | `PdfObjectModelTests.Keeps_an_entry_whose_key_is_the_empty_name`, `Opens_a_document_that_uses_the_empty_name_as_a_key` |
| A glyph drawn upside down (negative font size) faulted text extraction | `PdfGlyph.BoundingBox` takes the box between descender and ascender whichever way round | `PdfTextScannerTests.Gives_a_glyph_drawn_upside_down_a_box` |
| `PdfDate.TryParse` threw for a time-zone offset beyond 14 hours | an offset no time zone has is read as no offset | `PdfSerializationTests.Reads_an_offset_no_time_zone_has_as_no_offset` |
| An incremental update wrote a new identifier into both elements of `/ID` | the first element of the source's `/ID` is kept; only the second is new | `PdfIncrementalInvariantTests.Keeps_the_first_identifier_element_across_an_incremental_update` |
| `UseIncrementalUpdate` appended a renumbered copy of the whole document, rewriting the signature dictionary after signing | the edited document's objects keep their numbers, and an object written exactly as the source states it is left out: rotating one page of a signed document appends 716 bytes and three objects instead of 20,969 bytes and twelve, and pyHanko places the signature at `ENTIRE_REVISION` | `PdfIncrementalInvariantTests.Appends_only_the_objects_an_edit_changes`, `Leaves_the_signature_dictionary_out_of_an_appended_revision` |
| A merge copied a page that states no `/MediaBox` (and inherits none) without one | the page is written with the A4 box the inspection describes it with, and `PageSizeAssumed` says so | `PdfMergeFidelityTests.Writes_a_media_box_for_a_page_that_has_none` |
| Reals a merge or an edit copied were re-formatted to five decimals (`0.000012` became `0.00001`), and a real too large for the formatter's buffer failed the write of the whole document — the first crash the `document` fuzz target found | a real read from a document is written from its own text when that text is a well-formed PDF real; other values are formatted at any magnitude | `PdfMergeFidelityTests.Writes_the_reals_it_copies_as_the_source_states_them`, `Writes_a_real_of_any_magnitude_in_the_form_pdf_defines` |
| The copy route of an image let the decompressor's `InvalidDataException`, and for other inputs its `ZLibException`, escape for damaged Flate data — the two crashes the `flate` fuzz target found | the copy route refuses damaged data with `PdfSourceFormatException`, with or without a predictor | `PdfContentReaderTests.Refuses_to_copy_an_image_whose_flate_data_is_damaged` |
| The edit engine threw `ArgumentOutOfRangeException` for a `/Rotate` that is not a multiple of 90, and read a real or indirect one as none — the second crash the `document` fuzz target found | the edit reads the rotation as the inspection does, to the nearest quarter turn | `PdfMergeFidelityTests.Edits_a_page_whose_rotation_is_not_a_quarter_turn` |
| A free text annotation was written without the `/DA` ISO 32000-1 requires, and annotation appearances without `/Resources` — both reported by the Arlington check's first run | `/DA` states the font, size and colour the appearance draws with; every appearance states its resources, empty if it needs none | `PdfDocumentEditorTests.States_the_default_appearance_and_resources_of_a_free_text_annotation`, `States_resources_on_an_appearance_that_needs_none` |
| A table that parsed but whose offsets had moved was used as it was, and reconstruction could not see into object streams | the table is rebuilt when its offsets miss their objects; reconstruction indexes object streams and takes `/Root` from a cross-reference stream's dictionary | `PdfReaderRecoveryTests.Rebuilds_a_table_whose_offsets_no_longer_point_at_their_objects`, `Rebuilds_a_table_from_object_streams_when_the_cross_reference_stream_is_lost`, `Rebuilds_a_document_whose_catalog_lives_in_an_object_stream` |
| AESV2 with a short declared key, wrapped predictor row sizes, truncated `endstream` candidates, ignored generations | sixteen-byte AESV2 keys; 64-bit row sizes on both predictor paths; Adler-32-checked candidates, at most sixteen; a mismatched generation resolves to null | `PdfMergeEngineTests.Opens_an_aesv2_document_whose_crypt_filter_declares_a_short_key`, `PdfPredictorTests.Refuses_a_predicted_row_larger_than_the_engine_decodes`, `PdfStreamParsingTests.Scans_past_a_candidate_whose_compressed_data_is_cut_short`, `PdfReaderRecoveryTests.Resolves_a_reference_to_a_generation_the_table_does_not_list_as_null` |
| A revision appended to a file that uses cross-reference streams ended in a classic table | the revision ends in a cross-reference stream; qpdf and pyHanko accept both an edit and two signatures appended this way | `PdfIncrementalWriterTests.Appends_a_cross_reference_stream_to_a_document_that_uses_them`, `PdfDocumentSignerTests.Signs_a_document_that_uses_cross_reference_streams_with_one` |
| A merge copied the outline recursively, so a source nested about fifty thousand levels deep overflowed the stack; a looping or shared outline was walked again at every visit — a crash the `document` fuzz target found | the walk stops at 256 levels with `BookmarksTruncated`; a bookmark reached twice is copied once with `BookmarkSkipped` | `PdfMergeOutlineLimitsTests` |
| Rebuilding a table sliced the document at offsets the damaged table stated past its end, or beyond an index's range, and threw `ArgumentOutOfRangeException` — a crash the `document` fuzz target found | an offset outside the document is passed over, and the rebuild finds the catalog | `PdfReaderRecoveryTests.Rebuilds_a_table_that_states_an_offset_past_the_end_of_the_file` |
| Copying an attachment the listing reported, whose specification embeds no stream, threw `ArgumentException` — the public-corpora job's fault on `isartor-6-1-11-t01-fail-a.pdf` | it writes no bytes, matching the `ByteLength` of zero the listing reports | `PdfContentReaderTests.Copies_nothing_for_a_listed_file_that_embeds_no_stream` |
| Looking for signatures walked every path of the form's field tree, so a form whose levels each list the next twice (forty levels, 2.6 KB) never finished — a timeout the `document` fuzz target found | each field is visited once | `PdfDocumentSignatureValidatorTests.Finishes_looking_for_signatures_in_a_form_whose_levels_each_list_the_next_twice` |
| A media box whose digits overflow a double read as infinite, and the inspection, the page reader and the edit engine passed it to a constructor that refuses it — a 378-byte crash the `document` fuzz target found on the first Robustness run of this branch | a number that is not finite is unreadable, so the page is described as A4 with a remark, as one with no box is | `PdfMergeFidelityTests.Assumes_a_size_for_a_page_whose_media_box_overflows`, `PdfDocumentEditorTests.Edits_a_page_whose_media_box_overflows` |
| A hybrid-reference file read as having no pages: its classic table lists the objects it keeps in object streams as free, and the free entry hid the real one in `/XRefStm` | the stream may answer for the numbers its own section's table frees, and is read before the revision `/Prev` points at | `PdfCrossReferencePrecedenceTests.Reads_an_object_a_hybrid_file_lists_as_free_in_its_table_and_describes_in_its_stream`, `.Reads_the_stream_of_a_hybrid_section_before_the_revision_it_follows` |
| An object stream answered for numbers the table places elsewhere: an object a later revision rewrote came back stale, and one it freed came back from the dead, depending on which object was resolved first | only the numbers the table places in a stream are taken from it, and the table is consulted before any cache | `.Resolves_the_object_the_table_names_not_the_copy_an_object_stream_still_holds`, `.Does_not_bring_back_an_object_the_table_lists_as_free` |
| A page that paints forms without end — six levels of forms, each painting the next 40 times, from a 3.6 KB document — never finished reading | `PdfEngineOptions.MaxFormPaintsPerPage` (100,000) and a per-page budget of 256 MiB of decoded form content, with a per-page cache | `PdfFormBudgetTests` |
| A check box or radio button's appearance stream had no `/Resources`, which the Arlington model of PDF 1.7 and later requires | the entry is stated, empty when the button draws no text | `PdfFormEditorTests.States_resources_on_the_appearance_of_a_button_that_draws_no_text` |
| The PDF/A conversion wrote documents that broke rules its analysis never looked at: annotation flags and types, the actions of widgets, fields, bookmarks and `/Next` chains, XFA, device colour under a mismatched output intent, undefined operators, graphics-state keys | see [the section below](#the-pdfa-conversion-against-the-verapdf-corpus) and chapter 24 | `PdfAArchivalChecksTests` (32 tests, 21 of which fail on the previous analysis) |
| An elliptic-curve signature was written as the bare pair of numbers instead of the DER sequence CMS defines, and the validator expected the same form; the CAdES signing-certificate attribute lacked its inner sequence — pyHanko refused both (issue #86) | both follow their RFCs, the validator reads the DER form, and the corpus holds a file of each for pyHanko | `PdfSignatureEncodingTests` |

## Known limits

What the checks show and nothing here fixes, stated so that no claim goes further than the evidence:

| Limit | Where it shows | What a caller does |
| --- | --- | --- |
| A document that declares PDF 2.0 and draws with one of the 14 standard fonts omits `/FirstChar`, `/LastChar`, `/Widths` and `/FontDescriptor`, which PDF 2.0 withdrew the exemption from | the Arlington check, `FontType1-*-11` on `report.pdf`; accepted in `validation.yml` with the reason beside it | embed a font, or write the document as PDF 1.7 |
| The PDF/A conversion does not read every rule of ISO 19005: the Level U Unicode character-map rules (`6.2.11.7.2`), the font-program content rules over the programs it does not parse (glyph widths against the program, embedded glyph coverage and `.notdef` references over a Type 1 `/FontFile` program and an `/OpenType` wrapper — the same three rules are read for `FontFile2`, Compact Font Format (`Type1C`, `CIDFontType0C`) and Type 3 programs — plus the embedding requirement, `CharSet`/`CIDSet` completeness and TrueType cmap lookup coverage), metadata extension schemas (`6.6.2.3`), permissions dictionaries (`6.1.12`), and the values that need the program's own tables. The descriptor entries, composite-font `/Encoding`, single descendant, `/CIDSystemInfo`, `/CIDToGIDMap`, CMap embedding/UseCMap/WMode, simple-font metrics, TrueType symbolic/non-symbolic encoding and cmap table presence, rendering intents (`6.2.6`), image/form/reference/PostScript XObject entries (`6.2.8`/`6.2.9`), halftone transfer functions (`6.2.5-6`), `Separation`/`DeviceN` colorant consistency and 32-colorant limit (`6.2.4.4`, `6.1.13-9`), Type 3 operators, hexadecimal-string parity (`6.1.6`), syntax numeric/string/name bounds (`6.1.13`), `q`/`Q` nesting and page-boundary sizes are checked | the preflight measurement below, which lists the remaining clauses | judge the result with veraPDF; the library says so in `PdfAProfileWritten` |
| A source whose own output intent is not a usable ICC profile, or whose content paints in a space no intent covers, is refused rather than converted | `PdfAConversionResult.UnsatisfiedRequirements` | supply an `OutputIntent` the content was prepared for |

## Corpus readings, 2026-11-16

| Corpus | Files | Read | Refused | Fault | Crash | Timeout |
| --- | --- | --- | --- | --- | --- | --- |
| veraPDF corpus, `PDF_A-2b` and `PDF_A-4` at `bb75f4f` | 1,471 | 1,471 | 0 | 0 | 0 | 0 |
| pdf.js `test/pdfs` at `v6.4.299` | 987 | 977 | 4 | 6 | 0 | 0 |
| synthesized hostile documents, before the fixes | 4 | 0 | 0 | 3 | 1 | 0 |

The six pdf.js faults were the empty-name, upside-down glyph and date-offset defects in the fixed table;
after those fixes all six are read, as is `jpeg-selector.pdf`.

## The PDF/A conversion against the veraPDF corpus

`validate-preflight-corpus.py` converts every file of the veraPDF corpus for its profile and asks veraPDF 1.30.4
whether the result conforms. Each file breaks one clause (`-fail-`) or passes one (`-pass-`), so the answer
separates three things: a conversion that writes a file veraPDF rejects (a *false success*), one that
refuses a source that already conformed (an *over-refusal*), and one that damages a conforming source.

**Before** (`robustness.yml` on `f529b02`, 2,074 files, five profiles): 395 false successes, of which 378 were
sources meant to fail and 17 were sources that conformed — the converter damaged them, chiefly by replacing a CMYK
output intent with sRGB. By profile: 1b 48, 2b 169, 2u 9, 4 169, 3b 0.

| Clause group | False successes | What veraPDF found |
| --- | --- | --- |
| Colour: `6.1.7`, `6.2.4.x`, `6.2.5`, `6.2.10` (transparency, part 2) | 88 | chiefly `6.2.4.3-3`: DeviceCMYK used with no CMYK output intent |
| Annotations and forms: `6.3.x`, `6.4.x` | 79 | `/F` missing (`6.3.2-1`), types the profile does not list, actions on widgets and fields, XFA |
| Actions: `6.5.x`, `6.6.1`, `6.6.3` | 28 | forbidden actions along `/Next` chains and on bookmarks; named actions |
| Fonts: `6.2.10.x` (part 4), `6.2.11.x` (part 2) | 88 | not looked at |
| The rest: output intent profile `6.2.3` (18), integers beyond 32 bits `6.1.13` (15), operators `6.2.2` (15), `6.1.12` (13), `Alternates`/`OPI`/reference XObjects `6.2.7` to `6.2.9` (26), strings, metadata | 112 | not looked at, except `6.2.2` |

**After**, on the same corpus and the same veraPDF (`robustness.yml` run on `a23fdc3`, 2,074 files): 229 false
successes, of which 227 were sources meant to fail and 2 sources that conformed (`6-6-2-3-2-t01-pass-b` and
`-d`, whose metadata extension schemas the conversion rewrites). By profile: 1b 33, 2b 95, 2u 9, 4 92, 3b 0. The
remaining 229 are mostly rules the analysis does not read: fonts `6.2.11` (43) and `6.2.10` (38), colour `6.2.4`
(34), integers `6.1.13` (15), `6.1.12` (13), `6.2.8` (13).

The ten clause groups that were changed, converted and judged locally file by file (150 fail-inputs and 51
pass-inputs of `PDF_A-2b`):

| | Refused | Conforms | Still fails |
| --- | --- | --- | --- |
| Inputs meant to fail (150) | 48 | 76 | 26 |
| Inputs meant to pass (51) | 3 | 39 | **0** |

No conforming source is damaged any more, which is the defect that mattered most: a caller who archives a
document that already conformed is told so by the result, not given a file that no longer does. The 26 inputs that
still fail break `6.2.4.4-1/-2` (colorant consistency, 7), the remaining `6.2.4.3` shapes (14), and a few single rules
the analysis does not read (`6.2.2-2`, `6.2.5-6`, `6.2.6-1`, `6.5.1-1`); they are the known limits above, by
clause. The three conforming sources refused are over-refusals: their colour use is allowed by an intent or a
`Default` space the analysis does not read.

**After the next preflight slice** (the image/form/reference entries, halftone transfer functions,
`Separation`/`DeviceN` consistency and 32-colorant limit, the remaining font dictionary/CMap/TrueType encoding
rules, Type 3 operators, syntax bounds and page boundaries, on the same corpus and veraPDF): **148 false
successes**, by profile 1b 23, 2b 52, 2u 8, 4 65, 3b 0, and 0 faults/crashes/timeouts. The remaining 148 are
mostly fonts `6.2.11`/`6.2.10` (the Level U Unicode maps, glyph-program content and `.notdef`), colour `6.2.4`,
actions and annotations, metadata extension schemas and the content-stream syntax limits. The run also saw 32
over-refusals (1b 10, 2b 7, 2u 1, 4 14); the three introduced by this slice — a PDF/A-4 hex-string check on an
unreferenced object, a PDF/A-1b q/Q nesting check where part 1 has no such limit, and a TrueType cmap check that
did not accept MacRoman — were corrected, with targeted re-checks leaving the false-success count unchanged.

`robustness.yml` repeats the full measurement weekly. Its `--max-false-success` is the ratchet, set to 0, the
figure measured below: the run fails when the count of false successes rises above it. Lower it in the change
that lowers the count.

**Measured again on 2026-12-25** — veraPDF 1.30.4, the pinned corpus (`bb75f4f`), all five profiles, 2,074 files,
on a workstation. Seven slices landed before it: the 6.1.13 bounds now read what no scan of a file's bytes can
see (the decoded payload of every object stream, and the numbers of every content stream), the preflight was
recut to what the reference validator actually tests, the font-program rules were read over the programs
they used to pass over, the clauses the analysis did not read at all were read, the clauses the corpus
still had were read, the Adobe Glyph List was brought in, and the last four clauses were read.

| Profile | False successes | Over-refusals |
| --- | ---: | ---: |
| PDF/A-1b | 0 (was 17) | 4 (was 4) |
| PDF/A-2b | 0 (was 32) | 3 (was 3) |
| PDF/A-2u | 0 (was 8) | 0 (was 0) |
| PDF/A-3b | 0 (was 0) | 0 (was 0) |
| PDF/A-4 | 0 (was 41) | 8 (was 11) |
| **all five** | **0 (was 98)** | **15 (was 18)** |

No fault, crash or timeout. The ratchet above is this measurement. It came down in seven steps. The first (139)
was three rules driven by the per-part differences below: a part 1 **widget** must carry an appearance (6.9-2)
even though no other part 1 annotation must, part 1 fixes the **DeviceN** colorant limit at eight where part 2
allows thirty-two (6.1.12-9 against 6.1.13-9), and an **inline image** states a filter from ISO 32000-1's table —
LZW, Crypt, JPX and JBIG2 are outside it (6.1.10-1). The second (120) is the font-program rules over TrueType
programs: the preflight walks the text-showing operators of every page and form XObject, maps each code to a
glyph through the encoding and the program, and judges the glyphs it reaches against the program — the widths the
dictionary states against the advances the program carries (6.2.11.5-1, tolerance one thousandth of an em), a
reference to `.notdef` (6.2.11.8-1, in every rendering mode), and a glyph the program does not carry
(6.2.11.4.1-2, exempt in rendering mode 3). That took 2b from 45 to 41 and 4 from 57 to 53.

The third (98) reads the same three rules over the programs that step could not parse: the Compact Font Format
(`Type1C`, `CIDFontType0C`) and Type 3 glyph procedures. A CFF states the advance of a glyph in its charstring,
as the first operand of the first stack-clearing operator, so `CffFont` reads the charstrings INDEX, the charset
(a glyph name for a simple font, a CID for a `CIDFontType0`), the private dictionaries and that one operator —
following the subroutines, because a stem may be stated inside one. A Type 3 glyph is a content stream, and its
width is the first operand of the `d0` or `d1` the procedure opens with. A code the encoding names no glyph at
all is read as the `.notdef` a renderer paints, which is what the reference validator reads it as. That took 1b
from 18 to 17, 2b from 41 to 32 and 4 from 53 to 41, and it is the first slice that reads Type 1 and `MMType1`
fonts at all: the glyph walk used to pass over them. An attempt at `/CharSet` completeness (6.2.11.4.2-1) was
reverted — the reference validator accepts a subset whose entry omits a glyph the charset names (1b
`6-3-5-t02-pass-b`), so the rule refused a conforming file.

The fourth (23) reads the clauses the analysis had never tested, each measured against the reference validator's
own answer for its corpus file. The **embedding requirement** (6.2.11.4.1-1, part 1's 6.3.4-1) follows the
text-showing operators now: a font a page or form *paints* with has to carry its program, one whose text is
shown in rendering mode 3 does not (the corpus carries that pair: `6-2-10-4-1-t01-pass-a` against `-fail-a`),
and a `/FontFile3` that resolves to `null` carries none. A **form XObject that states `/Subtype2 /PS` or `/PS`**
is refused where content *paints* it, not where a resource dictionary lists it — the part 1 corpus carries the
same form unpainted in a conforming file. **Named resources** (6.2.2-2/-3) are checked where a content stream or
a Type 3 glyph procedure uses them, and a form that uses one without `/Resources` of its own is refused. An
**output intent's profile** must be a printer or monitor profile in a device space (6.2.3-1, part 1's 6.2.2-1),
an `ICCBased` stream's `/N` must agree with the profile's data colour space (6.2.3.2-2), and part 4 refuses an
ICCBased CMYK space that is a copy of the intent's or the blending space's profile (6.2.4.2-3) — where two
profiles that differ only in the identifier at offset 84 are one profile if either identifier is zero, which
the corpus states as `6-2-4-2-t03-fail-e` (identifier zero against calculated) and `-pass-d` (one byte of a
stated identifier apart). **Rendering intents** on an image or an inline image are read (6.2.6-1), **overprint
mode 1** is tracked through `q`/`Q` and the graphics state and judged on what an operator paints (6.2.4.2-2),
and **DeviceRGB/DeviceCMYK inside Type 3 glyph procedures** are judged as a page's content is (6.2.4.3-2/-3).
Two small parsers feed the rest: `PdfCidMap` reads an embedded CMap (the CID limit of 6.1.13-10 and the CID of
every code, which the `/CIDSet` rules of 6.3.5-3 and 6.2.11.4.2-2 need) and `PdfToUnicodeMap` reads a
`ToUnicode` map (a value of zero or a byte order mark, 6.2.11.7.2-2); `Jp2Header` reads the JPEG 2000 boxes
(6.2.8.3-1..5); font and colorant names are checked as UTF-8 (6.1.8-1); and the content scanner now reports a
real beyond part 1's ±32767, a string beyond the profile's limit, and a hexadecimal string with an odd count or
a non-hex character. Part 4's own clauses came with them: `/PresSteps` (6.11-2), `/HTO` (6.2.5-3), the keys of
an additional-actions dictionary (6.6.3-1), `LZWDecode` as a filter (6.1.6.2-1) and the `/F`, `/UF` and MIME
type of an embedded file (6.9-1/-2).

The fifth (13) is the same reading applied to the files that were left, each again checked against the reference
validator's own answer. **A Type 3 glyph procedure uses the resources of its font** and never the page's: the
corpus carries `6-2-2-t02-pass-e` and `-fail-a`, whose pages are alike and whose procedures differ in one thing —
the passing one states `/Resources` on the procedure stream itself, which the reference validator reads as the
resources of that procedure. **A page's own output intent** is the one its content is judged by, where part 4
lets a page state one (`6-2-4-3-t04-fail-n` states a CMYK intent on its page while the document states none, so
the DeviceRGB of its form has no RGB intent to lean on). An **ICCBased CMYK space inside the alternate of a
`Separation` or `DeviceN`** is judged as the painted space it is (6.2.4.2-3 on `6-2-4-4-t01-fail-i/-j`, whose
alternate is a copy of the blending profile). An **`ActualText` value** may not state a Private Use Area code
point (part 4's 6.2.10.8-1), read from the property list a `BDC` writes in the stream or names in the resources
(6-2-10-8-t01-fail-b against `-pass-b`). An **embedded file of part 4** has to be a document of ISO 19005-1, -2
or -4 itself (6.9-3): the analysis reads the bytes the file holds, states the header and the binary comment the
parts require (6.1.2-1/-2, which the writer states for the top-level document and cannot state for a file it
copies) and runs the analysis on those bytes, so a text file conforms to none of the parts
(`6-9-t03-fail-a`) and neither does a PDF whose binary comment is four letters (`-fail-b`). And a **code a
non-symbolic TrueType font's encoding leaves unmapped** reaches `.notdef` (6.2.11.8-1, part 4's 6.2.10.9-1),
where a symbolic font's code is left to its program's own character map — a first reading that treated every
unmapped code as `.notdef` refused six conforming part 4 files whose symbolic subsets paint the code 1, and the
descriptor's symbolic flag is what separates them from `6-2-11-8-t01-fail-b`.

The sixth (4) brings in the **Adobe Glyph List** (`PdfGlyphList`, generated from `glyphlist.txt` and
`zapfdingbats.txt` of `adobe-type-tools/agl-aglfn` under the BSD-3-Clause licence the `NOTICE` file repeats) and
with it the three clauses that read a glyph name. **Level U's mapping half** (6.2.11.7.2-1) asks a font without
a `/ToUnicode` map to give every code a Unicode value anyway: through the names its encoding gives, its
`/Differences`, or the clear-text header of the Type 1 program it embeds, each read as the characters the list
says the name stands for. The five 2u files fail because no mechanism is left — a `Differences` name the list
does not hold, a Type 3 font whose glyph names are its own, an `Identity-H` font with no map, a symbolic
TrueType program whose character map names glyphs and not characters — while what this library cannot read is
not refused: `MacExpertEncoding`, a code the header leaves unnamed, and a composite font whose CMap names a
character collection. A **Type 1 subset's `/CharSet`** (part 1's 6.3.5-2, part 2's 6.2.11.4.2-1) has to list the
glyphs the page paints; the reference validator reads the glyphs the content uses, which the corpus states with
`6-3-5-t02-pass-b` (an entry that omits `x`, which its program has and its page does not paint) beside
`-fail-c` (an entry that lists only `/space` while the page paints fourteen glyphs). A non-symbolic TrueType
font's **`/Differences` names** have to be ones the list holds (6.2.11.6-2, part 4's 6.2.10.6-2:
`6-2-11-6-t02-fail-d` names `/grav`). And the list is what a name reads as everywhere the library resolves one,
so `parenlefttp` and `eacute.sc` now read as the characters they name instead of as nothing.

Part 4 has no mapping requirement to match: its 6.2.10.7-1 judges the values a `/ToUnicode` map states and asks
for none, and its corpus carries Type 3 fonts whose glyph names are their own — a reading that applied the 2u
clause to part 4 refused five conforming part 4 files before the profile was told apart.

The seventh (0) reads the last four. A **string that stops inside a two-byte code** reads as the reference
validator reads it: the bytes the string does not state are `0xFF`, so `(#)` under `Identity-H` is the code
`0x23FF`, and its CID 9215 is one the program of 4,998 glyphs carries nothing for (2b `6-2-11-4-1-t02-fail-e`
and its part 4 twin). An **extension schema** a source's packet declares is carried into the packet a profile
writes when a packet the writer keeps — a page's own — states a property of it, written fresh around the schema
entries that are kept: `6-6-2-3-2-t01-pass-b/-d` state a page property whose schema only the document's packet
declares, while `6-6-2-3-3-t01..t04-fail-*` and `6-7-8-t05..t07-fail-a` are documents whose malformed
declaration nothing else uses and which the writer drops with the packet it replaces. Parts 1 and 4 carry none:
part 1 judges the declaration's own form (6.7.8) and part 4 does not read it.

The over-refusals that went were clauses the preflight read more strictly than the profile states, each checked
against the rule text in `veraPDF-validation-profiles` and against the corpus file that passes:

* **Part 1 states no appearance requirement for annotations** — and does for a form field's widget (6.9-2).
  ISO 19005-1 6.5.3 asks what a stated appearance looks like; part 2's 6.3.3-1 requires one on every annotation
  that draws.
* **The appearance requirement has its own exceptions** (6.3.3-1): a zero-size rectangle (the corpus carries it
  on a signature widget), a Popup, a Link, and — part 4 — a Projection.
* **Part 1's implementation limits differ** (6.1.12): reals within ±32767 (not ±3.403 × 10^38), strings 65535
  bytes (not 32767), and no floor on a non-zero real.
* **An alpha is opaque to within one part in a million** (part 1's 6.4-5/-6 test `|CA − 1| < 1e-6`), so a graphics
  state that states 0.9999999 is not a faded one.
* **`/CIDToGIDMap` may be omitted by a part 1 CIDFontType2** — part 2's 6.2.11.3.2-1 asks an *embedded*
  CIDFontType2 for it; part 1 does not.
* **A form XObject that states `/Subtype2 /PS` is refused where content paints it**, in every part that names the
  rule (part 1's 6.2.5-1, part 2's 6.2.9.1-1): the part 1 corpus carries the same form unpainted in a conforming
  file (`6-2-5-t02-pass-a`) and painted in the failing one.
* **`/Subtype /PS` is the PostScript XObject the rules name**, in both parts.
* **Device-space defaults are inherited**: an image or form with no `/Resources` of its own is painted under the
  page's, so a `/DefaultCMYK` in the page's resources makes DeviceCMYK legal where the analysis used to lose it —
  while a name such an image or form *uses* is still refused for want of a `/Resources` of its own (6.2.2-2).
* **Part 4 allows what its whitelist lists**: a bookmark's `JavaScript` action (part 4's 6.6.1-1 lists it where
  parts 1 to 3 do not) and embedded files (6.9), which the analysis used to refuse by testing the list of
  actions and the presence of an attachment against parts 1 to 3.

The false successes that went are six rules the preflight did not test: a rewritten document that carries a
**digital signature** cannot conform to part 2's 6.4.3-1 (the digest covers the whole file and a rewrite changes
those bytes), an **action type no part lists** (the rule is a whitelist; the corpus carries `/NOP`), an
**additional-actions dictionary** on the catalog or the page (6.5.2-1/-2, whatever it holds), an **appearance
dictionary with a `/D` or `/R`** entry (6.3.3-2), a **button whose normal appearance is a single stream**
(6.3.3-3), and the 6.1.13 bounds of the **object streams and content streams** above.

Nothing in the corpus is left: the preflight's answer and the reference validator's agree on all 2,074 files.
What the analysis still does not read is stated rather than implied — the Unicode value a character
collection's own table gives a CID, so a composite font with a CMap that names one and no `/ToUnicode` map is
left unjudged, and a schema declaration's own soundness, which the writer carries or drops as the packet that
uses it needs it.

Of the 15 over-refusals that remain, two shapes account for most: a document that already conforms but cannot be
rewritten into a conforming file (a signed part 2 document whose digest covers the whole file, and an object no
reference reaches that states an odd hexadecimal string), and a resource the analysis reads although the page's
content never paints it (an unpainted form holding an undefined operator, or one painting in DeviceCMYK under a
matching output intent, which the reference validator allows for any intent). An attempt at reachability —
checking only the XObjects a `Do` operator names — fixed five of the second shape and turned three `-fail-`
files into false successes (`/Subtype2 /PS` and `/CIDToGIDMap` among them), so it was reverted: the analysis
stays on the conservative side, because a false success is the defect class that matters.

## How the checks were calibrated

A check that never fails proves nothing, so each was shown to fail on purpose before it was trusted:

- **Rendering.** A plain pixel difference is mostly anti-aliasing: on the example output it reaches 1.4% of a
  page while a page with all its annotations dropped differs by 0.6%, so a threshold on it cannot separate
  the two. The comparison uses two measures instead: solid regions (the difference mask eroded by a 5 x 5
  minimum filter, which removes edge noise) and total darkness. At 96 dpi every agreeing page stays at 0
  solid pixels and at most 9.3% darkness; dropping the annotations of `annotated.pdf` gives 676 solid pixels
  and 50% darkness, and a missing watermark 53% darkness. The thresholds are 200 pixels and 20%. PDFium is
  given its form environment (`init_forms`) because without it it does not draw widgets, which first showed
  up as a false disagreement on the form pages.
- **Fonts.** Raising one width in a `/W` array by 50 units is reported as `CID 1: /W says 368, the program's
  advance is 317.9`.
- **Encryption.** pypdf answers a wrong password on a document with an empty user password with
  `NOT_DECRYPTED`, the same for a file qpdf encrypted, so the check expects that rather than a user open.
- **Incremental.** The `appends-only` check flags a revision that redeclares none of the earlier objects; a
  change to a page has to redeclare the page or the tree that points at it.
- **Robustness.** The four synthesized documents each produce the outcome named above, and a file listed as
  known that is read cleanly fails the run.
- **JPEG 2000 fixtures.** Removing one `*.expected.bin` fails with "`… is missing, so there is no reading to
  compare with`"; flipping one byte of another reports "1 differ, worst 1 level(s)" and is refused as above the
  0 a reversible fixture allows; an empty folder fails with "holds no codestream, so nothing was asked"; and
  `--require-openjpeg` on a machine without the tool refuses to fall back. All four were run before the check
  was trusted.
- **Fuzzing.** The JPEG selector input reproduces on the instrumented build through SharpFuzz's single-run
  path (`SCPDF_FUZZ_TARGET=dct dotnet SharpCorePDF.Validation.dll <file>`), with the stack ending in
  `JpegDecoder.DecodeBlock`; the seeds of `document`, `dct` and `ccitt` run clean.

## What runs where

On a Windows workstation the checks that need only Python, Node, .NET and a portable JRE run in a minute or
two, and veraPDF installs without a system change (`jdk-17` and `verapdf-greenfield-1.30.4` unpacked into a
scratch directory), which is how the per-clause measurement above was taken file by file. Two things do not run
there: libFuzzer, which needs Linux, and the Arlington service, which needs a Docker daemon. Both run in
`robustness.yml` and `validation.yml`, where the Arlington check is blocking and its accepted rules are listed
beside the step with the reason for each.
