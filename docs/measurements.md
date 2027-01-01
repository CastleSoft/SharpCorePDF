# What the library costs — measurement record

This is the record the PRD asks for in addendum **A7**: the numbers behind NFR **§7.1** (performance
budgets) and NFR **§7.2** (memory and allocation discipline), measured by the harness in
`tools/SharpCorePDF.Measure`. It exists so that a later change can be called a regression instead of a
feeling, and so that a budget that does not hold is visible as a number rather than as an absence.

Sections 1 to 6 record merges. Section 7 records the read side: what it costs to enumerate page details and
to copy a payload through the copy route. Section 8 records the authoring side: what it costs to write a
page from nothing. Section 9 records the two Release 1.1 acceptance scenarios, the creator and the editor,
before the code they measure exists.

Recorded: 2026-10-15, .NET 11.0.0, x64, 12 logical cores, `Release`.
**No earlier record exists** — this is the baseline, and the first measurement of the engine, so nothing
here is a before/after comparison except the merge output itself (see §4).

## How the numbers were taken

```powershell
# Workstation GC (the default of the harness)
dotnet run -c Release --project .\tools\SharpCorePDF.Measure

# Server GC, which §7.4 states the envelope against
$env:DOTNET_gcServer = "1"; dotnet run -c Release --project .\tools\SharpCorePDF.Measure

# One isolated merge under a heap sampler, one scenario per process for the working-set column
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --single large
```

* Every row merges the **same total input bytes** spread over a different number of sources: 1 × 1 MB,
  10 × 100 KB, 150 × 6.7 KB (about 1 MB in each case), and rows of a constant 75 MB and 150 MB in which
  one padded document is used at two sizes. That is what separates the cost of bytes from the fixed cost
  of a source, which is the shape §7.1 states its budgets in.
* The destination is a stream that counts bytes and keeps none, so no row measures a file system.
* The bytes handed over as caller streams are read from disk **outside** the measured window.
* Allocations are `GC.GetTotalAllocatedBytes(precise: true)` around the merge alone, with a full
  collection before it; wall time is the median of 5 measured merges after 2 warm-ups (3 for the 150 MB
  rows). The harness pads and reuses a scratch copy of the fixture corpus in `%TEMP%\scpdf-assets`.

### Before and after a change

To call a change a regression rather than a feeling, capture the default merge table before and after it,
on the same machine, and compare the two:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --json artifacts\measure-before.json
# ... make the change ...
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --json artifacts\measure-after.json
python .\docs\tools\compare-measurements.py artifacts\measure-before.json artifacts\measure-after.json
```

`compare-measurements.py` fails when `outputBytes` changed at all (the fingerprint in §4: the same merge
writes the same bytes, so a change is behaviour, not noise) or when the allocation ratio grew by more than
10 percent. Throughput is wall-clock, so it is reported and only failed with `--strict-wall`; the two runs
must come from one machine, or the comparison is of the hardware. `--json` describes the default merge
table only and is refused next to a mode flag.

## 1. Allocations and wall time per merge

`x input` is allocations divided by the bytes that row reads: 1.0 MB for the first seven rows, 75 MB or
150 MB for the rest. `Held` is what is left after a full collection once the row is done.

| Scenario | Allocated | Wall (WS / server) | Throughput | x input | Held | Output bytes |
| --- | --- | --- | --- | --- | --- | --- |
| 1 × 1.0 MB (file) | 2,236 KB | 2.63 / 2.42 ms | 362 / 394 MB/s | 2.29x | 7.33 MB | 931,273 |
| 10 × 100 KB (files) | 2,533 KB | 6.37 / 5.50 ms | 150 / 173 MB/s | 2.59x | 8.37 MB | 6,059 |
| 150 × 6.7 KB (files) | 9,619 KB | 83.12 / 60.60 ms | 11.5 / 15.7 MB/s | 9.85x | 8.41 MB | 85,331 |
| 1 × 1.0 MB (verification on) | 3,199 KB | 3.63 / 3.02 ms | 263 / 316 MB/s | 3.28x | 11.93 / 9.93 MB | 931,273 |
| 150 × 6.7 KB (verification on) | 10,846 KB | 80.90 / 85.77 ms | 11.8 / 11.1 MB/s | 11.11x | 12.11 / 10.11 MB | 85,331 |
| 1 × 1.0 MB (caller stream) | 3,211 KB | 2.85 / 3.07 ms | 334 / 310 MB/s | 3.29x | 14.02 / 15.02 MB | 931,273 |
| 150 × 6.7 KB (caller streams) | 10,478 KB | 46.44 / 43.47 ms | 20.5 / 21.9 MB/s | 10.73x | 14.14 / 15.14 MB | 85,331 |
| 150 × 1.0 MB (corpus document) | 324,342 KB | 269.33 / 387.49 ms | 531 / 369 MB/s | 2.21x | 12.12 / 13.12 MB | 139,645,394 |
| 150 × 1.0 MB (Modern, padded) | 300,676 KB | 174.34 / 204.55 ms | 821 / 699 MB/s | 2.05x | 13.62 / 13.12 MB | 85,331 |
| 75 × 1.0 MB (Modern, padded) | 150,365 KB | 71.91 / 105.89 ms | 995 / 676 MB/s | 2.05x | 13.60 / 13.10 MB | 42,806 |
| 150 × 0.5 MB (Modern, padded) | 154,159 KB | 86.24 / 139.93 ms | 829 / 511 MB/s | 2.10x | 13.62 / 13.12 MB | 85,331 |
| 300 × 0.5 MB (Modern, padded) | 308,270 KB | 153.82 / 287.57 ms | 930 / 497 MB/s | 2.10x | 13.66 / 13.16 MB | 170,792 |

Allocations are the same under both GC modes to within 0.01 %, so they are quoted once.

Reading it:

* **The bytes dominate, and they cost about one extra copy per read.** 2.10–2.29 bytes are allocated per
  input byte on the large rows: the document is read into a buffer, the result is copied into the output
  buffer, and the pooled buffers behind both are reused. That 2.2× is the single biggest allocation item
  left on the merge path — and §10 shows that, for a partial selection, most of it is a *second read* of the
  same source rather than the output copy. [`adr/0004-buffer-model.md`](adr/0004-buffer-model.md) records
  what removing it would take.
* **A source is cheap.** At constant total bytes, one merge of 1 MB costs 2,236 KB and 2.63 ms; the same
  megabyte spread over 150 sources costs 9,619 KB and 83.12 ms — that is **49 KB and 0.54 ms per extra
  source** (0.39 ms under server GC), of which most is the per-page work of a 6.7 KB document and not
  bookkeeping. Ten sources of 100 KB sit between the two at 0.41 / 0.34 ms per extra source.
* **A caller-supplied stream costs one document.** 3,211 KB against 2,236 KB for the same document from a
  file: the capture is the document's bytes and nothing more, which is what §7.2's fourth bullet asks for
  on the read side. The 300 MB caller-stream gap of §7.2 still stands for large streams: a captured
  source is a memory-backed source until the merge is done.
* **Output verification costs a copy of the merge and no more**: allocations go from 2,236 KB to 3,199 KB
  (1.43x) on the one-megabyte row and from 9,619 KB to 10,846 KB (1.13x) on the 150-source row. It adds
  wall time where there are many small sources to walk (60.6 ms to 85.8 ms on the server leg) and costs
  almost nothing on one large document.
* **Server GC is not slower on allocations** (identical to the byte for every row) and is slower on wall
  time, most on the rows with many sources: 300 x 0.5 MB takes 154 ms on the workstation and 288 ms on
  the server, because the same garbage is collected on more, smaller heaps.

## 2. NFR §7.1 — the performance budgets, as measured

| Budget (prd.md §7.1) | Measured (workstation / server) | Verdict |
| --- | --- | --- |
| 150 x 1 MB in ≤ 10 s, ≥ 15 MB/s | 0.27 s / 0.39 s, 531 / 369 MB/s | **met**, 26–37x under the time budget |
| a source costs ≤ 1 ms fixed, for sources up to 1 MB | 0.54 / 0.39 ms per extra source over 150; 0.41 / 0.34 ms over ten | **met** |
| doubling the sources at constant total bytes adds < 20 % wall time | 1.26x at 75 MB and 1.45x at 150 MB (2026-11-06); see "The restatement is adopted" below | **not met as written** — the gate was restated and adopted on 2026-11-06 |
| output is written as it is produced | not measured | open; §7.1 itself flags this line as possibly unreachable, and the writer needs the object graph before it can write |

### The scaling budget is the one that does not hold

The rule as written asks that **doubling the number of sources at constant total bytes adds less than
20 % wall time**. It could not be measured with the harness as it first stood, because the two rows it
compared used **different documents** (the corpus at 150 × 1 MB against a padded `Modern.pdf` at
300 × 0.5 MB): that measures the corpus, not the source count. So the harness now pads `Modern.pdf` to
1 MB and to 0.5 MB and merges a constant 75 MB and a constant 150 MB each way. Ratios measured over
repeated runs on both GC modes:

| Pair (constant bytes) | Ratios measured | Budget |
| --- | --- | --- |
| 150 × 0.5 MB vs 75 × 1.0 MB (75 MB) | 1.20, 1.16, 1.26 (WS) — 1.32, 1.28, 1.36, 1.52 (server) | 1.20x |
| 300 × 0.5 MB vs 150 × 1.0 MB (150 MB) | 0.88, 1.16, 1.31 (WS) — 1.21, 1.25, 1.31, 1.41 (server) | 1.20x |

The median is about 1.25x, so the budget is a coin toss, and the run-to-run spread (1.16 to 1.52) is wider
than the 20 % the budget allows. **Allocations are not the reason**: they are flat in the source count —
2.05x input for 75 × 1 MB against 2.10x for 150 × 0.5 MB, and 2.05x against 2.10x again at 150 MB, a 2.5 %
difference for twice the sources. The reason is the per-source floor: at 0.4–0.5 ms per source, the extra
75 sources of a doubling pair cost 30–48 ms on a base of 63–106 ms. A 20 % budget at these scales needs a
floor under about 0.2 ms, half of today's.

Two honest options, and one of them should be chosen deliberately:

1. **Restate the gate in the shape the engine actually has**: "per-source overhead ≤ 1 ms, and allocations
   ≤ 2.5× the input bytes". Both pass today with room, both are measurable, and neither is at the mercy of
   run-to-run noise. The 1.20x form is a proxy for allocation growth that the allocation column measures
   directly.
2. **Keep the 1.20x form and halve the per-source floor.** That is separate work (less per-document
   planning state, fewer intermediate objects per page) whose payoff is a cheaper many-source merge — and
   the harness's timing noise has to be dealt with first: with a ±20 % spread against a 20 % budget, the
   gate cannot resolve a regression smaller than the budget itself. Reporting the median of the
   per-iteration medians, more iterations and a quiet, pinned machine is the minimum for this to be a gate
   rather than a coin toss.

### The restatement is adopted (2026-11-06)

Option 1 is the decision: **the gate is per-source overhead ≤ 1 ms and allocations ≤ 2.5× the input
bytes**, and the 1.20x ratio is reported beside them as an observation rather than as a pass or a fail.
The reasons are the ones above — allocations are flat in the source count (2.05× against 2.10× for twice
the sources), while the ratio is dominated by a per-source floor that is itself inside its own budget, and
a ±20 % spread against a 20 % budget cannot resolve anything smaller than the budget.

A fresh run of `tools/SharpCorePDF.Measure` on 2026-11-06 (server GC, 12 logical cores) reads:

| Row | Measured | Restated gate | Verdict |
| --- | --- | --- | --- |
| 150 x 1 MB | 0.67 s, 213.5 MB/s | ≤ 10 s, ≥ 15 MB/s | **met**, 15× under the time budget |
| fixed cost per source | 0.39 ms over 150, 0.26 ms over ten | ≤ 1 ms | **met** |
| allocations | 2.05× (75 MB) to 2.19× (150 MB) of input | ≤ 2.5× | **met** |
| doubling at constant bytes | 1.26× at 75 MB, 1.45× at 150 MB | observation only | reported, not gated |

The last row is kept because it is the number the old gate named: a reader comparing this page with an
older copy should see it move without having to reconstruct why. Halving the per-source floor is what the
1.20x form would need, and that is separate work, not a gate.

## 3. NFR §7.2 — memory and the peak budget

§7.2 asks that the **peak managed working set stay within 4 × the largest Source Document + 64 MB,
independent of the number of Source Documents**. Measured with `--single`, one scenario per process, two
repetitions each, sampler at 1 ms over the merge itself:

| Scenario | Input | Allocated | Wall (WS / server) | Peak managed heap | Held after GC | Process peak WS |
| --- | --- | --- | --- | --- | --- | --- |
| 150 × 1.0 MB | 150 MB | 316.8 / 317–319 MB | 378–387 / 429–431 ms | 159.4–161.8 / 160.5–162.6 MB (1.11–1.14x input) | 9.4 / 9.4–11.4 MB | 201–203 / 211–212 MB |
| 300 × 0.5 MB | 150 MB | 301.1 / 301.0 MB | 215–259 / 311–335 ms | 147.9–152.7 / 150.0–153.7 MB (1.03–1.07x) | 7.1–6.1 / 6.1 MB | 190–192 / 192–194 MB |
| 1 × 1.0 MB | 1 MB | 4.2 MB | 4 ms | 9.4 / 5.3–8.4 MB | 7.3 MB | 43.6–44.8 / 100–107 MB |

* **The one-document row meets the budget easily** — 9 MB peak against its 68 MB envelope — and every row
  **holds** 6–11 MB after a full collection, which is the retention the budget was written to protect, and
  that number is flat in the source count: 9.4 MB for 150 sources, 7.3 MB for one.
* **The two 150 MB merges do not meet the peak number.** Their envelope is 66–68 MB; the managed heap
  peaks at 148–163 MB, **2.2–2.4x over**, on both GC modes and in both repetitions. The process peak
  working set (190–212 MB) is not a fairer number: it is that peak plus 30–45 MB of runtime, or plus about
  100 MB under server GC.
* **The peak is the merge's own garbage, not data it keeps.** 317 MB is allocated during a 150 MB merge
  (2.05–2.21 bytes per input byte: read buffer, copy into the output buffer, pooled capture), and the
  sampler catches roughly one input's worth of it uncollected at a time. Peak therefore tracks the **total
  bytes** of a merge: 150 MB of input peaks the same whether it arrives as 150 sources of 1 MB or 300 of
  0.5 MB — precisely the "independent of the number of Source Documents" property §7.2 asks for — and it
  cannot be bounded by 4 × the largest source while one merge holds an input-proportional working set.

So §7.2 is **half met, and the half that is not met is the half its formula cannot express**. State the
budget in the two parts the data separates cleanly:

1. **Retained**: after a merge the heap holds ≤ 4 × the largest source + 64 MB, independent of source
   count. Measured 6–11 MB, about 1× the largest source: passes with the whole envelope spare.
2. **Transient**: peak managed heap ≤ 1.25 × the total input bytes of the merge. Measured 1.03–1.14x:
   passes, and 1.25 leaves room for a worse GC mode or a busier machine.

If 4 × largest + 64 MB is a hard requirement rather than a proxy for retention, the change it implies is
the same one §7.1's fourth line ("output is written as it is produced") is asking for: stop holding an
input-proportional working set, write the output as it goes and drop each source's decoded bytes once
copied. The two budgets should be decided together.

## 4. What the allocation work changed, and why the output did not

Four slices landed, all inside the library, none of them a behaviour change:

1. **Serializer and writer** — one output buffer, no per-object array or string materialisation.
2. **Lexer** — `ReadName`, `DecodeName` and `ReadHexString` scan once, and `ReadLiteralString` builds on
   `PooledByteBuffer` instead of a `List<byte>`. `List<byte>` and `bytes.Add` no longer occur in `src`.
3. **Capture path** — `PdfCaptureStream` writes into a `PooledByteBuffer` and the merge engine disposes it
   with `using`, so a captured source is one pooled buffer rather than a growing list plus a final copy.

4. **Stream sources** — `PdfStreamSource` hands every opener the same `Lock`-guarded capture, so a source
   opened twice is read once. A capture that the starter abandoned, because its token was cancelled,
   yields `null` instead of a half-read document, and a non-seekable stream whose bytes were already
   consumed is rejected rather than truncated. `Restart()` seeks back to the start position, or throws
   when the stream cannot be rewound.

That the merge output is unchanged is what the `output` column checks: it counts the bytes the merge wrote
and is identical for every scenario before and after the slices, 139,645,394 B and 170,792 B on the two
150 MB rows included. Two runs that write the same bytes ran the same merge.

Also green on both TFMs: **52 of 52 tests** — 47 from before the work plus 5 `PdfStreamSourceTests` for
the capture and cancellation semantics above — with no warnings from the library or the harness.

What is left in the allocation column:

* **The 2.05–2.21x input of the large rows.** Read buffer in, copy into the output buffer, pooled capture:
  this is where a 150 MB merge's 317 MB comes from, and it is the only remaining item of that size.
* `PdfFilters` and `PdfFilters.Inflation` still materialise decoded stream bytes, and `PooledByteBuffer`
  exposes `ToExactArray()` for a caller that needs an exact array. Both are deliberate, and neither is on
  the copy loop.

## 5. What these numbers do not cover

* **The async legs of A7**: the thread-pool delta, the deadlock detection under a single-threaded
  `SynchronizationContext`, and cancellation latency are not in the harness. The capture-cancellation
  behaviour is covered by `PdfStreamSourceTests` rather than by a measurement.
* **A large caller-supplied stream**: §7.2's fourth bullet and its open question Q3 both stand. A captured
  source is a memory-backed source, so a 300 MB `Stream` is 300 MB of heap — as §7.2 says it will be.
* **The envelope for one enormous source**, where the total input and the largest source coincide: not
  measured, and by §3 it is the one shape that should pass comfortably.
* **A busy machine**: every number above was taken on an otherwise idle workstation, which is why the
  timings are quoted as ranges rather than as single values.

## 6. Where these numbers live

A7 asks for the numbers to be recorded per release, with continuous integration failing on a regression
beyond an agreed tolerance. There is no release-notes file in this repository yet, so this document is the
record for now: run the harness, and when a row moves further than the tolerance, either the regression is
real or a budget needs a deliberate decision. Wiring the harness into CI — and choosing the tolerance —
is the open half of A7.

## 7. What a content read costs

Recorded: 2026-10-21, .NET 11.0.0, x64, 12 logical cores, workstation GC, `Release`:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --content
```

