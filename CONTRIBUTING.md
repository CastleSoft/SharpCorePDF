# Contributing

SharpCorePDF reads and writes every PDF byte itself: no PdfSharp, no iText, no native library underneath.
That is the whole point of it, and it is also the reason a change here is held to a different bar than a
change in a wrapper — a bug in this repository is a bug in the file a caller hands to someone else.

This file is the practical part: how to build it, what a pull request has to clear, and what happens after
it is merged. The [Code of Conduct](CODE_OF_CONDUCT.md) applies to every part of it. Vulnerabilities go
through [SECURITY.md](SECURITY.md), never through a public issue.

## Getting set up

Two SDKs, not one:

```powershell
dotnet --list-sdks        # needs an 11.0.x band and a 10.0.x band
```

CI installs `11.0.x` and `10.0.x` for a reason worth knowing before your first build fails: the test project
is an executable, and the .NET 11 SDK alone cannot produce the `net10.0` app host it needs (`MSB3030`).
`global.json` pins the test runner, not the SDK band.

Then the whole thing:

```powershell
dotnet build .\SharpCorePDF.slnx -c Release
dotnet test  .\SharpCorePDF.slnx                      # both legs: net10.0 and net11.0
dotnet run --project .\examples\SharpCorePDF.Examples -c Release
```

`dotnet test` against the test project directly needs the target framework named, because the project
multi-targets:

```powershell
dotnet test .\tests\SharpCorePDF.Tests\SharpCorePDF.Tests.csproj -p:TargetFramework=net11.0
dotnet test .\tests\SharpCorePDF.Tests\SharpCorePDF.Tests.csproj -p:TargetFramework=net10.0 -r win-x64
```

The `-r` is not decoration: the RID-less `net10.0` leg of some SDK builds skips the app host. On a
non-Windows machine use your own RID.

Optional but useful, when a change touches what a merge writes:

```powershell
# An independent reader, so "it opens in our library" is not the only evidence
uv run --with pikepdf python .\docs\tools\validate-pdf.py <file.pdf>

# An independent PDF/A validator, so "the structures are there" is not the only evidence.
# 1.30.4 is the version compliance.yml pins; a lower one exits 2 rather than answering.
python .\docs\tools\validate-pdfa.py --require-version 1.30.4 --profile 2b <file.pdf>

# A second and a third implementation, when the claim matters: PDFBox judges 1b and parses 2b/3b,
# Ghostscript rewrites the document. The jar comes from Maven Central; preflight-app-*.jar is ignored.
python .\docs\tools\validate-pdfa-cross.py --pdfbox .\preflight-app-3.0.8.jar --profile 2b <file.pdf>

# The fixture corpus itself is generated, not committed by hand
uv run --with pikepdf python .\docs\tools\make-fixtures.py .\tests\SharpCorePDF.Tests\Assets
```

`validate-pdf.py` and the fixture generator are what a maintainer runs before believing a result, and
quoting their output in a pull request is worth more than a description of it. `validate-pdf.py` and the
other independent readers (text extraction, the encryption matrix, fonts, rendering, signatures and the
incremental-update invariants) also run in `validation.yml`; [`docs/validation.md`](docs/validation.md) says
how to run them locally. A change that fixes one of the defects listed there removes its `--known-defect`
flag (or the skip on its test) in the same commit: the flags are strict, so the run fails until it does. `validate-pdfa.py` and
`validate-pdfa-cross.py` also run in CI: `compliance.yml` writes the `archive-pdfa` documents, validates
each one against the profile it was written for with the validator pinned, and then puts the same files
through PDFBox preflight and Ghostscript, keeping the reports as an artifact. Running them locally against
the same pins is what makes a claim about archival output checkable rather than quoted.

## What a pull request has to clear

1. **A test that fails when the behaviour is reverted.** Not "a test was added" — revert the fix locally,
   watch it go red, and mention that you did. This suite exists to catch regressions, not to record that
   code was written.
2. **The public API snapshot, in the same commit.** `PublicAPI.Shipped.txt` is the frozen surface;
   `PublicAPI.Unshipped.txt` takes the additions. `RS0016` (a public member the snapshot does not list) and
   `RS0017` (a snapshot entry that outlives its member) are build errors, so a forgotten entry fails the
   build rather than review — and an entry that changes is the clearest possible signal that a release is
   a breaking one.
3. **Zero warnings, with the analyzer's rules in the build.** The build is clean today on both legs, and
   `SonarAnalyzer.CSharp` runs the same rule set SonarCloud applies, so a finding appears at the line that
   causes it instead of after a push. A new warning is a regression like any other; `TreatWarningsAsErrors`
   already covers nullable and the two snapshot rules, and the rest is a habit. A rule this repository
   decides not to follow is silenced per file in `src/.editorconfig`, with the reason, and the line carries
   `// NOSONAR` so the server agrees — never by turning the rule off globally.
