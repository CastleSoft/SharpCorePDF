# What the tests would notice — mutation testing

`ci.yml` measures **coverage**, and coverage answers exactly one question: was this line executed. It
cannot answer the question behind it — would a test have failed had that line done something else. A line
can be covered by an assertion that passes either way, and a suite can execute 92% of a tree while letting
an operator change, a boundary move or a statement disappear with every test green.

Mutation testing asks the second question. Stryker changes one thing at a time in a compiled assembly —
`+` for `-`, `<=` for `<`, a constant for another constant, a statement removed — rebuilds, and runs the
tests that cover the change. If a test fails, the mutant is **killed** and the suite is doing its job
there. If every test still passes, the mutant has **survived**, and the line it changed is a line no test
pins down.

This is the record: what the configuration is, how to run it, how to read a report, and what has been
measured so far.

## Running it

| Where | What runs |
| --- | --- |
| [`mutation.yml`](../.github/workflows/mutation.yml) | the four layers, Mondays at 03:00 UTC, or on dispatch with one layer, a mutation level and a `--since` switch |
| locally | the same configuration file, one layer at a time, from the repository root |

Stryker is a local tool of this repository, not something a clone has to install: `.config/dotnet-tools.json`
pins `dotnet-stryker` to the version `stryker-config.json` is written for, so `dotnet tool restore` is the
whole setup and `dotnet stryker` is the command. The workflow restores the same manifest, which is why the
pin is stated in one place.

```powershell
dotnet tool restore

# One layer. The five projects under src/ are four layers and a meta package: SharpCorePDF itself has no
# code to mutate.
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx --mutate "src/SharpCorePDF.Domain/**/*.cs" --output artifacts/mutation/Domain

# One file, when the question is about one file
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx --mutate "**/PageRange.cs"

# Only the lines a branch changes against main
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx --mutate "src/SharpCorePDF.Domain/**/*.cs" --since:main

# The reading, out of the report the run leaves behind
python ./docs/tools/mutation-summary.py ./artifacts/mutation/Domain/reports/mutation-report.json --detail

# What moved between two readings: the verdicts, not only the score
python ./docs/tools/mutation-summary.py ./artifacts/mutation/Domain/reports/mutation-report.json `
    --compare ./artifacts/mutation/Domain-earlier/reports/mutation-report.json
```

`artifacts/mutation/<layer>/reports/` keeps one reading three ways: `mutation-report.html` opens in a
browser and shows each mutated line with the mutation in place, which is the one to read when a survivor
has to be understood; `mutation-report.json` is what a tool reads, and what `mutation-summary.py` reads;
`mutation-report.md` is the per-file table a run summary shows.

### On a machine with Visual Studio installed

Stryker's project analysis runs an MSBuild it discovers, and on a workstation that can be Visual Studio's
rather than the SDK's. The symptom is a run that finds the test project but reports every layer under
`src/` as `simulated build failed`, then stops with `error CS0518: Predefined type 'System.Attribute' is
not defined or imported`, because the mutants were compiled with no framework references at all. Name the
SDK's own copy:

```powershell
$sdk = (& dotnet --version).Trim()
$env:MSBUILD_EXE_PATH = "$env:ProgramFiles\dotnet\sdk\$sdk\MSBuild.dll"
```

The hosted runners carry no Visual Studio, so `mutation.yml` needs none of this.

## The configuration

[`stryker-config.json`](../stryker-config.json) holds every setting, so that the workflow and a local run
ask the same question. It names no solution: Stryker finds `SharpCorePDF.slnx` in the directory it is run
from and builds it first, which is what keeps the other layers' assemblies current while one is mutated.

| Key | Value | Why |
| --- | --- | --- |
| `test-projects` | `tests/SharpCorePDF.Tests` | one suite covers all four layers; Stryker can mutate one assembly against it at a time, which is what the workflow's matrix is for |
| `test-runner` | `mtp` | `global.json` pins Microsoft.Testing.Platform, and Stryker's default runner is the VSTest one — the same reason `ci.yml` collects coverage with `dotnet-coverage` instead of `dotnet test --collect` |
| `target-framework` | `net11.0` | every project multi-targets. It is the leg `ci.yml` instruments; the net10.0 leg needs a runtime identifier (README → Building and testing) that Stryker's build has no switch for |
| `configuration` | `Release` | the mutants the suite is asked about are the ones that ship |
| `mutation-level` | `Standard` | the default set of mutators: enough to be useful on a real operator, boundary and statement without the `Advanced` and `Complete` levels' noise |
| `coverage-analysis` | `perTest` | each mutant runs only the tests that reach it, which is what makes a sweep of a suite this size finite |
| `thresholds` | `high` 90, `low` 80, `break` 0 | `break` is 0: see "Why nothing gates on it" below. The first two only colour the report |
| `reporters` | `ClearText`, `Html`, `Json`, `Markdown` | the console table, the report a person reads, the report a tool reads and the table a run summary takes |
| `report-file-name` | `mutation-report` | the name the workflow's summary step reads back (`reports/mutation-report.json`); the two have to agree |
| `mutate` | `**/*` | everything in the assembly under mutation. A narrower question is a command-line `--mutate`, not a check-in |
| `break-on-initial-test-failure` | `true` | a suite that is already red cannot tell a killed mutant from a broken build, so the run stops instead of measuring nothing |

`language-version` is deliberately absent: Stryker reads the project's own, which is C# 14 on `net10.0` and
`preview` on `net11.0`. Nothing is silenced with `ignore-mutations` or `ignore-methods` either — the score
is about the suite as it stands. `concurrency` is absent too, so Stryker starts one test process per core,
which is right on a 4-core runner and on a workstation alike.

## Reading a report

| Status | What it means | In the score |
| --- | --- | --- |
| `Killed` | a test failed on the mutant, so the suite noticed the change | detected |
| `Timeout` | the suite hung on the mutant, which is also noticing it | detected |
| `Survived` | every test passed with the mutant in place: the finding | undetected |
| `NoCoverage` | no test reaches the line, so nothing could notice | undetected |
| `Ignored` | outside the `--mutate` filter, or silent by configuration | neither |
| `CompileError`, `RuntimeError` | the mutant could not be compiled or run, so no test was asked | neither |

The score is `detected / (detected + undetected)`, which is Stryker's own arithmetic and the one
`docs/tools/mutation-summary.py` recomputes from the JSON so that a summary cannot drift from the report it
summarises. Ignored and uncompilable mutants take part in neither half: they measure the filter and the
compiler, not the suite, and counting them as survivors would turn the score into a report about
configuration.

Two things a single number hides, so read them beside it. A layer at 90% with every survivor in the reader
is not the same finding as one at 90% with its survivors spread through the domain. And the report is per
line, not per assertion: a survivor next to a test that exercises the line usually means the test asserts
the *type* of the result rather than its *value*.

## The first record

Recorded: 2026-10-29, Windows 11 x64, .NET SDK 11.0.100, `dotnet-stryker` 5.0.0,
`Release`, `Standard`, `net11.0`. **A scoped run, not a baseline**: `--mutate "**/PageRange.cs"` on
`SharpCorePDF.Domain`, which is one value object out of one layer, taken to prove the pipeline end to end.
No sweep of a whole layer has been recorded yet; the first scheduled run of `mutation.yml` is what a
baseline would come from.

```powershell
./.tools/dotnet-stryker --config-file stryker-config.json --project SharpCorePDF.Domain.csproj `
    --mutate "**/PageRange.cs" --output artifacts/mutation/PageRange
```

The path is the command that was run: that first sweep predates `.config/dotnet-tools.json`, and installed the
tool with `--tool-path .tools`. The manifest and `.tools/` held the same 5.0.0 at the time; the manifest now
pins 5.2.0, and the solution-context re-run is recorded at the end of this file. `dotnet stryker` after
`dotnet tool restore` is the same tool from one pin — which is what the commands above and `mutation.yml` use,
and what a clone has without any install step.

| Mutants | Detected | Undetected | Compile errors | Ignored | Score |
| --- | --- | --- | --- | --- | --- |
| 105 | 70 | 6 | 9 | 20 | 92.11% |

Of the 105, 102 are in `PageRange.cs` and 3 are in `ProductInfo.cs`, which the `--mutate` filter dropped and
the report keeps as `Ignored`. The MTP runner found 908 test cases, and the whole command — solution build,
initial suite, 102 mutants — took 1 minute 27 seconds.

### The two tests the first reading produced

The first sweep left survivors that were gaps rather than equivalents, and each became a test in
`tests/SharpCorePDF.Tests/PageRangeTests.cs`:

- **The refusal said nothing a caller could use.** `Parse` threw a `FormatException` naming the text it
  refused and the four notations that would have been accepted, and no test read the message: it could be
  blanked and the suite stayed green. `Says_what_a_range_looks_like_when_it_refuses` asserts it whole —
  `'first' is not a valid page range. Expected 5, 2-7, 3- or -4.` The message is the part of a refusal a
  user acts on, so it is part of what the method promises.
- **`3-3` was never parsed.** Every closed range in the file ended above where it began, which is why
  `end >= start` could be weakened to `end > start` with nothing failing: the one spelling that tells the
  two comparisons apart was missing. `Parses_the_notation` carries `[InlineData("3-3", 3, 3)]` now, and the
  range it produces formats back to `3` — `Parse("3")` and `Parse("3-3")` were always the same range, and
  only the dash spelling was unproven.

Both are `Killed` in the run above, and the suite went from 906 test cases to 908. What the six survivors
left say is narrower than what the first eight did, which is the point of reading the table rather than the
number.

### What survives now

All six are equivalent mutations or unreachable code: the guard they delete is restated by the code a moment
later, so no test can tell the mutant from the original without asserting the order two guards are written
in.

| Line | Mutation | Reading |
| --- | --- | --- |
| 106 | `single >= 1` dropped from the single-page branch | equivalent: `TryCreate(single, single)` refuses the same values a moment later, so the guard restates a rule rather than enforcing one |
| 109 | `trimmed.IndexOf('-', separator + 1) >= 0` narrowed to `> 0` | equivalent: the search starts at index 1 or later, so the two comparisons cannot disagree |
| 124, 129 | the `>= 1` guard dropped from a `TryParse` chain | equivalent: the same values are refused by `TryCreate` |
| 196 | `from < 1 \|\| to < from` weakened to `&&` | equivalent from `Parse`: `end >= start` has already been checked, so the second half cannot be true when `TryCreate` is reached |
| 199 (not covered) | `return false` replaced with `true` | unreachable: the guards above refuse first, so no test can reach the line. The one survivor that is about the shape of the code rather than about the tests |

None of them is worth a test. An assertion that pinned one down would assert the order two guards are
written in, and would break on the day the guard moved rather than on the day the behaviour changed. What
they say is that `TryParse` and `TryCreate` overlap — the guards are a second statement of a rule `TryCreate`
enforces — and that overlap is where the guards could go, not where the suite is thin.

### Two of the seventy were caught by the clock

`Detected` is not all assertions. Two mutants hang instead of failing:

| Line | Mutation | Why it does not return |
| --- | --- | --- |
| 152 | `IsOpenEnded ? documentPageCount : To` with the condition forced `false` | an open-ended range resolves to `int.MaxValue`, so `Enumerate` has two billion pages to hand out |
| 175 | `page++` in `Enumerate` decremented | the loop counts down from 1, wraps at `int.MinValue` and keeps going |

Stryker records `Timeout` and counts it as detected, which is right: an enumeration that never terminates is a
failure a caller would live through, and the suite noticed it by not returning. But a hang is a weaker witness
than a failing assertion — it says the harness ran out of patience, not which test was watching — so the two are
named here rather than folded silently into the seventy. Neither is worth a test that asserts on a duration:
that test would be slower and less reliable than the timeout that already catches them.

### Two reports, two trees, and where the two points came from

Both reports were kept, and diffing them by mutant says what changed where a score cannot:

| Report | Detected | Undetected | Score | Survivors |
| --- | --- | --- | --- | --- |
| before the two tests | 68 | 8 | 89.47% | 86, 106, 109, 124, 129, 135, 196, 199 |
| after them | 70 | 6 | 92.11% | 106, 109, 124, 129, 196, 199 |

Two mutants changed verdict and no other one did: line 86, where the refusal's message could be blanked, and
line 135, where `end >= start` could be weakened. Both are `Killed` now because a test reads them. The two
points between the scores are those two tests, and nothing else in the file moved.

A third reading printed 90.79%, which is 69 detected of 76: one more than the run before the two tests and one
fewer than the run after them, which is the count a tree with one of the two tests in place would produce. Its
report was deleted before it could be diffed, so that number is quoted from the run rather than from a file;
the two reports above are the evidence.

The run recorded on this page was then repeated against the same tree: all 102 verdicts identical, 1 minute 27
seconds the first time and 1 minute 34 the second. Between two runs of one tree the clock varies and the
verdicts do not, so the comparison worth making is between reports rather than between scores:

```powershell
python .\docs\tools\mutation-summary.py .\artifacts\mutation\PageRange\reports\mutation-report.json `
    --compare .\artifacts\mutation\SharpCorePDF.Domain\reports\mutation-report.json
```

