# ADR-008: An opt-in seek-based lazy read path

- **Status**: Accepted (2026-12-31) — `PdfEngineOptions.UseSeekBasedRead` implemented for inspection, selected-page text/glyph extraction and selected-page merge/edit; the `byte[]` path stays the default and the fallback
- **Date**: 2026-12-31
- **Related**: [ADR-004](0004-buffer-model.md) (the model this record revisits), issue #56,
  [`docs/measurements.md`](../measurements.md) §15, [`tools/SharpCorePDF.Measure`](../../tools/SharpCorePDF.Measure)

## Context

ADR-004 kept the single `byte[]` document model and deferred a revisit on two conditions: a caller needs a
document larger than `MaxSourceBytes` (512 MiB by default), or a read path appears that does not need the whole
file in one array. Issue #56 is both. The reader materialised every source into one array before resolving the
trailer or cross-reference table: a 600 MiB file was refused by `MaxSourceBytes`, and a file just under the
limit allocated roughly 1.00× its size to open and inspect it.

The external reference point in issue #56 (OpenNetPDF 0.1.0-alpha.1, Linux x64) reported a full open of a
500 MB PDF at about 0.65 ms and 58,512 managed bytes, against about 500 MB for readers that materialise the
source. SharpCorePDF's inspector is structural-only, so the comparison is indicative; the acceptance criterion
is the same shape: managed memory bounded independently of the file size.

## Decision

**Add an opt-in seek-based read path, enabled by `PdfEngineOptions.UseSeekBasedRead` (default `false`), and
keep the contiguous `byte[]` path as the default and fallback.**

### What the opt-in path does

- **Positioned reads over a seekable stream.** `PdfSeekSource` reads the caller's `Stream` directly at an
  offset. A source whose `CanSeek` is `true` (a `FileStream` from `PdfFileSource`, a seekable caller stream)
  takes this path; a non-seekable stream, and every source with the option off, takes the existing
  `PdfByteReader.ReadAllAsync` path unchanged.
- **A bounded page cache.** `PdfDocumentBuffer` serves lexer, parser, cross-reference reader and object
  resolution from 64 KiB pages held in an LRU cache of `SeekCacheBytes` (default 4 MiB). The cache holds at
  most that many bytes regardless of file size, and a stream body is a deferred read (`PdfStream.Raw` reads it
  the first time an operation asks for the body), so resolving an image dictionary for a text read does not
  read the image payload.
- **The same parser and object model.** The trailer, classic cross-reference tables, cross-reference streams,
  object streams, incremental `/Prev` chains and hybrid `/XRefStm` sections are read through the same
  `PdfCrossReferenceReader` and `PdfObjectParser`, now backed by the buffer instead of a `byte[]`. This is not
  a second PDF implementation: the tests compare lazy reads against the full-read baseline for text, glyphs,
  geometry, metadata, merge output and edit output.
- **The three stages of issue #56.**
  - **Inspection:** `PdfDocumentReader.ReadAsync` opens a lazy reader and describes page count, geometry and
    metadata without materialising the file.
  - **Selected-page text/glyph extraction:** `PdfPageContentReader` (and the layout, object and font readers
    built on it) accepts the lazy reader; page 1 and the last page of the padded fixture match the full-read
    baseline text, glyphs and warnings.
  - **Selected-page merge/edit:** `PdfMergerService`/`PdfDocumentEditorService` skip the materialised-bytes port
    for a reader that reports `PrefersSeekBasedRead`, and `PdfMergeEngine`/`PdfEditEngine` open their sources
    through the lazy opener. Selecting pages copies only the objects those pages reach, and writes the same
    bytes as the full-read path.
- **Positioned-read limits.** Every positioned read checks the caller's `CancellationToken` (before the read
  and after each chunk), the byte budget `MaxSeekReadBytes` (default 1 GiB) and the wall-clock deadline
  `SeekReadTimeout` (default 10 minutes). Reaching the budget or the deadline throws
  `PdfReadLimitException`; cancelling throws `OperationCanceledException`.

### Limits recorded and enforced

- **Encrypted documents are refused by the seek-based path** with
  `PdfUnsupportedFeatureException` (`feature = "seek-based read of encrypted documents"`). A caller that needs
  an encrypted document leaves `UseSeekBasedRead` off (or uses the full-read path); the default path still
  opens encrypted files exactly as before. Silently falling back would hide that the opted-in path did not
  handle the file.