4. **The change keeps the 90% coverage target.** The SonarCloud quality gate fails a pull request whose new
   code is below 90% covered, and `ci.yml` waits for that verdict (`sonar.qualitygate.wait`) instead of
   reporting it. The threshold is a condition on the gate, set on sonarcloud.io — this repository wants 90%
   on new code, above Sonar's 80% default, and cannot declare it itself. `Sonar way` is built in and cannot be
   edited, so 90% means a copy of it bound to the project — which is why a change that lowers the number is a
   red run rather than a suggestion. A change under `src/` without a test that exercises it
   is what the new-code condition exists to catch, and test code contributes no lines to the number,
   because a suite covering itself is not coverage of anything. One red step is not about your change at
   all: if it is named *Check that Automatic Analysis is off*, the project's analysis method is set to
   Automatic Analysis on sonarcloud.io, which refuses a CI analysis and cannot be turned off through the
   API — a maintainer has to click it off under Administration → Analysis Method, and the step links there.
   The order a release follows is therefore: push, wait for `ci.yml` to be green, then tag the commit that run
   analysed. `publish.yml` re-reads the gate for the tagged commit and stops before packing when the newest
   analysis of `main` belongs to a different one, so a tag does not inherit a verdict about another tree.
5. **PDF fixtures stay binary.** `.gitattributes` marks `*.pdf binary` on purpose: two AES fixtures carry
   no byte Git detects as binary, so without that rule a checkout rewrites them (1119 → 1155 bytes) and
   every cross-reference offset in them moves.
6. **No drive-by reformatting.** A diff that mixes a behaviour change with whitespace is a diff nobody can
   review, and this repository reviews diffs.
7. **Prose that matches the change.** The README and `docs/` state what the library refuses to do; if a
   change makes one of those sentences false, the sentence is part of the change.
8. **A file that grows past about 500 lines is split by concern, not extended.** Large files are slow to
   review and inflate the mutation run, and this repository already splits by concern (`PdfFilters.*.cs`,
   `PdfPageContentReader.*.cs`, `PdfEditEngine.*.cs`). A split is a pure move — no behaviour change — and it
   rides a change that already touches the file; it is never a drive-by rewrite (item 6).
9. **A test is removed only with evidence, never to make a run shorter.** `python docs/tools/test-inventory.py`
   lists the duplication a pruning pass would look for — a repeated `[InlineData]`, two identical bodies, a
   test that asserts nothing — and [`docs/test-inventory.md`](docs/test-inventory.md) records what the last
   run found. A deletion also has to survive a scoped Stryker run over the `src/` area it covers
   ([`docs/mutation-testing.md`](docs/mutation-testing.md)): if the mutation score drops, the test was
   noticing something, and a deletion that needs a replacement test is a rewrite.

The subject line says what the commit does, in the imperative, and the body says what breaks without it. A
pull request that cannot answer "what is wrong today" is a preference, not a fix.

## Changes that need an issue first

These are architectural, not incremental, and a pull request that arrives without the conversation is
likely to be declined on grounds that have nothing to do with its quality:

- **a runtime dependency** — the four layer packages have none beyond `Microsoft.Extensions.*`, and Domain
  has none at all. That is a feature, and it is what makes the allocation numbers in `docs/measurements.md`
  meaningful.
- **a native library or a platform-specific binary**, for the same reason plus a deployment one.
- **another target framework.** The two legs are a deliberate pair; adding `netstandard2.0` or `net8.0` is
  a reach decision with a build-matrix cost, not a fix.
- **anything that changes the shape of a public API** without saying so in the pull request. The snapshot
  will catch it; the reviewer still needs to know whether it was intended.
- **a new package ID or a public-API/dependency footprint increase** — the measured package count, runtime
  dependencies, shipped sizes and public API snapshot counts live in `docs/footprint.md` (reproduce with
  `docs/tools/footprint.py` after `dotnet pack`); a new package, runtime dependency, target framework or
  large surface addition needs an issue and an ADR first, per ADR-0014.

## Review, and what happens after a merge

One maintainer reviews here. An issue or a pull request gets a first answer within 7 days — the same
commitment `SECURITY.md` and `CODE_OF_CONDUCT.md` make, so that the slowest thing about this project is
never the silence.

Rights are granted on evidence, and the ladder is written down rather than assumed, because a contributor
who cannot see how to earn trust is being asked to work for free:

| Stage | What it lets you do | Earned by |
| --- | --- | --- |
| Contributor | open issues and pull requests | showing up |
| Triage | label, close duplicates, ask for a reproducer, mark a fix as verified | two merged pull requests |
| Reviewer | approve a change, including in the area you have been working in | five merged pull requests, with at least one that changed behaviour and one that only changed tests or docs |
| Committer | push to `main`, cut a preview, hold the snapshot discipline | six months of sustained contribution, and a stated commitment to points 1–3 above |

The ladder is not a formality: a project that never hands out rights is a project whose bus factor is one,
however good its code is.

## Licensing of contributions

Everything in this repository is MIT (see [LICENSE](LICENSE)), and contributions come in under the same
terms — inbound equals outbound, and no copyright assignment is asked for. There is no CLA today. If one is
ever introduced, it will be announced before it applies, it will never be retroactive, and the reason will
be stated: the .NET Foundation's eligibility criteria expect committers to be bound by one.

## Where to talk

The [issue tracker](https://github.com/MPCoreDeveloper/SharpCorePDF/issues) is the channel that exists
today, and it is the right place for a question that has an answer worth keeping — "how do I merge these
two documents and keep the bookmarks" belongs there as much as a bug does. A defect nobody can reproduce
yet is still worth filing: say what you expected and what you got, and the reproducer can follow in the
thread. End-to-end validation belongs in `tests/SharpCorePDF.Tests` once it is known, because a bug that
stays in the tracker is a bug the next consumer finds again.

GitHub Discussions is not enabled yet. When it is, questions move there and bugs stay in the tracker; this
paragraph will say so on the day it changes.