It prints both tallies and every verdict that moved, by file, line, mutator and replacement. That is how the
paragraph above is known rather than remembered: an earlier draft of this page claimed the score drifted by two
points between runs of one tree, which the reports do not support.

## Why nothing gates on it

`thresholds.break` is 0, so a red run means Stryker could not finish — never "the score dropped". The
reason is not modesty about the suite: a floor has to be a number that was measured and then agreed to be
held, and no layer has been swept yet. `docs/adr/0002-new-code-coverage-1.1.0.md` records the same lesson
from the other side, where a 90% floor on new code existed before a tree met it and `1.1.0` shipped under a
signed exception instead. `high: 90` and `low: 80` colour the report; they fail nothing.

When a baseline exists, raising `break` is one line in `stryker-config.json` and one deliberate commit, and
the run summary `mutation.yml` writes is what it would be derived from.

## Mutants that do not compile

Where a mutation leaves the C# uncompilable — a removed assignment to an `out var`, a `return` the flow
analysis needs — Stryker records `CompileError`, drops the mutations in that method (its log calls this
Safe Mode) and carries on. They take part in neither half of the score because no test was ever asked about
them: they cost a compile each and they say nothing about the suite. The scoped run above recorded 9 in
`PageRange.cs`, and the report of a run narrowed to that one file still records several hundred across the
layer, which is the shape of this codebase's guard clauses rather than a fault in the tests.

## The second record: the image code

Recorded: 2026-10-31, Windows 11 x64, .NET SDK 11.0.100, `dotnet-stryker` 5.0.0, `Release`,
`Standard`, `net11.0`. Three files of `SharpCorePDF.Infrastructure` — the colour space an image states, the
pixels its payload becomes, and the filters it is decoded through — taken because they are the newest code
in the tree and because the first of them had no suite of its own before this reading:

```powershell
dotnet stryker --config-file stryker-config.json --project SharpCorePDF.Infrastructure.csproj `
    --mutate "**/PdfSampleSpaces.cs" --mutate "**/ImagePixels.cs" --mutate "**/PdfImageFilters.cs" `
    --output artifacts/mutation/images
```

Four readings of the same three files, each taken after the tests the reading before it produced:

| Reading | `PdfSampleSpaces.cs` | `ImagePixels.cs` | `PdfImageFilters.cs` | Scoped total |
| --- | --- | --- | --- | --- |
| before the tests | 48.84% (21/43) | 86.49% (64/74) | 59.40% (158/266) | 63.45% |
| after the resolution tests | 88.24% (30/34) | 86.67% (65/75) | 59.02% (157/266) | 67.20% |
| after the profile and empty-table tests | 97.06% (33/34) | 86.67% (65/75) | 59.02% (157/266) | 68.00% |
| after the equivalences removed and the pixel tests | 100.00% (32/32) | 95.89% (70/73) | 59.02% (157/266) | 69.81% |

The denominator moves between rows because the code did: the last reading removed a guard and a conditional,
so two mutants in each of those files stopped existing rather than started being killed. That is the honest
way to read a score that rises by removing code — the page states what changed, not the number.

### The survivor that was a bug, not a gap

The first reading's most interesting survivor was not an unasserted line but a wrong one: `ImagePixels`
returned no pixels for an image whose `filter` was `null`, on the reasoning that a payload with nothing to
undo had nothing to read. Every image a test covered carried `/FlateDecode` or `/DCTDecode`, so the branch
was covered and the suite stayed green — and the case it refused was the simplest one there is, an
unfiltered image, which is also how an inline image is written when nobody compresses it. The manual had
described that image as the ordinary case all along; the test that found it was written for inline images
and failed for a reason nobody was looking for.

`Exposes_the_samples_of_an_image_that_declares_no_filter` is the test the reading asked for, and the
condition it pins is `filter?.Contains("DCTDecode", …) == true`: what makes a payload unreadable as samples
is a JPEG, not the absence of a chain.

### The survivors that were missing tests

Each of these was a real path no test walked, which is what a survivor of this shape means:

- **A profile that states one component, and one that states four.** Only `/N 3` was ever exercised, so
  `ICCBased` grey and `ICCBased` ink could have been dropped from the switch with nothing failing.
  `Exposes_the_samples_of_a_profile_by_the_components_it_states` reads both.
- **A lookup table that holds nothing.** `when text.Bytes.Length > 0` was never exercised in either
  direction: an empty palette string had never been read. `Does_not_read_a_palette_whose_table_is_empty`
  covers it.
- **A palette whose expansion crosses the budget.** Every budget test was on a single-channel image, where
  the byte count and the pixel count are the same number, so `columns * rows * channels` could be divided by
  `channels` with nothing failing. `Keeps_an_expansion_that_fits_the_budget_exactly` reads a three-channel
  palette at the budget and one byte under it.
- **A sample narrower than a byte in more than one channel.** All the sub-byte tests were grey, where
  `(column * channels) + component` collapses to `column`. `Exposes_four_bit_samples_of_a_three_channel_image`
  reads four-bit RGB, which is the only shape in which the offset arithmetic can be wrong.
- **An image that states no extent.** `width is not > 0` could be loosened to `>= 0` because no fixture
  stated a zero width or height. `Does_not_expose_an_image_that_states_no_extent` reads both.

### The two survivors that were redundant statements

Neither is a missing test, so neither got one:

| Where | Mutation | Why no test can tell |
| --- | --- | --- |
| `PdfSampleSpaces.ReadLookup` | `when text.Bytes.Length > 0` narrowed to `>= 0` | the table becomes entries a few lines later, and `entries == 0` refuses an empty one — the guard restated a rule the code already enforced, so it was removed rather than tested |
| `ImagePixels.Of` | `colorSpace.IsIndexed ? PaletteStride : Components` forced `true` | for every non-indexed kind the two properties hold the same number — one, three or four — so the conditional stated a difference that cannot exist; it is `PaletteStride` now |

### What survives in `ImagePixels`, and why it is not a test

Three mutants, and all three are equivalent rather than unasserted:

| Line | Mutation | Reading |
| --- | --- | --- |
| 179 | the `bits == 8` fast path in `Read` removed | equivalent: the general path computes `shift = 0` and `offset >> 3 == index` for eight-bit samples, so removing the shortcut changes the work and not the answer |
| 186 | `>>` widened to `>>>` | equivalent: `offset` is `index * bits` with both non-negative, and an unsigned shift of a non-negative value is that value |
| 186 | `offset >> 3` widened to `offset >>> 3` | equivalent for the same reason |

`PdfSampleSpaces` has no survivors. Not because its tests are clever: the file is small, its branches are
the spaces it names, and the two statements no test could pin down were deleted instead of asserted.

### The third reading: the capped route

`PdfImageFilters` is the file the two readings above left unexplained: 109 undetected of 266 across four
runs, in the loops that exist so a payload above the inline budget is counted rather than held. The tests
that existed walked those loops through `Decode` with a megabyte of budget, which keeps every route on its
buffered side, and through the copy route only for payloads that fit one chunk. A mutant that moves a budget
comparison is invisible there by construction: the payload fits, so the comparison never decides anything.

Written against the capped route instead — a payload of exactly the budget, one byte under it and one byte
over; a prediction that ends mid-row; a chain whose first filter dropped what the second one needed; a
predicted row wider than a chunk — the same file reads differently. Six readings: the baseline the second
record left, and five runs of this file alone, each taken after the tests the run before it produced:

```powershell
dotnet stryker --config-file stryker-config.json --project SharpCorePDF.Infrastructure.csproj `
    --mutate "**/PdfImageFilters.cs" --output artifacts/mutation/image-filters-5
```

| Reading | Detected | Undetected | Score |
| --- | --- | --- | --- |
| with the suite the second record left | 157 | 109 | 59.02 % |
| after the decoder and budget tests | 192 | 69 | 73.56 % |
| after the prediction, LZW and copy tests | 206 | 55 | 78.93 % |
| after the raw-Deflate and crossed-budget chain tests | 208 | 53 | 79.69 % |
| after the wide-row test and the primed buffer | 209 | 52 | 80.08 % |

The denominator moves from 266 to 261 for the same reason it moved in the table above: the code changed
underneath the reading, not the tests. The duplicated predictor question in `CopyAsync` — `HasPredictor`
first, then a null test on the decoder, with a fallback no document could reach — is gone, and the
pass-through decision is now the complement of the four filters this class decodes rather than a list of five
names, so five `or` mutations on that list stopped existing and four took their place.

One run in that table is worth its own sentence, because it is the case the comparing mode of
`docs/tools/mutation-summary.py` exists for: the run after the wide-row test scored the same 79.69 % as the
run before it. Two verdicts had moved — a mutant killed, and a survivor that a *different* test had been
masking — so the score agreed while the tree did not, and reading the survivor lists rather than the number
is what said so.

### The second survivor that was a bug, not a gap

The survivor worth following in that list sat on `TryDecodeOne`'s `default` arm, which answers "not decoded"
for a name the switch does not know. A mutant that turned that answer into `true` survived, which says the
arm was never taken; asking why turned up the reason. `Decode` tested a filter against a list of five names —
`JPXDecode`, `JBIG2Decode`, `CCITTFaxDecode`, `RunLengthDecode`, `Crypt` — and let every *other* unknown name
reach that arm, which reports `Failed`. `Failed` is the signal the page reader turns into
`ImageDataUnreadable`, "the payload could not be decoded", while both
`specs/001-pdf-content-inspection/contracts/warnings.md` and `docs/manual/src/08-inspection.md` say a name the
library does not know is an unsupported filter: nothing was decoded because the decoder is not there, not
because the bytes are damaged.

The manual and the contract were right and the code was the outlier, which is the shape a mutation reading
finds and a coverage reading cannot. `IsPassThrough` is the complement of `IsDecodable` now, so a document
that invents a filter name is reported as `ImageFilterUnsupported` with its stored bytes whatever the name
is. `Reports_a_filter_name_it_has_never_seen_as_unsupported` pins the invented name and
`Reports_a_filter_it_passes_through` keeps the named one, because a fix that widens a condition can just as
easily swallow the case that already worked.

### What survives in `PdfImageFilters`, and why it is not a test

52 mutants, and none of them is a path a test could walk. Reading them one at a time is what says so; they
fall into four groups, and the table is that reading rather than a tally.

| Group | Mutants | Reading |
| --- | --- | --- |
| pooled memory | 13: every `ArrayPool.Return` and `Dispose` in a `finally`, and the four `output.Dispose()` statements that sit in front of `output = null` | the bytes are copied out of the buffer before it goes back, so returning it changes working set and not the answer; `output = null` is what stops the capturing |
| a budget the code asks twice | 13: the four `cap > 0 ? new PooledByteBuffer(Math.Min(cap, CopyChunkSize)) : null` allocations with their `Math.Min`, and `Keep`'s `(true ? data : null)` | a buffer over-sized by a mutant is caught by the guard that follows, which compares the running total with the same `cap`, and `Decode` applies `Buffer` once more at the end — so keeping more than the budget allows is dropped by the second question |
| a branch no document reaches | 9: `buffered ? … : null` in the two early returns, the `default` arm of `TryDecodeOne`, its `catch (InvalidDataException)`, the two `catch (IOException)` arms, and the two predictor null tests in the capped routes | the loop returns *before* those arms whenever capturing stopped; `Decode` passes only the names `IsDecodable` lists; a `MemoryStream` cannot throw `IOException`; and a capped predictor route is entered only when `HasPredictor` was already true |
| work, not bytes | 17: six `ConfigureAwait(false)` flips, `written > 0` loosened to `>= 0`, `PendingRow.Length > 0` loosened to `>= 0`, the three parts of the zlib header test, the two `Normalize` arms for names that pass through either way, and `OpenInput`'s copy of a memory that is always array-backed | a continuation, a zero-byte write and an allocation size are not what a caller receives |

The two `Normalize` arms are worth naming: `CCF` and `RL` are expanded for a reader that would refuse them a
line later either way, so a mutant that blanks those strings is one no document can tell apart — the name
only has to arrive at `IsPassThrough` intact. The header test is the same kind of thing: `(b0 << 8) & b1` is
zero for every pair of bytes, so the checksum term stops discriminating, and a *valid* raw Deflate block can
never begin with a byte whose low nibble is eight, which is the only input that mutant would send down the
wrong branch.

The suite this record produced is `tests/SharpCorePDF.Tests/PdfImageFilterTests.cs`: 45 cases over the three
routes — `Decode` within the budget, `Decode` past it, and `CopyAsync` — with each boundary stated in the name
of the test that reads it, because a budget that is off by one is exactly what a mutation of `>` to `>=` is
looking for.

## The fourth record: the extension conveniences

A review of the two extension files raised three findings — a copy a `ReadOnlyMemory<byte>` return type did not
need, a destination path the library does not confine, and a hand-driven async enumerator — and only the first
is a change a test can see. The run was scoped to the two files:

```powershell
dotnet stryker --config-file stryker-config.json --project SharpCorePDF.Application.csproj `
  --mutate "**/PdfContentReaderExtensions.cs" --mutate "**/PdfMergerExtensions.cs" `
  --output artifacts/mutation/extensions