- **Recovery-damaged tables fall back to the full-read path when the source fits `MaxSourceBytes`.** The
  seek-based cross-reference reader never scans the whole file for object headers: that scan is what would
  defeat bounded memory. When the table or `startxref` is unusable, the opener restores the stream position
  and re-opens through the full-read recovery path, matching ADR-004's behaviour and warnings. If the file is
  larger than `MaxSourceBytes`, the opener throws `PdfSourceFormatException` naming `MaxSourceBytes` rather
  than reading it all.
- **Linearized files are supported through the ordinary cross-reference chain.** Hint tables are not used:
  the reader looks for `startxref` in the last 4 KiB, then in the last 1 MiB of a seek-based source, and
  follows `/Prev`/`/XRefStm` as for any other file. A file whose `startxref` lies further back falls back to
  the full-read path when it fits the limit; a linearized file therefore needs the usual positioned reads
  and no special case.
- **Documents above the parser's `int` offset range (`int.MaxValue` bytes)** are refused with
  `PdfUnsupportedFeatureException` (`feature = "seek-based read"`); the engine addresses offsets with `int`
  throughout.
- **Operations that need the contiguous bytes stay on the full-read path:** `ReadWithBytesAsync` (its
  contract returns the bytes), PDF/A-profile edits (`PdfARequirements`/syntax checks inspect `reader.Data`), and
  `PdfLayoutReader.OpenAsync` sessions (the application service disposes the stream once `OpenAsync` returns;
  one-shot layout reads use the lazy path). Incremental edits use the lazy reader when the caller selected
  it: the prior bytes are streamed through the bounded page cache into the destination, and encrypted or
  rebuilt-table sources keep their existing plan-validation refusals (ADR-0017).
- **A malformed stream with a missing or wrong `/Length` is still found by scanning for `endstream`**, as in
  the full-read path. On the seek-based path the scan reads through the same bounded cache and counts against
  `MaxSeekReadBytes` and `SeekReadTimeout`; the candidate body is materialised when the parser needs it, so a
  document with a damaged length on a huge stream is bounded by the budget rather than by the file size.
- **The `stream` keyword must follow its dictionary within 64 KiB of whitespace/comments** on the seek path.
  The bounded probe exists so that a trailer dictionary in front of hundreds of megabytes of padding does
  not scan the padding to discover there is no stream; a stream separated by more whitespace than that is
  read as a plain dictionary on the seek path only.

### Alternatives weighed

- **Keep `MemoryMappedFile` only.** It would not cover a seekable caller `Stream`, and the issue asks for
  `Stream`/`RandomAccess` positioned reads. The page cache also gives one budget/deadline/cancellation point
  and one place where a page miss is a real stream read.
- **A second lazy-only parser.** Duplicating the cross-reference and object readers would let them drift
  apart on object streams, encryption and recovery warnings. Reusing the existing parser over a buffer keeps
  the baseline and lazy results comparable by construction.
- **Adopt `System.IO.Pipelines`/`ReadOnlySequence<byte>`.** Still rejected for the reasons ADR-004 gives: the
  reader addresses absolute offsets, and a segmented contiguous buffer is not the shape a positioned-read
  cache needs.
- **Make the seek path the default.** Rejected for this release: it changes behavior for encrypted and
  recovery-damaged files and brings budget/deadline limits that existing callers did not opt into. The option
  is additive and off by default.

## Evidence

Measured on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), using the
same harness (`tools/SharpCorePDF.Measure`). The machine differs from the x64 12-core record in ADR-004, so
the absolute times are not directly comparable to that earlier table; the allocation ratios and the
before/after rows are the evidence for this decision.

