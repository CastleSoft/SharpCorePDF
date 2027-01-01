# Workflows — what each one proves, and what a red run means

Nine workflows run in this repository. This is the one-page index; the long reasoning lives in each file's header
comment and in [`README.md`](../README.md#continuous-integration). Read a run by asking what it answers, not by
the colour of the badge.

| Workflow | When it runs | What it proves | A red run means |
| --- | --- | --- | --- |
| [`ci.yml`](../.github/workflows/ci.yml) | push to `main`, pull request, dispatch | The solution builds with **zero warnings** on both `net10.0` and `net11.0`, both test legs pass, coverage is measured, and the **SonarCloud quality gate** (which waits for its verdict) passes for this run's assemblies and coverage. | The build, a test leg, or the quality gate failed. This is the gate a change has to clear. |
| [`publish.yml`](../.github/workflows/publish.yml) | a `v*` tag, dispatch with `publish: true` | SonarCloud is green **for the exact tagged commit** (Automatic Analysis off, newest analysis of `main` is that commit, a `new_coverage` condition judged), the five packages pack, the package check passes, and the OIDC exchange to nuget.org succeeds. | The gate is not green for that commit, a package is malformed, or trusted publishing is not configured. Nothing should be published from a red run. |
| [`scheduled-release.yml`](../.github/workflows/scheduled-release.yml) | cron at 23:00 UTC on 2026-12-31, or dispatch | After Europe/Amsterdam is on or after 2027-01-01 00:00, merges the reviewed `Release 1.14.0` PR with `--match-head-commit`, waits for `ci.yml` and the SonarCloud gate on the merge commit, creates annotated tag `v1.14.0`, dispatches `publish.yml` with `publish: true`, and verifies all five `v3-flatcontainer` indexes list 1.14.0. It is a no-op when the release or package already exists. | The time guard is not open, the expected release PR is not the single open one, a check is red, or a published package does not appear. |
| [`codeql.yml`](../.github/workflows/codeql.yml) | push to `main`, pull request, Mondays, dispatch | A second, independent static-analysis engine finds no security defect in the C# that parses untrusted bytes. The pair with SonarCloud is deliberate — different query packs, different authors. | A CodeQL security query (or build) failed. Read the alert in the Security tab; fix rather than suppress. |
| [`validation.yml`](../.github/workflows/validation.yml) | push to `main`, pull request, dispatch | The independent readers agree: qpdf, the text extractors, the RC4/AES matrix, fontTools/OTS, PDFium vs MuPDF, pyHanko, the incremental-update invariants, `opj_decompress` and `jbig2dec` on the committed fixtures, and the hostile documents. See [`validation.md`](validation.md). | An independent implementation disagrees with this library. This is the strongest signal the repo has; treat it as a defect. |
| [`compliance.yml`](../.github/workflows/compliance.yml) | push to `main`, pull request, Mondays, dispatch | The archival documents the example writes really conform: veraPDF (pinned), PDFBox preflight and Ghostscript over them. Repeated weekly because a validator upgrade changes the answer without this library changing a byte. | A profile no longer conforms, or the pinned validator is missing below its required version. |
| [`robustness.yml`](../.github/workflows/robustness.yml) | Tuesdays, dispatch | libFuzzer over the parser and every decoder, the veraPDF and pdf.js corpora one process per file, and the PDF/A writer judged by veraPDF over the veraPDF corpus — no crash, hang or unbounded allocation on untrusted input. | A fuzz target found a crash/hang, or a corpus document was mishandled. Reproduce with `-- replay`. |
| [`mutation.yml`](../.github/workflows/mutation.yml) | Mondays, dispatch | Whether the suite would *notice* a line changing: Stryker mutates one thing at a time and reports killed / survived / not covered. `break-at` is 0, so it reports and does not gate. | Stryker could not finish (a sweep hit its time cap). A red run is **not** "the score dropped" — read the run summary and the artifact. |
| [`perf.yml`](../.github/workflows/perf.yml) | Mondays, dispatch | The merge budgets of [`measurements.md`](measurements.md) still hold: `tools/SharpCorePDF.Measure` takes the rows and `docs/tools/check-perf-budget.py` answers on the two restated gates (at most 1 ms per extra source, allocations at most 2.5x the input bytes on the large rows) and on the throughput budget. Its `streaming-memory-budgets` job runs `--memory-budgets --json` and `docs/tools/check-memory-budgets.py` enforces the epic #71 allocation/live ceilings, determinism, output-size and validation status for text, report, navigation, composition, visual-table, rich-flow and in-memory scenarios, uploading `perf-streaming-memory`. Its `large-file-budgets` job self-tests and runs the 100 MiB competitive `--large-files` row with SharpCorePDF and OpenNetPDF, then `docs/tools/check-large-file-budgets.py --require-size 100 --require-opennet` gates the lazy inspect/text allocations and uploads `perf-large-files`. | A merge gate of `check-perf-budget.py`, a memory gate of `check-memory-budgets.py` or a lazy large-file gate of `check-large-file-budgets.py` failed on that runner. Merge wall times are noisy; memory and allocation gates are allocation-first, so read the JSON row and validation detail before treating it as a regression; the conventions are recorded in `measurements.md` sections 2, 22 and 24. |

`scheduled-release.yml` is the 1.14.0 publication guard and ran for the 2027-01-01 release; ordinary
releases still use `publish.yml` on a `v*` tag. The README's workflow table and
[`release-checklist.md`](release-checklist.md) record the published result.

The veraPDF installation that `compliance.yml` and `robustness.yml` both need is one composite action,
[`.github/actions/install-verapdf/action.yml`](../.github/actions/install-verapdf/action.yml): the JDK, the
cached installer and the CLI launcher live there once, so the two workflows judge with the same validator and
a change to the unattended-install XML is one edit. The version stays in each workflow's `env`, because its
`validate-pdfa` invocation quotes it with `--require-version`. The two SDK bands every job installs are the
other shared action, [`.github/actions/dotnet-sdks/action.yml`](../.github/actions/dotnet-sdks/action.yml):
thirteen jobs carried the same six lines and the same `net10.0` app-host reason, and the pair is now one edit.
The external corpus checkout duplicated between the `corpora` and `preflight` jobs of `robustness.yml` is a
third, [`.github/actions/fetch-verapdf-corpus/action.yml`](../.github/actions/fetch-verapdf-corpus/action.yml):
the clone, the sparse paths (one per line, so a path with a space stays one path), the pinned commit and the
HEAD check live there once, and each job passes only its sparse set. `actions/checkout` itself is not wrapped:
a local composite action cannot run before the repository it lives in has been checked out, so each job keeps
its one `Check out` step, pinned to the same commit hash in every workflow, which Dependabot moves together.

## Running the same gates locally

`./build.ps1` runs the build and both test legs the way `ci.yml` does (and refuses a build with any warning),
so a local run and a workflow cannot drift. `./build.ps1 -Target Mutate -Scope '<glob>'` runs a changed-only
Stryker reading over the files you touched and prints the same summary `mutation.yml` writes. The SonarCloud and
CodeQL scans are CI-only: they need the tokens and the server, and a local skip proves nothing about them.