```

| Reading | Mutants | Detected | Undetected | Compile errors | Ignored | Score |
| --- | --- | --- | --- | --- | --- | --- |
| before the new tests | 72 | 3 | 54 | 4 | 11 | 5.26 % |
| after them | 72 | 16 | 41 | 4 | 11 | 28.07 % |

The first reading is the one worth keeping. `ReadPageDetailAsync` — the member whose enumerator the review
asked about — had **no test at all**: the mutation that removes its `return detail;` came back `NoCoverage`, so
the suite had never run the line, let alone asserted it. The four null guards of the two materialising reads
were in the same state, which also said that nothing had ever asserted that the stream is *sized* to the
payload. `PdfContentReaderExtensionsTests` was written against that reading: two tests that pin the returned
memory to the buffer the copy wrote into, one for a payload of unknown length, one for the guards, and two for
the page detail — and the second reading shows the `return detail;` block killed and the four guards killed
with it.

### What survives in the two files, and why it is not a test

41 mutants survive the second reading, and they fall into five groups.

| Group | Mutants | Reading |
| --- | --- | --- |
| the pre-sizing conditional, both halves | 8: four at the image's `ByteLength is > 0 and <= int.MaxValue ? … : 0` and four at the file's | only the four that flip the condition *false* are killed, by `Assert.Equal(PayloadLength, segment.Array.Length)`: they leave the stream growing, so its buffer is 524 288 bytes for a 400 000-byte payload. The four that pin it *true* — and `>= 0`, and `< int.MaxValue` — ask for exactly the capacity the original asks for, so no payload can tell them apart |
| `ConfigureAwait(false)` flipped to `true` | 3: the two materialising reads and the page detail | a continuation, not a byte a caller receives; the test host installs no synchronization context, so both continuations run on the pool |
| `SaveImageDataAsync`, `SaveEmbeddedFileAsync` and `OpenDestination` | 15, every one `NoCoverage` | these three have no test in the suite: the two `Save*` members and the helper they share are reached by no case at all. That is a gap the reading found and this change does not close — it touches those members' documentation, not their behaviour, and gate 6 says a fix does not grow a scope |
| `MergeToFileAsync`'s guards and file handling | 11: `ThrowIfNull(plan)`, `ThrowIfNullOrWhiteSpace`, the `string.IsNullOrEmpty(directory)` test, `CreateDirectory`, `bufferSize: 64 * 1024`, `FileShare`, `useAsync` and the `FlushAsync` | none of them changes the bytes that land on disk: the guard clauses are redundant with the `ArgumentNullException` the merger itself raises, `Path.GetFullPath` never yields a null directory for a path it just made absolute, and a destination that already exists needs no `CreateDirectory` |
| `MergeToBytesAsync` and `MergeAsync` guards and statements | 4: `ThrowIfNull(plan)`, `ThrowIfNull(sources)`' neighbours, and the two statements that build the plan | `ThrowIfNull(sources)` is this file's one kill, because `sources.Select(…)` would raise `NullReferenceException` where the test expects `ArgumentNullException` — that difference is what makes it observable. `ThrowIfNull(plan)` is not: the merger raises the same exception itself for a null plan. The plan construction the mutants remove is then done again by the call below |

**Correction, from the fifth record below.** Three of those readings did not survive being tested, and each was
the same mistake in a different dress: a statement looks unobservable while the only test of it cannot tell
which layer acted.

- The fifteen `NoCoverage` mutants over `SaveImageDataAsync`, `SaveEmbeddedFileAsync` and `OpenDestination` were
  a real gap. The fifth record closes it, and **eleven of the fifteen** are now killed — every one the two
  members' behaviour actually decides.
- "The guard clauses are redundant with the `ArgumentNullException` the merger itself raises" was the wrong thing
  to conclude from `PdfMergerExtensionsTests.Refuses_a_missing_argument`. That test uses the real merger, which
  refuses a null plan of its own accord, so it passes whether the overload guards or not. Put a merger in front
  of the overload that answers anything it is given, and **eight of those fifteen** are killed — the two
  `ThrowIfNull(plan)` guards and `ThrowIfNull(destination)` on nothing but that stub.
- `ThrowIfNull(sources)` was **not** that file's one kill — the statement inside `MergeToBytesAsync` was. It
  survives for the same masking reason: `Enumerable.Select` raises `ArgumentNullException` for a null source
  before `MergePlan` ever sees the call.
- The `string.IsNullOrEmpty(directory)` tests were not unobservable either. `Path.GetFullPath` does yield a
  non-null directory for every path it is given here, but the mutation is not "the directory is empty": it is
  the negation inside a `!`, so the mutant skips `CreateDirectory` and the write fails with
  `DirectoryNotFoundException`. All three are killed by a destination two folders deep.

The `ConfigureAwait` group is the repository's largest single answer and the same one recorded in the third
reading: a continuation is not part of what a caller receives.

### The mutant this run cannot express

The change itself — `ToArray()` replaced by `GetBuffer().AsMemory(0, (int)Length)` — has **no mutant**. Stryker's
`Standard` level mutates operators, string literals and statements; it does not mutate an integer literal, and
neither `ToArray` nor `AsMemory` is a construct it can substitute. So the reading cannot carry this decision,
and the suite carries it instead: `Materialises_an_image_as_a_view_of_the_buffer` asserts that the returned
memory's array *is* the destination stream's buffer (`Assert.Same`), which a copy cannot satisfy. Restoring
`ToArray()` in either member fails both tests — run, observed, restored — so the revert that Principle IV asks
about is a demonstrated one rather than an assumed one.

## The fifth record: closing the gaps the fourth found

The fourth record ended with three things it had not fixed: fifteen `NoCoverage` mutants over the two `Save*`
members and the `OpenDestination` helper they share, eleven survivors in `PdfMergerExtensions` that had been read
as equivalent, and eight over the pre-sizing conditional. Each was then tested rather than argued about. Same
scope, same command:

```powershell
dotnet stryker --config-file stryker-config.json --project SharpCorePDF.Application.csproj `
  --mutate "**/PdfContentReaderExtensions.cs" --mutate "**/PdfMergerExtensions.cs" `
  --output artifacts/mutation/extensions3
```

| Reading | Mutants | Detected | Undetected | Compile errors | Ignored | Score |
| --- | --- | --- | --- | --- | --- | --- |
| second, as the fourth record left it | 72 | 16 | 41 | 4 | 11 | 28.07 % |
| third, after the save tests and the merger stub | 72 | 37 | 20 | 4 | 11 | 64.91 % |
| fourth, after the whitespace path is asserted to its `ParamName` | 72 | 39 | 18 | 4 | 11 | 68.42 % |

In the last reading `PdfContentReaderExtensions.cs` kills 30 of its 41 scored mutants (73.17 %) and
`PdfMergerExtensions.cs` 9 of 16 (56.25 %), and both files' `NoCoverage` column is zero.

### The tests the reading asked for

- `PdfContentReaderExtensionsTests.Save.cs`, the second part of the class: an image and an embedded file are
  written where the caller named them and read back byte for byte, a destination two folders deep is created, a
  file that is already there is truncated, and a refused call leaves no file behind.
- `PdfMergerExtensionsTests` gains the same four for `MergeToFileAsync`, and a `RecordingMerger` — a merger that
  writes a known payload and answers *any* plan, a null one included — with the three refusals over it: a missing
  plan, a path that is not a path, a missing list or destination.
- `Materialises_a_payload_whose_stated_length_is_impossible` hands `ByteLength = -1` to both materialising reads.
  The original falls back to a stream that grows; the mutant that pins the conditional true would pass minus one
  to `MemoryStream`'s constructor and throw before the copy ran. That is what kills the `Conditional (true)` and
  the `Logical` mutant per site, which the fourth record had written off as "asking for the capacity the original
  asks for".

### Two guards whose exception type was not enough

`ArgumentException.ThrowIfNullOrWhiteSpace` and `Path.GetFullPath` refuse a whitespace path with the same
exception, so deleting the guard changes nothing a caller can see — except the name of the argument. The refusal
tests now assert `ParamName == "destinationPath"` for that one case: the difference between "the overflow refused
this" and "the framework underneath did". It is the only assertion in the suite that reaches into an exception's
fields, and it is there because the alternative was a survivor explained as equivalent when it was not.

### What is left, and why each of the eighteen is not a test

**Correction, from the sixth record below.** Two of these eighteen survive again, by choice: the `ParamName`
assertions that were killing them have been removed, and the sixth record says why and what it costs. The
table is left exactly as this reading produced it.

| Survivors | Where | Reading |
| --- | --- | --- |
| `ByteLength is > 0` → `>= 0` | 2, one per materialising read | equivalent: the true branch computes `(int)ByteLength`, which for zero is the same zero the false branch returns |
| `<= int.MaxValue` → `< int.MaxValue` | 2, the same two lines | differs only at a stated length of exactly `int.MaxValue`, where the original asks for a two-gigabyte buffer. A test that killed it would have to allocate one |
| `ConfigureAwait(false)` → `true` | 5 in the reader, 3 in the merger | a continuation is not a byte a caller receives, and the test host installs no synchronization context |
| `bufferSize: 64 * 1024` → `64 / 1024`, and `useAsync: true` → `false` | 2 + 2, the two `FileStream` constructors | neither is observable: a zero buffer means no buffering, and a synchronous stream still serves `WriteAsync` |
| `await file.FlushAsync(cancellationToken)` deleted | 1 | the `await using` disposal flushes before the method returns. It stays because it flushes *under the caller's token*, before success is reported — a cancellation arriving after the merge has a defined place to surface |
| `ThrowIfNull(sources)` deleted | 1 | equivalent through `Enumerable.Select`, which raises `ArgumentNullException` for a null source before the plan is ever built |

The four compile errors are unchanged and are still not the suite's: Stryker's LINQ mutator rewrites
`PageRange.Single` to `PageRange.SingleOrDefault`, which cannot compile against a static factory.

### What this record did not change

Production code is untouched: the two extension files are the ones the fourth reading measured, and every new line
is a test. `MergeToBytesAsync`'s `ToArray()` still copies, on purpose (research D2); no threshold moved, `break`
stays at 0, and no `ignore` was added to the configuration. The score went from 28.07 % to 68.42 % because
eighteen mutants stopped being invisible — not because the number was flattered.

## The sixth record: the two assertions that came back out

The fifth record's last section reached for a field to make a guard observable. It worked — the reading went to
68.42 % — and the assertion was still the wrong instrument, because nothing in the members' contract mentions
the field. This record takes it back out, states what that costs, and measures the cost instead of estimating it.

### Why `ParamName` was the wrong instrument

`SaveImageDataAsync` and `SaveEmbeddedFileAsync` both reach the guard through one private helper,
`OpenDestination`; `MergeToFileAsync` carries its own copy of the same three lines. Each guard is
`ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath)` followed immediately by
`Path.GetFullPath(destinationPath)`, and both refuse a whitespace path with an `ArgumentException`. The guard's
exception carries `ParamName == "destinationPath"`, because `CallerArgumentExpression` captured the caller's
expression; the framework's carries `"path"`, as its message says — *The path is empty. (Parameter 'path')*. That
name is the entire difference a caller can observe.

What the members document is the type:
`<exception cref="ArgumentException"><paramref name="destinationPath"/> is null, empty or whitespace.</exception>`.
They do not promise which field the exception carries, so a test that asserts the field pins an implementation
choice rather than a contract: a reader who replaced the guard with an explicit
`if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException(…, nameof(destinationPath))` keeps
every documented promise, and the guard moving back inside the two members would keep them too. The suite
asserts what the documentation states and records the rest as a survivor — the rule this repository set for
itself, that a survivor is a finding to explain rather than a number to raise.

### The reading, with the assertions and without them

Both readings are the same command and the same scope; only the two assertions differ. The first was run on the
tree the fifth record describes, the second on the tree this record describes. On a machine with Visual Studio
installed, `MSBUILD_EXE_PATH` is set first, as [Running it](#running-it) records.

```powershell
dotnet stryker --config-file stryker-config.json --project SharpCorePDF.Application.csproj `
  --mutate "**/PdfContentReaderExtensions.cs" --mutate "**/PdfMergerExtensions.cs" `
  --output artifacts/mutation/extensions-paramname    # the second run wrote extensions4