### 100 MiB padded fixture (`SafeWebCore.pdf`), `--large`

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --large
```

| Row | Allocated | × input | Median wall | Units |
| --- | --- | --- | --- | --- |
| bytes read from disk, no parsing | 100.0 MB | 1.00 | 18.7 ms | 104,857,600 B |
| open + inspect (default `byte[]`) | 100.1 MB | 1.00 | 284.4 ms | 6 pages |
| **seek-based open + inspect** | **0.9 MB** | **0.01** | **8.3 ms** | 6 pages |
| merge 10 of its pages (default) | 104.2 MB | 1.04 | 569.0 ms | 931,370 B |
| **seek-based merge 10 of its pages** | **7.0 MB** | **0.07** | **12.6 ms** | 931,370 B |
| edit one page of it (default) | 104.2 MB | 1.04 | 493.0 ms | 931,225 B |
| **seek-based edit one page** | **7.0 MB** | **0.07** | **3.5 ms** | 931,225 B |
| text of page 1 (default) | 103.7 MB | 1.04 | 270.6 ms | 0 blocks |
| **seek-based text of page 1** | **2.6 MB** | **0.03** | **7.9 ms** | 0 blocks |

The padded `SafeWebCore` pages are images, so the text row reports zero blocks on both paths; the 2.6 MB is
the read model and stream decoding overhead, not a failure to extract. The harness reports 134.3 MB live after
GC and 280.4 MB process peak working set for the whole run (the default rows hold a 100 MiB `byte[]` and a
100 MiB output capture in turn).

### 600 MiB padded generated text fixture, `--lazy`

This file is larger than the default 512 MiB `MaxSourceBytes`, so the default path would refuse it before
parsing. The generated text fixture has 10 pages, each with a paragraph and fonts, so the text rows measure
real content and report word counts. Padding is written in 81-byte comment lines by streaming, so the
harness's own padding does not inflate the peak working set.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --lazy
```

| Row | Allocated | × input | Median wall | Units |
| --- | --- | --- | --- | --- |
| **seek-based open + inspect** | **0.2 MB** | **0.00** | **7.0 ms** | 10 pages |
| **seek-based text of page 1** | **0.3 MB** | **0.00** | **8.1 ms** | 82 words |
| **seek-based text of last page** | **0.3 MB** | **0.00** | **6.8 ms** | 82 words |

The run reports **0.3 MB live after GC** and **37.2 MB process peak working set** (runtime and harness
included). The managed allocation is independent of the 600 MiB file: it is the cache (at most 4 MiB), the
resolved objects for the pages touched, and the read model. The first and last pages of the padded fixture
match the full-read baseline in the new tests, including glyph positions and warnings.

### Tests pinning the behaviour

`tests/SharpCorePDF.Tests/PdfSeekBasedReaderTests.cs` covers: 600 MiB seekable inspection under 4 MiB
allocated and under 4 MiB read from the stream while exceeding the default `MaxSourceBytes`; text, glyph and
warning parity against the full-read baseline for the first and last page of a padded fixture; object streams
and a cross-reference stream parity; encrypted refusal; recovery fallback and the over-limit refusal; a
truncated stream object; cancellation before and during a positioned read; the deadline and byte budget;
non-seekable fallback; and selected-page merge/edit output equality with the full-read path.

Validation on 2026-12-31 (the integrated tree, both SDK legs available through the installed .NET 11.0.101 SDK
and the `net10.0` ref packs): `dotnet build .\SharpCorePDF.slnx -c Release` succeeded with 0 warnings and 0
errors; `dotnet test .\SharpCorePDF.slnx` passed 1,807 tests on each of `net10.0` and `net11.0`; and
`dotnet test .\tests\SharpCorePDF.Tests\SharpCorePDF.Tests.csproj -c Release -p:TargetFramework=net11.0` and
the same command with `-p:TargetFramework=net10.0 -r win-x64` each passed 1,807/1,807.

### Addendum (2027-01-01, epic #70 / issue #73): page-cache lifetime

