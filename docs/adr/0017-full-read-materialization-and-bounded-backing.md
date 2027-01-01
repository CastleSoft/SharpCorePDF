# ADR-017: Bounded backing for the full-read `byte[]` path

- **Status**: Accepted (2027-01-01) — direct exact-length materialisation, bounded chunked unknown-length
  reads, limit metadata and lazy incremental updates implemented; `MemoryMappedFile` and segmented parser
  backing rejected for 1.x
- **Date**: 2027-01-01
- **Related**: [ADR-004](0004-buffer-model.md), [ADR-008](0008-seek-based-lazy-reader.md), issue #75,
  [`docs/measurements.md`](../measurements.md) §23,
  [`tools/SharpCorePDF.Measure`](../../tools/SharpCorePDF.Measure)

## Context

The default read path materialises a document into one `byte[]`, and several operations still require
that contract: `ReadWithBytesAsync`, PDF/A profile analysis and edits (`PdfARequirements`/syntax checks
walk `reader.Data`), layout sessions (the stream is released before `OpenAsync` returns), encrypted
automatic fallbacks and recovery-damaged tables that need a whole-file scan. Issue #75 asks whether those
paths can be bounded, or whether materialisation should remain with a strict and predictable limit.

Profiling found two avoidable costs on the old full-read path:

1. `PdfByteReader.ReadAllAsync` rented an array of the source length from `ArrayPool<byte>.Shared` and then
   called `ToExactArray()`, allocating a second exact array and copying the whole document into it. A cold
   `PdfByteReader.ReadAllAsync` of the 500 MiB fixture allocated **1,061,195,856 B** (~2.02× the input),
   and the rented 536,870,912 B buffer was returned to the shared pool, where it could remain parked after
   the read. A warm second call appeared to allocate only ~524 MB because the first call's rented buffer was
   reused, hiding both the copy and the retention from a warmed benchmark.
2. Incremental edits always disabled the seek-based reader because the prior revision had to be copied to
   the destination; the copy itself needed only the bytes, not a contiguous array.

## Spike: bounded-backing options (issue #75)

Recorded on 2027-01-01, .NET 11.0.1, Arm64, 18 logical cores, workstation GC, one process, median of three
rounds after warm-up, using `tools/SharpCorePDF.Measure -- --full-read-backing` on the deterministic
100 MiB padded Lato sentinel fixture (104,857,600 B, SHA-256
`C8DB2AFE6CCC0D973F6CD7A5FB3F2B20271F0A7862D38428EBD272DDD284E835`; source document 11,755 B, SHA-256
`0D58A428C0C55FB3DF7C788654515AD322CAEA3B712FAB1ADF8C17B87A4F116D`):

| Backing option | Managed allocated | × input | Median wall | Compatibility / correctness |
| --- | ---: | ---: | ---: | --- |
| `File.ReadAllBytes` (contiguous baseline) | 104,859,336 B | 1.00 | 11.0 ms | reference read only |
| default full-read inspect (`byte[]` path, direct exact read) | 104,879,328 B | 1.00 | 197.1 ms | unchanged public contract; full parse |
| `ReadWithBytesAsync` (`byte[]` contract) | 104,878,704 B | 1.00 | 205.8 ms | unchanged contract; full parse |
| **windowed positioned reads** (`PdfSeekSource` + 4 MiB page cache) | **20,928 B** | **0.0002** | **3.96 ms** | implemented product lazy path; parity tests in `PdfSeekBasedReaderTests`; refuses explicit encrypted, byte[]-returning operations still materialise |
| **segmented pooled scan** (reused 1 MiB `ArrayPool` chunk, no single array) | **2,400 B** | **0.00002** | **9.92 ms** | prototype raw scan only; parser/lexer address absolute offsets today, so adopting it requires an offset-to-segment map across lexer, parser, filters, scanners and signature checks |
| **BCL memory-mapped scan** (`MemoryMappedFile` + `ReadArray`) | **2,536 B** | **0.00002** | **83.11 ms** | BCL-backed OS view; slowest scan here; adds file-lifetime/truncation/platform/AOT/trimming caveats and still returns no `byte[]` |

The windowed option is the only bounded backing that already preserves byte-for-byte output and all
correctness cases (object streams, xref streams, incremental updates, encrypted fallback, recovery). The
two prototype options show that raw sequential scanning can be made allocation-light, but neither can
replace the current random-access parser without a large offset-mapping rewrite, and the mapped option is
slower in this harness and carries lifetime/platform constraints.

## Decision

1. **Keep the `byte[]` contract and default full-read semantics unchanged.** Existing callers and
   deterministic diagnostics keep the same behaviour; no public API is removed or renamed.