```

| Reading | Mutants | Detected | Undetected | Compile errors | Ignored | Score |
| --- | --- | --- | --- | --- | --- | --- |
| fifth, the whitespace path asserted to its `ParamName` | 72 | 39 | 18 | 4 | 11 | 68.42 % |
| sixth, the two assertions removed | 72 | 37 | 20 | 4 | 11 | 64.91 % |

The two mutants that moved are one statement in two files:
`ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);` at line 244 of `PdfContentReaderExtensions.cs` —
inside the `OpenDestination` helper both `Save*` members share — and at line 38 of `PdfMergerExtensions.cs`. Each
is a `Statement mutation` to `;`, each was `Killed` in the first reading and is `Survived` in the second, and
nothing else moved: same 72 mutants, same four compile errors, same eleven ignored, and `NoCoverage` stays at
zero — the two refusal tests still run the guard's line, because what they assert is that the call is refused
and that no file appears.

`PdfContentReaderExtensions.cs` is now 29 of its 41 scored mutants (70.73 %) and `PdfMergerExtensions.cs` 8 of
16 (50.00 %), where the fifth record read 30 and 9.

**Correction to the fifth record's command block.** The report that record points at,
`artifacts/mutation/extensions3`, holds the reading from *before* the assertions were added — 37 detected, 20
undetected, 64.91 % — so the 68.42 % row had no report on disk to read it back from. Re-running it for this
record reproduced both numbers exactly: `extensions-paramname` at 68.42 % and `extensions4` at 64.91 %, with the
two statement mutants flipping between them and nothing else changing. The earlier reading's numbers were right;
only where to find them was wrong.

### What is left, and why each of the twenty is not a test

The fifth record's table stands unchanged, plus the one statement this record gave back — the refusal's own
guard, in both files:

| Survivors | Where | Reading |
| --- | --- | --- |
| `ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);` deleted | 2: `OpenDestination` in the reader, `MergeToFileAsync` in the merger | not equivalent, and not claimed to be. The call is still refused — `Path.GetFullPath` refuses the same path — and what changes is `ArgumentException.ParamName`: `destinationPath` from the guard, `path` from the framework underneath. The members document the type and not the field, so the assertion that would kill this one pins an implementation choice. Everything the contract does say is still asserted, including that nothing is created |

### What this record did not change

Production code is untouched, and so are the thresholds: `break` stays at 0, `high` and `low` stay at 90 and 80,
and no `ignore` was added. The two test files lose one assertion each and gain a remark that says where the
survivor is recorded, so the next reader of a refusal test is not left wondering why its whitespace case looks
weaker than the null cases above it. The suite is still 1010 tests, green on both legs.


## The seventh record: the scan pass, and what the vector scan was worth

The 2026-11-06 performance pass changed how a content stream is scanned and how its glyphs become words.
Four scopes were read; a fifth is recorded as blocked rather than as passed.

| Reading | Scope | Tested mutants | Score | The survivors, read |
| --- | --- | --- | --- | --- |
| seventh-a | `**/SimdByteScan*.cs`, as first written — the single-byte kernel and the two set kernels | 195 | 46.24 % | 2791 mutants are compile errors — the intrinsics and their `Vector256` constants do not survive Stryker's edit — and 74 are `NoCoverage` in the AdvSimd kernels, which cannot run on this x64 machine. The survivors that are not either are dispatch and lane-count changes that only choose *which* path answers: every path returns the same answer, which is exactly what the property test over lengths 0–300 asserts. A mutation that makes the vector loop never run falls through to the scalar tail and agrees. When the per-token use was measured out, the two set kernels had no caller left and were removed; the file that ships is the single-byte `IndexOf` the inline-image search uses, and this reading describes the version that still had them |
| seventh-b | `**/PdfTextScanner.cs`, first reading | 340 | 51.34 % | the inline-image path and the literal names were uncovered: `SkipInlineImage` was never exercised by a text read, and `true`/`false`/`null` were skipped by a branch no test reached |
| seventh-c | `**/PdfTextScanner.cs`, after two tests | 343 | 59.12 % | the two tests added for that reading — a stream whose inline image contains a false `EI` and then the real one, and a stream that states the literal names before an operator — moved the score by 7.78 points and left the remaining survivors in error-tolerance branches (`index <= data.Length`, the delimiter switch) that a well-formed stream never takes |
| seventh-d | `**/WordExtractor.cs` | 119 | 79.34 % | 23 survivors: the two `ArgumentNullException.ThrowIfNull` guards (no test passes null), two capacity expressions (`end - start` mutated to `end + start`, which only sizes a list), the `SameLine` tolerance at its boundary (`<` for `<=`, `*` for `/`), and `Math.Max` for `Math.Min` of the two font sizes. The last three are real gaps in the fixtures — every glyph of the sample document is drawn at one size and on one baseline — and are recorded rather than papered over |
| seventh-e | `**/PdfGlyphEncodings.cs` | — | not read | blocked: a test server from the killed run above held `tests/SharpCorePDF.Tests/bin/Release` and the solution build could not copy into it. The full suite was run from a separate output path instead (2178 tests, green on both legs), and the file's behaviour is covered by the decoding tests |

### What the vector scan taught

The SIMD kernels were written in the shape this team uses elsewhere, and then measured on the work they
were meant to speed up. Applied to the whitespace skip and the keyword scan — the two calls that run before
every token — the extraction median went from 75.2 ms to 97.6 ms while allocations fell: the runs there are
one to three bytes, and 32 bytes of six to sixteen comparisons is more work than the three branches it
replaced. That use was reverted. The kernels remain in `PdfTextScanner.SkipInlineImage` and
`PdfContentScanner.TryFindEndOfInlineData`, where the run between `ID` and `EI` is hundreds of kilobytes.

The record is kept because the next person to reach for a vector in this scanner will otherwise make the
same measurement twice. A vector is for a run, not for a token.

## The eighth record: the allocation pass, and a struct conversion that was measured out

The allocation pass that followed the scan pass changed four production files. Each scope was read again
with `--configuration Debug`, because the IDE's test server held the Release output and the score does not
depend on the configuration.

| Reading | Scope | Tested mutants | Score | The survivors, read |
| --- | --- | --- | --- | --- |
| eighth-a | `**/WordExtractor.cs`, after the word text became one `string.Create` at its final length | 124 | 80.16 % | one point above the seventh reading. The fixture gap recorded there stands — every glyph of the sample is drawn at one size and on one baseline — and the string build added no survivor: a mutation that corrupts the length or the copy is killed by the word-equality assertions |
| eighth-b | `**/PdfObjectParser.Streams.cs` and `**/PdfFilters.Predictors.cs` | 302 | 80.58 % | the new `endstream` search and the vector `Up` row are covered by `Reads_a_stream_whose_length_is_wrong` and `Undoes_an_up_row_wider_than_a_vector`; the survivors are the error-tolerance branches of the stream scan (`index + 9 > data.Length`, the whitespace tests on the byte before and after the keyword), which a well-formed document never reaches |
| eighth-c | `**/PdfPageContentReader.Glyphs.cs` and `**/DerEncoding.cs`, as first read | 87 | 41.41 % | 23.81 % and 46.15 %. The glyph file's capacity heuristic changes only how often a list grows, so its mutants answer the same bytes and no assertion can see them — unobservable by design rather than a missing test. The DER encoder's 30 survivors were tag and length paths no signature test walked, which was a gap and was closed rather than accepted |
| eighth-d | `**/DerEncoding.cs`, after `DerEncodingTests` was added | 98 | 70.51 % | 18 survivors and 5 `NoCoverage` remain in the base-128 arc encoding and the error messages; the length forms at every boundary (0x7F/0x80, 0xFF/0x100, 0xFFFF/0x10000), the set ordering, the integer padding, the three algorithm shapes and the UTCTime/GeneralizedTime year boundary are now pinned byte for byte. The glyph file is unchanged at 23.81 %: its survivors are arithmetic no output can observe, and they are recorded as such rather than papered over with a test that asserts the list's capacity |

### What the pass measured out

The recommendation that followed the scan pass was to turn `PdfGlyph`, `PdfLetter` and `PdfRectangle` into
structs. It was implemented, built and measured on the same harness: allocations rose from 33 183 KiB to
44 852 KiB (34 985 KiB once the capacity estimate carried slack) and warm extraction moved between 38.6
and 52.9 ms against 58.8 ms before — inside the run-to-run noise, not a win.

The reason is structural rather than a detail of the conversion. `PdfWord` stores its own glyph and letter
arrays, so a struct glyph is copied into two places where a class instance is referenced from both; the
copy is the allocation the struct was meant to remove. It is also a major-version surface change that
removes shipped members. The conversion was reverted, and the measurement is recorded in
`docs/competitive-scoreboard.md` so the next proposal starts from it.

What the pass kept: a word's text built once at its final length, a glyph list sized from the first page
instead of doubling, the `endstream` search through the vector kernel, and a vector `Up` predictor. Those
are the changes behind warm extraction 58.8 → 38.3 ms and allocations 33 183 → 29 557 KiB.

## Seventh record — the font inspector, and what its survivors built (2026-11-06)

The increment that added `PdfPageCanvas.SetAlpha` and `IPdfFontInspector` was read with four scoped runs
over the files it touched (`--configuration Debug`, `--mutate` once per file), because the Release output
folder was held open by a stale test host for the whole session.

| File | First reading | Final reading | What moved |
| --- | --- | --- | --- |
| `Pdf/PdfFontDescriptorLookup.cs` | 42.55% (20/16) | **97.44%** (38/0) | a `/FontFile` and a `/FontFile3` font joined the fixture, an encoding dictionary that names a base encoding, a `CIDFontType0` descendant and a subset tag of exactly eight characters; eight `ThrowIfNull` guards were removed as unreachable |
| `Reading/FontAccumulator.cs` | 69.44% (25/5) | **94.44%** (34/1) | a Type 3 font that states no `/CharProcs`, and a nested form read at a limit that cuts between the levels |
| `Reading/PdfFontInspector.cs` | 46.67% (7/7) | **90.91%** (10/1) | an encrypted document the library wrote itself, read with and without its password; the redundant `?? page.Inherited…` fallback was removed once a survivor showed the page tree already merges a page's own attributes |
| `PdfPageCanvas.cs` | 40.13% (63/70) | 42.04% (66/67) | the zero and opaque ends of the alpha interval, the two guard messages, and the PDF/A pairing |

The canvas figure is a reading of the whole file, most of which this increment did not write: 24 mutants
have no coverage at all and 67 survived in drawing code that predates it. Inside `SetAlpha` and its
operation every mutant is killed except three block removals Stryker ignores and one it cannot compile.

Two survivors remain in the new code, and both are unobservable rather than untested:

- `PdfFontInspector` line 45, `ConfigureAwait(false)` mutated to `true`. The argument decides where a
  continuation runs, not what the read returns; a library cannot assert it without asserting the
  implementation of `Task`.
- `FontAccumulator` line 109, the string `$"descriptor:{key}"`. It is a key handed to `WarnOnce` so the
  same observation is reported once; any value that is unique per font behaves identically, and the mutant
  produces a value that is still unique per font.

The one survivor the first reading produced in `PdfPageCanvas`'s new code was an equality mutant on the
alpha guard: `alpha is < 0.0 or > 1.0` flipped at a boundary, which no test could see because no test
stated 0. `Accepts_a_zero_alpha` and `Accepts_an_opaque_selection_and_writes_no_state` were added for it,
and the second one pinned a behaviour worth stating on its own: an opaque, normal selection is the state a
page starts in, so it writes nothing.

## Eighth record — the second read, and the two thin services (2026-11-07)

ADR-004 was accepted and the merge and the edit stopped reading each source twice. The change is small and
sits in two orchestration files, so the run is read for what it says about them rather than for its total.

```powershell
dotnet stryker --config-file stryker-config.json `
  --project .\src\SharpCorePDF.Application\SharpCorePDF.Application.csproj `
  --mutate "**/Services/PdfMergerService.cs" --mutate "**/Services/PdfDocumentEditorService.cs" `
  --configuration Debug
```