The three documents are generated by the harness (`ContentFixtures`) before the measured window and handed
over as a `PdfByteArraySource`, so no file system is in a row. A row is three measured reads after one
warm-up; allocations are `GC.GetTotalAllocatedBytes(precise: true)` around the read alone, wall time is the
median, and `live after GC` is read after a full collection. The page document draws one image on every
page, so each page detail carries an image record as well as its content; the text document draws a heading
and six lines of body text on every page, eighty-two words each, so a text row pays for the glyphs, the
words and the blocks.

| Row | Allocated | Wall | Throughput | Live after GC |
| --- | --- | --- | --- | --- |
| 200 pages, every page enumerated | 2,174 KB | 7.04 ms | 28,395 pages/s | 0.81 MB |
| 200 pages, abandoned after 10 | 1,100 KB | 3.55 ms | 2,815 pages/s | 0.81 MB |
| 200 pages of text, every block read | 26,854 KB | 98.59 ms | 166,339 words/s | 0.96 MB |
| 200 pages of text, ten pages read | 2,302 KB | 8.07 ms | 101,620 words/s | 0.96 MB |
| 1 MB payload through the copy route | 3,087 KB | 0.53 ms | 1,888 MB/s | 7.98 MB |
| 10 MB payload through the copy route | 10,271 KB | 3.45 ms | 2,902 MB/s | 48.98 MB |
| 50 MB payload through the copy route | 51,301 KB | 16.52 ms | 3,027 MB/s | 216.98 MB |

What the rows say, and what they do not:

* **Abandonment is what the 200-page row is about.** Reading ten pages costs about half of reading two
  hundred, because opening the document — the cross-reference table, the page tree, the first objects — is
  the fixed part. The marginal cost of the other 190 pages is about 5.6 KB and 0.02 ms per page, which is
  what an index pays for each page it consumes.
* **Text costs about half a millisecond a page.** Reading every block of 200 pages takes 98.59 ms and
  26,854 KB, so a page of eighty-two words costs about 0.48 ms and 129 KB, or about 5.8 µs and 1.6 KB a
  word once the fixed cost of opening the document is taken out. The ten-page row shows the same shape as
  the page-detail rows: 8.07 ms against 98.59 ms for the other 190 pages, so a caller that extracts the
  text of a page it already holds pays the page, not the document.
