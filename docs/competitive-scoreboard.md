# Competitive scoreboard

**Purpose**: turn "come close to or beat PdfPig / PDFsharp / OpenNetPDF" into measured evidence, not a slogan.
**Harness**: `benchmarks/SharpCorePDF.Competitive` (separate solution; never part of `SharpCorePDF.slnx`).
**Latest local report** (gitignored): `artifacts/competitive/report.md` and `results.json`.
**Public report**: [SharpCorePDF 1.14.0 vs OpenNetPDF 0.1.0](comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md)
(historical 1.14.0 release report). The renewed 1.15.0-engine OpenNetPDF 0.1.0 comparison is in
[Large-file low-memory reading](#large-file-low-memory-reading-epic-70-2027-01-01) below and `docs/measurements.md` §24.

## What this is, and is not

This scoreboard is **capability- and workload-specific**. It does not declare a single overall winner.
It never treats PdfPig, PDFsharp or OpenNetPDF as ground truth. Correctness uses the repository's
human-labelled parity fixtures; independent validators (`qpdf` via `docs/tools/validate-pdf.py`) check
captured writer output. Competitor packages stay out of shipped packages and out of the unit-test
project. Read `benchmarks/SharpCorePDF.Competitive/THIRD-PARTY.md` before redistributing the harness:
PdfPig is Apache-2.0; PDFsharp 6.5 is AGPL-or-commercial and the harness selects the AGPL option only
for that isolated project; OpenNetPdf 0.1.0 is MIT and has no transitive dependencies.

Pinned subjects for the current methodology:

| Engine | Pin | Role |
| --- | --- | --- |
| SharpCorePDF | repository commit under test | product under measurement |
| PdfPig | NuGet `0.1.16` | reading and layout comparison; limited creation/merge |
| PDFsharp | NuGet `6.5.1` | creation and merge comparison; no text-extraction adapter |
| OpenNetPDF | NuGet `OpenNetPdf` `0.1.0` | reading/preview/extract, creation and `ImportPages` comparison; `OpenNetPdf.Layout` 0.1.0 is not referenced because the harness has no cross-engine report-layout scenario |

## How to run

```powershell
dotnet restore .\benchmarks\SharpCorePDF.Competitive.slnx
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\competitive --warmups 2 --iterations 5 --capture

# Optional local corpus only — nothing is downloaded by the harness. Write the SHA-256 lock once
# after reviewing the folder, then run against it: a byte that changed is reported as LockMismatch and
# no engine opens that file.
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --skip-performance --robustness <folder> --robustness-lock <manifest.json> --write-robustness-lock
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --skip-performance --robustness <folder> --robustness-lock <manifest.json> --robustness-limit 50
```

Useful switches: `--skip-correctness`, `--skip-performance`, `--warmups`, `--iterations`,
`--capture` (one unmeasured create/merge PDF per writer), `--robustness <folder>`,
`--robustness-lock <manifest.json>`, `--write-robustness-lock`.
`--engine <name>` measures one adapter in a process of its own.

For a number that goes into release notes, run each engine in its own process under server GC, then
read the two reports side by side:

```powershell
$env:DOTNET_gcServer = '1'
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- --output artifacts\cite-sc  `
  --warmups 2 --iterations 5 --skip-correctness --engine SharpCorePDF
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- --output artifacts\cite-pig `
  --warmups 2 --iterations 5 --skip-correctness --engine PdfPig
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- --output artifacts\cite-net `
  --warmups 2 --iterations 5 --skip-correctness --engine OpenNetPDF
```

Run correctness separately (or without `--skip-correctness`) to score the labelled corpus. OpenNetPDF
0.1.0 is reported as `n/a` on that corpus for the refusals recorded below rather than scored against a
different document.

## Large-file low-memory reading (epic #70, 2027-01-01)

The 1.14.0 comparison report measured SharpCorePDF's lazy path at 216,104 B for inspect and
281,200 / 281,064 B for selected-page text on its 500/560 MiB fixtures against OpenNetPDF 0.1.0's
82.7 KB lazy inspect and ~237 KB lazy text. Issue #73 found the dominant lazy allocation was rented
64 KiB page-cache arrays that were never returned to `ArrayPool<byte>.Shared`; disposing the reader at
the end of each operation returns them.

Same-machine profile on 2027-01-01, .NET 11.0.1, Arm64, 18 logical cores, workstation GC, deterministic
2-page Lato TrueType sentinel fixtures padded to 500 MiB (524,288,000 B, SHA-256 `D5B3E8BD...8917F9`)
and 560 MiB (587,202,560 B, SHA-256 `3D986EBA...5C631D`):

| SharpCorePDF lazy path | Before (1.14.0 engine) | After #73 | Budget |
| --- | ---: | ---: | ---: |
| open + inspect (public API) | 217,416 B | **20,760 B** | ≤150 KiB |
| selected-page text, page 1 | 273,080 B | **76,424 B** | ≤250 KiB |
| selected-page text, last page | 272,944 B | **76,288 B** | ≤250 KiB |

Both fixtures show the same allocations. The first open in a fresh process still rents the shared pool's
64 KiB pages once; after that each open returns and reuses them. Measured managed allocation only:
RSS/native heap, warm page cache and timing noise are not part of these budgets. The fixture differs from
the ABeeZee fixture in the 1.14.0 report, so use these as same-fixture before/after rows; the head-to-head
OpenNetPDF rows from the #76 harness are recorded below. Full stage rows and caveats are
in `docs/measurements.md` §15.

### Full-read materialization and bounded backing (issue #75, 2027-01-01)

`PdfByteReader` now reads a known-length source directly into one exact array (no rented intermediate copy
and no large buffer parked in the shared pool), gathers unknown-length streams in bounded 1 MiB chunks,
attaches uniform `PdfLimitInfo` metadata (and legacy `LimitName`/`LimitValue` keys) to `MaxSourceBytes` refusals, and lets legacy incremental edits stream
prior bytes through the lazy path when selected. On the deterministic 100 MiB sentinel fixture
(104,857,600 B, SHA-256 `C8DB2AFE...84E835`, .NET 11.0.1, Arm64, workstation GC, `--full-read-backing`):

| Backing | Managed allocated | × input | Wall |
| --- | ---: | ---: | ---: |
| `File.ReadAllBytes` | 104,859,336 B | 1.00 | 11.0 ms |
| default full-read inspect (`byte[]`, direct exact read) | 104,879,328 B | 1.00 | 197.1 ms |
| `ReadWithBytesAsync` (`byte[]` contract) | 104,878,704 B | 1.00 | 205.8 ms |
| windowed positioned reads (`UseSeekBasedRead`, product lazy path) | **20,928 B** | 0.0002 | 3.96 ms |
| segmented pooled scan prototype | 2,400 B | 0.00002 | 9.92 ms |
| BCL memory-mapped scan prototype | 2,536 B | 0.00002 | 83.11 ms |

On the 500 MiB fixture, a cold `PdfByteReader.ReadAllAsync` fell from 1,061,195,856 B (~2.02×, with a
536,870,912 B rented buffer retained in the pool) to 524,315,944 B (~1.00005×); a 560 MiB default full-read
refusal reports `LimitName=MaxSourceBytes` and `LimitValue=536870912`. Segmented/mapped prototypes are not
shipped: the random-access parser needs contiguous offsets and the mapped scan was slower. See
`docs/measurements.md` §23 and `docs/adr/0017-full-read-materialization-and-bounded-backing.md` for the
decision and caveats (managed-only, warm page cache, prototypes parse nothing).

### OpenNetPDF 0.1.0 head-to-head (issue #76, 2027-01-01)

The competitive harness now has a deterministic `--large-files` leg on the same two-page Lato TrueType
sentinel document (11,755 B, SHA-256 `0D58A428...A4F116D`) padded with 81-byte comment lines before
`startxref` to 100 MiB (104,857,600 B, `C8DB2AFE...84E835`), 500 MiB (524,288,000 B, `D5B3E8BD...8917F9`)
and 560 MiB (587,202,560 B, `3D986EBA...5C631D`). First page contains `FIRST-PAGE-SENTINEL`, last page
`LAST-PAGE-SENTINEL`. Measured on 2027-01-01, Windows 10.0.28000 Arm64, 18 logical processors, workstation
GC (`ServerGarbageCollection=false`), invariant globalization, .NET 10.0.16 (harness targets `net10.0`):
SharpCorePDF `1.14.0+87483cdb16fe28bad16ec7268c99f4cc5888c491`, OpenNetPDF `0.1.0+f678cb35991fa00094b807d7b281a7b67a7ccc9e`
(NuGet `OpenNetPdf` 0.1.0, isolated `packages.lock.json`).

SharpCorePDF rows use warmups 1 / measured iterations 2; OpenNetPDF moved to single-sample rows
(warmups 0 / iterations 1) because its parser rescans every padded comment line on each operation and its
500/560 MiB full/lazy text rows take 40-46 s each. Wall times are therefore informational and
fixture-specific, not gated; managed allocation is the stable comparison. The OS page cache was warmed by
fixture hashing and repeated operations. Exact commands (the scheduled workflow runs the cheaper 100 MiB
row with both engines together):

```powershell
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --large-files --large-file-sizes 100,500,560 --engine SharpCorePDF `
  --warmups 1 --iterations 2 --output artifacts\large-files\sharp
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --large-files --large-file-sizes 100,500,560 --engine OpenNetPDF `
  --warmups 0 --iterations 1 --output artifacts\large-files\opennet
```

**Default-limit behaviour, no options raised** (milliseconds / median allocated bytes):

| Operation | 100 MiB | 500 MiB | 560 MiB |
| --- | ---: | ---: | ---: |
| SharpCorePDF full inspect (default 512 MiB `MaxSourceBytes`) | 1,718.57 / 104,882,400 B | 8,431.44 / 524,310,236 B | Refused `PdfSourceFormatException`: `LimitName=MaxSourceBytes`, `LimitValue=536,870,912` |
| SharpCorePDF full text, page 1 | 1,671.43 / 104,934,608 B | 7,287.39 / 524,371,104 B | Refused, same limit |
| SharpCorePDF full text, last page | 1,432.10 / 104,934,064 B | 7,623.91 / 524,364,392 B | Refused, same limit |
| OpenNetPDF preview/lazy/full inspect (default 256 MiB `MaxInputBytes`) | Refused `ResourceLimitExceeded (MaxWorkPerOperation)` | Refused `ResourceLimitExceeded (MaxInputBytes)` | Refused `ResourceLimitExceeded (MaxInputBytes)` |

For 100/500 MiB the 512 MiB default does not bind, so the default full rows above are also the full-path
comparison; the 560 MiB full-path rows need raised limits and are in the raised table below.

**Lazy/automatic and raised selected-page rows** (OpenNetPDF rows use raised `MaxInputBytes=1 GiB`, raised
work/lifetime/extraction limits and a five-minute deadline; millisecond / median allocated bytes):

| Operation | 100 MiB | 500 MiB | 560 MiB |
| --- | ---: | ---: | ---: |
| SharpCorePDF lazy inspect (`UseSeekBasedRead=true`) | 5.36 / 22,624 B | 3.60 / 22,692 B | 3.87 / 22,176 B |
| SharpCorePDF automatic inspect (`UseAutomaticSeekBasedRead=true`) | 5.13 / 22,176 B | 3.52 / 22,176 B | 3.95 / 22,176 B |
| SharpCorePDF lazy text, page 1 | 4.81 / 78,568 B | 3.67 / 78,416 B | 3.94 / 78,336 B |
| SharpCorePDF lazy text, last page | 4.81 / 78,432 B | 3.53 / 78,200 B | 4.02 / 78,200 B |
| OpenNetPDF preview inspect (raised) | 531.47 / 86,576 B | 2,690.49 / 85,952 B | 3,293.47 / 85,952 B |
| OpenNetPDF lazy inspect (raised) | 3,708.16 / 82,960 B | 19,458.87 / 82,960 B | 21,371.96 / 82,960 B |
| OpenNetPDF lazy text, page 1 (raised) | 4,724.07 / 250,136 B | 19,888.86 / 249,896 B | 22,247.98 / 249,920 B |
| OpenNetPDF lazy text, last page (raised) | 4,005.47 / 249,728 B | 19,027.11 / 249,728 B | 21,866.90 / 249,752 B |

**Full-path raised-limit comparison** (SharpCorePDF 560 MiB rows were refused by default; OpenNetPDF
raised full rows across all sizes; millisecond / median allocated bytes):

| Operation | 100 MiB | 500 MiB | 560 MiB |
| --- | ---: | ---: | ---: |
| SharpCorePDF full inspect (`MaxSourceBytes=1 GiB`) | default row 1,718.57 / 104,882,400 B | default row 8,431.44 / 524,310,236 B | 10,341.23 / 587,225,532 B |
| SharpCorePDF full text, page 1 (`MaxSourceBytes=1 GiB`) | default row 1,671.43 / 104,934,608 B | default row 7,287.39 / 524,371,104 B | 8,273.50 / 587,279,368 B |
| SharpCorePDF full text, last page (`MaxSourceBytes=1 GiB`) | default row 1,432.10 / 104,934,064 B | default row 7,623.91 / 524,364,392 B | 8,540.66 / 587,280,816 B |
| OpenNetPDF full inspect (raised) | 3,786.14 / 151,352 B | 19,022.78 / 149,896 B | 21,454.72 / 149,896 B |
| OpenNetPDF full text, page 1 (raised) | 7,869.30 / 372,464 B | 40,514.39 / 353,640 B | 44,983.04 / 354,312 B |
| OpenNetPDF full text, last page (raised) | 8,185.45 / 354,144 B | 40,175.10 / 354,144 B | 45,607.58 / 354,144 B |

Reading these rows honestly:

- **The lazy reading gap is closed on allocation.** SharpCorePDF lazy/automatic allocations are flat across
  100/500/560 MiB at ~22 KB for inspect (the #73 profile's 20,760 B plus the public service wrapper) and
  ~78 KB for selected-page text (vs 76,288-76,424 B in the direct #73 profile). OpenNetPDF is ~86 KB
  preview / ~83 KB lazy inspect and ~250 KB lazy text, so SharpCorePDF now allocates ~3.8x less on inspect
  and ~3.2x less on lazy text; the 1.14.0 report had SharpCorePDF 2.6-2.8x above OpenNetPDF. Both engines
  stay flat as the file grows.
- **SharpCorePDF's full path still materialises the file by contract:** ~104.9 MB at 100 MiB, ~524.4 MB at
  500 MiB, ~587.3 MB at 560 MiB, and the 560 MiB default refusal is explicit. OpenNetPDF's full `Open`
  stays ~150 KB on all three because it parses/indexes rather than copying the source to a `byte[]`; it
  still refuses all three at defaults (100 MiB on `MaxWorkPerOperation`, 500/560 MiB on `MaxInputBytes`)
  until limits are raised.
- **Wall times here are dominated by the fixture's 81-byte comment padding.** OpenNetPDF appears to scan
  every padded comment line on each operation, giving 0.5-3.3 s preview, 3.7-21.5 s lazy/full open and
  4-46 s text on this shape, whereas SharpCorePDF's lazy path seeks to the trailer and reads only the
  selected pages in 3.5-5.4 ms. That is not a general claim about OpenNetPDF on realistic large PDFs (the
  1.14.0 ABeeZee fixture recorded 0.12-0.19 ms preview/lazy); it is the measured behaviour on this
  deterministic fixture. Allocation and correctness are the comparison to carry forward.
- **Correctness/work:** every completed row reports `pages=2` (inspect) or `sentinel=present` (text);
  SharpCorePDF extracts 72/71 characters and OpenNetPDF 70/69 on first/last page with its own text
  shaping, and both contain the sentinel; SharpCorePDF reports 0 warnings; no `Error` rows.
- **Regression gates:** `PdfSeekBasedReaderTests.Budgets.cs` holds lazy inspect/automatic inspect to
  150 KiB and selected-page text to 250 KiB on 500/560 MiB on every test leg. A temporary 1 MiB allocation
  injected into the lazy reader made both fixture cases fail (1,064,816 B > 153,600 B) and was reverted, so
  the gate catches a real allocation regression without timing noise. `docs/tools/check-large-file-budgets.py`
  checks the harness JSON (and `--self-test` fails inflated lazy rows), and `.github/workflows/perf.yml`
  runs the 100 MiB row plus the gate weekly with `contents: read`; full details and caveats are in
  `docs/measurements.md` §24 and `benchmarks/README.md`.
- **1.15.0 release-gate rerun (100 MiB, 2027-01-01):** with `SharpCorePDF
  1.15.0+42e38fcda224fc922c94a105daad274504257c26` and OpenNetPDF `0.1.0`, the weekly both-engine
  command passed `check-large-file-budgets.py --require-size 100 --require-opennet`. SharpCorePDF lazy and
  automatic inspect allocated 21,728 B and lazy selected-page text 77,832 B; OpenNetPDF's three default
  rows were refused (`MaxWorkPerOperation`) and its raised rows allocated 86,576 B preview, 83,608 B lazy
  inspect, 150,544 B full inspect, 250,544/250,376 B lazy text and 354,960/353,496 B full text. Exact rows
  and caveats are in `docs/measurements.md` §24.

## Scenarios

| Scenario | Engines | Work asserted |
| --- | --- | --- |
| Labelled extraction | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: base-14 Type1 fixtures refused with PDF-006) | Characters, words, boxes and reading order against `tests/.../parity/labelled` |
| `text-200-all` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: Type1 fixtures refused with PDF-030) | All pages of a 200-page generated text document (cold open each sample) |
| `text-200-all-warm` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: same Type1 refusal) | Same document via a reusable open (`IPdfLayoutSession` / PdfPig document) |
| `text-200-pages-1-10` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: same Type1 refusal) | Pages 1–10 of the same document |
| `create-10x20-truetype` | SharpCorePDF, PdfPig, PDFsharp (OpenNetPDF `n/a`: DejaVu subset Cmap refused with PDF-012) | Ten A4 pages, twenty lines, same supplied DejaVuSans subset bytes and text |
| `merge-10x10` | SharpCorePDF, PdfPig, PDFsharp (OpenNetPDF `n/a`: Type1 import refused with PDF-030 and fixed 10,000,000 AggregateWork import cap) | Ten generated ten-page sources |
| `extract-1-inline-image-1mb` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: default MaxWorkPerOperation on open, then Type1 PDF-030) | One page with a 1 MiB `BI`/`EI` image and one line of text |
| `text-200-two-questions` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: one text extraction call, no separate letters/words session API) | Letters then words of the same selection; work summary adds `questions=2` |
| `text-200-all-nearest-neighbour-alt` | PdfPig only | Named alternate word rule; its work counts differ from the default row by design |
| `text-200-all-blocks-docstrum` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: no block/Docstrum API) | Block segmentation: each engine's Docstrum over the same document; work is blocks and the words inside them |
| `truetype-text-200-all` | SharpCorePDF, PdfPig, OpenNetPDF | All 200 pages of a TrueType (Lato-Regular) fixture with the same text shape and work counts as the Type1 fixture (16,400 words, 69,492 letters) |
| `truetype-text-200-all-warm` | SharpCorePDF, PdfPig, OpenNetPDF | The same TrueType document through the reusable open path |
| `truetype-text-200-pages-1-10` | SharpCorePDF, PdfPig, OpenNetPDF | Pages 1–10 of the TrueType document |
| `truetype-text-200-two-questions` | SharpCorePDF, PdfPig (OpenNetPDF `n/a`: no separate letters/words API) | The two-question row over the TrueType document |
| `create-10x20-truetype-lato` | SharpCorePDF, PdfPig, PDFsharp, OpenNetPDF | Same ten A4 pages × twenty lines with the same full Lato-Regular bytes supplied to every creator |
| `merge-10x5-truetype` | SharpCorePDF, PdfPig, PDFsharp, OpenNetPDF | Ten generated five-page TrueType sources; 50 output pages, the largest equal source shape OpenNetPDF `ImportPages` accepts under its fixed AggregateWork cap |
| External robustness | SharpCorePDF, PdfPig | Open + word extract on a caller-supplied, hash-lockable folder (opt-in) |

An `n/a` row in `report.md` carries the exact refusal or missing-API reason in the final column; the
adapter never substitutes a different document and calls the row equal. The TrueType scenarios use the
same `examples/SharpCorePDF.XlsxFontAdapter/Assets/Lato-Regular.ttf` bytes because OpenNetPDF 0.1.0's
stable profile admits static TrueType resources and rejects the base-14 Type1 fonts and the
DejaVuSans-subset Cmap used by the older fixture family.

Performance rows report median/p95/min–max wall time, median allocated bytes, an approximate managed
peak from a 1 ms whole-process sampler, retained heap after a full collection, and the work summary
so a run that does less work cannot look "faster". Engines are interleaved and order is reversed on
alternate iterations. Warm-ups sit outside the measured samples.

### OpenNetPDF 0.1.0 profile, quotas and n/a rules

OpenNetPDF's public package exposes a bounded core rather than the same fixture surface as PdfPig or
SharpCorePDF. The adapter records the refusals it actually returns and configures the quotas the 200-page
runs need; it does not hide them:

- Reading in the stable profile admits static TrueType resources; `GetPageText` on the shared base-14
  Type1 Helvetica fixture raises `PDF-030 UnsupportedFeature`, and the labelled Type1 corpus raises
  `PDF-006` at `Open`.
- `EmbedTrueTypeFont` rejects `DejaVuSans-subset.ttf`'s Cmap with `PDF-012 UnsupportedFeature` (both
  `Full` and `Subset` modes); it accepts the full Lato-Regular program, so the Lato scenarios supply the
  same full font bytes to all four creators. Output sizes still differ by product design: OpenNetPDF
  embeds the full Lato program, while the other creators subset.
- OpenNetPDF's defaults are `MaxInputBytes = 256 MiB`, `MaxWorkPerOperation = 10,000,000`,
  `MaxLifetimeWork = 100,000,000` and extraction `MaxGlyphs = 100,000` / `MaxTextCodeUnits = 1,048,576`.
  The benchmark adapter sets `MaxInputBytes = 64 MiB` (above every fixture), raises
  `MaxWorkPerOperation` to 1,000,000,000 and `MaxLifetimeWork` to 10,000,000,000, raises
  `MaxContentOperatorsPerPage` and the extraction limits (`MaxGlyphs = 1,000,000`,
  `MaxTextCodeUnits = 10,000,000`) and uses a five-minute deadline; without the work raise the
  200-page TrueType extraction stops at `MaxLifetimeWork`.
- `ImportPages` carries a fixed 10,000,000 `AggregateWork` budget inside 0.1.0 with no public option to
  raise it. It rejects a ten-page source outright and caps the equal merge comparison at five-page
  TrueType sources (`merge-10x5-truetype`); `OpenNetPdf.Layout` 0.1.0 is not referenced because no
  cross-engine report-layout scenario exists in this harness (the public report covers layout separately).
- The adapter derives word observations from OpenNetPDF's glyph stream by splitting on whitespace glyphs
  and baseline/gap breaks, because 0.1.0 exposes glyphs and text but no word extractor. Letter, word and
  page counts match in every recorded shared row; the public comparison report treats this as a
  harness-side grouping, not an OpenNetPDF word algorithm.
## Reading the correctness numbers

- **Character recall** matches inked characters one-to-one by page, text and nearest geometry.
  Duplicate emissions cannot raise the score.
- **Word precision / recall / F1** match non-whitespace words the same way. Extra splits lower
  precision; missing words lower recall.
- **Box agreement (label convention)** compares character boxes to the label files baseline-box
  convention (`boxConvention` in each JSON). SharpCorePDF follows that convention on these fixtures;
  PdfPig reports ink glyph rectangles and scores 0% on this column even when it found every character.
- **Box overlap (IoU)** is the second, convention-free column: intersection-over-union of each matched
  character box against its label box, averaged. A different convention shrinks it; a missed character
  zeroes it. On the current labelled corpus PdfPig scores **40.83%** here against 0% on the label
  column — which is what separates a coordinate convention from a miss.
- **Reading order** is concordant matched-word pairs. The labelled `table` document is still scored
  here; the default order is column-aware, and the product's layout suite records the column-by-column
  table read as a characterisation. `PdfReadingOrderStrategy.RowBands` is the opt-in that reads a table
  row by row (asserted by `Table_page_reads_row_by_row_with_the_row_band_order`), so the limitation is a
  default, not a missing capability
  separately in `docs/parity.md`.

## Four-engine measurement (2027-01-01)

This is the four-engine run recorded for the 1.14.0 release on 2027-01-01; the current 1.15.0
large-file head-to-head is above, and the previous-release-vs-current comparison is below. The older
sections after this chapter are historical baselines from earlier
SharpCorePDF versions and are kept as history; they used different package versions, GC modes and
machines, so do not compare an absolute millisecond across chapters. The public
[SharpCorePDF 1.14.0 vs OpenNetPDF 0.1.0 comparison report](comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md)
is a separate, broader report (workstation GC and a different harness); this chapter is the pinned
`SharpCorePDF.Competitive` harness evidence.

### Environment, pins and exact commands

Recorded 2027-01-01: .NET SDK `11.0.101` building the `net10.0` harness, runtime `.NET 10.0.16`,
`Microsoft Windows 10.0.28000` Arm64, 18 logical processors, **server GC** (`DOTNET_gcServer=1`),
Release build, 2 warm-ups and 5 measured iterations, one engine per process. Release build:
`dotnet build .\benchmarks\SharpCorePDF.Competitive.slnx -c Release` → **0 warnings, 0 errors**.

| Engine | Pinned NuGet / source | Informational version |
| --- | --- | --- |
| SharpCorePDF | repository commit under test | `1.14.0+bb2281ed0d23549f02bb6f32976d923b4aab65e2` |
| PdfPig | NuGet `0.1.16` | `0.1.16+a7bb35662bbbf405efddad50aedc9bcdcf515afc` |
| PDFsharp | NuGet `6.5.1` | `6.5.1+62c27caddd1d1f3283779d4b3e87ba4a41b31b1d` |
| OpenNetPDF | NuGet `OpenNetPdf` `0.1.0` | `0.1.0+f678cb35991fa00094b807d7b281a7b67a7ccc9e` |

```powershell
$env:DOTNET_gcServer = '1'
dotnet build .\benchmarks\SharpCorePDF.Competitive.slnx -c Release
dotnet run -c Release --no-build --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\cite-sharpcorepdf --warmups 2 --iterations 5 --skip-correctness --engine SharpCorePDF
dotnet run -c Release --no-build --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\cite-pdfpig --warmups 2 --iterations 5 --skip-correctness --engine PdfPig
dotnet run -c Release --no-build --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\cite-pdfsharp --warmups 2 --iterations 5 --skip-correctness --engine PDFsharp
dotnet run -c Release --no-build --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\cite-opennetpdf --warmups 2 --iterations 5 --skip-correctness --engine OpenNetPDF
dotnet run -c Release --no-build --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\cite-correctness --skip-performance
dotnet run -c Release --no-build --project .\benchmarks\SharpCorePDF.Competitive -- `
  --output artifacts\cite-captures --skip-performance --skip-correctness --capture
```

### Labelled extraction correctness

| Engine | Documents | Character recall | Word F1 | Box agreement (label convention) | Box overlap (IoU) | Reading order |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SharpCorePDF | 5/5 | 100.00% | 90.20% | 100.00% | 100.00% | 100.00% |
| PdfPig | 5/5 | 100.00% | 90.20% | 0.00% | 40.83% | 100.00% |
| PDFsharp | n/a — no text-extraction adapter | — | — | — | — | — |
| OpenNetPDF | n/a — `Open` rejects the labelled corpus with `PDF-006 UnsupportedFeature` (base-14 Type1 fixtures; stable profile admits static TrueType resources only) | — | — | — | — | — |

SharpCorePDF and PdfPig remain tied on characters, word F1 and reading order; the box columns still
separate label-convention agreement from convention-free overlap.

### Extraction on the shared Type1 fixture (historical fixture family)

| Scenario | SharpCorePDF | PdfPig | PDFsharp | OpenNetPDF | Equal work |
| --- | ---: | ---: | ---: | ---: | --- |
| `text-200-all` | 68.94 ms / 29,231 KiB | **41.60 ms** / 55,991 KiB | n/a | n/a — Type1 `PDF-030 UnsupportedFeature` | 200 pages, 16,400 words, 69,492 letters |
| `text-200-all-warm` | 60.49 ms / 29,231 KiB | **36.78 ms** / 55,986 KiB | n/a | n/a — Type1 `PDF-030 UnsupportedFeature` | same work |
| `text-200-pages-1-10` | 6.78 ms / 2,146 KiB | **3.15 ms** / 3,980 KiB | n/a | n/a — Type1 `PDF-030 UnsupportedFeature` | 10 pages, 820 words, 3,461 letters |
| `text-200-all-blocks-docstrum` | **128.46 ms** / 32,786 KiB | 145.16 ms / 138,365 KiB | n/a | n/a — no block/Docstrum API | 200 blocks, 16,400 words |
| `extract-1-inline-image-1mb` | **3.99 ms** / 2,072 KiB | 6.52 ms / 7,268 KiB | n/a | n/a — default `MaxWorkPerOperation` then Type1 `PDF-030` | 1 page, 3 words, 15 letters |
| `text-200-two-questions` | 76.21 ms / 42,501 KiB | **73.43 ms** / 111,956 KiB | n/a | n/a — one text call, no separate letters/words session API | 200 pages, `questions=2` |

### TrueType-profile extraction (all three extracting engines)

The TrueType fixture keeps the same text shape as `ContentFixtures.Text` (200 pages, 16,400 words,
69,492 non-whitespace letters) with an embedded Lato-Regular program, so OpenNetPDF's stable
TrueType profile can be measured on the same bytes as SharpCorePDF and PdfPig. It is generated once
before measurement by `TruetypeFixtures.Text` with the repository's SharpCorePDF builder and the same
Lato bytes; every engine receives the same byte array, so fixture generation is outside the measured
window and cannot favour one reader.

| Scenario | SharpCorePDF | PdfPig | OpenNetPDF | Equal work |
| --- | ---: | ---: | ---: | --- |
| `truetype-text-200-all` | 78.57 ms / 35,319 KiB | **40.47 ms** / 55,942 KiB | 24,217.20 ms / 1,352,811 KiB | 200 pages, 16,400 words, 69,492 letters |
| `truetype-text-200-all-warm` | 80.04 ms / 35,319 KiB | **39.74 ms** / 55,942 KiB | 23,336.28 ms / 1,352,810 KiB | same work |
| `truetype-text-200-pages-1-10` | 7.88 ms / 2,465 KiB | **3.06 ms** / 4,119 KiB | 1,310.08 ms / 73,447 KiB | 10 pages, 820 words, 3,461 letters |

Approximate managed peak was 38.9 MiB (SharpCorePDF), 42.9–47.0 MiB (PdfPig) and 31.2–31.3 MiB
(OpenNetPDF) on the 200-page rows; retained heap after a full collection was 4.3 MiB, 5.9 MiB and
2.3 MiB respectively. OpenNetPDF's 200-page extraction allocates about 1.29 GiB of transient managed
memory and takes about 23–24 seconds median per run on this machine; the work counts are identical,
so this is a real engine cost difference, not a smaller-job artefact. The `truetype-text-200-two-questions`
row is reported as n/a for OpenNetPDF (single text API) and ran only for SharpCorePDF (`96.31 ms`,
48,589 KiB) and PdfPig (`79.55 ms`, 111,883 KiB).

### Creation and merge

Both rows supply the same full `Lato-Regular.ttf` bytes and the same text; output bytes differ because
OpenNetPDF embeds the full font while SharpCorePDF/PdfPig/PDFsharp subset, which is part of the
product comparison rather than a fixture difference. The merge source is authored once before
measurement by `TruetypeFixtures.MergeSource` with OpenNetPdf's builder, because `ImportPages` rejects
subset fonts written by other engines; all four engines merge the same ten five-page byte arrays.

| Engine | `create-10x20-truetype-lato` | `merge-10x5-truetype` | Work |
| --- | --- | --- | --- |
| SharpCorePDF | 7.28 ms / 851 KiB / 86,110 B | 5.51 ms / 1,162 KiB / 1,207,529 B | create 10 pages; merge 50 pages |
| PdfPig | 5.84 ms / 10,303 KiB / 17,121 B | 26.69 ms / 45,246 KiB / 1,209,948 B | create 10 pages; merge output bytes (adapter does not report page count) |
| PDFsharp | 6.52 ms / 1,130 KiB / 11,994 B | 6.58 ms / 4,594 KiB / 1,209,741 B | create 10 pages; merge 50 pages |
| OpenNetPDF | 8.51 ms / 579 KiB / 154,765 B | 4,916.50 ms / 41,383 KiB / 1,213,013 B | create 10 pages; merge 50 pages |

The legacy DejaVu and ten-page merge rows remain three-engine comparisons: `create-10x20-truetype`
(SharpCorePDF 5.88 ms / 728 KiB / 80,535 B; PdfPig 17.64 ms / 9,909 KiB / 11,805 B; PDFsharp 6.79 ms /
1,130 KiB / 11,994 B) and `merge-10x10` (SharpCorePDF 6.07 ms / 1,540 KiB / 75,821 B; PdfPig 10.98 ms /
22,056 KiB / 80,715 B; PDFsharp 5.72 ms / 2,662 KiB / 79,594 B). OpenNetPDF is n/a there for the
`PDF-012` Cmap refusal and the Type1 `PDF-030` refusal plus its fixed `ImportPages` AggregateWork cap.

### Previous release vs current code (1.14.0 → 1.15.0)

The previous published release is 1.14.0 (`v1.14.0` tag, `bb2281e`); the current `main` tree in this
review is the 1.15.0 release preparation (`Version` 1.15.0, commit `76266a0` at measurement). To see
whether the current code is actually better than the previous release, tag `v1.14.0` was extracted to
a temporary tree outside this repository with the same standard-scenario harness snapshot, built
Release (0 warnings, 0 errors), and run back-to-back against the current worktree on the same machine
and server-GC recipe (`--engine SharpCorePDF --warmups 2 --iterations 5 --skip-correctness`),
alternating 1.15.0 / 1.14.0 / 1.14.0 / 1.15.0, plus a labelled-correctness run per version. The two
runs reported themselves as `SharpCorePDF 1.15.0+76266a0…` and `SharpCorePDF 1.14.0`.

All 14 scenarios produced identical work summaries and identical output bytes, and correctness was
identical: 5/5 documents, 100% character recall, 90.20% word F1, 100% box agreement, IoU and reading
order. The measured change is in allocation: creation is **~41–47% lower** in 1.15.0, while extraction
is unchanged to within 48 bytes and merge moves by 640 bytes (0.04–0.05%, negligible). Wall times below
are the two paired medians per version and the average of the two paired deltas; they run from −16.8%
to +15.4% with no consistent direction, so wall clock is machine noise rather than a win or a
regression:

| Scenario | 1.14.0 median range (ms) | 1.15.0 median range (ms) | Average paired delta | Median allocated (1.14.0 → 1.15.0) |
| --- | ---: | ---: | ---: | ---: |
| `text-200-all` | 54.90–61.77 | 53.53–56.44 | −5.6% | 29,932,744 → 29,932,792 B |
| `text-200-all-warm` | 40.55–52.87 | 42.01–43.59 | −6.5% | 29,932,768 → 29,932,792 B |
| `text-200-pages-1-10` | 4.31–5.46 | 4.22–4.42 | −10.5% | 2,197,096 → 2,197,120 B |
| `create-10x20-truetype` | 3.98–5.32 | 4.03–4.88 | −3.5% | **745,264 → 396,824 B (−46.8%)** |
| `text-200-all-blocks-docstrum` | 82.62–84.22 | 79.64–94.61 | +4.4% | 33,572,416 → 33,572,440 B |
| `merge-10x10` | 3.92–4.38 | 3.77–5.18 | +9.1% | 1,577,192 → 1,577,832 B (+0.04%) |
| `extract-1-inline-image-1mb` | 2.81–3.40 | 2.81–3.06 | −4.2% | 2,121,256 → 2,121,280 B |
| `text-200-two-questions` | 45.98–51.44 | 44.37–64.73 | +13.5% | 43,521,584 → 43,521,552 B |
| `truetype-text-200-all` | 47.86–48.27 | 48.67–53.47 | +6.3% | 36,166,744 → 36,166,712 B |
| `truetype-text-200-all-warm` | 47.68–49.52 | 48.23–64.20 | +15.4% | 36,166,768 → 36,166,736 B |
| `truetype-text-200-pages-1-10` | 4.82–4.84 | 4.90–5.34 | +5.9% | 2,524,224 → 2,524,248 B |
| `truetype-text-200-two-questions` | 76.47–121.15 | 76.75–97.84 | −9.4% | 49,755,528 → 49,755,552 B |
| `create-10x20-truetype-lato` | 5.49–5.70 | 5.97–6.07 | +7.5% | **871,432 → 517,416 B (−40.6%)** |
| `merge-10x5-truetype` | 4.72–5.74 | 3.93–4.62 | −16.8% | 1,189,664 → 1,190,304 B (+0.05%) |

What this does and does not show: current 1.15.0 is measurably better than 1.14.0 on creation
allocation (roughly 41–47% less transient managed memory for the same pages, text and output bytes),
neutral on extraction and merge allocations, and unchanged on correctness and output bytes. The
1.15.0-specific report, streaming-navigation and large-file improvements are measured separately in
`docs/measurements.md` §22–§24 and in [Large-file low-memory reading](#large-file-low-memory-reading-epic-70-2027-01-01)
above; they are additional code paths rather than changes to these older scenarios.

### Captured output validation

`--capture` wrote 12 PDFs under `artifacts/cite-captures/captures/` (two fixtures, create and merge
captures for the writers). `python .\docs\tools\validate-pdf.py <file>` on every capture reported
`qpdf check: no problems` and `0 failed` decoded streams (12/12 passed on 2027-01-01), including
`OpenNetPDF-create-lato.pdf` (10 pages, 13 decoded streams) and `OpenNetPDF-merge-truetype.pdf` (50
pages, 80 decoded streams). The same validator checked the 200-page TrueType and Type1 fixtures.

### Reading it honestly

- **The server-GC numbers reverse the 2026-11 ordering on the Type1 fixture.** On this machine and
  process-per-engine server-GC recipe, PdfPig is faster on cold, warm and 10-page extraction
  (`41.60/36.78/3.15 ms` vs `68.94/60.49/6.78 ms`), while SharpCorePDF allocates less on the 200-page
  row (29,231 KiB vs 55,991 KiB). The historical 1.4 baseline below showed the opposite wall-time ordering;
  that is why cross-chapter absolute times are not compared.
- **On the TrueType profile, PdfPig leads the wall clock and SharpCorePDF leads allocation** among the
  two fast engines; OpenNetPDF's 0.1.0 cold 200-page extraction is roughly 300× slower than SharpCorePDF
  (about 600× slower than PdfPig) and allocates roughly 38× SharpCorePDF's memory (24× PdfPig's), while
  its 10-page create row has the lowest allocation and the largest output because it embeds the full
  Lato program.
- **OpenNetPDF merge is slow here for the same reason it is capped:** `ImportPages` copies the full
  decorated resource closure per source under a fixed 10,000,000 AggregateWork budget, so the equal row
  uses ten five-page TrueType sources rather than ten ten-page sources, and takes 4,916.50 ms.
- **Correctness is tied only where both engines could read the corpus.** OpenNetPDF's n/a rows are
  refusals of its stable profile, not a claim about its hypothetical score.
- **OpenNetPDF quota settings are explicit, not defaults.** The adapter sets `MaxInputBytes = 64 MiB`,
  `MaxWorkPerOperation = 1,000,000,000` and `MaxLifetimeWork = 10,000,000,000`, and its extraction
  options set `MaxGlyphs = 1,000,000` and `MaxTextCodeUnits = 10,000,000` (defaults are 100,000 and
  1,048,576) with a five-minute deadline. `OpenNetPdf.Layout` 0.1.0 is not referenced. Defaults, fixed
  caps and their errors are listed in the profile section above.
- **No `OpenNetPdf.Layout` row exists in this harness.** The public comparison report covers the
  paragraph/table layout comparison separately; this chapter only measures the core `OpenNetPdf` 0.1.0
  package on the scenarios both engines can share.
- **The words are harness-grouped for OpenNetPDF.** OpenNetPDF exposes glyphs and text, not words; the
  adapter splits them on whitespace and baseline/gap breaks so that the work summary has the same
  16,400 words and 69,492 letters as the other engines. The scoreboard does not treat that row as an
  OpenNetPDF word algorithm.

## Historical 1.4.0 baseline run (local, 2026-11-05, post zero-copy + session + WordExtractor + font cache + scanner reuse)

Environment: .NET 10.0.14, Windows x64, 12 logical processors, workstation GC.
Warm-ups 2, measured iterations 10. **Note on noise:** this workstation shows large run-to-run variance
(PdfPig cold full-document has read 65–282 ms median across runs). Engines are interleaved inside a run,
so within-run medians are comparable; between-run absolute times are not. Allocation medians are the
stable leg of the comparison.

Engines: SharpCorePDF `1.4.0+a08cc3fd…` (tree under test), PdfPig `0.1.16+a7bb356…`, PDFsharp `6.5.0+9c879a4…`.

### Correctness (five labelled documents; unchanged shape)

| Engine | Character recall | Word F1 | Box agreement (label convention) | Box overlap (IoU) | Reading order |
| --- | ---: | ---: | ---: | ---: | ---: |
| SharpCorePDF | 100% | 90.20% | 100% | 100% | 100% |
| PdfPig | 100% | 90.20% | 0% (ink box vs baseline box) | 40.83% | 100% |

### Performance (median of 10, within-run)

| Scenario | SharpCorePDF | PdfPig | PDFsharp | Equal work? |
| --- | ---: | ---: | ---: | --- |
| text-200-all (cold) | 108 ms / 34 MB alloc | **74 ms** / 54 MB alloc | n/a | Yes: 200 pages, 16 400 words, 69 492 letters |
| text-200-all-warm | 68 ms / 34 MB | **57 ms** / 54 MB | n/a | Yes; open reused inside the sample |
| text-200-pages-1-10 | **1.1 ms** / 2.5 MB | 2.9 ms / 3.9 MB | n/a | Yes: 10 pages, 820 words |
| create-10x20-truetype | **5.5 ms** / 0.8 MB / 80 534 B out | 21 ms / 9.7 MB / 11 805 B out | 7.1 ms / 1.1 MB / 11 950 B out | Same input; output size differs by design |
| merge-10x10 | **2.6 ms** / 1.6 MB / 75 820 B / 100 pages | 30 ms / 22 MB / 80 715 B | 11 ms / 2.6 MB / 79 594 B / 100 pages | Same ten inputs |

### What the perf slices have done so far, measured

1. **Cold full-document extract ~4.3× faster than the smoke baseline** (467 → 108 ms median, equal work)
   from zero-copy open, a letter-lite `WordExtractor`, per-read font caching, a single-instance text
   scanner, one-byte width-table lookup, a shared per-read glyph list (no per-page `AddRange`) and a
   copy-free glyph result. **SharpCorePDF allocations on extract are ~36% below PdfPig** (34 MB vs 54 MB)
   — the stable metric.
2. **PdfPig still leads cold and warm full-document wall time** here (74/57 ms vs 108/68 ms) — warm is
   now within ~1.2×. Cross-run medians swing on this workstation (PdfPig cold has read 65–131 ms); the
   within-run ratio and the allocation column are the stable reads.
3. **Pages 1–10 cold leads consistently** (~1.1 ms vs ~2.9 ms) with equal work.
4. **Create and merge leads hold**, full-embed vs subset size caveat on create.
5. **Correctness unchanged** (tied on characters/words/order; box convention still unfair to PdfPig).

### The scan pass (2026-11-06, the work behind the next version)

Seven changes to the content scan and the word grouping, measured on the same fixture, the same mode
(`DOTNET_gcServer=1`, per-engine process, 2 warm-ups / 5 iterations) and the same work counts
(200 pages, 16 400 words, 69 492 letters). The left column is the release-cite reading above; the right
is the same command after the pass.

| Scenario | Before | After | Change |
| --- | ---: | ---: | ---: |
| text-200-all (cold median) | 75.2 ms | **57.8 ms** | −23 % |
| text-200-all-warm (median) | 68.8 ms | **58.3 ms** | −15 % |
| Allocations, cold extract | 35 028 KiB | **33 183 KiB** | −5.3 % |
| Allocations, block segmentation | 38 059 KiB | **36 214 KiB** | −4.8 % |
| External corpus letters, both engines | 1 852 569 | **1 852 569** | unchanged |

The block-segmentation row is the one to read with care: its median has read 73–100 ms across four runs
on this workstation, and the 73.4 ms of the last run is inside that band rather than a win. The text rows
and the allocation columns are the stable reads, and the corpus row is the one that says nothing about
the text moved.

What moved the numbers: `Utf8Parser` over the number span instead of a string per operand, literal
strings as slices of the stream, one array per hexadecimal string instead of a list plus a copy, operator
keywords from a cached set, `TJ` items as a struct instead of boxed objects, the base-encoding tables
built once, and word grouping over a range instead of a per-page copy.

What did **not** move them: a vectorised whitespace and keyword scan (AVX2/SSE2/NEON, in the shape this
team uses elsewhere). Applied before every token it measured 97.6 ms — slower than the 75.2 ms it
replaced — because those runs are one to three bytes. It was reverted from the per-token path and kept
where the run is bulk, the inline-image `EI` search. `docs/mutation-testing.md` records the measurement
and the reading.


### Release-cite isolation (per-engine process, server GC)

Each engine in its own process with DOTNET_gcServer=1, 2 warm-ups / 5 iterations, run 2026-11-06:

| Scenario | SharpCorePDF | PdfPig |
| --- | ---: | ---: |
| text-200-all (cold) | **75.2 ms** / 35 MB | 227.4 ms (min 99.7) / 56 MB |
| text-200-all-warm | 68.8 ms / 35 MB | **50.6 ms** / 55 MB |
| text-200-all-blocks-docstrum | **75.9 ms** / 38 MB | 209.1 ms / 138 MB |
| create-10x20-truetype | **4.0 ms** / 0.8 MB | 12.6 ms / 9.7 MB |
| merge-10x10 | **1.7 ms** / 1.6 MB | 17.8 ms / 22 MB |

Server GC changes the picture enough that it is the mode a release note must name: warm extraction is
within a few milliseconds of parity here, cold extraction and block segmentation lead, and PdfPig is block
row allocates 3.6x what its word row does. Work counts remain equal on every row.

### Re-measured after the allocation pass (2026-11-06, later run)

The same recipe — one engine per process, `DOTNET_gcServer=1`, 2 warm-ups / 5 iterations — run again
after the scan and allocation pass, with two harness changes that make a row steadier: every scenario is
executed once per engine before any warm-up is taken (so a row excludes tiered compilation), and the
per-letter observation the harness builds is a struct rather than a class. Two runs of each engine agreed
within a few per cent on every row; the table quotes the second.

| Scenario | SharpCorePDF | PdfPig | PDFsharp |
| --- | ---: | ---: | ---: |
| text-200-all (steady state) | **67.5 ms** / 29 MB | 120.9 ms / 53 MB | — |
| text-200-all-warm (session) | **38.3 ms** / 29 MB | 67.9 ms / 53 MB | — |
| text-200-pages-1-10 | **1.4 ms** / 2.1 MB | 4.0 ms / 3.9 MB | — |
| text-200-all-blocks-docstrum | **78.0 ms** / 33 MB | 230.6 ms / 135 MB | — |
| create-10x20-truetype | **5.3 ms** / 0.8 MB / 80 534 B | 14.5 ms / 9.7 MB / 11 805 B | 5.6 ms / 1.1 MB / 11 950 B |
| merge-10x10 | **1.9 ms** / 1.4 MB / 75 820 B | 16.9 ms / 22 MB / 80 715 B | 7.0 ms / 2.7 MB / 79 594 B |
| extract-1-inline-image-1mb (new) | **0.7 ms** | 8.2 ms | — |
| text-200-two-questions (new) | **31.3 ms** / 41 MB | 89.3 ms / 109 MB | — |

What the pass changed, measured: warm extraction 58.8 → 38.3 ms and allocations 33 183 → 29 557 KiB on
the text row; the external corpus's median open+extract 36.1 → 21.9 ms, still 13/13 completed and
1 852 569 letters on both engines. PdfPig's own warm row read 47.8 ms in the earlier session and 63–68 ms
in this one with identical code, which is why the in-run ratio is the comparison and a cross-session
number is not.

Two findings are worth carrying forward:

* **The inline-image row exists because none did before.** No earlier scenario contained a `BI`/`EI`
  image, so the vector byte scan was not exercised by any published number. On the new row SharpCorePDF
  reads the page in 0.7 ms against PdfPig's 8.2 ms.
* **A session now keeps the glyphs of its two most recent ranges, and that row measures it.**
  `text-200-two-questions` asks the letters and then the words of the same pages: SharpCorePDF answers the
  second question from the walk the first one made, PdfPig opens and walks twice. Measured 31.3 ms and
  41 MB against 89.3 ms and 109 MB. In the same row, the same build with the cache bypassed allocated
  50 356 KiB against 42 433 — the 7.9 MB of one glyph list — while its wall time difference (33.3 against
  31.3 ms) sat inside the noise, so the allocation column is the evidence and the timing is not.
  A row's absolute number depends on where in the run it sits — the two-question row reads faster than the
  single-question warm row because of the heap state the earlier scenarios leave — so a row is compared with
  the same row in another engine or run, never with a neighbouring row.
* **Turning `PdfGlyph`, `PdfLetter` and `PdfRectangle` into structs was measured and rejected.**
  `PdfWord` stores its own glyph and letter arrays, so a struct glyph is stored twice: allocations rose
  to 44 852 KiB (34 985 KiB with a capacity slack) against 33 183, and wall time moved inside the noise.
  It is also a major-version surface change. It can only pay off if `PdfWord.Glyphs`/`Letters` become
  slices over one array, which is a redesign rather than a conversion — the decision and the numbers are
  [ADR-003](adr/0003-per-letter-read-model.md).

### Block segmentation (Docstrum, workflow GC, 1 warm-up / 3 iterations)

| Engine | Blocks | Words in blocks | Median ms | Allocated |
| --- | ---: | ---: | ---: | ---: |
| SharpCorePDF | 200 | 16 400 | **117.9** | 38 MB |
| PdfPig | 200 | 16 400 | 198.3 | 138 MB |

Equal segmentation output (200 blocks, 16 400 words) on both sides: this is a block-producing comparison,
not a word row, and PdfPig is Docstrum costs about 3.6x the memory of its own word path.

### External corpus leg (first sample, 2026-11-06)

Thirteen documents fetched and produced by the operator into `artifacts/`, never committed: six IRS forms
and IRS Publication 15, two USCIS forms (AcroForm-heavy), two arXiv papers (LaTeX output), NIST SP 800-53r5
(5.8 MB), a linearised copy of one arXiv paper (`qpdf --linearize` through pikepdf) and an image-only A4
page standing in for a scan. Lock manifest SHA-256
`fca6dd1783903cca62ca1b44ba36280bb6754421562068775c079d8c925dab5b`; a second run against the same lock
reproduced every row with no `LockMismatch`.

| Measure | SharpCorePDF | PdfPig |
| --- | ---: | ---: |
| Completed | 13/13 | 13/13 |
| Errors / timeouts | 0 / 0 | 0 / 0 |
| Median open+extract per file | 37.9 ms (29.1 on re-run) | 124.3 ms (125.3 on re-run) |
| Letters read, summed over the corpus | 1 852 569 | 1 852 569 |
| Files whose letter count differs | 0 of 13 | — |
| Readability warnings | **0** | not reported by the adapter |
| Notes (informational) | 1 — a USCIS form opened with an empty user password and read decrypted | — |

What the sample says, and does not say:

- **Character-level agreement is now exact.** The first run of this leg found 16 glyphs SharpCorePDF
  missed in a 54 000-letter paper, plus eight `TextUnreadable` warnings. The cause was structural: those
  glyphs are drawn with pdfTeX subsets of the Computer Modern math fonts, which state no `/Encoding` and
  no `/ToUnicode`, so what their codes mean is stated only in the clear-text header of the embedded Type1
  program. The reader now reads that header when the document states no encoding, and the glyph table now
  knows the mathematical and Greek names those programs use — after the fix both engines read 1 798 648
  letters on the same bytes. No readability warning remains on the corpus: the last one the harness counted
  was the encryption note for a form opened with an empty user password, which the harness now reports in a
  Notes column instead of the warning count. PdfPig's adapter reports neither by construction, so those
  columns are not cross-engine metrics.
- **Word counts are not comparable across engines**, exactly as on the labelled corpus: IRS field text is
  drawn character by character and SharpCorePDF groups it as one word per glyph (7 927/7 927) while
  PdfPig merges it (2 232), and on arXiv paper one SharpCorePDF under-splits (5 106 vs 7 162). Neither is
  ground truth; the labelled corpus remains the place word segmentation is scored.
- **Timing favours SharpCorePDF by roughly 3-4x** on this sample, which is the opposite of the early
  synthetic cold-open result and closer to what the server-GC isolated runs showed.
- **The linearised and image-only additions behave.** The linearised copy reads the same 53 921 letters as
  its original on both engines with no warning, and the image-only page yields no text on either engine and
  raises nothing - "this page has no text" stays distinct from "this page could not be read".
- **Caveats, stated plainly:** n = 13, and the sample is skewed to US federal forms plus arXiv rather
  than a random slice of the web; the image-only page is one the library wrote, not a captured scan. Downloading, hashing and scoring was an operator step; the harness
  itself still downloads nothing. A scanned document, a linearised file or a broken XFA form is not in
  this sample and would be the next thing to add.

### External corpus leg, second sample (2026-11-06, seventeen documents)

Four shapes joined the sample: two public web sample PDFs from unrelated sites, a rasterised image-only
copy of the IRS 1040 (a scan-shaped input, derived rather than captured) and a USCIS I-9 whose `/XFA`
payload was replaced with bytes that are not XML. The last two are derived, which is why their names say
so — the corpus stays operator-supplied, hash-locked and uncommitted. Lock SHA-256
`e57a43385ba3bc9c948d2b1851ccbf724a4ef5658d26ac13d367799e1f3c476e`.

| Measure | SharpCorePDF | PdfPig |
| --- | ---: | ---: |
| Completed | 17/17 | 17/17 |
| Errors / timeouts | 0 / 0 | 0 / 0 |
| Median open+extract per file | **19.2 ms** | 98.3 ms |
| Letters read, summed | **1 867 235** | **1 867 235** |
| Files whose letter count differs | 0 of 17 | — |
| Readability warnings | 0 | not reported |
| Notes (informational) | 2 — two documents opened with an empty user password, which is a note and not a warning | — |

**The wider sample found a defect the first one could not.** `web-sample-pdfobject.pdf` was written on a
Mac: its three fonts state `/MacRomanEncoding`, which the reader did not implement, so the page read as no
text and said why — a warning per font, no guessed characters. Adding the table turned 0 letters into
2 432, exactly what PdfPig reads, and the corpus now agrees on all seventeen files. That is the argument
for widening a corpus rather than for trusting a sample that already agrees with itself.

### Local robustness sample (synthetic, from repository assets)

The script benchmarks/SharpCorePDF.Competitive/scripts/sample-corpus.ps1 rebuilds a deterministic sample (13 PDFs: the labelled parity
fixtures plus any generated fixture or capture already under artifacts/) and pins it with a SHA-256 lock.
Latest run: **SharpCorePDF 13/13 completed, PdfPig 13/13 completed**, no errors or timeouts; median
per-file open and extract 15.3 ms vs 54.8 ms. This is a synthetic sample and is not an external corpus:
a genuinely external subset stays operator-supplied, hash-locked and uncommitted.

### Captured writer validation

Unmeasured captures under `artifacts/competitive/captures/` — re-check with `docs/tools/validate-pdf.py`
before a release cite.

## What the 2026-11 numbers said about "beating" the competitors

1. **Full-document extraction is now led on both rows under the steady-state method** (67.5 ms cold,
   38.3 ms warm against PdfPig's 120.9 and 67.9 ms), with 45 % less allocated. PdfPig led the warm row in
   the earlier session (47.8 ms against 68.8); its own code path is identical for both rows, so that
   movement is machine state, and the in-run ratio is what this table supports.
2. **SharpCorePDF leads the 10-page cold slice, create, and merge** on wall time and allocations here.
3. **Correctness on the labelled corpus remains tied** with PdfPig on characters, words and order.
   The dual box score now shows why the box columns disagreed: PdfPig overlaps the labels by 40.83% under
   a convention-free IoU while scoring 0% against the label baseline box.
4. **External-corpus robustness rows exist but are sample-specific.** Two operator-supplied, hash-locked
   samples (13 and 17 documents) are recorded below; the harness downloads nothing, and n = 13/17 is not
   evidence of parser superiority on the wider web.
5. **PDFsharp's licence/framework reach and PdfPig's broader layout toolkit** remain product comparisons
   outside these scenarios (`docs/parity.md`).

## Package, dependency and API footprint (2027-01-01)

Performance is tracked above; adoption cost is tracked here on the same release cadence. The full
inventory, reproducible commands and per-workflow package guidance are in
[`docs/footprint.md`](footprint.md), measured from the packed 1.15.0 packages on this branch
(`docs/tools/footprint.py`). The task-focused usage guides and runnable examples are in
[`docs/quickstarts.md`](quickstarts.md). The SonarCloud code-quality refactoring folded into 1.15.0
changes no package ID, target framework, runtime dependency or public API surface count.

| Aspect | SharpCorePDF (measured) | OpenNetPDF 0.1.0 (comparison report; not re-measured here) |
| --- | --- | --- |
| Package IDs | 5: `SharpCorePDF` meta + 4 layer packages | 2: `OpenNetPdf`, `OpenNetPdf.Layout` |
| Target frameworks | `net10.0`, `net11.0` | `net10.0` |
| NuGet dependencies of entry/Core | meta: 4 transitive `Microsoft.Extensions.*` on net10.0, 0 on net11.0; `SharpCorePDF.Infrastructure` slim path: 0 on both | Core: 0 NuGet dependencies |
| `.nupkg` size | 2,946,742 bytes total (largest 2,011,309 bytes) | not measured here |
| Public API surface | 325 public types, 4,360 snapshot entries | not measured here (smaller surface; report §6–§7) |
| Trimming/AOT | `IsTrimmable` + `IsAotCompatible` on all four assemblies; AOT smoke published in CI | not measured here |
| Install for merge + logo cover | `SharpCorePDF` meta or `SharpCorePDF.Infrastructure` (slim, zero `Microsoft.Extensions`), `PdfTasks` facade | `OpenNetPdf` + `OpenNetPdf.Layout` |

Measured package totals: `SharpCorePDF` meta 91,497 B (no assembly), Domain 568,288 B, Application
169,661 B, Infrastructure 2,011,309 B, DependencyInjection 105,987 B. Only
`SharpCorePDF.DependencyInjection` has NuGet dependencies (`Microsoft.Extensions.Configuration.Abstractions`,
`DependencyInjection.Abstractions`, `Options` 11.0.1 on net10.0; none on net11.0 once the shared
framework prunes them). Decision recorded in
[`docs/adr/0014-package-and-dependency-strategy.md`](adr/0014-package-and-dependency-strategy.md):
the five package IDs stay, the meta package is the one-install entry, and Infrastructure is the
zero-`Microsoft.Extensions` slim/facade path; no new package or runtime dependency is added.

## Streaming report memory budgets (epic #71, tracked separately from competitor adapters)

The competitive adapters measure reading, extraction and creation; streaming report memory is a library
contract with its own allocation gates in [ADR-0016](adr/0016-streaming-memory-budgets.md) and the
`tools/SharpCorePDF.Measure` scenarios. These rows are same-machine absolute allocations, not a
competitor ratio:

| Workload | Budget gate | Latest measured | Reference |
| --- | ---: | ---: | --- |
| 1,000-page text streaming, uncompressed / Flate | 2 MiB (2,097,152 B) each | 236 / 446 KB | `docs/measurements.md` §14, §22 |
| 1,000-page two-pass text report streaming, Flate | 1,536 KiB (1,572,864 B) | 1,195 KB | `docs/measurements.md` §22 |
| 2,000-page two-pass text report streaming, Flate | 2,560 KiB (2,621,440 B) | 2,273 KB | `docs/measurements.md` §22 |
| 1,000-page statement + 1,000 links + 11 bookmarks + XMP (None/Flate) | 1,536,000 B total, 512 KiB navigation delta | 488 / 736 KB total (navigation delta 276,112 / 297,288 B) | `docs/measurements.md` §22 (issue #77 ceilings) |
| 1,000-page mixed rich-flow report (two-pass, Flate) | 10 MiB (10,485,760 B) | 8,995 KB | `docs/measurements.md` §18 update, §22 |
| 2,000-page mixed rich-flow scaling control | 20 MiB (20,971,520 B) | 17,879 KB | `docs/measurements.md` §18 update, §22 |
| 100-page styled visual table (two-pass, Flate) | 100 KiB/page (10,240,000 B) | 8,254 KB gate (`7,071 KB` `--report-tables`) | `docs/measurements.md` §19 update, §22 |
| 1,000-page styled visual table (two-pass, Flate) | 100 KiB/page (102,400,000 B) | 67,958 KB (~66.4 KiB/page) | `docs/measurements.md` §19 update, §21, §22 |
| 2,000-page styled visual table scaling control | 100 KiB/page (204,800,000 B) | 135,698 KB (~66.3 KiB/page) | `docs/measurements.md` §19 update, §21, §22 |
| 1,000-page templated composition report (Flate) | 2 MiB (2,097,152 B) | 1,207 KB | `docs/measurements.md` §20, §22 |
| 1,000-page in-memory statement, uncompressed (not bounded; streaming recommended) | 40 MiB (41,943,040 B) | 34,709 KB (147x streaming) | `docs/measurements.md` §14 update, §22 |
| 1,000-page in-memory statement, Flate (not bounded; streaming recommended) | 24 MiB (25,165,824 B) | 14,955 KB (33.5x streaming) | `docs/measurements.md` §14 update, §22 |
| 1,000-page in-memory report layout (42 lines/page, not bounded) | 48 MiB (50,331,648 B) | 40,115 KB (33.6x streaming) | `docs/measurements.md` §14 update, §22 |
| `SaveAsync` prebuilt 1,000-page in-memory statement | 16 MiB (16,777,216 B) | 13,940 KB (59.1x streaming) | `docs/measurements.md` §14 update, §22 |

The values are reproduced with `--author`, `--report-navigation`, `--report-flow`, `--report-tables`,
`--report-visual` and the unified `--memory-budgets --json` gate; deterministic output hashes, validator
results and profile notes stay in `docs/measurements.md`. All rows are enforced by the scheduled
`perf.yml` job `streaming-memory-budgets` through `docs/tools/check-memory-budgets.py` (weekly and
dispatch; off pull requests; allocation first with live/output/determinism/validation checks; artifact
`perf-streaming-memory`). The ceilings, environment caveats and the reviewed update process are in ADR-0016
and `docs/measurements.md` §22. In-memory rows are retained-page budgets, not bounded-memory claims: use
streaming for large reports.

## Next measurements to add (from the 2026-11 baseline)

- ~~A PdfPig Docstrum **block-level** row~~ **landed (2026-11-06)**: `text-200-all-blocks-docstrum` compares
  both engines as block producers on the same document — 200 blocks and 16 400 words on each side.
- ~~AdvSimd executed~~ **landed by workflow**: the `arm64` job in `ci.yml` runs the suite on an arm64 runner,
  which is the only place `SimdByteScan`'s NEON kernel can run; the numbers it prints are the same property
  test the x64 legs run, so a divergence shows up as a failure rather than as a timing difference.
- ~~Remaining per-code decode cuts~~ **closed as exhausted (2026-11-06)**: caching the text state per show
  and testing the space without a string compare left allocation medians byte-identical (35 028 KiB) and
  moved cold extraction inside its own noise band (71.5-95.8 ms across runs, before: 75.9). The remaining
  cost is the per-glyph record itself, which is the product contract, not waste. What the attempt did
  surface is a real test gap: character spacing, word spacing and horizontal scaling had no assertion, so
  `PdfTextCollector` scored 41.9% under mutation. A spacing fixture and test now pin them (46.6%).
- **Extend the external leg** — the first and second samples (13 and 17 documents, including the linearised
  file and image-only page) are recorded below; the mechanism, lock and procedure are proven, so this is now
  corpus collection (a random web slice, a captured scan and a broken XFA form), not engineering.
- ~~A multi-cell table fixture~~ **landed (2026-11-06)**: three tests pin the row-band order on a real
  two-column, three-row page — the default segmentation merges tightly-led rows into one block per column
  (documented in the fixture), the raw segmentation keeps each string a block, and a touching row whose
  left edge contradicts the row above proves the band comparison is strict. `ReadingOrderer` mutation
  score 64.7% -> 67.7%; two survivors remain and are recorded as shape limits rather than gaps: a band
  whose blocks differ in height with a later block between the two bottoms (needs mixed font sizes in one
  band), and two blocks at identical x inside one band (the default segmentation merges those rows before
  the order ever sees them).

## Governance note

The original parity research preferred not to reference competitor packages inside the product suite.
That rule still holds for `src/` and `tests/`. This harness is the deliberate exception: a separate
restore boundary, lock file, third-party notice, and gitignored outputs. If redistributing a project
that links PDFsharp is unacceptable for a given organisation, run that adapter externally and keep
only methodology and numbers in this repository.