| File | Score | Killed | Survived | No coverage | Compile errors | Mutants |
| --- | --- | --- | --- | --- | --- | --- |
| `Services/PdfMergerService.cs` | 39.13% | 9 | 14 | 0 | 4 | 34 |
| `Services/PdfDocumentEditorService.cs` | 32.26% | 20 | 33 | 0 | 6 | 81 |

What the new code owes, and paid: in `PdfMergerService` the branch itself (`bytesReader is not null`) is
**killed**, and so is adding the captured stream to the list that gets disposed — the two mutants that would
show a merge that reads twice or leaks the view it was handed. `SourceReadOnceTests` is what kills them.

What survived, read one by one:

- **The `ConfigureAwait(false)` arguments on the two new awaits** (mutated to `true`). The argument decides
  where a continuation runs, not what the merge returns; a library cannot assert it without asserting the
  implementation of `Task`. The same survivor appears in the font inspector's record and is accepted for the
  same reason.
- **The argument guards and the message strings** — `ArgumentNullException.ThrowIfNull(plan/destination)`,
  the `CanWrite` check, and the split plan's two message literals. No test in either file's suite asserts a
  guard's parameter name or a refusal text, so removing them changes nothing observable. That is a standing
  gap in these two files rather than a product defect, and it is recorded here as the next thing to close if
  their suite is ever extended.
- **The rewind in the fallback branch** (three mutants on one condition and one block removal). This one is
  worth the space it takes: it was verified by disabling the branch and running the whole suite — **all 1142
  tests stayed green**, because the engine rewinds the same stream itself in `ReadSourcesAsync`. The branch is
  therefore redundant with our engine and correct for a third-party one, since `ResolvedPdfSource` does not
  promise an engine that the stream is at its start. A comment beside the branch now says exactly that, so the
  survivor is explained in the code rather than only in this record.

## 1.7.0 — the diagnostics service (2026-11-14)

Scoped run over `Services/PdfDiagnoserService.cs` after the one-call report was added:

| File | Score | Killed | Survived | No coverage | Compile errors | Mutants |
| --- | --- | --- | --- | --- | --- | --- |
| `Services/PdfDiagnoserService.cs` | 42.86% | 6 | 8 | 0 | 10 | 24 |

The first run scored 21.43% and named two real gaps, both now closed: no test passed an undefined
`PdfAProfile`, and no test asserted a warning the font read makes but inspection does not
(`FontDescriptorMissing`). `Refuses_an_undefined_profile` and
`Reports_a_font_warning_the_inspection_did_not_make` close them, and `Reads_a_closed_document_once`
counts the source's opens so the early return for a document that stays closed is a behaviour rather
than an optimisation.

What survived, read one by one:

- **The four `ConfigureAwait(false)` arguments** (mutated to `true`): equivalent, for the same reason the
  merge and font records state.
- **The `ArgumentOutOfRangeException` message string**: no test asserts a refusal's wording, which is not
  a contract.
- **`ArgumentNullException.ThrowIfNull(source)`**: redundant with the guard in each of the four use cases
  the diagnoser calls; removing it changes which layer throws, not the exception the caller sees.
- **The two warning-merge statements** (`Add(document.Warnings)` and the archival block): the damaged
  fixture reports `CrossReferenceRebuilt` through the font read as well, and the authored archival page
  produces no warning of its own, so the current fixtures cannot tell the merge from the omission. A
  document with an inspection-only warning and an archival removal is the fixture that would close them,
  and it is the next thing to add if this service's suite is extended.



## 5.1.0 — the solution-context reading (2026-11-14)

`dotnet tool update dotnet-stryker --version 5.1.0` moves the harness to a version that runs in solution
context: it finds `SharpCorePDF.slnx`, discovers the test project itself, and refuses a `test-projects`
entry in `stryker-config.json`. The key is gone; the workflow and the commands above name the solution and
scope the layer with `--mutate`. The configuration is otherwise unchanged.

The scoped reading of `Services/PdfDiagnoserService.cs` with 5.1.0 is **38.46%** (5 killed, 8 survived,
11 compile errors, 13 mutants), against 42.86% on 5.0.0. The survivor set is the same one the 1.7.0 record
names — the redundant null guard, the exception message string, the four `ConfigureAwait` arguments and
the two warning-merge statements — and the single kill that moved is a mutant 5.1.0's Safe Mode rejects
at compile time rather than executes. No test changed, and no new survivor appeared.

## PdfPageCanvas — the drawing surface (2026-11-14)

The canvas carried the largest survivor set in the tree. The 1.6.0 increment measured it at **42.04%** and
left it there because that increment had not written the drawing code; this pass read the survivors and
closed them with tests that assert the operation the canvas records, not the content stream it becomes —
the same distinction the font record draws between a font's fields and its bytes.

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `PdfPageCanvas.cs` (1.6.0) | 42.04% | 66 | 67 | 24 | 201 |
| `PdfPageCanvas.cs` (this pass) | **85.99%** | 135 | 13 | 0 | 201 |

`PdfPageCanvasTests` adds thirty-three cases (the suite moves from 1196 to 1229). They divide into three
groups. **The guards** — every public method that takes a reference, and every one that takes a raw
coordinate or size — are called with the null, NaN, zero and negative a caller can actually supply, so a
removed `ThrowIfNull`/`ValidatePosition`/`ValidateSize` is a test that fails. **The geometry** — the ellipse
test rebuilds the four cubic curves from the same bounds with the same `0.5522847498307936` constant and
compares the segments point by point, so a sign flip or a doubled radius fails even though the rendered page
would still look round. **The state counter** — one `SaveState` allows one `RestoreState`, and the second
restore throws, which is what makes `stateDepth` a contract rather than a pair of tokens.

The thirteen that remain, read one by one:

- **The eight exception-message strings** (`L41`, `L84`, `L285`, `L540`, `L552`, `L557`, `L584`, `L589`):
  no test asserts a refusal's wording, which is not a contract — the reason the merge, font and diagnoser
  records already state.
- **The three constructor guards** (`L36`): `PdfPageSize` refuses a non-positive dimension in its own
  constructor, so the only invalid value a caller can still pass is `default(PdfPageSize)`, which is
  `0 x 0`; at `0 x 0` the `||`, `&&`, `<=` and `<` variants all throw the same way, so no reachable input
  distinguishes them. The guard stays for that `default` case.
- **`ValidatePosition` in `DrawTextLayout`** (`L124`): a `PdfPoint` refuses a non-finite coordinate in its
  constructor, so this call can never throw. It is the one guard this file keeps although no input reaches
  it, because the alternative is a documented exception that cannot occur; the existing test in
  `PdfDocumentBuilderTests.Drawing` passes `new PdfPoint(double.NaN, 0)`, which throws in `PdfPoint` before
  `DrawTextLayout` is entered.
- **`origin.X + run.Start.X`** (`L139`): the first run of a left-aligned line starts at x = 0, and the
  layout fixtures in the suite are left-aligned, so `+` and `-` record the same operation. A centred or
  indented layout is the fixture that would close it.

## RunLengthDecode — the first image codec (2026-11-14)

`RunLengthDecode` joined the decoded filters, and its decoder is a new file, so it gets its own reading:

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/PdfFilters.RunLength.cs` | **96.00%** | 22 | 1 | 2 | 31 |

The one survivor is `control < RunLengthEndOfData` mutated to `<=`: the `control == RunLengthEndOfData`
check above the branch already breaks on the end-of-data byte, so no input distinguishes the two
comparisons. Two earlier survivors were statements rather than missing tests — a `Math.Max` capacity hint
and a `count <= 0` guard whose empty write and zero step are the same behaviour — and both were **removed**
rather than pinned, which is what a survivor is for. `PdfImageFilters` gained the whitelist entry and the
dispatch case, and the RunLength tests exercise both through `Decode`.

## CCITTFaxDecode — the fax codecs (2026-11-15)

`CCITTFaxDecode` is the largest decoder in the tree: T.4's two run-length tables, the two-dimensional
modes, Group 3's end-of-line and tag bits, and the bitmap the samples become. Its reading:

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/PdfFilters.Ccitt.cs` | **78.80%** | 394 | 48 | 58 | 580 |

The survivors divide into three groups. **The parameter defaults** — `columns` and `rows` falling back
from the decode parameters to the image and then to 1728/0, `EncodedByteAlign`, `EndOfLine` — are guards
whose alternatives produce the same bitmap for the fixtures, which state the geometry and leave both flags
at their defaults. **The error branches** (`return false` for an out-of-range transition, a truncated run,
a mode that does not decode) are the no-coverage column: the fixtures are valid streams, and the malformed
stream test covers only the first of them. **The loop guard** (`++guard > columns * 2 + 64`) is never
reached by a valid stream, and its mutants are equivalent for data that terminates.

Two of the survivors are a **missing fixture** rather than an equivalent: a run longer than 63 pixels (a
make-up code) and a Huffman code thirteen bits wide. The Pillow fixture is 16 x 16, so every run and code
is short; a wide fixture is the test that would close them.

Three tests were added after the run — a stream without a row count, a bitmap above the budget, and a
stream that stops mid-line — and their effect is not measured here.

## DCTDecode — the baseline JPEG decoder (2026-11-15)