The original implementation rented 64 KiB cache pages from `ArrayPool<byte>.Shared` but never returned
them because `PdfFileReader` had no disposal point. Every lazy open therefore allocated three or four fresh
64 KiB arrays (192-256 KiB) in addition to the parser's own objects — the 216 KB inspect and 281 KB text
figures in the 1.14.0 comparison. `PdfFileReader` now implements `IDisposable` and every read, merge and
edit disposes the reader (or the source set that owns it) when the operation ends, returning the pages to
the pool. On the deterministic 500/560 MiB sentinel fixtures the steady-state public-API allocation drops
from **217,416 B to 20,760 B** for inspect and from **273,080 / 272,944 B to 76,424 / 76,288 B** for first
and last page text. The first open in a fresh process still pays the one-time page rents until the pool is
warm. Full stage rows, fixture hashes, runtime and caveats are in `docs/measurements.md` §15 (issue #73);
`PdfSeekBasedReaderTests.Budgets.cs` enforces ≤150 KiB for inspect and ≤250 KiB for selected-page text and
pins 500/560 MiB parity with the full-read baseline. The semantics of the option, its limits, its fallback
rules and its output bytes are unchanged.

### Addendum 2 (2027-01-01, epic #70 / issue #74): automatic selection for large seekable sources

The opt-in flag is still the default because flipping `UseSeekBasedRead` would change existing encrypted
and recovery-damaged behaviour. Issue #74 adds an explicit additive policy instead:
`PdfEngineOptions.UseAutomaticSeekBasedRead` (default `false`) with
`AutomaticSeekBasedReadThresholdBytes` (default 64 MiB, validated non-negative). When it is enabled and
`UseSeekBasedRead` is left off, a seekable source whose length is at least the threshold is opened through
the seek-based path; smaller seekable sources and non-seekable streams keep the full-read path. If both
flags are set, `UseSeekBasedRead` wins and keeps the explicit semantics, including the encrypted refusal.

Automatic selection differs from explicit selection only where transparency for a caller who did not ask
for the lazy path matters:

- **Encrypted documents** fall back to the full-read path when they fit `MaxSourceBytes`, producing the same
  `PdfDocumentInfo`/warnings as the default path; if they exceed `MaxSourceBytes` the fallback cannot run
  and `PdfUnsupportedFeatureException` (`seek-based read of encrypted documents`) names `MaxSourceBytes` in
  its detail. Explicit `UseSeekBasedRead` still refuses every encrypted document.
- **Recovery-damaged cross-reference tables** fall back to the full-read recovery path within
  `MaxSourceBytes` and throw `PdfSourceFormatException` naming `MaxSourceBytes` above it, exactly as the
  explicit path does.
- **Non-seekable streams** stay full-read, including the `MaxSourceBytes` refusal.
- **Operations that need contiguous bytes** (`ReadWithBytesAsync`, PDF/A-profile edits, layout sessions)
  remain on the full-read path; selected-page merge and edit use the lazy path through the application
  services' size-aware `IPdfDocumentReader.PrefersSeekBasedReadFor(long)` (defaulting to the existing
  `PrefersSeekBasedRead` property for third-party readers), so a small source under automatic policy keeps
  the materialised-bytes fast path and a large one avoids materialising. Incremental edits also use the lazy
  reader when selected, streaming prior bytes through the cache (ADR-0017).
- **Limits and cancellation** (`MaxSeekReadBytes`, `SeekReadTimeout`, `CancellationToken`) apply to
  automatic positioned reads exactly as to explicit ones.

Migration is one line and can be reverted the same way: replace
`PdfEngineOptions.Default with { UseSeekBasedRead = true }` with
`PdfEngineOptions.Default with { UseAutomaticSeekBasedRead = true }` (adjust
`AutomaticSeekBasedReadThresholdBytes` to move the boundary), or keep the explicit flag where encrypted
files must be refused rather than transparently falling back. Both flags off is the unchanged 1.14.0
behaviour.

## Consequences

- `PdfEngineOptions` gains `UseSeekBasedRead`, `SeekCacheBytes`, `MaxSeekReadBytes` and `SeekReadTimeout`, all
  validated by `Validate()` and bound by the configuration overload of `AddSharpCorePDF()`.
- `PdfDocumentInfo`, text/glyph read models, merge results and edit results are unchanged; only the backing
  read path of the engine changes when the option is enabled.
- `IPdfDocumentReader` gains the default `PrefersSeekBasedRead` property so an application service can keep
  the materialised-bytes fast path for third-party readers and take the stream path only for a reader that
  asks for it.
- The `byte[]` path and ADR-004's single-read contract remain the default; a future release can consider
  flipping the default after the encrypted/recovery limits are lifted, but this record keeps it opt-in.
- `docs/measurements.md` §15 records the rows above, and the manual's inspection, dependency-injection,
  extraction and architecture chapters document how to opt in and what the limits mean.
