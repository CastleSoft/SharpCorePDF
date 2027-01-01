# What the test suite covers — inventory and duplication record

This is the per-area inventory the maintenance plan asked for before any test was removed (P9). It
answers two questions: what the 173 files under `tests/SharpCorePDF.Tests` hold, and whether any of it is
duplication worth pruning. The second answer is no, and this record says how that was checked, so a later
pass can be held to the same reading rather than to a feeling.

Recorded for the 1.15.0 release: 2027-01-01, `Release`, 2,072 tests executed on each of `net10.0` and `net11.0`.
The SonarCloud code-quality refactoring folded into 1.15.0 adds no tests and leaves the inventory unchanged.

## How the numbers were taken

```powershell
python .\docs\tools\test-inventory.py
```

The script reads `tests/SharpCorePDF.Tests/**/*.cs` (bin and obj excluded) and prints the files, the
partial-class families, the method names that occur in more than one file, and three pruning candidates:
a repeated `[InlineData]` within one theory, two tests with the same body, and a test with no assertion.
It reads attributes and braces rather than a syntax tree, so a hit is a prompt to open the file, not a
verdict — the run below shows why that distinction matters.

## The shape of the suite

| Measure | Value |
| --- | --- |
| Test files | 173 |
| Test methods | 1,583 (1,444 `[Fact]`, 139 `[Theory]`) |
| `[InlineData]` cases | 610 |
| Cases fed by `[MemberData]`/`[ClassData]` | 18, from three theories |
| Executable tests per target framework | 2,072 |
| Helper and fixture files with no tests | 9 |

The 2,072 is 1,444 facts + 610 inline cases + 18 member-data cases. The same count runs on `net10.0` and
`net11.0`. An `[InlineData]` whose argument contains a `]` is one case; the script's earlier pattern
dropped those, and it counts every attribute now. The nine helper files — `PdfContentFixtures`,
`SigningFixtures`, `TestAssets`, `PdfBuilder`, `TestPng`, `TestGif`, `TestBmp`, `TestJpeg` and `TestLzw` —
hold no tests and are outside the count.

## Where the tests are

The suite is split by concern into partial-class families rather than one file per class. The families
with the most tests:

| Family | Test methods |
| --- | ---: |
| `PdfContentReader` | 131 |
| `PdfDocumentBuilder` | 112 |
| `PdfAArchivalChecks` | 86 |
| `PdfDocumentEditor` | 75 |
| `PdfLayoutReader` | 50 |
| `PdfImageFilter` | 46 |
| `PdfReportStreaming` | 45 |
| `PdfStreamingDocumentWriter` | 42 |
| `PdfReportLayout` | 40 |
| `PdfReportComposition` | 37 |
| `PdfSeekBasedReader` | 34 |
| `PdfA` | 32 |
| `PdfReportFlow` | 32 |
| `PdfJpxFilter` | 28 |
| `PdfJbig2Filter` | 27 |
| `PdfMergeEngine` | 26 |
| `PdfPageCanvas` | 25 |

The remaining 740 methods are spread over the smaller families — the filters, the parser, encryption and
signing, the form editor, the metadata and diagnostics surfaces, and the JPX and JBIG2 slices beside
`PdfJpxFilter` and `PdfJbig2Filter`.

## The duplication that is not there

Each candidate the plan named, and what the run found:

* **A repeated `[InlineData]` within one theory — none.** The one apparent repeat is
  `PdfLayoutExportTests`, where `PdfLayoutFormat.Alto`, `PageXml`, `Hocr` and `SvgText` each appear four
  times. They are four theories — `Exports_alto_pagexml_hocr_and_svg`,
  `Writes_a_page_element_for_a_page_with_no_text`, `Writes_the_same_bytes_for_the_same_input` and
  `Escapes_text_that_looks_like_markup` — each asserting a different property over the same four formats.
  Counting per method rather than per file is what separates those from a duplicate.
* **Two tests with the same body — one candidate, kept.** `PdfJbig2FilterTests` holds
  `Reports_a_text_region_shorter_than_its_header_as_damage` and
  `Reports_a_refinement_region_shorter_than_its_header_as_damage`, whose bodies are the same because both
  compose one segment type too short for its header and assert the page is refused as damage. They are two
  theories over disjoint segment-type ranges — 4 and 6 for a text region, 40, 42 and 43 for a refinement —
  and a shared helper would hide which range each names; the extractor compares the body, not the types it
  covers.
* **A test that asserts nothing — none.** The first reading reported eight, and all eight were
  expression-bodied tests (`=> Assert.Throws<…>(…)`) whose object initializer or interpolated string was
  read as a block body. The extractor now skips the parameter list and reads an expression body to its
  semicolon; the corrected run reports none.
* **The same method name in more than one file — 16, all deliberate.** They are contract-parity tests
  over different types, not copies:

| Method | Files | Why both stay |
| --- | --- | --- |
| `Has_the_documented_defaults` | `MergeOutputOptionsTests`, `PdfEngineOptionsTests` | two options records |
| `Measures_a_bitmap_above_the_budget_without_keeping_it` | `PdfCcittFilterTests`, `PdfJbig2FilterTests` | one budget contract over two decoders |
| `Parses_the_notation` | `PageRangeTests`, `PageSelectionTests` | two parsers with different signatures |
| `Reads_a_composite_font_through_its_ToUnicode_map` | content reader text, layout reader letters | the content and layout read surfaces |
| `Refuses_a_destination_that_cannot_be_written` | signer, layout export, merger service | three writers |
| `Refuses_a_missing_argument` | the two extension APIs | `PdfContentReaderExtensions` and `PdfMergerExtensions` |
| `Refuses_a_missing_destination` | `PdfContainerTests`, `PdfOutputBufferTests` | container and output buffer |
| `Refuses_a_null_source` | `PdfDiagnoserTests`, `PdfFontInspectorTests` | diagnoser and font inspector |
| `Refuses_a_page_number_below_one` | `PageRangeTests`, `PdfObjectInspectorTests` | page range and object inspector |
| `Refuses_bytes_that_are_not_a_document` | `PdfObjectInspectorTests`, `PdfReaderRecoveryTests` | inspector and reader recovery |
| `Refuses_text_that_is_not_a_selection` | `MergePlanTests`, `PageSelectionTests` | plan and selection |
| `Slow_destination_applies_backpressure_with_bounded_writes` | `PdfReportStreamingTests.Failure`, `PdfStreamingDocumentWriterTests.Failure` | the report renderer and the fixed-position writer share the backpressure contract |
| `Truncates_a_file_that_is_already_there` | content save, merger extensions | two file-writing extensions |
| `Uses_the_jfif_density_of_a_jpeg_for_its_natural_size` | the builder (async), `PdfImageTests` (sync) | two APIs over one decoder |
| `Uses_the_pixels_per_metre_of_a_bmp_for_its_natural_size` | the same two APIs | the same |
| `Writes_the_same_bytes_for_the_same_input` | builder, editor, layout export, merge engine | determinism of four writers |

## The decision: no test is removed

Nothing in the inventory justifies a deletion. A test is a pinned behaviour; removing one lowers what
the suite would notice, and the structural evidence above says there is nothing redundant to lower it by.
`docs/mutation-testing.md` is the harness that would show the cost if there were: a scoped Stryker run
over the `src/` area a candidate covers, with the score unchanged after the removal. A deletion that needs
a new test to stay green is a rewrite, not a prune.

The rule for a later pass is therefore two steps: re-run `docs/tools/test-inventory.py`, and for any
candidate it raises, keep the test unless a scoped mutation reading shows the score holds without it.