The baseline decoder is a marker parser, a canonical Huffman decoder, an 8 x 8 inverse DCT and the colour
paths. Its reading:

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/JpegDecoder.cs` | **61.65%** | 351 | 114 | 105 | 671 |

The survivors are the **variants the two fixtures do not carry**, not statements to remove:

- **Marker and segment edge cases** (`L75`–`L121`): the fixtures have one valid layout, so a wrong length,
  a standalone marker, or a segment that runs past the buffer is not reached.
- **The parsers' alternate shapes** (`L207`–`L379`): a 16-bit quantisation table, a second Huffman table, a
  frame with another component count, an Adobe APP14 segment, and a scan that names a table the frame does
  not.
- **The plane arithmetic and upsampling** (`L418`–`L452`, `L615`–`L616`): the 16 x 16 fixture is one MCU
  with H = V = 1, so `x * H / maxH` is `x` and several offsets are zero; a 4:2:0 fixture is the test that
  distinguishes them.
- **Restart markers** (`L466`): the fixtures carry none.
- **The colour paths for four components** (`L644`–`L659`): a CMYK/YCCK fixture is missing.
- **The error branches** (`return false`): the no-coverage column, which a malformed-stream test covers only
  in part.

Those tests are now in — `jpeg-420.jpg`, `jpeg-cmyk.jpg`, `jpeg-restart.jpg` and a truncated stream — and
the score above predates them. The fancy upsampling that matches Pillow at every edge followed, and the
progressive variant's reading is below.

## DCTDecode — progressive (SOF2) (2026-11-15)

Scoped run over `Pdf/JpegDecoder.cs` after the progressive scans landed. The command is the 5.0.0
project-mode form with a copy of `stryker-config.json` that restores the `test-projects` entry, because
5.1.0 in this environment ignores the scope (the note at the end of this section has the evidence):

```powershell
"%TEMP%\stryker-tools\dotnet-stryker.exe" --config-file stryker-jpeg-config.json `
  --project src\SharpCorePDF.Infrastructure\SharpCorePDF.Infrastructure.csproj `
  --mutate "**/JpegDecoder.cs" --output artifacts\mutation\jpeg-progressive
```

20,004 mutants are created for the solution and the filter leaves **839** for the file (710 killed, 127
survived, 2 timeouts). The report is per file, so the whole decoder is read, not only the new region:

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/JpegDecoder.cs` (baseline, 2026-11-15) | 61.65% | 351 | 114 | 105 | 671 |
| `Pdf/JpegDecoder.cs` (progressive, before the coverage fixtures) | 70.23% | 650 (+1 timeout) | 146 | 130 | 1122 |
| `Pdf/JpegDecoder.cs` (progressive, after them) | **76.81%** | 710 (+2 timeouts) | 127 | 88 | 1122 |

The coverage fixtures the first reading asked for — the restart interval, the sparse image, the CMYK file
and the non-square grid — and the truncated-stream theory moved the new region (line 520 onwards) from
**72.0% to 82.5%**: 471 killed, 46 survived, 54 without coverage, 71 compile errors and 72 ignored. What
remains is the boundary and error end of the decoder rather than a scan that is not decoded:

- **The DC size and the end-of-band boundaries** (L689, L700, L953, L960, L975, L998): a valid stream
  whose DC difference needs eleven bits, or whose last coefficient sits exactly on `Se`, is the missing
  variant. The fixtures' DC differences are small and their bands end before the last coefficient.
- **The DC refinement at Al = 0** (L719): `|=` and `^=` agree while the bit is clear and `1 >> 0` is `1`,
  so the fixture cannot tell them apart. A stream that refines the DC at `Ah = 2, Al = 1` does.
- **The YCCK transform** (L1093–L1115): `jpeg-progressive-cmyk.jpg` is a plain CMYK file (Adobe transform
  0); the YCCK branch (transform 2) has no fixture. The baseline record's CMYK note has the same gap.
- **The upsampling boundaries** (L1145–L1180): the 4:2:0 fixtures take the H = V = 2 path, so a 4:2:2
  image or an odd width would exercise `horizontal == maxH`/`vertical == maxV` and the edge column. The
  `x / horizontal` arithmetic survives because the fixtures' chroma is a whole multiple of the luma.
- **The null-table and budget boundaries** (L946, L1055): a stream naming a table it never defined, and an
  image exactly at the byte budget.
- **The bit reader's marker branches** (L1264–L1327): the truncation theory reaches some of them; a
  stuffed `FF 00` or a marker inside entropy data reaches the rest. The `symbol >>> 4` and `>>> 8`
  mutations are equivalent — a symbol comes from a byte and is never negative.
- **The baseline marker and segment edge cases** (L82–L248) are unchanged from the baseline reading.

None of the survivors is a statement to remove: each is a variant or a boundary the fixtures do not state,
and they are recorded rather than papered over. The two conventions the progressive decoder had to get
right — the sign bit before the correction bits, and 1 meaning positive — are killed by the progressive
fixtures, which is why they are written down in ADR-005.

**Harness note (5.1.0).** On this workstation, `dotnet stryker` 5.1.0 in solution context mutates the whole
tree however the scope is stated: the `mutate` entry in `stryker-config.json`, `--mutate` and `--since:main`
all leave 23,042 mutants, and the documented 5.1.0 example (`--mutate "**/PdfDiagnoserService.cs"`, 13
mutants in the 5.1.0 record above) reads the whole tree here. Project mode is refused with "Test projects
cannot be specified when running Stryker in solution context". The reading above is therefore taken with a
local 5.0.0 — `dotnet tool install dotnet-stryker --version 5.0.0 --tool-path %TEMP%\stryker-tools` — run
from the repository root with `--project` and the command-line `--mutate`, which applies the filter (839 of
20,004). The pin, the config and the workflow are unchanged; the version is stated because 5.1.0 rejected
one mutant at compile time in the earlier comparison, so a 5.1.0 re-run may move a point either way.

## `ReadModels/PdfPageDetail.cs` (2026-12-10)

The package refresh touched exactly one line of production code — the trailing `// NOSONAR S2365` on
`Links` — so the file it sits in was read rather than assumed, with the manifest's own pin.

**Harness note (5.2.0).** The note above is unchanged in this version: solution context still ignores the
scope (`--solution SharpCorePDF.slnx --mutate "src/SharpCorePDF.Domain/ReadModels/PdfPageDetail.cs"` reports
all four `src` projects as "Found project … to mutate" and runs the 1,494-test suite once per project, so
that run was stopped), and project mode still refuses a `test-projects` entry while the solution sits beside
the project ("Test projects cannot be specified when running Stryker in solution context"). Holding
`SharpCorePDF.slnx` aside for the length of the run — renamed away and back, no content change — puts 5.2.0
in project mode: 2,542 mutants created for `SharpCorePDF.Domain`, and `--mutate "**/PdfPageDetail.cs"` leaves
**1**, which is the filter applying rather than the whole tree. The 5.0.0 tool path no longer installs here
(the extraction leaves four assemblies and no `Stryker.CLI.dll`), so the workaround above is 5.2.0's.

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `ReadModels/PdfPageDetail.cs` | **0.00%** | 0 | 0 | 1 | 1 |

A single mutant is not the file being thin: at `Standard` level the record's `required` properties, the
`Links` filter and `DisplaySize` produce none, so the whole reading is the line below. The run took 1 minute
16 seconds.

- **L54, the `ToString()` interpolation — no coverage.** No test calls `PdfPageDetail.ToString()`, so nothing
  pins the diagnostic text the type hands to a log or a console (`page 1: 0 image(s), 0 annotation(s), 0 form
  field(s)`). It is a missing test rather than a redundant statement: one assertion on that line kills the
  mutant, and it belongs in a test-only change rather than in a package refresh.

The survivor is recorded, not papered over. Nothing in this file's behaviour changed in this release.

## `Pdf/JpxCodestream.cs` (1.9.0, 2026-12-10)

The file the `JPXDecode` slice puts its behaviour in: the JP2 box walk and the codestream main header, which is
the part of the filter a caller can observe — a payload that identifies itself as JPEG 2000 and is broken
becomes damage instead of an unknown filter. Read with the pinned tool and the workaround above —
`SharpCorePDF.slnx` held aside, project mode, `--mutate "**/JpxCodestream.cs"`:

| File | Score | Killed | Timeout | Compile errors | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- | --- |
| `Pdf/JpxCodestream.cs` | **100.00%** | 120 | 93 | 6 | 0 | 255 |

**No survivor, so there is nothing to explain.** The 93 timeouts are mutants whose covering test did not
finish inside the runner's window; Stryker counts a timeout as detected, and they are stated here rather than
folded into the kill count, so the number is not read as 213 kills out of 120. The 6 compile errors are
mutants a `switch` arm cannot be built from, and the 36 ignored ones sit outside what `Standard` level
mutates.

The three other files the slice adds — `JpxMqDecoder.cs`, `JpxMqTables.cs` and `JpxContextLabels.cs` — are the
tier-1 machinery named for `specs/006-jpx-decode/tasks.md` T011/T011b, and their definitive reading belongs
with the passes that consume them (T012 onward). `JpxTier1.cs` and the two files beside it are read in the
section below.

## `JPXDecode`'s entropy layers (2026-12-11)

The slice adds `Pdf/JpxTier1.cs`, `Pdf/JpxSamples.cs`, `Pdf/JpxBitReader.cs` and `Pdf/JpxTagTree.cs`, and extends
`Pdf/JpxMqDecoder.cs` and `Pdf/JpxCodestream.cs`. Three of the four new files are read here; the fourth and the
two edited ones are named below with the reason.

**Two operational facts, because neither is free to rediscover.** A run in solution context captured per-test
coverage and then made no progress on any mutant: every test host it starts hangs at exit until Stryker's
sixty-second window closes, which the log states once per run (`Test run timed out while capturing per-test
coverage … marking as Dubious`). The same pattern stopped the `1.9.0` record's attempt at this machinery. What
does finish is `--coverage-analysis off`, passed through a temporary copy of the configuration with that one key
changed, in project mode — and project mode refuses `--test-project` while `SharpCorePDF.slnx` is visible, so the
solution file has to be held aside for the run and put back after it. With that setting every mutant runs the
whole suite instead of its covering tests, about six seconds each, and *which* mutants survive is unchanged.

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/JpxTagTree.cs` | **100.00%** | 69 | 0 | 0 | 81 |
| `Pdf/JpxTier1.cs` | **100.00%** | 267 | 0 | 0 | 314 |
| `Pdf/JpxBitReader.cs` | **100.00%** | 34 | 0 | 0 | 42 |

**No survivor in any of the three, so there is nothing to explain.** The 11, 39 and 8 mutants that took part in
neither half are `Ignored` (outside what `Standard` mutates) or `CompileError` (a mutant a loop header or an
`init` cannot be built from); they measure the filter and the compiler, not the suite.

That a decoder reaches 100% is the fixture comparison's doing rather than a surprise: `JpxSamplesTests` holds the
four reversible OpenJPEG fixtures against Pillow's committed pixels byte for byte, so a mutation anywhere in the
bit-plane passes, the tag tree or the bit reader changes a decoded sample. A pass order, a context label or a
`0xFF` rule that were *nearly* right would not survive that test, which is the property the slice was built for.

`Pdf/JpxSamples.cs` holds 421 testable mutants and is **not** read here: at the rate this workstation manages it
is a forty-five-minute run of its own, and the packet walk is pinned by the same fixture comparison.
`Pdf/JpxMqDecoder.cs` is the same story in miniature — two entry points and three statements — and
`Pdf/JpxCodestream.cs` already carries a 100.00% reading from 2026-12-10 above.

## The JPEG 2000 route through the read model (1.10.0, 2026-12-11)

The slice adds one enum member and changes three files under `src/`: `Pdf/JpxSamples.cs` (the outcome, the sample
budget, the subset check and the interleaving), `Pdf/PdfImageFilters.cs` (the branch that reports what became of a
payload) and `PdfPageContentReader.Images.cs` (the read model that carries the samples). `JpxSamples.cs` was the
gap this record named one line above, and it is closed here.

Same method as the record above — project mode, the solution file held aside, `--coverage-analysis off` through a
temporary copy of the configuration:

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/JpxSamples.cs` | **100.00%** | 403 | 0 | 0 | 472 |