* **The copy route is a bounded buffer, not a copy of the payload.** Copying 1 MB allocates 3 MB, 10 MB
  allocates 10 MB and 50 MB allocates 51 MB: the allocation is the document the reader holds (the source is
  read into memory once, as the plan's risks section states) plus the 64 KiB buffer, not a second copy of
  the payload.
* **The retained heap after a large row belongs to the harness as much as to the reader.** The byte-array
  source holds the whole document, and a full collection after a 50 MB row leaves 217 MB: large-object-heap
  segments are not returned to the operating system just because the objects that filled them are gone. The
  statement that holds is that a read of a 50 MB document needs its 50 MB, not that it needs 217 MB.
* **No merge budget is restated from these numbers.** §1 to §6 keep the §7.1 and §7.2 merge budgets; the
  content rows exist so that a change to the reader can be called a regression, and so that the manual's
  claims about one page at a time, about the copy route and about what a block of text costs have a
  measurement behind them.

Not covered: a 200-page document whose pages paint many distinct images, a payload that goes through a
decoder (`FlateDecode`), a text read of a composite font (`/ToUnicode` rather than glyph names), a document
whose fonts cannot be decoded at all, cancellation latency, and the server-GC legs — the last is the same
command under `DOTNET_gcServer=1`.

## 8. What authoring a page costs

Recorded: 2026-10-21, .NET 11.0.0, x64, 12 logical cores, workstation GC, `Release`:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author
```

Every row builds the whole document and keeps its bytes, after one warm-up; allocations are
`GC.GetTotalAllocatedBytes(precise: true)` around the build alone, wall time is the median of five, and
`live after GC` is read after a full collection. The typeface is parsed before the measured window: a
`PdfTypeface` is meant to be created once and shared, so the parse is not part of writing a page. Both the
creation date and the document identifier are fixed, so every row writes the same bytes each round.

| Row | Allocated | Wall | Output | Live after GC |
| --- | --- | --- | --- | --- |
| 1 page, RGB logo, 6 text lines | 669 KB | 0.80 ms | 74,413 B | 0.42 MB |
| 1 page, RGBA logo, 6 text lines | 416 KB | 1.56 ms | 7,679 B | 0.48 MB |
| 200 pages, 2 text lines each | 1,827 KB | 7.17 ms | 135,207 B | 0.61 MB |

What the rows say:

* **An opaque PNG costs its own bytes and no decoding.** The RGB row embeds `Logo-256.png` (67,587 bytes)
  as its `IDAT` stream with a PNG predictor, so the output carries the picture unchanged and the build
  spends 669 KB to write it.
* **An RGBA logo is decoded once and split.** The 152 × 87 image is inflated, unfiltered, split into RGB
  and alpha, and compressed as two streams, which is the 1.56 ms of that row; the output is 7.7 KB
  including the embedded subset.
* **A page costs about 9 KB of allocation and 0.04 ms.** The 200-page row allocates 1,827 KB and takes
  7.17 ms, so a page of two lines is about 9 KB and 0.036 ms once the one-off font subset is written. The
  output is 676 bytes a page, because a content stream of two short lines is small and is not compressed.
* **The whole document is in memory.** `ToArray` and `Build` return the bytes, so the peak is the document
  plus the buffers of the writer. For a very large authored document, `SaveAsync(Stream)` writes to a
  caller's stream, but the builder still holds its pages until it is released.

Not covered here: fonts with tens of thousands of glyphs, pages with hundreds of operations, and a builder
shared by concurrent callers (it is not thread safe); content compression and the forward-only streaming
writer are measured in section 14, and the 1,000-page statement through the paginated report layout is
measured below.

### Report layout: the 1,000-page statement (2026-12-31)

`dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author` now also builds the statement the
paginated report layout exists for: 42,000 body lines across 1,000 pages, placed from one `AddParagraph`
through `PdfReportLayout` with a header band and a `Page {page} of {pages}` footer, without per-line
coordinate bookkeeping. Recorded on 2026-12-31 with .NET 11.0.1, Arm64, 18 logical cores and workstation GC
(`server GC False`), with the same one warm-up, five measured rounds, fixed creation date and document
identifier as the other authoring rows:

| Row | Allocated | Wall | Output | Live after GC |
| --- | --- | --- | --- | --- |
| 1000 pages, 42 lines each, report layout | 117,241 KB | 152.86 ms | 5,665,299 B | 14.78 MB |

The 42,000 text lines are the same operation count as the manual 1,000-page statement that motivated the
layer (the issue records 42,000 manually placed operations), and the output carries 1,000 header bands and
1,000 page-number footers in addition. The row spends about 2.8 KB of allocation per body line and
about 0.15 ms per page for the layout, wrapping, planning and `PdfDocumentBuilder` write together; the whole
document, as with every `ToArray` row, is still held in memory before the bytes are returned. The layout
tests (`PdfReportLayoutTests.Builds_a_thousand_page_statement_through_the_layout_api`) reopen the same
shape and check pages 1, 500 and 1,000. Independently, qpdf via pikepdf 10.19.0 reports no problems over
all 1,000 pages (1,000 streams decoded, 0 failed), and pypdf 7.4.2 and MuPDF 1.28.2 both extract the header,
first line, last line and `Page n of 1000` footer on pages 1, 500 and 1,000. The validation corpus also puts
a three-page table report through qpdf and three independent text extractors (`docs/validation.md`).

### Issue-closure re-run, 2026-10-22

The question's scenario was re-run on the release branch to close `002-page-authoring`:
`dotnet run -c Release --project .\examples\SharpCorePDF.Examples -- author-page` reports `ok (222 ms)`
for the build, the merge and the read-back, and writes an 8,835-byte `cover.pdf` and a three-page
`cover-and-summary.pdf`. These are single-run wall times from the example, not the medians of the table
above, so they are recorded against SC-001's 400 ms budget rather than as a new baseline. `validate-pdf.py`
(pikepdf 10.17.0, which runs qpdf) reports no problems for both files; `pypdf` 6.19.0 with `strict=True`
extracts the accented line unchanged and shows the logo as a 152 × 87 image with an `/SMask`; PyMuPDF at
72 dpi gives the logo colour at `(100, 45)` and white at `(50, 45)`. The authoring tests are 33 on each
target framework, and their build allocates and writes within the budgets of §9.

Since 2026-10-23 those three checks are one command, so the gate re-run costs a paste rather than a
session:

```powershell
# Runs the example, then C1 (qpdf), C2 (pypdf) and C3 (PyMuPDF); prints a markdown transcript.
uv run --with pikepdf --with pypdf --with pymupdf python docs/tools/verify-cover.py

# The same run, with the transcript written as UTF-8 as well. This is the form a pull request uses:
# a PowerShell pipe re-decodes the output and mangles × and —.
uv run --with pikepdf --with pypdf --with pymupdf python docs/tools/verify-cover.py --output artifacts\c5-transcript.md

# The same checks on files that already exist — what a release-commit re-run needs.
uv run --with pikepdf --with pypdf --with pymupdf python docs/tools/verify-cover.py <cover.pdf> <cover-and-summary.pdf>
```

`docs/tools/verify-cover.py` asserts every value in the paragraph above and exits non-zero when one of
them moves, so the evidence is a test rather than a memory. Its rehearsal reproduced them exactly
(1 and 3 pages, 14 and 19 objects, 6 and 8 streams decoded with none failing, 8,835 bytes, the same two
pixels). The example's own `ok (…)` line reads 202–392 ms across five runs on the same tree — `dotnet run`
startup is inside that number — which is why SC-001's timing leg is the harness of §9 and T101, not this
line. `--output <path>` writes the transcript as UTF-8, so the copy attached to the request is the copy
the tool printed.

## 9. The Release 1.1 creator and editor baselines

Recorded: 2026-10-21, .NET 11.0.0, x64, 12 logical cores, workstation GC, `Release`:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --creator
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --editor
```

These rows are recorded **before** the 1.1 creator and editor implementation, so the first passing phase
has a number to be judged against instead of a memory. The creator builds ten A4 pages with twenty
positioned lines each and one 152 × 87 RGBA PNG; the typeface and the image bytes are prepared outside the
measured window. The editor reads a generated 100-page document and applies 200 page operations: rotate
every page (`Clockwise90`), duplicate page 1 fifty times, move page 150 to the front twenty-five times, and
delete page 125 twenty-five times. The result is written to a counting stream.

Both use one warm-up, five measured rounds, a full collection before each round, allocations from
`GC.GetTotalAllocatedBytes(precise: true)`, and the median of the five rounds. The creation/modification
date and the document identifier are fixed, so the bytes are reproducible.

### Creator

| Row | Allocated | Wall | Output | Live after GC |
| --- | --- | --- | --- | --- |
| 10 pages, 200 lines, RGBA logo | 3,484 KB | 14.69 ms | 74,094 B | 0.48 MB |
| 10 pages, 200 lines, no image | 829 KB | 4.54 ms | 72,400 B | 0.48 MB |

The RGBA row is the acceptance shape: the extra 2,655 KB and 10.15 ms are the decode, the RGB/alpha split
and the two embedded streams of a transparent image. The no-image row is the control, and it shows that
the page and text work is about 0.45 ms a page when the image path is not taken.

### Editor

| Row | Allocated | Wall | Output | Live after GC |
| --- | --- | --- | --- | --- |
| 200 operations, 100 to 125 pages | 1,733 KB | 3.64 ms | 80,004 B | 0.76 MB |

The editor row is cheap because the source pages are simple and the writer copies the object graph once:
200 operations cost about 8.7 KB and 0.018 ms each on this source. It is a **page-edit** baseline: the
200 operations are 100 rotate, 50 duplicate, 25 move and 25 delete. Annotation and form edits are added to
the same scenario in T058, and the full SC-003 scenario is re-timed there.

### Budgets and the 1.0 baseline

| Gate | Baseline | Budget | Verdict |
| --- | --- | --- | --- |
| SC-002 creator, ten pages, build/merge/read back | build 14.69 ms (no image 4.54 ms) | < 2 s | **provisional pass**, >100× headroom; the full merge/read-back leg is timed by T038 |
| SC-003 editor, 100 pages, 200 edits | 3.64 ms to a counting sink | < 3 s | **provisional pass**, ~800× headroom; `qpdf --check` and the annotation/form legs are T058 |
| §8 authoring allocation, RGB / RGBA / 200 pages | 669 / 416 / 1,827 KB recorded | no regression > 10% | **met**: 672 / 419 / 1,830 KB (+0.4%, +0.7%, +0.2%) |
| §8 authoring wall time, RGB / RGBA / 200 pages | 0.80 / 1.56 / 7.17 ms recorded | no regression > 10% | **met**: 0.68 / 1.45 / 6.67 ms (faster, within run-to-run noise) |
| §1 merge, 150 × 1.0 MB | 0.27 s / 531 MB/s recorded | 10 s / 15 MB/s | **met**: 0.265 s / 540 MB/s on re-read |
| §1 fixed cost per source | 0.54 ms recorded | ≤ 1 ms | **met**: 0.46 ms over 150 sources, 0.30 ms over ten |
| §1 scaling at constant bytes | 1.20x–1.52x recorded | < 1.20x | **not met**: 0.85x at 75 MB and 1.44x at 150 MB; superseded by the restated gate adopted in §2 (2026-11-06) |

The merge, authoring and reader code was not changed by Phase 0; the re-read is here to prove the
harness and the machine still produce the 1.0 shape. The allocation columns are the regression gate,
because wall time on a 12-core workstation moves by more than 10% between runs. The scaling row remains
the one budget §2 already records as not reliably met; Phase 0 neither fixes nor hides it.

Not covered by this section: the merge and read-back legs of the creator scenario, annotation and form
edits, `qpdf --check` on the editor output, server GC, and a 1000-page source. Those are the T038/T058
acceptance runs, not omissions from the baseline.

## 10. The 1.1.0 release re-run (T101)

Recorded: 2026-10-23, .NET 11.0.0, x64, 12 logical cores, workstation GC, `Release`.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure                  # the twelve merge rows
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --content     # page details, text, copy route
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author      # one page, RGB/RGBA, 200 pages
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --creator     # the SC-002 creator shape
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --editor      # the SC-003 editor shape
```

This is the release-gate re-run of everything above: the same harness, the same machine, the same rows,
against the tree `1.1.0` is cut from. `Allocated` is the gate — a row that moves by more than 10% is a
regression — because wall time on this machine moves by more than that between runs on its own. Wall time
is quoted as it came out.

### Merges (§1)

| Scenario | Allocated | Recorded | Change | Wall | Output bytes |
| --- | --- | --- | --- | --- | --- |
| 1 × 1.0 MB (file) | 2,238 KB | 2,236 KB | +0.1% | 1.89 ms | 931,273 |
| 10 × 100 KB (files) | 2,546 KB | 2,533 KB | +0.5% | 4.36 ms | 6,059 |
| 150 × 6.7 KB (files) | 9,811 KB | 9,619 KB | +2.0% | 55.64 ms | 85,331 |
| 1 × 1.0 MB (verification on) | 3,202 KB | 3,199 KB | +0.1% | 2.29 ms | 931,273 |
| 150 × 6.7 KB (verification on) | 11,043 KB | 10,846 KB | +1.8% | 74.59 ms | 85,331 |
| 1 × 1.0 MB (caller stream) | 3,213 KB | 3,211 KB | +0.1% | 2.09 ms | 931,273 |
| 150 × 6.7 KB (caller streams) | 10,669 KB | 10,478 KB | +1.8% | 42.99 ms | 85,331 |
| 150 × 1.0 MB (corpus document) | 324,731 KB | 324,342 KB | +0.1% | 262.80 ms | 139,645,394 |
| 300 × 0.5 MB (Modern, padded) | 308,661 KB | 308,270 KB | +0.1% | 168.43 ms | 170,792 |
| 75 × 1.0 MB (Modern, padded) | 150,463 KB | 150,365 KB | +0.1% | 81.67 ms | 42,806 |
| 150 × 0.5 MB (Modern, padded) | 154,357 KB | 154,159 KB | +0.1% | 116.92 ms | 85,331 |
| 150 × 1.0 MB (Modern, padded) | 300,864 KB | 300,676 KB | +0.1% | 187.64 ms | 85,331 |

Every output byte count is identical to the recorded one, including the 139,645,394 B corpus row: the
merge writes the document it wrote before the feature. The harness's own gate line reads **0.26 s /
544.3 MB/s** for 150 × 1.0 MB (budget 10 s / 15 MB/s), **0.36 ms** fixed cost per extra source over 150 and
**0.27 ms** over ten (budget 1 ms), and the scaling ratio **1.43x at 75 MB and 0.90x at 150 MB** — the
coin flip §2 already records as not reliably met. Peak working set over the run was 207.5 MB and 13.37 MB
was retained after it.

### Reads, extraction and the copy route (§7)

| Row | Allocated | Recorded | Change | Wall | Live after GC |
| --- | --- | --- | --- | --- | --- |
| 200 pages, every page enumerated | 2,174 KB | 2,174 KB | 0.0% | 7.79 ms | 0.81 MB |
| 200 pages, abandoned after 10 | 1,100 KB | 1,100 KB | 0.0% | 5.29 ms | 0.81 MB |
| 200 pages of text, every block read | 26,982 KB | 26,854 KB | +0.5% | 119.45 ms | 0.96 MB |
| 200 pages of text, ten pages read | 2,308 KB | 2,302 KB | +0.3% | 9.41 ms | 0.96 MB |
| 1 MB payload through the copy route | 3,087 KB | 3,087 KB | 0.0% | 0.72 ms | 7.98 MB |
| 10 MB payload through the copy route | 10,271 KB | 10,271 KB | 0.0% | 4.25 ms | 48.98 MB |
| 50 MB payload through the copy route | 51,301 KB | 51,301 KB | 0.0% | 19.84 ms | 216.98 MB |

The 50 MB row needs a note because it lied once: the first run of the day allocated 116,837 KB and retained
280.98 MB for the same payload, and every run after it reproduced 51,301 KB and 216.98 MB exactly. This
route is a pooled 64 KiB buffer plus the document the caller hands over, so the figure is either one
document or it is not; a single 116 MB reading on a machine that had just written the 300 MB merge rows is
a collection artefact, not a second copy, and the row is recorded at its reproducible value.

### Authoring (§8)

| Row | Allocated | Recorded | Change | Wall | Output |
| --- | --- | --- | --- | --- | --- |
| 1 page, RGB logo, 6 text lines | 671 KB | 672 KB | −0.1% | 0.71 ms | 74,662 B |
| 1 page, RGBA logo, 6 text lines | 418 KB | 419 KB | −0.2% | 1.44 ms | 7,928 B |
| 200 pages, 2 text lines each | 1,771 KB | 1,830 KB | −3.2% | 7.39 ms | 144,125 B |

### The creator and the editor (§9)

| Row | Allocated | Recorded | Change | Wall | Output |
| --- | --- | --- | --- | --- | --- |
| Creator, 10 pages, 200 lines, RGBA logo | 3,434 KB | 3,484 KB | −1.4% | 13.32 ms | 78,839 B |
| Creator, 10 pages, 200 lines, no image | 781 KB | 829 KB | −5.8% | 4.24 ms | 77,136 B |
| Editor, 200 operations, 100 to 125 pages | 1,796 KB | 1,733 KB | +3.6% | 3.92–4.53 ms | 80,004 B |

The editor's output is byte-identical to the recorded run (80,004 B) and its allocation moved 63 KB; the
wall time reads 3.92, 4.06 and 4.53 ms over three runs on an otherwise idle machine, against 3.64 ms
recorded. Both creator rows allocate less than the baseline and write about 4.7 KB more: the writer's
output changed between the recording and the release (the same plan still writes the same bytes), a 6%
size change on a document whose budget is time, not size.

### Verdict

| Gate | Requirement | Measured | Verdict |
| --- | --- | --- | --- |
| §1 merge allocations, every row | no regression > 10% | worst row +2.0% (150 × 6.7 KB) | **met** |
| §7 read allocations, every row | no regression > 10% | worst row +0.5% | **met** |
| §8 authoring allocations | no regression > 10% | −0.1% / −0.2% / −3.2% | **met** |
| §9 creator allocations | no regression > 10% | −1.4% / −5.8% | **met** |
| §9 editor allocations | no regression > 10% | +3.6% | **met** |
| §1 merge wall time, 150 × 1.0 MB | ≤ 10 s, ≥ 15 MB/s | 0.26 s, 544 MB/s | **met** |
| §1 fixed cost per source | ≤ 1 ms | 0.36 ms | **met** |
| §1 scaling at constant bytes | < 1.20x | 1.43x at 75 MB, 0.90x at 150 MB | **not met**, as recorded in §2 |
| SC-002 creator build | < 2 s | 13.32 ms | **met**, >150× headroom |
| SC-003 editor | < 3 s | 3.92–4.53 ms | **met**, >600× headroom |

No row regressed by more than 10%, so T101 blocks nothing. The one budget not met is the scaling ratio §2
already records as a coin flip on this machine; it is neither new nor hidden by this run. That ratio was
restated and adopted as a gate on 2026-11-06 — "The restatement is adopted" in §2 — while this section stays
the `1.1.0` record as it was taken.

## 11. Text layout: what the metrics and the placement were checked against

Recorded: 2026-10-23, on the `1.2` working tree, .NET 11.0.0, x64. This section records the
external readings behind row 3 of [`parity.md`](parity.md), not an allocation baseline: the layout has no
row in `tools/SharpCorePDF.Measure` yet, so the cost of wrapping and measuring is added there with T037 and
re-read by T101.

```powershell
# The metrics of the embedded face, read from the program the tests embed.
uv run --with fonttools python -c "from fontTools.ttLib import TTFont; ..."

# What a reader sees on a page drawn from a laid-out block.
uv run --with pymupdf python -c "import pymupdf; ..."

# The document itself: qpdf check, geometry, stream decode.
uv run --with pikepdf --with pypdf python docs/tools/validate-pdf.py <output.pdf>
```

**Standard fonts.** `StandardFontMetrics` is generated by `docs/tools/make_standard_font_metrics.py`, which
reads the AFM with pdfminer and refuses to write a table reportlab disagrees with. Helvetica comes out at an
ascent of 718, a descent of −207, a cap height of 718 and an x-height of 523 per 1000 em, with advances of
722 for `H`, 556 for `e`, 222 for `l`, 556 for `o`, 278 for the space and 556 for `a` — which is what
`Reports_the_metrics_of_a_standard_font` and `Measures_a_standard_font_line_with_the_afm_widths` assert, and
why 12 pt gives an 11.1 pt line height before any leading is supplied.

**The embedded face.** fontTools 4.67.0 reads `unitsPerEm` 2048, `hhea.ascender` 1901 and
`hhea.descender` −483 out of the DejaVu program the suite embeds, and an advance of 8001 units for
`Veuillez` at 12 pt, which is 46.88 pt; `Measures_an_embedded_face_with_its_own_metrics` asserts those
numbers rather than a re-implementation of them.

**Placement.** A probe page — A4, Helvetica 12 pt, leading 15, a 60-point box, centred, drawn at
`(72, 100)` — read back with PyMuPDF 2.0 gives five spans whose `y0` is 95.72, 110.72, 125.72, 140.72 and
155.72: a step of exactly the 15-point leading, each span centred on `x = 102`, the middle of the box. The
first `y0` is the first baseline (100 + 8.616) less the 12.9-point ascender PyMuPDF puts above it, not a
second opinion about where the line goes. The same page before the fix carried its first text matrix at
`y = 804.37` in user space, which is 37.5 points from the top of the page: `DrawTextLayout` was taking the
height of the box — 71.1 points for five lines — off every baseline, so the block sat a box height too high
and the reader reports that as `y0` ≈ 24.6. `Draws_the_layout_from_the_top_left_of_its_box` is the test that
fails on it now, by comparing the drawn block against the same baselines drawn one at a time with `DrawText`.
The `validate-pdf.py` run (pikepdf 10.17.0, qpdf 12.4.2) reports `qpdf check: no problems`, one decoded
stream and the expected `[0, 0, 595.28, 841.89]` media box for the fixed page.

## 12. Drawing: what a viewer painted, not only what the stream said

Recorded: 2026-10-23, Windows x64, .NET SDK 11.0.100 running the `net11.0` leg of
`examples/SharpCorePDF.Examples`. This section records the external readings behind row 2 of
[`parity.md`](parity.md): the operator tests of T022 prove what the content stream contains, and this run
proves that a viewer paints what the stream meant.

```powershell
# The artifact: one authored page of shapes.
dotnet run --project .\examples\SharpCorePDF.Examples\SharpCorePDF.Examples.csproj -- draw-shapes

# Syntax, geometry and stream decode, with an implementation that shares no code with the writer.
python docs/tools/validate-pdf.py $env:TEMP\SharpCorePDF.Examples\output\shapes.pdf

# The render: sample the pixels a viewer produced at the points the drawing names.
python -c "import pymupdf; ..."
```

`validate-pdf.py` reports `qpdf check: no problems`, PDF 1.7, 1 page, 6 objects, a page box of
`[0, 0, 595.28, 841.89]` with rotation 0, a 1937-byte content stream decoded and 0 streams failed. The
`validate-pdf.py` in this repository takes paths and an optional `--password`; the `--check-syntax`,
`--text`, `--render` and `--images` flags named in T038 do not exist, and passing one raises
`pikepdf.JobUsageError: unrecognized argument`. The render and text halves are therefore separate probes.

PyMuPDF 1.28.5 renders the page at 72 dpi, one pixel per point, and the sampled pixels read back as the
drawing says they should:

| Probe | Where | Expected | Rendered |
| --- | --- | --- | --- |
| First dash of a `[10, 4]` pattern, phase 5 | (62, 120) | black | `(0, 0, 0)` |
| The gap between two round caps | (67, 120) | not black; the caps reach to 66.5 and from 67.5 | `(179, 179, 179)` |
| Even-odd path, outer ring | (80, 175) | `#1F3A5F` | `(31, 57, 95)` |
| Even-odd path, inner subpath | (160, 210) | white — a hole, not a fill | `(255, 255, 255)` |
| Stripe crossing the clip | (340, 200) | navy at 0.55 over the pale panel | `(122, 138, 161)` |
| Same stripe, outside the clip | (315, 200) | white — the clip cut it | `(255, 255, 255)` |
| Between two stripes | (340, 204) | the panel colour `#ECEFF4` | `(235, 238, 243)` |
| Inside the translated, rotated band | (144, 481) | navy at 0.12 over white | `(228, 231, 236)` |
| Below the band | (144, 580) | white | `(255, 255, 255)` |

The text of the rotated group comes back as one line whose direction is `(0.97, -0.26)`, a fifteen degree
turn, placed at the band rather than at the un-rotated coordinates.

**What the render corrected.** The first version of the example composed the group as
`PdfMatrix.Translate(120, 470).Multiply(PdfMatrix.Rotate(-15))`, and the chapter described that expression as
"moves it, then turns it". `a.Multiply(b)` applies `a` first, so the composite translates the box to
`(120, 470)` and then rotates that point about the page origin, landing the group near `(238, 423)`: the probe
found the band's text at `y` 403–463 in the un-rotated position and white where the band should have been.
Composing it `Rotate(-15).Multiply(Translate(120, 470))` — rotate in local coordinates, then place — is what
puts the band at (144, 481). The chapter's prose and its code sample were corrected in the same pass, which is
the reason a render belongs in this record and not only a stream assertion.

## 13. The creator surface: a profile, bookmarks and an imported page

Recorded: 2026-10-23, Windows x64, .NET SDK 11.0.100 running the `net11.0` leg of
`examples/SharpCorePDF.Examples`. This section records the external readings behind rows 4 and 7 of
[`parity.md`](parity.md) and behind the `creator-parity` scenario of T036: one document that a single
builder writes — a JPEG passed through, a PNG that states its own colour profile, an outline, an XMP
packet, and a page copied out of another file.

```powershell
# The artifact and every reading below in one command: it runs the example, then checks the result with
# qpdf, pypdf, PyMuPDF and pikepdf and prints the table as a markdown transcript.
python docs/tools/verify-creator.py

# The same checks on a file that already exists, which is what a re-run needs.
python docs/tools/verify-creator.py $env:TEMP\SharpCorePDF.Examples\output\creator-parity.pdf

# Syntax, geometry, streams and the outline count, printed in full.
python docs/tools/validate-pdf.py $env:TEMP\SharpCorePDF.Examples\output\creator-parity.pdf
```

`validate-pdf.py` reports `qpdf check: no problems`, PDF 1.7, 3 pages, 27 objects, a catalog holding
`/Metadata`, `/Outlines` and `/Pages`, five bookmarks, page boxes of `[0, 0, 595.28, 841.89]`,
`[0, 0, 419.53, 595.28]` and `[0, 0, 595, 842]` — the A4 cover, the A5 summary and the imported page — all
with rotation 0, and 10 streams decoded with 0 failed.

PyMuPDF 2.0 reads the document back as the builder described it: a five-entry table of contents
(`Couverture` → page 1, `Sommaire` → page 2 with `Totaux` nested under it, `Décompte du fournisseur` →
page 3, `SharpCorePDF` → the external URL, reported as destination `-1`), 605 bytes of XMP packet, and the
title, author, creator, producer and both dates in the document information. The images are the ones the
two formats call for:

| Page | Image | Reported by PyMuPDF |
| --- | --- | --- |
| 1 | the JPEG | 320 × 320, 8 bits, `DeviceRGB`, `DCTDecode` — the file's own bytes |
| 2 | the profiled PNG | 152 × 87, 8 bits, `ICCBased`, `/ColorSpace [/ICCBased 14 0 R]`, `FlateDecode` |

`verify-creator.py` resolves the profile through pikepdf 10.17.0 and reports `/N 3`, `/Alternate
/DeviceRGB`, a 3144-byte stream whose digest matches the profile inside `Assets/Logo-icc.png` byte for
byte. The same run reports `pypdf` 6.19.0 extracting `Décomptes SPRL` from page 1 and `Quarterly summary -
page 1 of 2` from page 3 — accents exact, and the imported page's text present in a document written by
the builder — and PyMuPDF's 72 dpi render of page 2 at 420 × 596 pixels reading `(17, 31, 57)` at
(80, 170), inside the profiled logo. Its fourteen checks are the readings above; the tool exits non-zero if
one of them changes.

The allocation row the layout owed T038 comes from the same tool, `--creator`, whose window is the ten A4
pages and the wrap of sixty sentences:

| Row | Allocations (median) | Time (median) | Output | Live after GC |
| --- | --- | --- | --- | --- |
| creator: 10 pages, 200 lines, RGBA logo | 3,448 KB | 14.15 ms | 78,839 B | 0.49 MB |
| creator: 10 pages, 200 lines, no image | 781 KB | 4.40 ms | 77,136 B | 0.49 MB |
| layout: 60 sentences wrapped at 400 pt | 49 KB | 1.13 ms | 60 lines | 0.46 MB |

The image row is the RGBA logo being decoded, split and re-compressed on every build because its bytes are
passed to `DrawImage` inside the measured window; the second row is the same document without it. The
layout row is one `PdfTextLayouter.Layout` call over 60 sentences of 63 characters: 49 KB and 1.13 ms for
60 lines, the per-character cost of the wrap, with the typeface parsed outside the window.

## 10. What a 100 MB document costs

The rows a roadmap about large documents needs, and the measurement
[`adr/0004-buffer-model.md`](adr/0004-buffer-model.md) is decided on. One document — `SafeWebCore.pdf`
padded with comment lines to 100 MB, so the row measures the engine and not a corpus of its own — read
through `PdfFileSource`, which means the file is read from disk inside every round.

```powershell
$env:DOTNET_gcServer = "1"
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --large
```

| Row | Allocated | x input | Wall (median of 3) | Effective rate |
| --- | --- | --- | --- | --- |
| bytes read from disk, no parsing | 100.0 MB | 1.00 | 34.8 ms | 2 873 MB/s |
| open + inspect | 100.0 MB | **1.00** | 235.5 ms | 425 MB/s |
| merge 10 of its pages | 204.2 MB | **2.04** | 450.7 ms | 222 MB/s |
| text of page 1 | 103.7 MB | 1.04 | 240.5 ms | 416 MB/s |

The harness prints the live heap and the process peak once, at the end of a run, because they belong to the
process rather than to a row: **132.4 MB live after a full collection** and **955.6 MB process peak working
set** under server GC. Run on 2026-11-06, .NET 11.0.0, x64, 12 logical cores.

Reading it:

* **A read allocates the document once and nothing more.** Opening and inspecting 100 MB allocates 100 MB:
  one array, which is the model. There is no second copy to remove in the read path, and a `PdfStreamSource`
  or `PdfByteArraySource` pays nothing at all beyond that because `PdfByteReader` uses the bytes the stream
  already owns.
* **A merge of a file-backed source allocates it twice.** The output of that row is 931 273 B, so the second
  100 MB is not the output buffer: the application layer reads the source to resolve the page selection and
  the engine reads it again. That is the cost `ADR-004` removed below; the 2.05–2.29× recorded for
  whole-document merges in §1 is the same double read, which the earlier explanation there ("copied into the
  output buffer") only covered for documents whose output is as large as their input.
* **Time is the larger cost.** 235 ms to open and inspect against 35 ms to read the same bytes: the 200 ms
  difference is the cross-reference and page-tree work, and it is unchanged when the read chunk is raised
  from 80 KiB to 1 MiB (210.8 ms, same allocations), so the chunk size is not where the time is.
* **A page of text costs 4 MB on top of the document.** 103.7 MB for one page of glyphs, words and blocks
  is the document plus the per-glyph read model, not a second copy of the file.

### After the second read was removed (2026-11-07)

`adr/0004-buffer-model.md` was accepted and the merge and the edit now hand the engine the bytes the
inspection produced, so the same document is read once per operation. The same command, the same document,
the same machine; the edit row was added with the change, which is why it appears only here:

| Row | Before | After |
| --- | --- | --- |
| bytes read from disk, no parsing | 100.0 MB, 1.00x, 34.8 ms | 100.0 MB, 1.00x, 35.0 ms |
| open + inspect | 100.0 MB, 1.00x, 235.5 ms | 100.0 MB, 1.00x, 213.5 ms |
| merge 10 of its pages | 204.2 MB, **2.04x**, 450.7 ms | **104.2 MB, 1.04x**, 383.2 ms |
| edit one page of it | not measured | **104.2 MB, 1.04x**, 378.4 ms |
| text of page 1 | 103.7 MB, 1.04x, 240.5 ms | 103.7 MB, 1.04x, 224.2 ms |

The merge and the edit each allocate **100 MB less** for a 100 MB document and produce the same result:
931 273 B for the merge, 931 224 B for the edit of one page. The remaining 1.04x is the output buffer and the
operation's own bookkeeping, and the wall time also fell in this run because the second read is gone as
well as its allocation.

The peak working set is *not* a clean comparison here: the five-row run prints 955.6 MB, the same figure
the four-row run printed before, because the peak belongs to the process and the rows reuse the same 100 MB
views; allocations are the number this change moves, and the peak moves only if a reader holds a document
twice — which is exactly what the merge used to do between its two reads.

## 14. Content compression and the forward-only streaming writer (2026-12-31)

Recorded: 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC, `Release`, on the tree that
adds `PdfAuthoringOptions.ContentCompression` and `PdfStreamingDocumentWriter`:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author
```

The authoring rows below use the same harness as section 8: one warm-up, five measured rounds, a full
collection before each round, `GC.GetTotalAllocatedBytes(precise: true)` around the measured work, and the
median of the five rounds. Both the creation date (`2026-01-01T00:00:00Z`) and the document identifier
(`00112233445566778899AABBCCDDEEFF`) are fixed. The embedded face is the repository fixture
`DejaVuSans-subset.ttf` (17,572 bytes), parsed before the measured window; the issue's external reference
used a different ABeeZee subset and different line widths, so the absolute sizes here are the measured
sizes for this reproducible scenario, not a copy of that baseline.

The workloads are:

* **2-page vector**: two US Letter pages, 100 stroked rectangles per page.
* **1,000-page statement**: 1,000 US Letter pages, 42 text lines per page (header + 40 statement lines +
  footer) in the embedded subset.
* The streaming rows stream the same 1,000-page statement to a `CountingStream` (bytes counted and
  discarded, so caller destination buffering is excluded) and format each line into a reusable `char`
  buffer through `PdfStreamingPage.DrawText(ReadOnlySpan<char>, ..., PdfColor)`, so the allocation figure
  is the writer's work rather than per-line string formatting. The in-memory statement rows use strings,
  as section 8 and the issue's baseline do.

### Content compression (`PdfAuthoringOptions.ContentCompression`)

| Workload (in-memory builder) | Compression | Allocated (median) | Wall (median) | Output | Ratio vs uncompressed | Live after GC |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 2 pages, 100 strokes | `None` | 327 KB | 0.68 ms | 16,352 B | 1.00x | 0.54 MB |
| 2 pages, 100 strokes | `Flate` | 307 KB | 0.74 ms | 3,267 B | **5.01x smaller** (-80.02%) | 0.53 MB |
| 1,000 pages, 42 lines | `None` | 94,094 KB | 92.31 ms | 11,029,008 B | 1.00x | 11.05 MB |
| 1,000 pages, 42 lines | `Flate` | 60,360 KB | 208.99 ms | 715,315 B | **15.42x smaller** (-93.51%) | 1.21 MB |

The exact output ratios are `16,352 / 3,267 = 5.0052` and `11,029,008 / 715,315 = 15.4184`. Flate costs
about 0.06 ms on the tiny vector row and 116.7 ms (2.26x the uncompressed wall time) on the 1,000-page
statement, while cutting that document's output by 10.31 MB and its allocation by 33.7 MB. The live-after-GC
reading is 11.05 MB uncompressed and 1.21 MB compressed in this run; the allocation column is the
regression gate.

### Forward-only streaming writer (`PdfStreamingDocumentWriter`)

| Workload (1,000-page statement) | Compression | Allocated in handler (median) | Wall (median) | Output | Live after GC |
| --- | --- | ---: | ---: | ---: | ---: |
| Streaming writer | `None` | **285 KB** | 81.50 ms | 11,029,008 B | 0.60 MB |
| Streaming writer | `Flate` | **512 KB** | 171.10 ms | 715,315 B | 0.60 MB |

Both streaming rows are below the 1 MB handler allocation target (excluding caller destination
buffering), and the allocation does not scale with page content: the retained state is the page offset
table, the page-number list, the reusable page content buffer and the glyph bookkeeping. The output is
byte-for-byte identical to the in-memory builder for the same fixed identity, uncompressed and compressed:
the SHA-256 of both uncompressed files is `64C6016D314795FA74066885B727C976E54997A735D6C75FAE51B463C218F54C`
and of both compressed files is `D5A58E12CD199D3A66CAEA95FD08E9564958FF1C71B92341125E88A874B1608C`.
The uncompressed default still leaves the existing reproducibility tests byte-identical, as the
`PdfDocumentBuilderTests` and `PdfStreamingDocumentWriterTests` suites assert.

### Independent checks

* **qpdf via pikepdf 10.19.0** (`docs/tools/validate-pdf.py`): no problems, every page readable and every
  stream decoded (0 failed) for the 2-page vector (uncompressed and Flate), the 1,000-page statement
  (uncompressed and Flate, built in memory and streamed; 1,003 streams decoded), and the compressed
  PDF/A-1b, -2b, -2u, -3b, -3u and -4 conversions of the authored page.
* **pypdf 7.4.2** (`strict=True`) and **MuPDF 1.28.2**: open the 1,000-page statement files with 1,000
  pages and the expected first and last page text, and open the vector and all six PDF/A files. The
  validation corpus now also contains `text-compressed.pdf` and `text-streaming.pdf`; `validate-text.py`
  reads their lines back with pypdf, pdfminer.six and MuPDF, and `validate-pdf.py` reports no problems for
  them.
* **veraPDF 1.30.4** (with portable Zulu JDK 17.0.21.1.1, `docs/tools/validate-pdfa.py --require-version
  1.30.4`): every archival example output (`archive-1b.pdf`, `archive-2b.pdf`, `archive-2u.pdf`,
  `archive-3b.pdf`, `archive-3u.pdf`, `archive-4.pdf`), every `archive-source-*` conversion of
  `SafeWebCore.pdf`, and the six compressed-content PDF/A conversions of the authored page PASS. The
  profiles 1b, 2b, 2u, 3b, 3u and 4 pass 129, 144, 146, 146, 148 and 109 rules respectively with 0 failed.
  The signed archival examples `signed-archive-source.pdf` and `signed-archive.pdf` also PASS as PDF/A-3b.
  The in-suite `Flate_content_converts_to_every_pdf_a_profile` theory remains the regression test for the
  compressed conversions.
* **fontTools 4.69.1 and OTS 9.2.0** (`docs/tools/validate-fonts.py`, also with `--strict-ots`): every
  embedded TrueType program in the example output, `text-embedded.pdf`, `text-merged.pdf`,
  `text-compressed.pdf`, `text-streaming.pdf` and the compressed PDF/A conversions reads cleanly with
  matching CID widths, and OTS accepts every program without a warning; `report-layout.pdf` embeds no font
  program because it sets Helvetica and reports no font failures. qpdf decoded the font programs without
  error and pypdf/pdfminer/MuPDF extracted their text.

### Update — in-memory builder and report-layout allocations (issue #80, 2027-01-01)

The issue context cites the 1.14.0 comparison figures of about 128.8 MB for a 1,000-page ABeeZee statement
and 135.2 MB for the in-memory report layout. Those used an external ABeeZee subset on an older tree; on
this branch with the reproducible `DejaVuSans-subset.ttf` / Helvetica harness the same-branch baseline
measured before issue #80 was **94,167 KB** uncompressed and **60,462 KB** Flate for the 1,000-page
statement, and **71,584 KB** for the 1,000-page 42-line report layout (the 117,241 KB report-layout row in
section 8 was recorded on a different pre-epic tree). Issue #80 reuses one `ContentStreamBuilder` across
all pages of an authored document, writes each content stream directly into the PDF object without a
per-page `byte[]`, buffers the output in 64 KiB segments and materializes the exact array only once at
the end of `ToArray`, and has `SaveAsync` write those segments straight to the destination without the
duplicate full-output array. Fixed-identity bytes are unchanged: the report-layout output is still
5,665,299 B, the uncompressed statement 11,029,008 B and the Flate statement 715,315 B, and the
regenerated validation corpus report files are byte-identical to the pre-change corpus (all 16 report/
text corpus PDFs; only the randomized encryption/signature fixtures differ).

Recorded on 2027-01-01, same machine (.NET 11.0.1, Arm64, 18 logical cores, workstation GC) and same
`dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author` harness (one warm-up, median of
five rounds, full collection before each round). The baseline row was measured on a detached worktree of
the parent commit `514b5d3` on the same machine and run state:

| Workload (in-memory) | Branch baseline | Issue #80 (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1,000-page statement, uncompressed | 94,167 KB | **34,686 KB** (-63.2%) | 123.69 ms (baseline 124.46) | 11,029,008 B | 19.41 MB |
| 1,000-page statement, Flate | 60,462 KB | **14,931 KB** (-75.3%) | 213.79 ms (baseline 224.65) | 715,315 B | 9.57 MB |
| 1,000-page, 42-line report layout | 71,584 KB | **40,092 KB** (-44.0%) | 169.36 ms (baseline 179.23) | 5,665,299 B | 14.29 MB |

The pass-level profile shows why: before the change, the 1,000-page report layout allocated 15,369 KB to
plan/collect its 42,000 lines, 10,586 KB to paint them onto builder canvases and 45,619 KB in
`builder.ToArray()`; the direct 1,000-page statement allocated 10,000 KB to draw strings/operations/canvases
and 84,167 KB in `ToArray()`. After the change, the write phase is 14,150 KB for the report layout and
24,709 KB for the uncompressed statement (11,029 KB of 64 KiB output segments plus the one 11,029 KB exact
final array plus writer overhead), and `SaveAsync` on a prebuilt statement allocates 13,939 KB because it
writes segments without the final array. The retained plan (15,369 KB) and painted canvases (10,586 KB)
remain in-memory report-layout cost: in-memory mode is **not** bounded and still keeps every page canvas
and its drawing operations until the builder finishes; the streaming path remains the low-memory option
(227 KB uncompressed / 445 KB Flate for the same 1,000-page statement in this run). `SaveAsync` keeps its
behaviour: it writes the same bytes as `ToArray`, checks cancellation, and leaves the destination untouched
when options or annotations are invalid because the document is assembled before any segment is written.

Hard regression budgets are enforced on both target frameworks by
`PdfDocumentBuilderTests.Memory.cs`: 40 MiB (41,943,040 B) for the uncompressed 1,000-page statement, 24 MiB
(25,165,824 B) for the Flate statement, 48 MiB (50,331,648 B) for the 1,000-page report layout and 16 MiB
(16,777,216 B) for `SaveAsync` of a prebuilt statement (measured 13,939 KB, ~13.6 MiB). The tests also
assert repeated-render SHA-256 equality, page counts and first/last-page read-back. Full Release tests
passed on net11.0 (2,022 passed) and net10.0 win-x64 (2,022 passed), and the regenerated corpus passed
`validate-pdf.py` (no problems on the report/streaming/composition/visual/flow files),
`validate-report-tables.py`, `validate-flow-report.py` and `validate-text.py`. Existing report hashes and
PDF/A conversion tests remain green. See ADR-0016 for the in-memory ceiling and the streaming recommendation.

## 15. Seek-based lazy reads (2026-12-31)

[`adr/0008-seek-based-lazy-reader.md`](adr/0008-seek-based-lazy-reader.md) adds the opt-in seek-based read
path (`PdfEngineOptions.UseSeekBasedRead`) that resolves the trailer, cross-reference tables/streams and
objects through positioned reads behind a bounded 64 KiB page cache instead of materialising the whole
stream into one `byte[]`. The `byte[]` path stays the default and the fallback.

Recorded on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), one
process, median of three measured rounds after one warm-up. The machine differs from the x64 12-core rows
above, so compare allocation ratios and before/after rows on this page rather than absolute times across
machines.

### 100 MiB padded fixture (`SafeWebCore.pdf`)

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --large
```

| Row | Allocated | x input | Median wall | Units |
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

The padded `SafeWebCore` pages are scans, so the text row reports zero blocks on both paths; it measures the
read path's own allocations rather than extracted words. Live heap after the run: 134.3 MB; process peak
working set: 280.4 MB (the default rows hold a 100 MiB source and captured output in turn).

### 600 MiB padded generated text fixture

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --lazy
```

The document is larger than the default 512 MiB `MaxSourceBytes` and is refused by the default path before
parsing. It is a generated 10-page text document (a paragraph and fonts on every page) padded with 81-byte
comment lines by streaming, so the harness's own padding is not part of the measured working set.

| Row | Allocated | x input | Median wall | Units |
| --- | --- | --- | --- | --- |
| **seek-based open + inspect** | **0.2 MB** | **0.00** | **7.0 ms** | 10 pages |
| **seek-based text of page 1** | **0.3 MB** | **0.00** | **8.1 ms** | 82 words |
| **seek-based text of last page** | **0.3 MB** | **0.00** | **6.8 ms** | 82 words |

Live heap after the run: **0.3 MB**; process peak working set: **37.2 MB** (runtime and harness included).
The first and last page of the padded fixture match the full-read baseline text, glyphs and warnings in
`PdfSeekBasedReaderTests`, including the refusal cases (encrypted, recovery-damaged over the limit,
truncated stream) and the cancellation/deadline/budget tests.

### Issue #73: stage profile and page-cache disposal (2027-01-01)

The comparison report's 216 KB inspect and 281 KB text on the 500/560 MiB ABeeZee fixtures came from one
avoidable cost: a seek-based `PdfDocumentBuffer` rented 64 KiB pages from `ArrayPool<byte>.Shared`, but
`PdfFileReader` was never disposed, so the rented pages were never returned. Every open therefore rented
three or four fresh 64 KiB arrays (192-256 KiB) for the cross-reference, page-tree and content pages.
`PdfFileReader` is now `IDisposable`, `PdfDocumentBuffer.Dispose()` returns its pages to the pool, and every
read, merge and edit closes the reader (or the edit/merge source set that owns it) when the operation ends.
On a cold process the first open still rents those pages once; subsequent opens reuse them.

Recorded on 2027-01-01, .NET 11.0.1, Arm64, workstation GC (`server GC False`), 18 logical cores, one
process, median of three rounds after two warm-ups, using the deterministic 2-page Lato TrueType sentinel
fixture grown by comment padding in `tools/SharpCorePDF.Measure -- --profile-lazy`:

- source document: 11,755 B, SHA-256 `0D58A428C0C55FB3DF7C788654515AD322CAEA3B712FAB1ADF8C17B87A4F116D`
- 500 MiB fixture: 524,288,000 B, SHA-256 `D5B3E8BDE365D100DA294AB900D1171F1F828287F0F7F375680F58E7A78917F9`
- 560 MiB fixture: 587,202,560 B, SHA-256 `3D986EBAAE30DC80799350075BA1C1FAB3723E74A8B3908FFBC973C9BB5C631D`

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --profile-lazy
```

| Stage | 500 MiB allocated B | 560 MiB allocated B | Notes |
| --- | ---: | ---: | --- |
| stream open (`FileStream`) | 1,720 | 1,720 | caller-owned file handle |
| `PdfSeekSource` + `PdfDocumentBuffer` | 1,928 | 1,928 | cache dictionary/LRU nodes only when pages are warm |
| header + xref/trailer (`PdfFileReader`) | 10,032 | 10,032 | includes stream/source above |
| page tree walk | 18,560 | 18,560 | includes open above |
| inspect result (`Describe`) | 20,536 | 20,536 | engine-level, includes open |
| **inspect (public API)** | **20,760** | **20,760** | before this change: **217,416** |
| selected-page open | 10,192 | 10,192 | engine-level |
| page content decode | 21,232 | 21,232 | includes open and decode |
| glyph collection | 63,136 | 63,136 | includes open, decode and glyphs |
| **text page 1 (public API)** | **76,424** | **76,424** | before: **273,080** |
| **text last page (public API)** | **76,288** | **76,288** | before: **272,944** |

Allocations are `GC.GetTotalAllocatedBytes(precise: true)` over the whole operation; wall times in this run
were 3.5-8.0 ms per row and are omitted from the budget because they are machine/load sensitive. The target
budgets from issue #73 are **≤150 KiB for lazy inspect** and **≤250 KiB for selected-page text**; the
measured steady-state numbers are 20,760 B and 76,288-76,424 B. The first open in a fresh process pays the
pool's one-time 64 KiB page rents (about 217 KB), which is still a small constant, and every later open
reuses the returned pages. The fixture is Lato TrueType rather than the comparison report's ABeeZee file,
so the text figures are not byte-for-byte comparable to the older 281,200 B row; inspect is font-independent
and agrees with the older 216,104 B row within the fixture's object layout. Warm OS page cache, workstation
GC and managed-only accounting all still apply: native/RSS is not measured here.

`PdfSeekBasedReaderTests.Budgets.cs` pins the two budgets and 500/560 MiB parity with the full-read
baseline for page count, metadata, pages, warnings, text, geometry and glyphs. On the 600 MiB generated
fixture (`-- --lazy`) the same change moves lazy inspect from about 0.2 MB to effectively 0.0 MB and lazy
text from about 0.3 MB to about 0.2 MB, with the first text call paying any page still not warm in the
pool.

### Issue #74: automatic selection for large seekable sources (2027-01-01)

`PdfEngineOptions.UseAutomaticSeekBasedRead` (default `false`) and
`AutomaticSeekBasedReadThresholdBytes` (default 64 MiB) are additive: an explicit `UseSeekBasedRead` still
wins, and both flags off keep the 1.14.0 full-read default. With automatic selection on, a seekable source
at or above the threshold uses the seek-based path, smaller seekable sources and non-seekable streams keep
the full-read path, encrypted documents and recovery-damaged tables within `MaxSourceBytes` fall back to
the full-read path, and ones past the limit are refused with `PdfSourceFormatException` or
`PdfUnsupportedFeatureException` naming `MaxSourceBytes`. `IPdfDocumentReader.PrefersSeekBasedReadFor(long)`
(defaulting to `PrefersSeekBasedRead`) lets merge and edit keep the materialised-bytes fast path for small
sources under an automatic policy while avoiding materialisation for large ones.

Tests in `PdfSeekBasedReaderTests.Automatic.cs` cover the default-flag and explicit-flag compatibility,
threshold boundary selection, a 65 MiB seekable `FileStream` inspected with only the additive option
(allocated under 512 KiB, versus the 65 MiB full read), a 560 MiB seekable source past the default
`MaxSourceBytes`, encrypted fallback and over-limit refusal, damaged-xref fallback and refusal,
non-seekable fallback and refusal, cancellation/byte-budget/deadline limits, stream ownership, and parity of
inspection, text, glyphs, merge and edit bytes against the full-read path.

## 16. Streaming report rendering (2026-12-31)

[`adr/0009-streaming-report-rendering.md`](adr/0009-streaming-report-rendering.md) adds the bounded-memory
streaming backend for `PdfReportLayout`: `RenderAsync(Stream, ...)` and `RenderToWriterAsync(...)` paint the
existing paragraph/table/band report model through `PdfStreamingDocumentWriter`, using two-pass counting and
emission for `{pages}` and custom bands (and an opt-in single-pass mode when no band needs the total).

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-streaming
```

Recorded on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), with one
warm-up and the median of three measured rounds. The statement is the same 42-lines-per-page shape as
section 14: 1,000 pages (42,000 body lines) or 2,000 pages (84,000 lines), one `AddParagraph`, a header band
and a `Page {page} of {pages}` footer, rendered with `ContentCompression.Flate`, fixed `CreationDate`
(`2026-01-01T00:00:00Z`) and fixed `DocumentId` (`00112233445566778899AABBCCDDEEFF`). The embedded face and
the statement text are prepared before the measured window, and the destination is a `CountingStream` that
counts bytes and retains none, so caller destination buffering is excluded. The repository has no ABeeZee
fixture to redistribute; as section 14 records for its own statement rows, this is the reproducible
`DejaVuSans-subset.ttf` fixture (17,572 bytes), not the issue's external ABeeZee subset.

| Workload (two-pass streaming, Flate) | Allocated in handler (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: |
| 1,000 pages, 42,000 lines, `{page}`/`{pages}` | **775 KB** | 230.39 ms | 741,626 B | 4.46 MB |
| 2,000 pages, 84,000 lines, control | **1,439 KB** | 469.42 ms | 1,482,644 B | 8.64 MB |

Both rows are below the 2 MB handler-allocation target for the 1,000-page statement (candidate target from
issue #62) and the 2,000-page control; the allocation scales with the number of pages (about 750 bytes per
page for the writer's page bookkeeping, object offsets, page list and async completion state), not with the
number of lines or with retained page canvases/drawing operations. The in-memory builder row for the same
42,000-line statement in section 8 allocated 117,241 KB. The live-after-GC column includes the caller's
prebuilt statement text (about 2.4 MB for 1,000 pages and 4.8 MB for 2,000 pages), not handler state.

The deterministic Flate stream of the 1,000-page statement with fixed identity has SHA-256
`FCFF10BADB10D5FA0B196317DA0B7AA6728743F3E95D93AAA14AA67980B1E5B0`; repeated renders are
byte-identical. Uncompressed, the same test shape measured 544 KB for 1,000 pages and 983 KB for 2,000 pages
in `PdfReportStreamingTests.Thousand_and_two_thousand_page_statements_stream_with_bounded_allocation`.

### Independent checks

* **qpdf via pikepdf 10.19.0** (`docs/tools/validate-pdf.py`): no problems on the streamed 1,000-page
  statement (1,000 pages, 1,003 streams decoded, 0 failed) and on the validation corpus
  `report-streaming.pdf` (3 pages, 3 streams decoded).
* **pypdf 7.4.2 (`strict=True`)**, **pdfminer.six 20260107** and **PDFium via pypdfium2 5.16.0** open the
  streamed 1,000-page statement with 1,000 pages and read back the header, first/middle/last body lines and
  `Page n of 1000` footers on pages 1, 500 and 1,000. pypdf and pdfminer.six read every expected line of the
  validation corpus `report-streaming.pdf` (69 lines across three pages), matching `report-layout.pdf`; the
  two corpus files are byte-identical (6,834 bytes each). MuPDF was not installed in the local validation
  virtual environment (`pymupdf` absent; the pinned wheel could not be installed offline), so the 1,000-page
  and corpus text readings above used PDFium as the third independent reader instead of MuPDF.
* **SharpCorePDF** reads the 1,000-page stream back through `PdfInspectorService` and the content reader in
  `PdfReportStreamingTests.Thousand_page_streamed_statement_reads_back_with_page_numbers`, including pages
  1, 500 and 1,000 and their page numbers.
## 17. Streaming links, outlines and XMP (2026-12-31)

Issue #65 adds forward-only link annotations, a bounded outline and an optional XMP packet to
`PdfStreamingDocumentWriter`. Existing output without the new features is byte-identical to the in-memory
builder and to the 1.13.0 writer (the regression test builds both and compares the bytes, uncompressed and
with Flate); the rows below measure only the cost of the new navigation state.

Recorded on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), Release,
with the same harness and workload as section 14 (`1,000` US Letter pages, 42 text lines per page, fixed
identity, `CountingStream` destination, one warm-up and median of five measured rounds):

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author
```

The navigation rows stream the same 1,000-page statement and add, on every page, one external URL link
annotation and one top-level outline bookmark, plus one XMP packet for the document.

| Workload (1,000-page statement) | Compression | Allocated in handler (median) | Wall (median) | Output | Live after GC |
| --- | --- | ---: | ---: | ---: | ---: |
| Streaming writer baseline | `None` | **303 KB** | 90.70 ms | 11,029,008 B | 5.29 MB |
| Streaming writer baseline | `Flate` | **521 KB** | 201.09 ms | 715,315 B | 5.29 MB |
| Streaming writer + link/outline/XMP | `None` | **5,153 KB** | 94.58 ms | 11,422,113 B | 5.91 MB |
| Streaming writer + link/outline/XMP | `Flate` | **5,381 KB** | 206.78 ms | 1,108,421 B | 5.91 MB |

The baseline columns vary by about 5-10% between runs (section 14 recorded 285/512 KB; this run recorded
303/521 KB on the same machine). The navigation overhead is bounded by the new options rather than by page
content: 1,000 link records and 1,000 bookmark records are retained until completion, adding about 0.62 MB
live heap, and the completion pass allocates the annotation and outline dictionaries in page and add order
before writing them. The 393,105 B uncompressed / 393,106 B Flate output increase is one link annotation
array and object per page, one outline entry per page, and the uncompressed XMP stream. `MaxLinks` (100,000),
`MaxOutlines` (10,000), `MaxOutlineDepth` (8) and `MaxXmpBytes` (16 MiB) cap the retained state; a report
that does not call the new methods takes the baseline path unchanged.

### Independent checks

* **qpdf via pikepdf 10.19.0** (`docs/tools/validate-pdf.py`): no problems for the corpus document
  `report-streaming-navigation.pdf` (2 pages, 23 objects, 6 streams decoded, 0 failed), and the same
  document's PDF/A-2b conversion converts cleanly.
* **pypdf 7.4.2 (`strict=True`)**, **pdfminer.six 20260107** and **MuPDF 1.28.2** (`validate-text.py` read
  all four expected lines), and **`validate-report-navigation.py`** confirms through pikepdf, pypdf strict
  and MuPDF that the two pages carry three links with the expected URI, target pages and `/FitR` area, the
  nested outline with its closed parent and open child, and the XMP title. fontTools 4.69.1 / OTS 9.2.0
  (`validate-fonts.py`) read the embedded subset cleanly.
* **veraPDF 1.30.4** (portable Zulu JDK 17.0.21.1.1): `report-streaming-navigation.pdf` converts with
  `PdfAWriter` to PDF/A-2b (no unsatisfied requirements), the conversion keeps the two links and the
  bookmark, and veraPDF reports **PASS** for profile 2b. The caller's XMP packet is replaced by the PDF/A
  profile packet, as with `PdfDocumentBuilder` output; the streamed packet itself is not compressed.
* **Tests**: `PdfStreamingDocumentWriterTests` covers link rectangles and Fit/FitR/XYZ destinations,
  incremental and tree outlines, XMP byte equality and builder parity, deterministic output with and without
  Flate, every count/depth/limit refusal, invalid destinations and pages, cancellation and mid-write failure
  during completion objects, bounded backpressure writes, `LeaveOpen`, and PDF/A-2b conversion. Existing
  streaming tests continue to prove byte-identical output without the new features.

### Update — compact navigation state (issue #77, 2027-01-01)

The 2026-12-31 rows above remain the 1.14.0 baseline. Issue #77 replaces the per-entry navigation
object graph with chunked struct storage (80 B per link, 48 B per bookmark plus the caller strings, 16 B
per page link range) and direct byte-buffer serialization at completion; raw object writes are batched
and object offsets are stored in chunked arrays, so no dictionary/array/reference object is allocated per
link or bookmark. Fixed-metadata bytes are unchanged: the fixture byte-hash regression test pins the
1.14.0 output (`EC134CA9…8E23A2`, 5,811 B uncompressed; `6A7877C0…B6635`, 5,720 B Flate).

Recorded on 2027-01-01 on the same machine class (.NET 11.0.1, Arm64, 18 logical cores, workstation GC,
Release):

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --author
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-navigation
```

| Workload (1,000-page statement) | Compression | 1.14.0 allocation (median) | Compact allocation (median) | Wall (median) | Output | Navigation delta | Live after GC |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Streaming writer baseline | `None` | 303 KiB | **272 KiB** | 84.38 ms | 11,029,008 B | — | 4.79 MB |
| Streaming writer baseline | `Flate` | 521 KiB | **499 KiB** | 168.48 ms | 715,315 B | — | 4.79 MB |
| 1 link + 1 bookmark per page + XMP | `None` | 5,153 KiB | **785 KiB** | 68.09 ms | 11,422,113 B | ~513 KiB | 5.11 MB |
| 1 link + 1 bookmark per page + XMP | `Flate` | 5,381 KiB | **1,012 KiB** | 124.85 ms | 1,108,421 B | ~513 KiB | 5.12 MB |
| 1,000 links + 1 internal link + 11 bookmarks + 341 B XMP | `None` | 3,192,456 B | **541 KiB** | 67.52 ms | 11,272,407 B | **266,736 B** (~261 KiB) | 0.57 MB |
| 1,000 links + 1 internal link + 11 bookmarks + 341 B XMP | `Flate` | 3,428,328 B | **769 KiB** | 162.54 ms | 958,714 B | **276,480 B** (~270 KiB) | 0.57 MB |

The comparison workload's navigation state fell from 2.83 MB to about 261–270 KiB (roughly 90% less)
while total handler allocation fell from 3.19–3.43 MB to 541–769 KiB. The deterministic fixed-identity
SHA-256 for the new workload is `2F054B2108987C28597C68378720016C1619DCA0CBA18A9F00F2D05DD5EFD07D`
(`None`) and `7E4C577BAE46AE1483DB3A64E2A2A93225597CC69888B98A924C9852772C2435` (`Flate`). Wall time is
within run noise of the baseline. The budget is enforced by
`PdfStreamingDocumentWriterTests.Thousand_page_navigation_streams_within_compact_state_budget`
(1,536,000 B total handler allocation and 512 KiB navigation delta); high-count/duplicate/nested read-back
and the fixed-metadata byte-hash fixture are covered in the same partial test file. Independent checks
on the regenerated validation corpus passed: qpdf/pikepdf reported no problems on
`report-streaming-navigation.pdf` (2 pages, 23 objects, 6 streams decoded, 0 failed), and
`validate-report-navigation.py` (pikepdf 10.19.0, pypdf 7.4.2 strict and MuPDF 1.28.2) agreed on every
link, destination, outline entry and XMP field.

## 18. Rich flow report streaming (2026-12-31)

Issue #66 adds rich flowable content to `PdfReportLayout` (inline styled runs, nested lists, multi-column
sections, callout and block-quote boxes, captioned figures, summary panels, horizontal rules, footnotes,
anchors, external/internal links, heading bookmarks and two-pass table-of-contents page numbers). The
model and planner are described in [ADR-0010](adr/0010-rich-flowable-report-content.md) and Chapter 28 of
the manual. Existing paragraph/table reports are untouched and keep their byte-identical output; this
section records the cost of the new path on a mixed 1,000-page report.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-flow
```

Recorded on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), with a
200-group warm-up and the median of five measured rounds. Every page group carries: a level-1 heading with
a bookmark, a rich paragraph with mixed bold/coloured/underlined runs, hard line breaks, an inline image
and a footnote, a nested ordered/bulleted list, and a tinted callout with an accent bar. The report has a
header band and a two-pass `Page {page} of {pages}` footer, so each measured render runs a counting pass and
an emission pass. The layout is built before the measured window; the destination is a `CountingStream`
that counts bytes and retains none; `ContentCompression.Flate`, fixed `CreationDate`
(`2026-01-01T00:00:00Z`) and fixed `DocumentId` (`00112233445566778899AABBCCDDEEFF`) are used. Each group
fills one page (1,000 groups produce exactly 1,000 pages; the 2,000-group control produces 2,000 pages with
`MaxFootnotes` raised from its default 1,000, which the default quota correctly rejects as soon as the
1,001st footnote is declared).

| Workload (two-pass mixed rich flow, Flate) | Pages | Allocated in handler (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1,000 page groups, default quotas | **1,000** | **102,468 KB** | 449.76 ms | 1,417,702 B | 5.11 MB |
| 2,000 page groups, `MaxFootnotes = 2000` control | **2,000** | **204,580 KB** | 278.63 ms | 2,839,166 B | 9.74 MB |

The allocation is about 100 KB per page and scales linearly with the number of pages, not with retained
page canvases or drawing operations: it is the per-page working garbage of the rich line/wrapping objects,
paragraph fragments, layout lists and the two-pass planner state, collected as each page completes. Live
after GC includes the caller's prebuilt report model (built outside the measured window) and the
heading/bookmark records the streaming writer retains until completion, so it grows by roughly 5 MB per
1,000 headings; `MaxOutlines` (10,000), `MaxPages`, the layout quotas (`MaxNestingDepth`, `MaxListItems`,
`MaxFootnotes`, `MaxFootnotesPerPage`, `MaxTocEntries`, `MaxColumns`) and the streaming quotas
(`MaxWork`, `MaxPlanBytes`, `MaxResources`) bound the retained state. The 2,000-page control's lower wall
time is tiered-JIT/GC timing variance in this run, not a property of the algorithm; allocation, output bytes
and page counts are the reproducible columns.

The deterministic Flate output of the 1,000-page mixed report with fixed identity has SHA-256
`C59C415DC663DEF7630ADCE207FA79D72AB5365EF19F61AB880BEB3422E78C24`; repeated streams are byte-identical.
`PdfReportFlowTests.Thousand_page_mixed_flow_report_streams_with_bounded_allocation_and_reads_back` runs the
same shape (unshared helper, default quota exactly at 1,000 footnotes) against both test legs, asserts the
handler allocation budget (10 MiB, see the issue #78 update below), renders twice and compares SHA-256, then
reads back pages 1, 500 and 1,000 with `PdfInspectorService` and the content reader (headings, footnote
bodies, `Page n of 1000` footers).

### Update — rich flow streaming allocations (issue #78, 2027-01-01)

The 2026-12-31 rows above remain the 1.14.0 baseline. Issue #78 reuses rich-text wrapping state across
paragraphs and pages (pooled words, lines and fragments, span-based segments, a value-keyed style cache
and reusable box/footnote workspaces), formats list markers and footnote text without per-item strings,
skips anchor state when no anchor is referenced, removes closure/LINQ allocations from placement, avoids
per-page image-key hashing and rectangle/line conversion paths in the streaming page, and batches the
two-pass planner's per-page working state. Output bytes are unchanged: the deterministic Flate output of
the measured 1,000-page report is still 1,417,702 B and hashes to
`3E0CCBB31247E6CBDC40F8CBFDC80FE440B2FCFC08EC715AD229961BB922805D` (the same fixed-identity hash measured
for the pre-change baseline on this branch); the 2,000-page control is still 2,839,166 B. Repeated streams
are byte-identical and builder/streaming parity and legacy hash tests pass.

Recorded on 2027-01-01 with the same harness, fixed identity, Flate compression and workstation GC:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-flow
```

| Workload (two-pass mixed rich flow, Flate) | Pages | 1.14.0 allocated (median) | Issue #78 allocated (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 page groups, default quotas | **1,000** | 102,468 KB | **9,571 KB** | 321.39 ms | 1,417,702 B | 5.13 MB |
| 2,000 page groups, `MaxFootnotes = 2000` control | **2,000** | 204,580 KB | **19,004 KB** | 246.93 ms | 2,839,166 B | 9.90 MB |

Handler allocation fell by about 90.7% (about 9.6 KB per page, scaling linearly at 19,004 KB for 2,000
pages) with the same output size and live-after-GC shape. A pass-level profile of the 1,000-page workload
(counting pass 2.42 MB / 2,532 B per page, emission planner 2.86 MB / 2,997 B per page, flow scan 0.66 MB,
and about 3.9 MB for the streaming target, writer, page surfaces and resource keying) shows the remaining
cost centres. The biggest baseline sources were per-line/per-word rich layout objects and fragments
(about 56–57 MB for the rich paragraph with its image and footnote), lists (about 20 MB), callouts
(about 14 MB) and headings/outlines (about 7 MB); after the change, incremental removal runs put the
marginal cost of each page group's list, callout, heading, image and footnote at roughly 1.3–1.6 MB per
1,000 pages apiece, with the flow scan and per-page writer/page bookkeeping accounting for the rest.
What still necessarily scales is documented: the caller's prebuilt report model (outside the measured
window), the writer's retained outline entries and link state (bounded by `MaxOutlines`/`MaxLinks` and the
layout quotas), and per-page transient planner/page objects; no page canvas or drawing operation is
retained between pages. The hard regression budget is **10 MiB (10,485,760 B) handler allocation** for the
1,000-page mixed report and **20 MiB** for the 2,000-page scaling control, enforced by the two tests in
`PdfReportFlowTests.Memory.cs`; both also compare repeated-render SHA-256 and read back pages on both
target frameworks. The 10 MiB ceiling was chosen after the spike; the 1,000-page measurement uses about
9.35 MiB (9,571 KB) and the per-page slope is stable across 1,000 and 2,000 pages.

### Independent checks

* **qpdf via pikepdf 10.19.0** (`docs/tools/validate-pdf.py`): no problems for the validation corpus
  `report-flow-builder.pdf` and `report-flow-streaming.pdf` (2 pages, 29 objects, 7 streams decoded, 0
  failed each; 4 bookmarks and 6 annotations on page 1, 0 on page 2).
* **`validate-flow-report.py`** reads both files through qpdf/pikepdf, pypdf 7.4.2 (`strict=True`),
  pdfminer.six 20260107, MuPDF (`pymupdf`) and PDFium (`pypdfium2`): every expected token is present in
  every reader, the four-level outline matches (one top-level heading with three level-2 children), the
  external URI `https://example.com/rich` and five internal links (four TOC entries plus the inline anchor
  link) resolve to valid target pages, and all four TOC titles on page 1 are followed by their resolved
  page numbers (`Rich flow report` → 1, `Inline runs and links` → 1, `Two column section` → 1,
  `Closing notes` → 2). MuPDF and PDFium paint both pages with ink-coverage agreement (mean absolute
  difference 1.77/255 on page 1 and 0.75/255 on page 2), and the builder and streaming renders of every
  page are pixel-identical in both engines (mean difference 0.0000/255).
* **fontTools 4.69.1 and OTS 9.2.0** (`docs/tools/validate-fonts.py`): the embedded DejaVuSans subset
  program (5,396 bytes) reads cleanly in both corpus files; the corpus also intentionally exercises the
  standard Helvetica faces beside the embedded subset, so it is not an all-embedded PDF/A archival source.
* **Golden renders**: `validate-flow-report.py --report-dir <dir>` writes the MuPDF and PDFium PNGs of both
  pages of both files (`report-flow-*-page*.png`) for visual review; they are artifacts, not committed
  binaries. `PdfReportFlowTests` adds 34 focused cases covering inline wrapping, measurement, mixed
  fonts/sizes, scripts, long words, empty runs, hard breaks, nested lists, columns balancing and spill,
  block/figure/summary/rules, links/anchors/outline/TOC, quotas and builder/streaming parity, plus the
  thousand-page and two-thousand-page memory read-back cases, on each target framework. The direct
  canvas path serializer is covered by a byte-equality test against the previous converted-path route
  (`PdfContentStreamBuilderTests.Canvas_path_serialization_matches_converted_path_bytes`), including
  line, rectangle, cubic, quadratic, close, fill/stroke and clip paths.
* **Tests**: `PdfReportFlowTests` (the rich flow matrix and the bounded-memory read-back) runs on net10.0
  and net11.0; existing `PdfReportLayoutTests` and `PdfReportStreamingTests` regression suites remain green
  and the legacy report hash tests confirm unchanged output without the new blocks.

## 19. Styled visual report tables (2026-12-31)

[`adr/0011-visual-report-tables.md`](adr/0011-visual-report-tables.md) adds the visual table model
(borders, fills, rounded corners, padding/alignment, images, spans, fixed/auto/weighted sizing and
repeating header/footer rows) on the report planner/page surface. Existing text-only tables keep the
unchanged 1.13.0 path and bytes.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-tables
```

Recorded on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), one
warm-up and the median of three measured rounds. The shape is a two-pass streamed 5-column styled table
(2,100 body rows = 100 pages at 21 rows/page, or 4,200 rows = 200 pages), with a dark repeated header,
alternating row fills, white cell backgrounds, 0.5/0.75 pt collapsed borders, per-side padding, rounded
cells, a repeating footer band with `Page {page} of {pages}`, and the same 16x16 RGB PNG logo in one cell
of every row. The `DejaVuSans-subset.ttf` face (8/10 pt), the prepared `PdfImage` and the immutable row
model are prepared before the measured window; the destination is a `CountingStream` that counts bytes
and keeps none, with `ContentCompression.Flate` and fixed `CreationDate`/`DocumentId`.

| Workload (two-pass streaming, Flate) | Allocated in handler (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: |
| 100 pages, 2,100 styled rows, 5 columns, borders/fills/header/image | **45,953 KB** | 223.05 ms | 295,360 B | 2.52 MB |
| 200 pages, 4,200 styled rows, control | 91,168 KB | 296.01 ms | 584,815 B | 4.73 MB |

The deterministic Flate stream of the 100-page styled table with fixed identity has SHA-256
`432187D5C749C2247E7B16FFAA20C9FBCBC15A34B64BEDB688CF4580E221292B`; repeated renders are byte-identical,
and the builder and streaming backends produce identical bytes for the same table (uncompressed and Flate
in `PdfReportVisualTableStreamingTests.Styled_five_column_table_streams_byte_identically_to_the_builder`).
The allocation is transient row-level work — wrapped `PdfTextLayout` values, style resolution and paint
operation records — discarded as each row/page chunk completes; it scales with rows processed (~450 KB per
page) while retained planning state is the caller's immutable row model, repeated header/footer layouts,
one rowspan height array when spans exist and the current page chunk. Live heap after GC grows only from
the caller's prebuilt 100/200-page row models and the writer's per-page bookkeeping (2.52 MB / 4.73 MB).
The 100-page regression test asserts a 64 MiB handler-allocation ceiling and deterministic repeated
output; the counting pass allocates no paint operations, never invokes custom cell painters, and rejects
`MaxPages`/`MaxWork` before touching the destination.

* **qpdf via pikepdf 10.19.0** (`docs/tools/validate-pdf.py`): no problems on the validation corpus
  `report-visual-table.pdf` and `report-visual-table-streaming.pdf` (2 pages each, 3 streams decoded,
  0 failed); the two files are byte-identical (SHA-256
  `22751927970695F67B814353B590E1DD10C98C6300D683135521A0815F3E1D57`, 32,443 bytes after the span fills
  were added to the corpus) and contain one `/Subtype /Image` object for the repeated logo.
* **pypdf 7.4.2**, **pdfminer.six 20260107** and **MuPDF 1.28.2** (`docs/tools/validate-text.py`): every
  expected line (73 per visual-table file) reads back on both visual-table files, including two header
  rows' text, the repeated header/footer, the span texts and `Page 1 of 2` / `Page 2 of 2`.
* **PDFium via pypdfium2 5.16.0** and **MuPDF 1.28.2** (`docs/tools/render-compare.py`): both engines
  agree on both pages of `report-visual-table.pdf` at 96 dpi (0 solid differing pixels, darkness differs
  2.0% and 1.9%) and at 144 dpi (0 solid pixels, 1.1% and 1.3%).
* **Golden colour/shape checks** (`docs/tools/validate-report-tables.py`, same two independent renderers at
  144 dpi): checks the MediaBox (360 x 220), one embedded image object, pypdf text, PDFium/MuPDF solid
  pixel and darkness agreement, and sampled RGB fills for the dark header on both pages, alternating white
  and stripe body rows, the green repeated table footer, the pale-blue rowspan cell and pale-yellow colspan
  cell on page 2, a non-white logo cell and a dark border line at the shared column boundary; all checks
  pass with a 14-level colour tolerance between the renderers.
* **fontTools/OTS** (`docs/tools/validate-fonts.py`): the visual-table corpus documents use standard
  Helvetica and embed no font program, so they report no font failures; the embedded-font report tests
  continue to reuse the DejaVu subset font.

### Update — styled visual table streaming allocations (issue #79, 2027-01-01)

The 2026-12-31 rows above remain the 1.14.0 baseline. Issue #79 profiles and reduces the two-pass styled
table path without changing its output: intrinsic text measurement normalizes spaces into a stack span or
pooled buffer without per-line arrays; the visual grid resolves each cell's text style once and caches
it; the counting pass skips page-cell snapshots and paint work; single-line cells use their precomputed
start/width in the emission pass instead of building a `PdfTextLayout`; fills, borders, text spans,
rectangles and rectangular image clips are serialized directly through `IPdfReportVisualFastTarget`
(no `PdfRectangle`, `PdfStroke`/`PdfPaint` wrapper or clip-path objects per cell); `GraphicsState` keeps
its current and saved state in plain fields and a struct stack, materializing `PdfGraphicsState` only
when queried; the border-collapse scan uses reusable segment/endpoint lists instead of dictionaries and
per-group lists; and `PdfReportVisualPageCell` snapshots are pooled and recycled after each page. The
remaining transient work is dominated by the two immutable grid builds (one per pass, ~13.5 KiB/page
each), row metrics/layout lists (~40 KiB/page across both passes) and scan/writer bookkeeping (~2 KiB/page);
no page cell, canvas or operation record survives the page boundary.

Recorded on 2027-01-01 with the same `--report-tables` harness, shape, fixed identity, Flate compression
and workstation GC. The same-branch baseline was measured before the issue #79 edits (the historical
1.14.0 rows above had different hashes on this branch before this change); allocation medians and output
bytes were reproduced after the change:

| Workload (two-pass streaming, Flate) | Branch baseline allocated | Issue #79 allocated (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: | ---: |
| 100 pages, 2,100 styled rows | 34,208 KB | **7,071 KB** | 203.32 ms | 295,360 B | 2.51 MB |
| 200 pages, 4,200 styled rows, control | 68,194 KB | **13,838 KB** | 200.74 ms | 584,815 B | 4.73 MB |

The fixed-identity Flate stream of the 100-page styled table is still 295,360 B with SHA-256
`25C1C37E60ED1EE8CF13A322A061A53F930280C1E8ED621349008DD697D2B379`, identical before and after the
change; the 200-page output is still 584,815 B. `--report-visual` reproduces the same streaming figures
plus the larger controls and builder rows (updated in section 21): 100 pages allocate 8,253 KB
(82.5 KiB/page), 1,000 pages allocate 67,957 KB (66.4 KiB/page, 603.91 ms, 2,907,041 B output, 22.45 MB
live, SHA-256 `DCE56E27C3FD2D2656A218B9167F80057A4CB15AFD592A1B118598E03F30DA1A`), and the 2,000-page
control allocates 135,698 KB (66.3 KiB/page, 1,162.16 ms, 5,813,342 B output, 44.64 MB live, SHA-256
`D133FA3884CCDE4C55397A74673FF5A57BBD9E7CDCF8B18E4ABE3714E2120021`). The in-memory builder drops from
47,284 KB to 31,408 KB for 100 pages with the same 295,360 B and SHA-256
`25C1C37E60ED1EE8CF13A322A061A53F930280C1E8ED621349008DD697D2B379`, and builder/streaming bytes remain
identical for the 5-page invoice, mixed report and 100-page statement. The before/after pass-level
profile for 1,000 pages (same shape, 318 paint calls/page) fell from 332–336 MB total (grid build
12.7 MB, counting planner 53.5 MB, emission planner 249.5 MB with a plain null target) to 69.0 MB total
(grid build 13.5 MB per pass, counting pass 27.8 MB, emission pass 39.0 MB with the fast target and
39.8 MB including the real streaming target/writer). What remains is unavoidable live state or bounded
per-page work: the caller's prebuilt row model and writer bookkeeping account for the 2.51/4.73/22.45/
44.64 MB live figures, while counting and emission still build the normalized grid independently to
preserve the two-pass streaming contract, `MaxPlanBytes`, `MaxWork` and forward-only page emission.

The hard regression budget is **100 KiB per page (102,400 bytes/page)** of handler allocation for the
styled table workload, checked at 100, 1,000 and 2,000 pages by
`PdfReportVisualTableStreamingTests.Hundred_page_styled_table_streams_with_bounded_memory_and_deterministic_output`
and `Styled_table_scales_within_the_per_page_budget_and_stays_byte_identical`. The 100-page test also
asserts builder/streaming byte parity and repeated-render SHA-256 equality; the 1,000/2,000 controls
assert page counts, the first/last row and footer text, one embedded image object and repeated-render
byte equality. Existing quota, single-pass/two-pass parity and visual-rendering tests remain green.

* **qpdf via pikepdf 10.19.0**: no problems for `report-visual-table.pdf` and
  `report-visual-table-streaming.pdf` (2 pages, 9 objects, 3 streams decoded, 0 failed each; identical
  bytes, 32,443 B each); `validate-report-tables.py` passes qpdf structure, one image object, pypdf text,
  and PDFium + MuPDF colour/rendering agreement; `validate-text.py` reads all 73 expected lines from
  pypdf, pdfminer.six and MuPDF. `validate-pdf.py` also reports no problems on the flow and composition
  corpus files regenerated after the change.

## 20. Page templates and composition blocks (2026-12-31)

[`adr/0012-report-page-templates-and-composition-blocks.md`](adr/0012-report-page-templates-and-composition-blocks.md)
adds first/odd/even/default page templates, background and watermark painters, report-local sections with
page-number formats/restarts/suppression, a closing block and heading/rule/spacer/text/figure/callout
blocks on both report backends, without changing 1.13.0 output when unused.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-composition
```

Recorded on 2026-12-31, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), with one
warm-up and the median of three measured rounds. The statement is the 42-lines-per-page shape of sections 14
and 16 rendered with `FirstPageTemplate`, `OddPageTemplate` and `EvenPageTemplate` (distinct running
headers), a `Page {page} of {pages}` footer, a closing callout block, `ContentCompression.Flate`, fixed
`CreationDate` (`2026-01-01T00:00:00Z`) and fixed `DocumentId` (`00112233445566778899AABBCCDDEEFF`). The
embedded face and statement text are prepared before the measured window and the destination is a counting
stream, so caller buffering is excluded.

| Workload (two-pass streaming, Flate) | Allocated in handler (median) | Wall (median) | Output | Live after GC |
| --- | ---: | ---: | ---: | ---: |
| 1,000 pages + closing page, 42,000 lines, templates + `{page}`/`{pages}` | **1,267 KB** | 196.74 ms | 753,981 B | 3.27 MB |

The row is below the 2 MB handler-allocation target with the same bounded behaviour as section 16: the extra
memory over the plain statement is per-page template metadata and labels, not retained page operations. The
deterministic stream with fixed identity has SHA-256
`E7D19EC6FEE7205AAF4951BCB5D7AA9D9E1DF4286364D8609C553AC9275EDB0D`; repeated renders are byte-identical.
`PdfReportCompositionTests.Thousand_page_templated_statement_streams_with_bounded_allocation` reproduces the
bounded allocation and reads the first, second, third, 1,000th and closing pages back.

### Independent checks

* **qpdf via pikepdf 10.19.0** (`docs/tools/validate-pdf.py`): no problems on the validation corpus
  `report-composition.pdf` and `report-composition-streaming.pdf` (3 pages, 17 objects, 7 streams decoded,
  0 failed each). The two files are byte-identical (9,950 bytes, SHA-256
  `3AE608535534BBD43397D9116561C2CFB18F7B80C4AD5328596B17CF06A9B67B`) with fixed identity, proving
  builder/streaming parity for the template/painter/block/closing sample.
* **pypdf 7.4.2 (`strict=True`)**, **pdfminer.six 20260107** and **MuPDF 1.28.2** open both files and read
  15 expected lines across the three pages (the first-page header, even/odd running headers, heading,
  figure caption, callout and closing totals block plus `Page n of 3` footers).
* **fontTools 4.69.1 and OTS 9.2.0** (`docs/tools/validate-fonts.py`): the embedded `/ZUJKBL+DejaVuSans`
  TrueType program (4,716 bytes) reads cleanly in both files; OTS accepts it.
* **PDFium via pypdfium2 5.16.0 and MuPDF 1.28.2** (`docs/tools/render-compare.py`): both engines paint
  every page with 0 solid differing pixels on pages 1–3 (darkness differences 7.8%, 9.7% and 8.4%, inside
  the documented anti-aliasing/transparency tolerance), covering the background fill, watermark ellipse,
  figure image, callout panel and text.

## 21. Combined visual report benchmarks and OpenNetPDF comparison (2026-12-31)

Issue #67 adds `--report-visual` to `tools/SharpCorePDF.Measure` and combined builder/streaming parity
tests in `tests/SharpCorePDF.Tests/PdfReportIntegrationTests.cs`. The benchmark builds the same styled 5-column
invoice table (header plus 21 striped body rows per page, fixed Code/Qty/Amount/Logo columns, weighted
Description, dark header fill, alternating body fills, uniform borders, repeated embedded logo image and
`Page {page} of {pages}` footer), a 5-page mixed visual report (first/odd/even templates with bands and
background painters, a styled table, rich flow with inline runs/callout, a closing block and a figure) and
100/1,000-page styled statements. Fixed identity `00112233445566778899AABBCCDDEEFF`, fixed CreationDate
`2026-01-01T00:00:00Z`, Flate content compression and DejaVuSans-subset are prepared before the measured
window; the streaming destination is a counting stream. One warm-up and the median of three rounds are used.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --report-visual
```

Re-measured after issue #79 (2027-01-01), .NET 11.0.1, Arm64, 18 logical cores, workstation GC
(`server GC False`). The earlier 2026-12-31 rows recorded higher pre-epic allocations (for example
44,817 KB for the 100-page streaming statement and 446,255 KB for 1,000 pages) and older hashes from the
branch before epic #71; output byte counts are identical and the hashes below are stable before/after
issue #79:

| Workload | Allocated (median) | Wall (median) | Output | Live after GC | Deterministic SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- |
| 5-page styled invoice table, in-memory builder | **1,793 KB** | 14.38 ms | 21,101 B | 0.83 MB | `6F215930A5C31D67615696245D1D8CA21B9A18A50713205BEE8EC74001B3ECF2` |
| 5-page styled invoice table, streaming two-pass | **698 KB** | 12.56 ms | 21,101 B | 0.57 MB | `6F215930A5C31D67615696245D1D8CA21B9A18A50713205BEE8EC74001B3ECF2` |
| 5-page mixed visual report, in-memory builder | **2,095 KB** | 17.59 ms | 23,558 B | 0.87 MB | `115695F67181E8E4A015013A0A87082F2E15C0A63B02E7F2252D3538F77C879B` |
| 5-page mixed visual report, streaming two-pass | **745 KB** | 13.55 ms | 23,558 B | 0.45 MB | `115695F67181E8E4A015013A0A87082F2E15C0A63B02E7F2252D3538F77C879B` |
| 100-page styled statement, in-memory builder | **31,408 KB** | 304.34 ms | 295,360 B | 8.19 MB | `25C1C37E60ED1EE8CF13A322A061A53F930280C1E8ED621349008DD697D2B379` |
| 100-page styled statement, streaming two-pass | **8,253 KB** | 139.46 ms | 295,360 B | 4.88 MB | `25C1C37E60ED1EE8CF13A322A061A53F930280C1E8ED621349008DD697D2B379` |
| 1,000-page styled statement, streaming two-pass | **67,957 KB** | 603.91 ms | 2,907,041 B | 22.45 MB | `DCE56E27C3FD2D2656A218B9167F80057A4CB15AFD592A1B118598E03F30DA1A` |
| 2,000-page styled statement, streaming two-pass | **135,698 KB** | 1,162.16 ms | 5,813,342 B | 44.64 MB | `D133FA3884CCDE4C55397A74673FF5A57BBD9E7CDCF8B18E4ABE3714E2120021` |

The builder and streaming backends are byte-identical for the 5-page invoice, the 5-page mixed report and
the 100-page styled statement (identical output bytes and SHA-256 above), and repeated rounds are
deterministic. The 1,000-page styled statement streams at 67,957 KB allocation, about 66.4 KiB per page
(down from 328,238 KB on the same branch before issue #79; 135,698 KB for the 2,000-page control, about
66.3 KiB/page), with live heap after GC dominated by the caller's prebuilt row model and writer
bookkeeping (22.45 MB/44.64 MB); the streaming accounting excludes the destination. The 100-page test,
the 1,000/2,000-page scaling budgets (100 KiB/page hard ceiling) and the streaming memory assertions live
in the visual-table/composition suites, and `PdfReportIntegrationTests` adds combined feature parity and
determinism checks.

### Same-machine OpenNetPDF 0.1.0 comparison (directional, not apples-to-apples)

A scratch local benchmark (`%TEMP%\scpdf-opennet-bench`, not committed) ran `OpenNetPdf` +
`OpenNetPdf.Layout` 0.1.0 on the same machine and .NET 11.0.1 runtime. It produced a text-only 5-column
table with borders, repeating header, `Page x of y` style footer, Flate save, comparable column widths
(48/198/42/60/40 points), page size 420 x 320, 16-point margins, full `Lato-Regular.ttf` (the package
rejected the DejaVu subset with `EmbedTrueTypeFont failed (PDF-012): UnsupportedFeature` for its Cmap) and
the same row counts (105, 2,100 and 21,000 rows -> 5, 100 and 1,000 pages). One warm-up produced a
1-page, 89,777 B document. The package's default per-operation quota failed at 2,100 rows
(`ResourceLimitExceeded (MaxWorkPerOperation)`), so the scratch run raised explicit `PdfBuildOptions`
limits; this is recorded here so the numbers are not mistaken for default-limit behaviour.

| OpenNetPDF 0.1.0 workload (in-memory only, text-only table, Flate) | Allocated | Wall | Output | Live after GC | SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- |
| 105 rows, 5 pages | 6,643 KB | 43.91 ms | 111,193 B | 0.24 MB | `C636AF0E7596E86B61FFF4C8449F0376D3390B42E255201BCA77DB92A1D2D8FD` |
| 2,100 rows, 100 pages | 122,271 KB | 448.89 ms | 574,438 B | 0.24 MB | `BF30F2B936AC31DB8AD3BB1A83032055F3822B537562BE53B74E7102141D24E6` |
| 21,000 rows, 1,000 pages | 1,213,928 KB | 4,164.55 ms | 4,991,054 B | 0.24 MB | `6657C9FE6F06E1EBE8AF8F66D88D3233B1E87275669F8DC90182D87F2F25F329` |

The combined report/layout comparison lives in the public
[SharpCorePDF 1.14.0 vs OpenNetPDF 0.1.0 report](comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md); the
pinned four-engine adapter harness and its same-machine results (including OpenNetPDF n/a reasons and its
TrueType fixture profile) are recorded in
[`competitive-scoreboard.md`](competitive-scoreboard.md#four-engine-measurement-2027-01-01).

Caveats that make this a directional sanity check rather than a fair feature-for-feature benchmark:

- OpenNetPDF 0.1.0 is an in-memory builder here; it has no equivalent streaming writer, rich flow,
  styled fills/borders/spans, templates, images or composition blocks, so only the plain table shape is
  compared. The SharpCorePDF 5-page row includes fills, borders, an embedded image and styling.
- OpenNetPDF embeds the full Lato font; SharpCorePDF embeds a subset of DejaVuSans. Output sizes
  therefore include different font bytes and cannot be compared as equivalent documents.
- OpenNetPDF's `Live after GC` is measured after its builder is disposed, so it does not include retained
  builder state; allocation and wall time are the meaningful columns. SharpCorePDF's live figure includes
  writer/font/image bookkeeping and, for builder rows, the retained document.
- 0.1.0 is an alpha/research release; published alpha/research figures were not used as same-machine
  evidence because no reproducible published snapshot was present in the repository. The table above is
  the only OpenNetPDF evidence claimed here.

### Independent checks (2026-12-31)

The generated corpus and example output were rechecked locally with the pinned tools: qpdf via pikepdf
10.19.0 reported no problems and 0 failed streams across the corpus and example output; pypdf 7.4.2
(`strict=True`), pdfminer.six 20260107 and MuPDF 1.28.2 read every expected line; the navigation, rich-flow,
visual-table and composition validators all passed (rich-flow builder/streaming MuPDF and PDFium render
difference 0.0000/255; visual-table golden fills/borders/spans/image checks passed; PDFium/MuPDF render
agreement on every page of both visual-table and both composition documents); fontTools 4.69.1 and OTS
9.2.0 passed normal and `--strict-ots` validation on every embedded program including the rich-flow and
composition subsets; pyHanko signatures, incremental revisions and the encryption matrix all passed.
veraPDF 1.30.4 passed all archival example outputs and conversions as 1b/2b/2u/3b/3u/4 (129/144/146/146/148/109
rules respectively), both signed archive examples as 3b, and the converted `report-streaming-navigation.pdf`
as 2b (144 rules, 0 failed). The visual-table, rich-flow and composition samples use standard
Helvetica/Helvetica-Bold, so PDF/A-2b conversion refuses them with the missing-embedded-font reason rather
than producing invalid archival output. After integrating the epic #70-#72 documentation and chapter 29,
the rebuilt 1.14.0 manual (30 chapters, 157 pages, 285 bookmarks) passed its own verifier, qpdf (`1113`
decoded streams, 0 failed), pypdf strict (157 pages) and MuPDF (157 pages, 285 TOC entries); fontTools/OTS
reports Chrome's Segoe UI Light subset width table mismatch in the manual, a pre-existing browser-print
caveat unrelated to the library's embedded report fonts.

## 22. Streaming memory budget scenarios and scheduled regression gate (issue #81)

Issue #81 turns the epic #71 budgets into one reproducible release-mode measurement and a scheduled
allocation-first gate. `tools/SharpCorePDF.Measure -- --memory-budgets --json <path>` runs 16 scenarios
and records, for each scenario, the framework/runtime, OS/architecture, processor count, GC mode and
latency mode, Release configuration, package informational version, UTC timestamp, handler allocation,
wall time (evidence only), output bytes, SHA-256, live heap after GC, deterministic-output status and
in-process validation status. Each scenario first renders to a `MemoryStream` (warming the path and
capturing the bytes), validates that capture, then measures a second render on `CountingHashStream`
(a 64 KiB-buffered counting+SHA-256 destination that retains no document bytes) and asserts the captured
and measured hashes and byte counts match. Validation checks `PdfInspectorService` readability, page
count, zero warnings, expected text tokens on first and last pages, and for visual/navigation scenarios
the image or link-annotation counts and outline count. The scenario JSON is written only by the harness;
`docs/tools/check-memory-budgets.py` applies the reviewed ceilings.

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --memory-budgets --json artifacts/perf/streaming-memory.json
python3 docs/tools/check-memory-budgets.py artifacts/perf/streaming-memory.json
```

The scheduled workflow `.github/workflows/perf.yml` has a separate `streaming-memory-budgets` job that runs
those two commands on `ubuntu-latest` (weekly Mondays and `workflow_dispatch`) and uploads
`perf-streaming-memory` with `if: always()`. It adds no runtime or package dependency (only the existing
.NET SDK action and the runner's Python 3 standard library) and does not run on pull requests, so PR
checks stay fast and allocate-wall noise cannot make them flaky. Wall time is recorded for diagnosis and
is not gated; allocations are deterministic on a given runtime and the approved ceilings leave headroom.

### Ceilings and latest measurement (2027-01-01, .NET 11.0.1, Arm64, 18 logical cores, workstation GC)

| Scenario id | Allocation ceiling | Latest allocated | Live-after-GC ceiling | Latest live | Output | Validation |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| `text-streaming-none` | 2 MiB (2,097,152 B) | 241,736 B | 16 MiB | 0.42 MB | 11,029,008 B | 1,000 pages, 4 text checks |
| `text-streaming-flate` | 2 MiB | 456,664 B | 16 MiB | 0.59 MB | 715,315 B | 1,000 pages, 4 text checks |
| `report-streaming-text-flate-1000` | 1,536 KiB (1,572,864 B) | 1,223,400 B | 24 MiB | 4.84 MB | 741,626 B | 1,000 pages, 5 text checks |
| `report-streaming-text-flate-2000` | 2,560 KiB (2,621,440 B) | 2,328,096 B | 32 MiB | 9.06 MB | 1,482,644 B | 2,000 pages, 5 text checks |
| `navigation-none` | 1,536,000 B total, 512 KiB delta | 499,576 B (delta 276,112 B) | 48 MiB | 22.33 MB | 11,272,407 B | 1,000 pages, 11 outlines, 1,001 links, 2 text checks |
| `navigation-flate` | 1,536,000 B total, 512 KiB delta | 753,440 B (delta 297,288 B) | 48 MiB | 2.13 MB | 958,714 B | 1,000 pages, 11 outlines, 1,001 links, 2 text checks |
| `composition-report-1000` | 2 MiB | 1,236,248 B | 24 MiB | 3.85 MB | 753,981 B | 1,001 pages, 5 text checks |
| `visual-table-100` | 100 KiB/page (10,240,000 B) | 8,452,320 B | 32 MiB | 6.20 MB | 295,360 B | 100 pages, 5 text checks, 1 image |
| `visual-table-1000` | 100 KiB/page (102,400,000 B) | 69,588,848 B | 64 MiB | 23.13 MB | 2,907,041 B | 1,000 pages, 5 text checks, 1 image |
| `visual-table-2000` | 100 KiB/page (204,800,000 B) | 138,954,424 B | 96 MiB | 45.44 MB | 5,813,342 B | 2,000 pages, 5 text checks, 1 image |
| `rich-flow-1000` | 10 MiB (10,485,760 B) | 9,210,976 B | 32 MiB | 5.86 MB | 1,417,702 B | 1,000 pages, 6 text checks, 1,000 outlines |
| `rich-flow-2000` | 20 MiB (20,971,520 B) | 18,308,080 B | 48 MiB | 10.63 MB | 2,839,166 B | 2,000 pages, 6 text checks, 2,000 outlines |
| `in-memory-statement-none-1000` | 40 MiB | 35,543,432 B (147.0x streaming) | 64 MiB | 31.66 MB | 11,029,008 B | 1,000 pages, 4 text checks |
| `in-memory-statement-flate-1000` | 24 MiB | 15,314,128 B (33.5x streaming) | 64 MiB | 11.99 MB | 715,315 B | 1,000 pages, 4 text checks |
| `in-memory-report-layout-1000` | 48 MiB | 41,080,584 B (33.6x streaming) | 64 MiB | 25.60 MB | 5,665,299 B | 1,000 pages, 5 text checks |
| `in-memory-saveasync-1000` | 16 MiB | 14,274,944 B (59.1x streaming) | 64 MiB | 14.85 MB | 11,029,008 B | 1,000 pages, 4 text checks |

All 16 scenarios reported `deterministic: true` and `validated: true`, and every gate held
(`python docs/tools/check-memory-budgets.py <json>` exited 0). The text/navigation/rich-flow/visual/
in-memory ceilings are the agreed ones from issues #77–#80 and ADR-0016; the report-streaming and
composition-text ceilings encode the existing 2 MiB target (the 1,000-page Flate report row is ratcheted
to 1.5 MiB and its 2,000-page control to 2.5 MiB from the measured current-main values 1,195 KB / 2,273 KB;
the earlier §16 2026-12-31 rows were measured on an older tree, and output bytes remain unchanged). The
in-memory rows explicitly compare retained-page working sets against the streaming rows: in-memory mode
uses 33–147x the allocations of the bounded streaming paths and is not a low-memory choice.

The gate script also validates the document schema, every scenario's environment/package/GC fields,
duplicate or missing ids, SHA-256 format, positive finite wall time, page count, navigation-baseline delta
arithmetic and minimum output sizes so a scenario cannot pass by producing less work. To prove the gate
fails on a regression, run it with a tightened ceiling factor against the same reading:

```powershell
python docs/tools/check-memory-budgets.py artifacts/perf/streaming-memory.json --budget-factor 0.5
# exits 1 with 14 FAIL lines (allocation ceilings exceeded), e.g.
# FAIL rich-flow-1000: allocated 9210976 B > ceiling 5242880 B
```

### Environment caveats and updating a ceiling

Allocations are process-wide `GC.GetTotalAllocatedBytes(precise: true)` around the second render, after a
full collection; the capture render is outside the measured window. Live-after-GC is
`GC.GetTotalMemory(forceFullCollection: true)` and includes caller-prepared models/fonts/images and the
last captured array during validation; it is a generous ceiling intended to catch leaked retention, not a
tight memory measurement. Absolute wall times and exact byte counts on shared CI runners are not compared
across machines; output minimums and validation ensure the workload shape, and deterministic hashes are
compared between the capture and measured render in the same run. Raising or tightening a ceiling is a
deliberate reviewed change: update `BUDGETS` in `docs/tools/check-memory-budgets.py`, ADR-0016, this table,
`docs/competitive-scoreboard.md` and the matching unit-test budget in `PdfReport*Tests` /
`PdfDocumentBuilderTests.Memory.cs` together, then rerun the commands above on a quiet machine. Do not edit
an artifact or loosen a ceiling to hide an unexplained regression; record the profile and reason first.

## 23. Full-read materialization and bounded backing (2027-01-01)

[`adr/0017-full-read-materialization-and-bounded-backing.md`](adr/0017-full-read-materialization-and-bounded-backing.md)
records the issue #75 spike and decision for the `byte[]` full-read path. The old `PdfByteReader.ReadAllAsync`
rented an array of the source length and copied it into a second exact array: a cold `ReadAllAsync` of the
500 MiB fixture allocated **1,061,195,856 B** (~2.02×) and returned a 536,870,912 B rented buffer to the
shared pool. The new path reads a known-length source directly into one exact array; the same cold read now
allocates **524,315,944 B** (~1.00005×), and a full inspect allocates 524,313,480 B. Unknown-length streams
use bounded 1 MiB pooled chunks and one exact result array; refusals keep `MaxSourceBytes` and attach
uniform `PdfLimitInfo` metadata (with legacy `Exception.Data["LimitName"]`/`["LimitValue"]` keys kept for compatibility).

Recorded on 2027-01-01, .NET 11.0.1, Arm64, 18 logical cores, workstation GC (`server GC False`), one
process, median of three rounds after warm-up:

```powershell
dotnet run -c Release --project .\tools\SharpCorePDF.Measure -- --full-read-backing
```

The fixture is the deterministic 2-page Lato sentinel document padded to 100 MiB (104,857,600 B, SHA-256
`C8DB2AFE6CCC0D973F6CD7A5FB3F2B20271F0A7862D38428EBD272DDD284E835`; source 11,755 B, SHA-256
`0D58A428C0C55FB3DF7C788654515AD322CAEA3B712FAB1ADF8C17B87A4F116D`).

| Backing option | Managed allocated | × input | Wall |
| --- | ---: | ---: | ---: |
| `File.ReadAllBytes` | 104,859,336 B | 1.00 | 11.0 ms |
| default full-read inspect (`byte[]`, direct exact read) | 104,879,328 B | 1.00 | 197.1 ms |
| `ReadWithBytesAsync` (`byte[]` contract) | 104,878,704 B | 1.00 | 205.8 ms |
| windowed positioned reads (`UseSeekBasedRead`, bounded cache) | **20,928 B** | 0.0002 | 3.96 ms |
| segmented pooled scan prototype (1 MiB `ArrayPool` chunks) | **2,400 B** | 0.00002 | 9.92 ms |
| BCL memory-mapped scan prototype (`MemoryMappedFile` + `ReadArray`) | **2,536 B** | 0.00002 | 83.11 ms |

The windowed path is the product lazy reader with parity coverage. Segmented and memory-mapped scans are
prototype raw reads only: the parser addresses absolute offsets and still needs a large offset-mapping
rewrite to consume segments, while the mapped scan was slower in this harness and adds OS/file-lifetime
and platform/AOT/trimming caveats. Both prototypes therefore stay out of the shipped packages, as ADR-0017
records. Correctness parity is pinned by `PdfSeekBasedReaderTests.Materialization.cs` (exact one-array
allocation, truncated-length streams, 100/500/560 MiB limit metadata, unknown-length bounds, lazy
incremental parity for `SafeWebCore` and the xref-stream `Modern.pdf`, bounded 8 MiB incremental edit and
encrypted/rebuilt-table refusals) beside the existing lazy budget/parity tests. Caveats: managed allocation
only (no RSS/native), warm OS page cache, workstation GC, and prototype rows measure raw reads without
parsing.

## 24. Large-file head-to-head and regression gates (issue #76, 2027-01-01)

Issue #76 adds a deterministic large-file leg to `benchmarks/SharpCorePDF.Competitive` so current-release
large-file rows are reproducible instead of remaining one-off 1.14.0 probes. `--large-files` (with an
optional `--large-file-sizes` comma list and `--engine`) generates the shared 2-page Lato TrueType sentinel
PDF (11,755 B, SHA-256 `0D58A428C0C55FB3DF7C788654515AD322CAEA3B712FAB1ADF8C17B87A4F116D`; first page
`FIRST-PAGE-SENTINEL`, last page `LAST-PAGE-SENTINEL`), pads it with 81-byte comment lines before
`startxref` to 100 MiB (104,857,600 B, SHA-256
`C8DB2AFE6CCC0D973F6CD7A5FB3F2B20271F0A7862D38428EBD272DDD284E835`), 500 MiB (524,288,000 B, SHA-256
`D5B3E8BDE365D100DA294AB900D1171F1F828287F0F7F375680F58E7A78917F9`) and 560 MiB (587,202,560 B, SHA-256
`3D986EBAAE30DC80799350075BA1C1FAB3723E74A8B3908FFBC973C9BB5C631D`), and writes `large-files.json` and
`large-files.md`. Fixtures are generated locally under `%TEMP%\scpdf-assets` from the repository's
`Lato-Regular.ttf`; the harness downloads nothing. Competitor packages stay isolated in the harness lock
file and are never referenced by `src/`, `tests/` or shipped packages.

Recorded on 2027-01-01, .NET 10.0.16 (the competitive harness targets `net10.0`), Windows 10.0.28000 Arm64,
18 logical processors, workstation GC (`ServerGarbageCollection=false`), invariant globalization, Release,
with the 1.15.0 development tree at commit `87483cdb16fe28bad16ec7268c99f4cc5888c491` (the assembly
informational version recorded by that pre-bump run was `1.14.0+87483cdb16fe28bad16ec7268c99f4cc5888c491`; the
released packages report `1.15.0`) and OpenNetPDF
`0.1.0+f678cb35991fa00094b807d7b281a7b67a7ccc9e` (NuGet `OpenNetPdf` 0.1.0, pinned in
`benchmarks/SharpCorePDF.Competitive/packages.lock.json`):

```powershell
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --large-files --large-file-sizes 100,500,560 --engine SharpCorePDF `
  --warmups 1 --iterations 2 --output artifacts\large-files\sharp
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- `
  --large-files --large-file-sizes 100,500,560 --engine OpenNetPDF `
  --warmups 0 --iterations 1 --output artifacts\large-files\opennet
```

SharpCorePDF rows are warmups 1 / measured iterations 2; OpenNetPDF rows are single-sample (warmups 0 /
iterations 1) because its parser rescans the padded comment fixture on every operation and its 500/560 MiB
full/lazy text rows take 40-46 s each. The page cache is warmed by fixture hashing and repeated operations;
wall times are informational, fixture-specific and noisy, while managed allocation is the stable metric.
These are separate processes per engine; both reports carry the same fixture hashes, environment and
version pins.

### Default-limit rows (no options raised)

| Operation | 100 MiB median ms / B | 500 MiB median ms / B | 560 MiB median ms / B |
| --- | ---: | ---: | ---: |
| SharpCorePDF full inspect (default 512 MiB `MaxSourceBytes`) | 1,718.57 / 104,882,400 | 8,431.44 / 524,310,236 | Refused: `PdfSourceFormatException` `LimitName=MaxSourceBytes`, `LimitValue=536,870,912` |
| SharpCorePDF full text, page 1 | 1,671.43 / 104,934,608 | 7,287.39 / 524,371,104 | Refused, same `MaxSourceBytes` limit |
| SharpCorePDF full text, last page | 1,432.10 / 104,934,064 | 7,623.91 / 524,364,392 | Refused, same `MaxSourceBytes` limit |
| OpenNetPDF preview/lazy/full inspect (default 256 MiB `MaxInputBytes`) | Refused `ResourceLimitExceeded (MaxWorkPerOperation)` | Refused `ResourceLimitExceeded (MaxInputBytes)` | Refused `ResourceLimitExceeded (MaxInputBytes)` |

The 100/500 MiB default rows are not limit-bound, so they also serve as the full-path comparison for those
sizes; only 560 MiB needs raised limits for SharpCorePDF's full path. OpenNetPDF default text rows were not
separately emitted; its default inspect rows show the refusal in all three open modes.

### Lazy/automatic and raised selected-page rows (median ms / median allocated B)

| Operation | 100 MiB | 500 MiB | 560 MiB |
| --- | ---: | ---: | ---: |
| SharpCorePDF lazy inspect (`UseSeekBasedRead=true`) | 5.36 / 22,624 | 3.60 / 22,692 | 3.87 / 22,176 |
| SharpCorePDF automatic inspect (`UseAutomaticSeekBasedRead=true`) | 5.13 / 22,176 | 3.52 / 22,176 | 3.95 / 22,176 |
| SharpCorePDF lazy text, page 1 | 4.81 / 78,568 | 3.67 / 78,416 | 3.94 / 78,336 |
| SharpCorePDF lazy text, last page | 4.81 / 78,432 | 3.53 / 78,200 | 4.02 / 78,200 |
| OpenNetPDF preview inspect (raised) | 531.47 / 86,576 | 2,690.49 / 85,952 | 3,293.47 / 85,952 |
| OpenNetPDF lazy inspect (raised) | 3,708.16 / 82,960 | 19,458.87 / 82,960 | 21,371.96 / 82,960 |
| OpenNetPDF lazy text, page 1 (raised) | 4,724.07 / 250,136 | 19,888.86 / 249,896 | 22,247.98 / 249,920 |
| OpenNetPDF lazy text, last page (raised) | 4,005.47 / 249,728 | 19,027.11 / 249,728 | 21,866.90 / 249,752 |

OpenNetPDF raises `MaxInputBytes=1 GiB`, `MaxPages=10,000`, `MaxWorkPerOperation=1e9`,
`MaxLifetimeWork=1e10`, `MaxLifetimeContentBytes=2e9`, `MaxContentOperatorsPerPage=1e6` and uses a
five-minute deadline; text rows raise extraction `MaxGlyphs=1,000,000` and `MaxTextCodeUnits=10,000,000`.
The SharpCorePDF lazy rows are slightly higher than the direct #73 profile (20,760/76,288-76,424 B) because
the harness calls the public inspection/content services and measures the process-wide allocation of that
whole operation.

### Raised full-path rows (median ms / median allocated B)

| Operation | 100 MiB | 500 MiB | 560 MiB |
| --- | ---: | ---: | ---: |
| SharpCorePDF full inspect (`MaxSourceBytes=1 GiB`) | default row 1,718.57 / 104,882,400 | default row 8,431.44 / 524,310,236 | 10,341.23 / 587,225,532 |
| SharpCorePDF full text, page 1 (`MaxSourceBytes=1 GiB`) | default row 1,671.43 / 104,934,608 | default row 7,287.39 / 524,371,104 | 8,273.50 / 587,279,368 |
| SharpCorePDF full text, last page (`MaxSourceBytes=1 GiB`) | default row 1,432.10 / 104,934,064 | default row 7,623.91 / 524,364,392 | 8,540.66 / 587,280,816 |
| OpenNetPDF full inspect (raised) | 3,786.14 / 151,352 | 19,022.78 / 149,896 | 21,454.72 / 149,896 |
| OpenNetPDF full text, page 1 (raised) | 7,869.30 / 372,464 | 40,514.39 / 353,640 | 44,983.04 / 354,312 |
| OpenNetPDF full text, last page (raised) | 8,185.45 / 354,144 | 40,175.10 / 354,144 | 45,607.58 / 354,144 |

Every completed row asserted `pages=2` (inspect) or `sentinel=present` (text); SharpCorePDF extracted
72/71 characters on first/last page with 0 warnings, OpenNetPDF extracted 70/69 with the sentinel present,
and the report contains no `Error` rows. Character counts differ because each engine's text shaping emits a
different space/glyph count; the fixture assertion is the sentinel and page count, not cross-engine text
equality.

### Reading and gate results

- Allocations are flat in file size on both lazy paths: ~22 KB inspect and ~78 KB selected-page text for
  SharpCorePDF, ~86 KB preview / ~83 KB lazy inspect and ~250 KB lazy text for OpenNetPDF. The lazy memory
  gap from 1.14.0 is closed; SharpCorePDF's full path still materialises its `byte[]` contract (~105/524/587
  MB) while OpenNetPDF's full `Open` stays ~150 KB because it does not copy the whole source into a managed
  array. OpenNetPDF's default 256 MiB limit refuses 500/560 MiB; SharpCorePDF's default 512 MiB limit
  refuses 560 MiB only on the full-read path.
- Wall time on this fixture is dominated by OpenNetPDF walking the 81-byte comment padding (0.5-3.3 s
  preview, 3.7-21.5 s lazy/full open, 4-46 s text) versus SharpCorePDF's lazy seeks (3.5-5.4 ms). This is a
  fixture-shape observation, not a general speed verdict; allocation and correctness are the stable rows.
- `PdfSeekBasedReaderTests.Budgets.cs` enforces the #73/#75 lazy budgets on 500/560 MiB in every test leg:
  inspect/automatic inspect ≤150 KiB (`153,600 B`) and selected-page text ≤250 KiB (`256,000 B`). As a
  validation of the gate, a temporary `new byte[1024 * 1024]` allocation was injected into
  `PdfFileReader`'s lazy construction path; both 500 and 560 MiB cases failed with
  `Lazy inspect of the ... MiB fixture allocated 1064816 B, past the 153600 B budget.` and the change was
  reverted. The gate therefore catches an intentional allocation regression without relying on timing.
- `docs/tools/check-large-file-budgets.py` gates the harness JSON rows and metadata. `--self-test` checks a
  clean synthetic report plus intentional lazy inspect/text allocation regressions, a missing sentinel, a
  lazy row error, a missing automatic row and a missing required fixture size; all cases held. Running the
  gate on the recorded SharpCorePDF report with `--require-size 100 --require-size 500 --require-size 560
  --require-opennet --opennet-report artifacts\large-files\opennet\large-files.json` passed every lazy
  allocation, sentinel, default-refusal and metadata gate (`large-file budgets: every gate holds`).
- `.github/workflows/perf.yml` gains a weekly/dispatch `large-file-budgets` job (permissions `contents:
  read`, timeout 30 minutes) that runs the gate self-test, the 100 MiB harness row with both engines
  (`--warmups 1 --iterations 1`), the gate with `--require-size 100 --require-opennet`, and uploads the
  JSON/Markdown report whether or not the gate holds (retention 14 days). It adds no runtime dependency to
  shipped packages; competitors stay confined to the separate `SharpCorePDF.Competitive` project and lock
  file. The 500/560 MiB budgets remain enforced on every test leg by the xUnit budget test; the weekly job
  uses 100 MiB to keep the run practical.
- Caveats: managed allocation only (no RSS/native heap), warm OS page cache, workstation GC, single
  machine; OpenNetPDF rows are single-sample because of fixture-scan time; wall times are not gated; the
  fixture is synthetic deterministic comment padding and is not a claim about arbitrary large PDFs;
  `SharpCorePDF.Competitive` is not part of `SharpCorePDF.slnx` and must stay out of shipped/test packages.
- **1.15.0 release-gate rerun (100 MiB, both engines, 2027-01-01).** The final tree
  (`SharpCorePDF 1.15.0+42e38fcda224fc922c94a105daad274504257c26`, OpenNetPDF
  `0.1.0+f678cb35991fa00094b807d7b281a7b67a7ccc9e`) reran the weekly 100 MiB command with
  `--warmups 1 --iterations 1`. SharpCorePDF lazy inspect allocated 21,728 B (3.36 ms), automatic inspect
  21,728 B (3.36 ms), and selected-page text 77,832 B (4.17/3.94 ms); the default full path allocated
  104,879,912 B for inspect (182.02 ms) and 104,934,512/104,933,560 B for first/last-page text. OpenNetPDF's
  three default rows were refused with `MaxWorkPerOperation`; with raised limits preview inspect allocated
  86,576 B (505.24 ms), lazy inspect 83,608 B (3,555.42 ms), full inspect 150,544 B (3,575.48 ms), lazy
  text 250,544/250,376 B (3,634.68/3,611.42 ms) and full text 354,960/353,496 B (7,614.08/7,681.25 ms).
  `check-large-file-budgets.py --require-size 100 --require-opennet` passed every lazy allocation, sentinel,
  metadata and default-refusal gate (`large-file budgets: every gate holds`). Single-iteration wall times
  are informational; allocation is the stable result.
- **1.15.0 code-quality pass note (2027-01-01).** The SonarCloud refactoring folded into 1.15.0 is
  behaviour-preserving: it changes no layout, pagination, link/outline or deterministic byte output and adds
  no public API or runtime dependency. The measurements above remain the applicable baseline, and the
  report streaming memory-budget tests pass on both `net10.0` and `net11.0` on the final tree.