2. **Known-length full reads allocate exactly one result array.** `PdfByteReader.ReadAllAsync` checks
   `MaxSourceBytes` and the runtime array limit before allocating, then reads a seekable/known-length
   source directly into `GC.AllocateUninitializedArray<byte>(length)`. There is no rented intermediate and
   no second copy on the normal path; a stream that ends before its announced length is trimmed once to
   the bytes it actually held. Cold 500 MiB allocation falls from **1,061,195,856 B to 524,315,944 B**
   (`ReadAsync` on the 500 MiB fixture: 524,313,480 B, ~1.00005×), and no 512 MiB buffer is parked in the
   shared pool. The cost is one exact source array plus the parse objects, as before.
3. **Unknown-length streams are gathered in bounded pooled chunks.** Non-seekable inputs read into
   reusable 1 MiB `ArrayPool` chunks with `MaxSourceBytes` enforced as each chunk arrives, then copy once
   into the exact result array and return every chunk in `finally`. Peak live bytes are roughly two times
   the source (chunks plus result) and managed allocation is the exact result plus any pool misses; no
   enormous rented array is created or kept.
4. **Refusals carry machine-readable limit metadata.** Existing exception types and messages stay
   unchanged; `PdfSourceFormatException`/`PdfUnsupportedFeatureException`/`PdfReadLimitException` for limit
   refusals attach `PdfLimitInfo` through `Exception.Data` and `PdfLimitInfo.TryGet` (and keep the legacy `LimitName`/`LimitValue` keys for callers that already read them), with names such as `MaxSourceBytes`, `MaxSeekReadBytes`, `SeekReadTimeout` and `Array.MaxLength`. This is additive and testable without matching
   prose; the uniform typed `PdfLimitInfo` surface from issue #84 is carried beside the legacy keys.
5. **Incremental edits use the seek-based path when selected.** With `UseSeekBasedRead` or
   `UseAutomaticSeekBasedRead`, an incremental edit copies prior bytes through the bounded page cache using a
   pooled 64 KiB scratch block and writes the same appended revision as the full-read path. Encrypted
   incremental edits keep their existing `PdfEditPlanValidationException` (the engine retries full-read to
   preserve it), and damaged-table incremental edits keep the rebuilt-table refusal.
6. **Operations that must materialise stay explicit.** `ReadWithBytesAsync` returns the caller's array,
   PDF/A profile analysis/edits need contiguous bytes, layout sessions keep their parse after the source
   stream is released, and encrypted or damaged automatic fallbacks need the full-read path. Each is bounded
   by `MaxSourceBytes` with the metadata above, and `docs/measurements.md` §23 records the exact allocation
   and peak expectations.

### Alternatives rejected

- **Adopting segmented pooled backing inside the parser.** Generic scan throughput is good (9.9 ms for
  100 MiB with ~2.4 KB managed allocation), but the parser resolves every object by absolute `int` offset
  across lexer, object/stream parser, cross-reference reader, filters and scanners; replacing the backing
  is a second parser boundary with high parity risk and no requirement from the `byte[]` API.
- **BCL memory-mapped files.** Available without a package, but the copied scan was 8× slower than
  segmented reads in this harness (83.1 ms vs 9.9 ms), the API still needs a `byte[]` to satisfy existing
  contracts, and holding a mapping raises file-lifetime, truncation, platform and trimming/AOT caveats.
- **Changing the default path to lazy.** ADR-008 and issue #74 keep that opt-in/automatic because it changes
  encrypted and recovery behavior and adds budget/deadline limits existing callers did not choose.

## Consequences

- `PdfByteReader.ReadAllAsync` no longer uses a rented large pool buffer on known-length sources; the
  direct read is faster on the allocation path and does not inflate pool-retained memory. `PooledByteBuffer`
  remains used by authoring/decode paths.
- Limit refusals can be inspected through `PdfLimitInfo.TryGet`/`PdfException.Limit` (and the legacy `Exception.Data["LimitName"]`/`["LimitValue"]` keys) while existing `PdfSourceFormatException` tests and messages continue to work.
- Incremental edits of large seekable files are bounded when the caller enables the lazy path; with both
  flags off, incremental edits keep the unchanged contiguous full-read behavior.
- Tests in `PdfSeekBasedReaderTests.Materialization.cs` cover exact allocation, truncated-length streams,
  100/500/560 MiB limit metadata, unknown-length bounds, lazy incremental parity and bounded incremental
  cost; `PdfSeekBasedReaderTests.Budgets.cs` continues to pin lazy inspect/text budgets.
- Spike rows and commands are recorded in `docs/measurements.md` §23 and the competitive scoreboard; the
  `--full-read-backing` mode is part of `tools/SharpCorePDF.Measure`.