**No survivor, so there is nothing to explain.** The 56 ignored mutants sit outside what `Standard` mutates and the
13 compile errors are mutants an array initialiser or a `stackalloc` cannot be built from; neither takes part in
either half of the score. The run took 38 minutes for those 403 mutants, about 5.8 seconds each — the figure the
paragraph after next leans on.

That the file scores 100% is the fixture comparison's doing again: `JpxSamplesTests` holds the four reversible
fixtures against the pixels committed beside them, and `PdfContentReaderTests` (the `Jpx` partial) asserts the same
samples through `PdfImageInfo`, so a mutation in the budget check, the subset check, the interleave or the variant
classification changes an answer a test states rather than a line that merely runs.

`Pdf/PdfImageFilters.cs` and `PdfPageContentReader.Images.cs` are **not** read here. At the rate measured above a
reading of both is a multi-hour run; their new branches — the four outcomes, the interleave fallback and the variant
warning — are covered by the seven tests in `PdfContentReaderTests.Jpx`, and `mutation.yml` reads the layer on its
weekly run. The gap is named rather than hidden.

## The JBIG2 generic region (2026-12-13)

The scoped run over the slice ADR-005 schedules after JPEG 2000, covering both the segment walk and the arithmetic
decoder the second pass added:

```powershell
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx `
  --mutate "**/Jbig2Segments.cs" --mutate "**/Jbig2ArithDecoder.cs" --output artifacts/mutation/jbig2-arith
```

| File | Score | Killed | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- |
| `Pdf/Jbig2Segments.cs` | **100.00%** | 554 | 0 | 0 | 621 |
| `Pdf/Jbig2ArithDecoder.cs` | **100.00%** | 123 | 0 | 0 | 148 |

**No survivor, so there is nothing to explain.** The 92 excluded mutants are the ones the compiler cannot build
from — the `using` directives, a `switch`/`case` whose body a removal empties, and the shifts in the test helper's
`BigEndian` — and they take part in neither half of the score. The run took thirty-nine minutes for 677 mutants, the
same order of magnitude the JPX slice's 5.8 seconds apiece recorded above.

The score is the fixture comparison's doing for the third time: `PdfJbig2FilterTests` holds the six committed page
streams — MMR, arithmetic for template 0 with and without typical prediction, and templates 1, 2 and 3 — against the
bitmaps `jbig2dec` decodes beside them, and states the variant (typical prediction for templates 1–3, a symbol
dictionary) and damage (a truncated stream, an empty payload, a geometry disagreement) cases, so a mutation in the
segment walk, the region gate, the MQ driver, the template loops, the TPGD line loop, the budget or the outcome
classification changes an answer a test asserts rather than a line that merely runs.
`PdfImageFilters.DecodeJbig2`'s branch and the variant message in `PdfPageContentReader.Images.cs` are not read
here — the tests that drive them through `PdfImageFilters` pin them, and `mutation.yml` reads the layer on its
weekly run, the same gap named for the JPX slice above.

## The inverse 5/3 wavelet (2026-12-14)

The slice adds `Pdf/JpxWavelet.cs` and changes `Pdf/JpxSamples.cs` (per-resolution bands, the LRCP walk across
resolutions and components, per-band bit-planes and orientation), `Pdf/JpxCodestream.cs` (every `QCD` sub-band
exponent, the `COC`/`QCC`/`RGN`/`POC` override flag) and `Pdf/ImagePixels.cs` (the `JPXDecode` exclusion). Read
in solution context with the pinned tool:

```powershell
dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx `
  --mutate "**/JpxWavelet.cs" --mutate "**/JpxSamples.cs" --mutate "**/JpxCodestream.cs" --mutate "**/ImagePixels.cs" `
  --output artifacts/mutation/jpx-wavelet
```

| File | Score | Killed | Timeout | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- | ---: |
| `Pdf/JpxWavelet.cs` | **100.00%** | 138 | 38 | 0 | 0 | 198 |
| `Pdf/JpxSamples.cs` | **100.00%** | 405 | 165 | 0 | 0 | 662 |
| `Pdf/JpxCodestream.cs` | **100.00%** | 185 | 80 | 0 | 0 | 318 |
| `Pdf/ImagePixels.cs` | **100.00%** | 75 | 5 | 0 | 0 | 100 |

**No survivor and no uncovered mutant, so there is nothing to explain.** The 152 ignored mutants (22, 77, 46 and
7 per file in table order) sit outside what `Standard` mutates and the 35 compile errors (0, 15, 7 and 13) are
mutants a loop header, initialiser or `switch` arm cannot be built from; neither takes part in the score. The run
took **1 hour 5 minutes 40 seconds** for the 1.091 detected mutants. The per-test coverage capture reported a
`MtpRunner` timeout per project as Dubious, yet completed and the run finished; the warning is stated here so a
later reader does not mistake it for a killed run.

That the score is 100% is the fixture comparison's doing for the fourth time. `JpxSamplesTests` holds the seven
reversible fixtures — the four original ones and the three wavelet decompositions, one of them 19 × 13 so the
lifting sees odd and even line lengths — against the pixels Pillow/OpenJPEG decodes from them byte for byte, and
`PdfContentReaderTests` (the `Jpx` partial) takes the grayscale and tiled wavelet fixtures through
`PdfImageInfo`. `JpxWaveletTests` pins the even-origin, odd-origin and single-sample lines. The `ImagePixels` line
is pinned by the gray wavelet fixture itself: its stored codestream is 247 bytes and the image is 19 × 13 = 247
samples, so treating the compressed bytes as raw samples fails the integration test exactly when the exclusion is
removed. A change to a lifting coefficient, the parity, the band offset, an exponent index, the orientation or the
packet order therefore changes a decoded sample a test asserts rather than a line that merely runs.

## The reversible colour transform and the orientation fix (2026-12-14)

The slice adds `Pdf/JpxColourTransform.cs` and changes `Pdf/JpxSamples.cs` (the component-transform gate and the
inverse RCT before the level shift) and `Pdf/JpxContextLabels.cs` (the HL/LH zero-coding orientation mapping the
new `mct=1` fixture exposed). Read in solution context with the pinned 5.2.0 tool and a temporary copy of the
configuration naming those three files as `mutate`:

```powershell
dotnet stryker --config-file stryker-config.jpx-rct.json --solution SharpCorePDF.slnx `
  --output artifacts/mutation/jpx-rct
```

| File | Score | Killed | Timeout | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- | ---: |
| `Pdf/JpxColourTransform.cs` | **100.00%** | 18 | 0 | 0 | 0 | 22 |
| `Pdf/JpxContextLabels.cs` | **100.00%** | 67 | 3 | 0 | 0 | 87 |
| `Pdf/JpxSamples.cs` | **100.00%** | 413 | 165 | 0 | 0 | 670 |

**No survivor and no uncovered mutant, so there is nothing to explain.** The 98 ignored mutants (4, 17 and 77 in
table order) sit outside what `Standard` mutates or remove a block already covered, and the 15 compile errors
(0, 0 and 15) are a loop header or initialiser the compiler cannot build from; neither takes part in the score.
The run took **40 minutes 5 seconds** for the 666 detected mutants. As in the wavelet record above, the per-test
coverage capture reported an `MtpRunner` timeout per project as Dubious and still completed; the warning is
stated so a later reader does not mistake it for a killed run.

That the score is 100% is the fixture comparison's doing for the fifth time. `JpxSamplesTests` now holds eight
reversible fixtures — the seven above plus `jpx-rgb-wavelet-rct.jp2`, 16 × 16 RGB at two levels with `mct=1` —
against the pixels Pillow/OpenJPEG decodes from them byte for byte, and `PdfContentReaderTests` takes the new
fixture through `PdfImageInfo` as well. The new fixture is what proves the reversed orientation mapping in
`JpxContextLabels` and the inverse RCT in `JpxSamples`/`JpxColourTransform`: a swap back, a different shift or a
different plane order changes a decoded sample. `JpxColourTransformTests` pins the arithmetic, its negative-sum
floor, the multi-sample pass, the null check and the plane-set refusals; `JpxContextLabelsTests` now carries
asymmetric HL/LH neighbour counts for both orientations. A change to a context label, a branch condition, the
colour-transform equation or the plane guard therefore changes a sample or an exception a test asserts rather
than a line that merely runs.

## The lossy path and the irreversible colour transform (2026-12-14)

The slice changes `Pdf/JpxCodestream.cs` (scalar-derived and scalar-expounded `QCD` reading with mantissas),
`Pdf/JpxWavelet.cs` (the inverse 9/7 lifting), `Pdf/JpxSamples.cs` (floating-point tile buffers, band steps and
the ICT call) and `Pdf/JpxColourTransform.cs` (the inverse ICT). Read in solution context with the pinned 5.2.0
tool and a temporary copy of the configuration naming those four files as `mutate`:

```powershell
dotnet stryker --config-file stryker-config.jpx-lossy.json --solution SharpCorePDF.slnx `
  --output artifacts/mutation/jpx-lossy
```

| File | Score | Killed | Timeout | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- | ---: |
| `Pdf/JpxCodestream.cs` | **100.00%** | 226 | 85 | 0 | 0 | 373 |
| `Pdf/JpxColourTransform.cs` | **100.00%** | 38 | 0 | 0 | 0 | 45 |
| `Pdf/JpxSamples.cs` | **100.00%** | 457 | 171 | 0 | 0 | 733 |
| `Pdf/JpxWavelet.cs` | **100.00%** | 271 | 56 | 0 | 0 | 368 |

**No survivor and no uncovered mutant, so there is nothing to explain.** The 186 ignored mutants (54, 7, 84 and
41 in table order) sit outside what `Standard` mutates or remove a block already covered, and the 29 compile
errors (8, 0, 21 and 0) are a loop header, initialiser or pattern the compiler cannot build from; neither takes
part in the score. The run took **1 hour 12 minutes 21 seconds** for the 1,304 detected mutants. As in the two
records above, the per-test coverage capture reported an `MtpRunner` timeout per project as Dubious and still
completed; the warning is stated so a later reader does not mistake it for a killed run.

That the score is 100% is the fixture comparison's doing for the sixth time. `JpxSamplesTests` now holds ten
fixtures: eight reversible ones checked byte for byte and two lossy ones (`mct=0` and `mct=1`) checked within the
two levels ADR-005 allows, and `PdfContentReaderTests` takes both lossy fixtures through `PdfImageInfo`.
`JpxWaveletTests` pins the 9/7 even- and odd-origin lines, a single sample, zero levels and refused arguments;
`JpxColourTransformTests` pins the ICT matrix, null guards and length refusals; `PdfJpxFilterTests` pins the
scalar-derived expansion (including its floor at zero) and malformed scalar `QCD` payloads. A change to the
quantization step, a lifting coefficient or edge rule, the ICT matrix, the wavelet/quantization gate, a float
rounding rule or the ICT call therefore changes a decoded sample or a refusal a test asserts rather than a line
that merely runs.

## JPEG 2000 variants, JBIG2 Phase B and PDF/A preflight (2026-12-14)

Three scoped runs cover the category-1 extensions. The JPX variant fixtures are pinned by `JpxSamplesTests`
(origin, tile-part count and the ten variant fixtures); the two new conditions in `JpxSamples` are asserted
directly, while the full-suite `JpxSamples` record above remains the 100% baseline. `PdfJbig2FilterTests` and
`PdfContentReaderTests` own the JBIG2 and globals tests, and `PdfAArchivalChecksTests`/`PdfATests` own the
preflight rules, so those classes filtered the two new runs (a filtered run is not comparable to the full-suite
record when other test classes pin older branches):

```powershell
dotnet stryker --config-file stryker-config.category1.json --solution SharpCorePDF.slnx `
  --output artifacts/mutation/pdfa-rules `
  --test-case-filter "FullyQualifiedName~PdfAArchivalChecksTests|FullyQualifiedName~PdfATests"
dotnet stryker --config-file stryker-config.category1.json --solution SharpCorePDF.slnx `
  --output artifacts/mutation/jbig2-codecs `
  --test-case-filter "FullyQualifiedName~PdfJbig2FilterTests|FullyQualifiedName~PdfContentReaderTests"
dotnet stryker --config-file stryker-config.category1.json --solution SharpCorePDF.slnx `
  --output artifacts/mutation/jbig2-core `
  --test-case-filter "FullyQualifiedName~PdfJbig2FilterTests|FullyQualifiedName~PdfContentReaderTests"
```

| Run | File | Score | Killed | Timeout | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- | --- | ---: |
| PDF/A | `Authoring/PdfAContentChecks.cs` | **100.00%** | 217 | 20 | 0 | 0 | 297 |
| PDF/A | `Authoring/PdfARequirements.Fonts.cs` | **100.00%** | 8 | 0 | 0 | 0 | 96 |
| PDF/A | `Authoring/PdfARequirements.Graphics.cs` | **100.00%** | 43 | 5 | 0 | 0 | 68 |
| JBIG2 codecs | `Pdf/Jbig2SymbolCodec.cs` | 51.59% | 81 | 0 | 43 | 33 | 175 |
| JBIG2 codecs | `Pdf/Jbig2TextCodec.cs` | 45.62% | 96 | 3 | 47 | 71 | 235 |
| JBIG2 codecs | `Pdf/Jbig2Refinement.cs` | 58.11% | 84 | 2 | 43 | 19 | 160 |
| JBIG2 core | `Pdf/Jbig2ArithDecoder.cs` | 62.60% | 75 | 2 | 29 | 17 | 148 |
| JBIG2 core | `Pdf/Jbig2GenericArith.cs` | 69.68% | 262 | 0 | 63 | 51 | 419 |
| JBIG2 core | `Pdf/Jbig2PageDecoder.cs` | 65.77% | 221 | 0 | 86 | 29 | 384 |
| JBIG2 core | `Pdf/Jbig2Symbols.cs` | 82.35% | 97 | 1 | 19 | 2 | 144 |

The PDF/A run is **100% over the three files — no survivor and no uncovered mutant**. Its 20/5 timeout mutants
are counted as detected (the suite hung on a mutated loop) and the compile-error/ignored columns (280/28 across
the three files) sit outside the score. The 293 active mutants took 9 minutes 5 seconds.

**The JBIG2 survivors were read and are findings, not a number to raise.** They cluster in paths the committed
fixtures do not exercise: `TPGRON` refinement typical prediction (the template 0/1 fixtures enable ordinary
prediction only), malformed symbol-dictionary flags and export-run guards, malformed text-region strip/instance
counters, alternate reference-corner/transposed placement branches, the arithmetic decoder's exhausted-stream
byte-in branches, and the generic template loops' out-of-bounds cases. The two codec runs scored 50.96% (266
detected, 256 undetected) and 68.97% (658 detected, 296 undetected); the uncovered mutants are the same untested
boundary branches, while the fixture comparisons kill the normal decode path. The guards added to the symbol and
text loops bound malformed streams to `Failed` instead of spinning; closing the remaining gap needs fixtures for
the malformed/variant branches and a `TPGRON` refinement fixture, recorded here rather than hidden by a lower
mutation level.


## The rest of the PDF/A preflight limits (2026-12-15)

The next preflight slice adds two check classes and extends five files: `Authoring/PdfAColorSpaceChecks.cs`
(`Separation`/`DeviceN` colorant consistency, the `Colorants` dictionary and the 32-colorant limit of 6.2.4.4
and 6.1.13-9), `Authoring/PdfASyntaxChecks.cs` (the syntax bounds of 6.1.6 and 6.1.13 and the page boundaries),
`Authoring/PdfAContentChecks.cs` (image and form dictionary entries, halftone transfer functions and Type 3
glyph procedures), `Authoring/PdfARequirements.Fonts.cs` (the font dictionary, simple-font widths, `FontFile3`
subtype, TrueType symbolic/non-symbolic encodings and cmap table presence, predefined and embedded CMaps,
`UseCMap`/`WMode` and `/CIDSystemInfo` agreement), `Authoring/PdfARequirements.Graphics.cs` (halftone transfer
functions), `Authoring/PdfARequirements.Streams.cs` (image, form, reference and PostScript XObject entries) and
`Authoring/PdfARequirements.cs` (the call to the syntax check). Read in solution context with the pinned 5.2.0
tool, the temporary configuration naming those seven files as `mutate`, and the two test classes the 2026-12-14
record used:

```powershell
$sdk = (& dotnet --version).Trim()
$env:MSBUILD_EXE_PATH = "$env:ProgramFiles\dotnet\sdk\$sdk\MSBuild.dll"

dotnet stryker --config-file stryker-config.category1.json --solution SharpCorePDF.slnx `
  --output artifacts/mutation/pdfa-rules3 `
  --test-case-filter "FullyQualifiedName~PdfAArchivalChecksTests|FullyQualifiedName~PdfATests"
```

| File | Score | Killed | Timeout | Survived | No coverage | Mutants |
| --- | --- | --- | --- | --- | --- | ---: |
| `Authoring/PdfAColorSpaceChecks.cs` | **100.00%** | 12 | 62 | 0 | 0 | 146 |
| `Authoring/PdfAContentChecks.cs` | **100.00%** | 248 | 39 | 0 | 0 | 400 |
| `Authoring/PdfARequirements.cs` | **100.00%** | 104 | 40 | 0 | 0 | 276 |
| `Authoring/PdfARequirements.Fonts.cs` | **100.00%** | 173 | 88 | 0 | 0 | 497 |
| `Authoring/PdfARequirements.Graphics.cs` | **100.00%** | 60 | 23 | 0 | 0 | 113 |
| `Authoring/PdfARequirements.Streams.cs` | **100.00%** | 62 | 19 | 0 | 0 | 120 |
| `Authoring/PdfASyntaxChecks.cs` | **100.00%** | 100 | 232 | 0 | 0 | 434 |

**No survivor and no uncovered mutant, so there is nothing to explain.** The 1,262 detected mutants are 759
killed and 503 timeouts; the suite hung on a mutated loop in the timeout cases, which Stryker counts as
detected, and they are stated here rather than folded into the kill count. The 543 compile errors and 181
ignored mutants take part in neither half of the score: they measure the compiler and the filter, not the
suite. The run took **48 minutes 25 seconds** for the 1,262 active mutants — the seven files carry 1,986
mutants where the earlier three carried 461, and the filter selects 97 tests.

That the score is 100% is the refusal tests' doing. `PdfAArchivalChecksTests` grew twelve methods — three
theories and nine facts, twenty cases — over the image, form and halftone entries, the `DeviceN` and
`Separation` arrays, the simple-font widths, the composite font and CMap rules, the Type 3 glyph procedure and
the syntax bounds, and each asserts the requirement text by the name of the condition it refuses (the
colorant, the CMap, the `BitsPerComponent` value, the operator), so a mutation in a set membership, a
comparison, a bound or a message changes an answer a test states rather than a line that merely runs.
`PdfATests` is needed for the rest: the profile gates the checks hang off are reached through the conversion
paths it drives, which is what the two classes are named together for.

**The filter is not optional, and one run proved it.** A first reading scoped to `PdfAArchivalChecksTests`
alone — 60 tests — left 318 mutants uncovered and read **29.95%** over the same files, because the branches
`PdfATests` reaches never ran. A filtered run is a reading of the filter as much as of the suite, which is the
same lesson the 2026-12-14 section states for its own three files.

The corpus reading in `docs/validation.md` is the other half of the evidence: the same slice brought the
veraPDF false-success count from 229 to 148, and `robustness.yml`'s ratchet was lowered to match. No public
member is added.


## The text line order fix (2026-12-15)

The manual builder failed its own check on the new `` `JBIG2Decode` `` heading. The heading is an `h3` whose code
span is set in a smaller face, so its words arrive as two lines that start on one baseline; `BuildLines` ordered
the lines of a page with `List.Sort` compared by the first word's baseline, and `List.Sort` is not stable. On
that page the tie put "answers today" ahead of "What JBIG2Decode". `PdfPageContentReader.ReadingOrder` now
breaks the tie by the left edge — the rule the words of a line already follow — and the manual's check passes
again. The run is scoped to the file the fix touches, with `PdfContentReaderTests` as its filter (138 tests,
`net11.0`, `Release`, `Standard`):

```powershell
$sdk = (& dotnet --version).Trim()
$env:MSBUILD_EXE_PATH = "$env:ProgramFiles\dotnet\sdk\$sdk\MSBuild.dll"

dotnet stryker --config-file stryker-config.json --solution SharpCorePDF.slnx `
  --mutate "**/PdfPageContentReader.Text.cs" `
  --test-case-filter "FullyQualifiedName~PdfContentReaderTests" `
  --output artifacts/mutation/text-line-order-3
```

| Reading | Score | Killed | Survived | No coverage | Compile errors | Ignored | Mutants |
| --- | --- | --- | --- | --- | --- | --- | --- |
| the fix, before the tests it asked for | 63.74% | 58 | 32 | 1 | 3 | 24 | 118 |
| after the null-guard test | 65.93% | 60 | 30 | 1 | 3 | 24 | 118 |
| after the mixed-face test | 68.13% | 62 | 28 | 1 | 3 | 24 | 118 |

The comparator's own mutants are all killed: `Orders_lines_top_to_bottom_and_then_left_to_right` fails on two
of its five cases when the left tie-break is reverted (run, observed, restored). The first reading left 33
undetected mutants; two of them were the null guards in `ReadingOrder`, killed by
`Refuses_to_order_a_line_against_nothing`, and the third reading killed `BuildLines`'s in-line `line.Sort`
statement with `Reads_a_line_left_to_right_when_a_smaller_word_sits_lower` — a page whose right word sits at
12pt on baseline 700 and whose left word sits at 10pt half a point lower reads "left right", and reads "right
left" when the sort is removed (run, observed, restored) — and the `-gap` term of `Continues`. What is left is
28 survivors and one uncovered mutant, all in the word and paragraph rules this change does not touch.

### What survives in the file, and why it is not a test in this change

| Group | Mutants | Reading |
| --- | --- | --- |
| unobservable or equivalent | 3: `ConfigureAwait(false)` at 61, the `double.IsFinite(left)` arm of `Union` at 309, the whitespace flush at 134 | a continuation is not a byte a caller reads, and the test host installs no synchronization context; `Union` is only called with a non-empty sequence, so its empty-rectangle arm is unreachable; a space glyph's width breaks the word at the next gap check anyway, and only a zero-width separator between two touching glyphs could tell the flush apart — a shape no accepted document draws |
| plumbing without a test | 4: `NoteClosedEncryption` at 66, the cancellation check inside the page loop at 70, `sizelessJoinsAnyBaseline: false` at 204, the zero-size line of `ParagraphContinues` at 274 (`NoCoverage`) | no text-read test reads an encrypted document's text for its warning, cancels between two pages (the tests cancel before the call, where `OpenAsync` throws), contains a zero-size word, or contains a zero-size line |
| the word and paragraph thresholds | 19: `Continues` (`Max`/`Min`, `<= 0`, `>`/`>=`, `gap <=`/`<`, its overlap bound) and `ParagraphContinues` (`Max`/`Min`, `Average`/`Min`, `<= 0`, the four comparisons of `drop`, the five of the start and right edge) | every one is an exact boundary or a mixed font size in a rule the suite exercises at ordinary positions only: no page sits on `size * WordGap`, `size * LineGap` or `size * IndentTolerance`, and no word or paragraph mixes sizes. A case per boundary would pin the constants of the rule rather than a documented promise; the contract stated for the reading is the block order, which the two new tests pin |
| the arrival order of the words | 3: the two `OrderBy` mutations at 203 and the `lines.Sort(ReadingOrder)` statement at 211 | the in-line `line.Sort` (now killed) and the line sort both normalise what the arrival order did, so sorting words bottom-up or right-to-left changes the work and not the blocks the suite reads; the line sort only matters for lines opened out of reading order, which takes two lines that overlap on the page — a shape no page in the suite has |

