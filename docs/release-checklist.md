# Release checklist

What has to be true before a version number reaches nuget.org.

This is the gate list, not the manual. The mechanics — the trusted publishing policy's fields, the
tag rule, the dry-run handshake, the `--skip-duplicate` behaviour — are in the README under
[Publishing](https://github.com/MPCoreDeveloper/SharpCorePDF#publishing) and are deliberately not
repeated here. What follows is the part a person has to decide, and the part a checklist can prove.

Story and epic numbers below come from the project's internal plan, which is not in this repository. Every
one of them is described where it is cited — "the story that narrows the shipped leg", "the changelog and
symbols story" — so the gate reads without it, and nothing here depends on a document a reader cannot open.

## Where the repository stands, 2027-01-02

The table below is the `1.0.0` baseline, kept as it was written. **`1.15.0` is the newest version on
nuget.org, published on 2027-01-02** (tag `v1.15.0` on `ff7fee3`, publish run `53253766806`); `1.14.0`
was published on 2027-01-01 (tag `v1.14.0` on `bb2281e`); `1.13.0` was pushed on 2026-12-31
(run `52970674025`, tag `v1.13.0` on `0e06885`); `1.12.0` was pushed on
2026-12-25 (run `51839493224`, tag `v1.12.0` on `9cf7576`), and `1.11.0` was
pushed on 2026-12-15 (run `49643772415`, tag `v1.11.0` on `ff1a3ae`). `1.9.0` never reached
the feed: its tag was created locally on 2026-12-10 and never pushed, and `publish.yml` runs on a tag push
or on a manual dispatch, so nothing ran for it — everything it held ships inside `1.10.0`. The sections
below record how each version reached the feed;
[`G1–G9 at 1.15.0`](#g1g9-at-1150-cut-and-published-2027-01-02) is the latest published record and the
1.14.0 section remains the previous published record. `scheduled-release.yml` is the 1.14.0
publication guard and stays untouched.

| Fact | State |
| --- | --- |
| Current `<Version>` | `1.0.0` (`src/Directory.Build.props`) |
| Published on nuget.org | **five packages at `1.0.0`**, listed since 2026-10-17: `SharpCorePDF` (the entry point) plus `SharpCorePDF.Domain`, `.Application`, `.Infrastructure`, `.DependencyInjection`. The four layers also still carry `1.0.0-preview.1` from 2026-10-15 |
| Tags | `v1.0.0-preview.1` (2026-10-15) and `v1.0.0` (2026-10-17), the source of the five `1.0.0` packages |
| Packages `dotnet pack` would produce | five at `1.0.0`: `SharpCorePDF` (the entry point, no assemblies) plus `SharpCorePDF.Domain`, `.Application`, `.Infrastructure`, `.DependencyInjection` |
| Build | `dotnet build SharpCorePDF.slnx -t:Rebuild` → 0 warnings, 0 errors, `net10.0` and `net11.0` |
| Tests | 549 pass on each leg |
| Coverage | 92% of the shipped assemblies, imported into SonarCloud by the scan; the 90% floor is a condition on the quality gate, where the suite's own 99% is not counted |
| External prerequisites | the trusted publishing policy, whose subject list must hold a line for the bare `SharpCorePDF` as well as the `SharpCorePDF.*` glob — the glob alone refuses the entry point with 403 — and the `NUGET_USERNAME` secret. Both were confirmed the hard way on the first `1.0.0` attempt; neither is visible from this repository. **Automatic Analysis being off** on sonarcloud.io belongs in this row for the same reason: no file here sets it, and both workflows stop while it is on |

**How to read the feed, because this page got it wrong once.** The earlier version of this table reported
"nothing published" on the strength of a 404 from
`api.nuget.org/v3/registration5-semver1/sharpcorepdf.domain/index.json`. That endpoint serves the SemVer1
view, and a package whose only versions are SemVer2 prereleases — `1.0.0-preview.1` has a dot in its
prerelease label, which is what makes it SemVer2 — is invisible there: the blob 404s while the package is
live, listed and downloadable. The endpoints that answer the question are
`api.nuget.org/v3-flatcontainer/<id>/index.json` and `.../registration5-gz-semver2/<id>/index.json`; a 404
from *those* is the evidence of an unpublished id. Four packages sat on nuget.org for two days behind a
false negative.

**What that costs, in version numbers.** `1.0.0-preview.1` is spent: it is on the feed, immutable, and the
four ids carry download history and a licence grant attached to it. So the next version for those four is
`1.0.0`, and the numbers this page previously called free — `preview.2` and `preview.3` — stay unused
because nothing needs them: a version nobody was served is a version nobody has to be told about. The
freedom that remains is the one that matters here — `SharpCorePDF` had never been pushed by anyone, so 1.0.0
is the first time the entry-point id is claimed, and G0 is what decided it. It was claimed on 2026-10-17.


## The gates

| # | Gate | Why it exists | True today? | Closed by |
| --- | --- | --- | --- | --- |
| G0 | The package id is the one we want to own forever | the first push claims the id; renaming later means a new id and no download history | **Yes — decided 2026-10-17**, see G0 below | — |
| G1 | The public surface has stopped moving | a preview is a promise a consumer builds against | **No** — 1 of 12 surface stories is in review; 1.0.0 was cut over it, see the sequence below | the remaining surface stories |
| G2 | One shipped leg, `net11.0` | 1.0 must not withdraw a target framework it once advertised | **No** — packages carry `lib/net10.0` and `lib/net11.0`, and `publish.yml` asserts both | the story that narrows the shipped leg |
| G3 | `CHANGELOG.md` exists and describes the version being published | a version with no notes is a version nobody can evaluate | **Yes, 2026-10-17** — the file holds a `[1.0.0]` entry, written in the same commit as the bump | keep the entry current in the commit that bumps `<Version>` |
| G4 | Symbols reach a debugger, and the build is proven reproducible | a stack trace from a consumer is useless without source mapping | **Yes, 2026-11-14** — every `dotnet pack` writes a `.snupkg` beside the `.nupkg` (`IncludeSymbols` and `SymbolPackageFormat` in `src/Directory.Build.props`), `publish.yml` pushes both, and `docs/tools/verify-reproducible.ps1` packs the same commit twice and compares every entry of every package; the `reproducible` CI job runs it on every push | `docs/tools/verify-reproducible.ps1`, `.github/workflows/ci.yml`, `.github/workflows/publish.yml` |
| G5 | Trusted publishing policy and `NUGET_USERNAME` exist | without them the workflow can publish nothing | **Yes, 2026-10-17** — the OIDC exchange minted a key that pushed all five (run `39025525848`); the first attempt was refused `403` on the bare id until its subject line was added to the policy | nuget.org → Trusted Publishing; repository secrets |
| G6 | A dry run is green on the commit that will be tagged | the local-feed handshake is the only rehearsal available | **Yes, 2026-10-17** — dispatch `39023732538` with `publish: false` pushed all five `1.0.0` packages into the runner's local feed on `a1d8f6a` | Actions → publish → `publish: false` |
| G7 | The tag equals `<Version>` | a tag must name the version, prerelease suffix included | **Yes** — `v1.0.0` names `<Version>` `1.0.0`, and `publish.yml` refuses a mismatch | `v` + the exact `<Version>` |
| G8 | The published packages install and open a document | the feed page is not the product | **Yes, 2026-10-17** — `1.0.0` installed from nuget.org into an empty `net11.0` console app; `AddSharpCorePDF()`, a merge of two sources (3 pages, 1,976 bytes, PDF 1.7, 0 warnings) and an inspection of the output that reported it readable with outlines | G8 below |
| G9 | The quality gate is green on the commit being released | a release is the one build nobody re-runs; the coverage and the analysis have to be true of the tree, not of a branch it came from | **Yes, enforced twice** — `ci.yml` fails on the gate, and `publish.yml` reads it again for the tagged commit before it packs anything; see G9 below | keep it green; tag the commit whose analysis is the newest on `main` |
| G10 | The package, dependency and public-API footprint is reviewed and recorded | growth in package count, dependencies or public surface is visible rather than accidental, and small consumers keep a documented slim path | **Yes, 2027-01-01 (1.15.0, epic #72)** — `docs/footprint.md` records the five final 1.15.0 packages (2,946,742 B of `.nupkg`) with 3 direct NuGet dependency ids (net10.0 only), 325 public types and 4,360 public API snapshot entries, unchanged in API/dependency count after the SonarCloud refactoring, with the transitive probe and reproducible script | re-run `docs/tools/footprint.py` at each version bump and update `docs/footprint.md` and the scoreboard summary; new package IDs, runtime dependencies or target frameworks need an issue and ADR first (`docs/adr/0014-package-and-dependency-strategy.md`) |

## G10 — the footprint is measured, not accidental

Every release re-runs the footprint commands and records the result in
[`docs/footprint.md`](footprint.md) with its version and date:

```powershell
dotnet pack .\SharpCorePDF.slnx -c Release -o .\artifacts\packages
python .\docs\tools\footprint.py --packages .\artifacts\packages --markdown
```

The review question is not "did it grow?" but "was the growth deliberate?". A new package ID, a new
runtime dependency (including a new `Microsoft.Extensions.*` reference), a new target framework, a
change to `IsTrimmable`/`IsAotCompatible` or a large public-API addition needs an issue and an ADR before
the version bump, per `CONTRIBUTING.md` ("Changes that need an issue first") and ADR-0014. The
task-focused quickstarts in [`docs/quickstarts.md`](quickstarts.md) are the package/API selection guide
that must stay in step with the footprint table. The 2027-01-01 measurement for epic #72 is in
[`docs/footprint.md`](footprint.md) and the summary in
[`docs/competitive-scoreboard.md`](competitive-scoreboard.md).

## The 1.1 boundary amendment (CA-001)

Recorded on 2026-10-21, before any 1.1 phase branch is cut. CA-001 is the entry gate for 1.1, not a
change to the published 1.0.0 facts above.

| Item | State | Evidence |
| --- | --- | --- |
| Constitution | **2.0.0 ratified** — Principle VII defines a PDF creation, editing and reading library and keeps rendering, conversion, OCR, conformance validation, services and CLIs outside it | `.specify/memory/constitution.md` |
| ADR | **Accepted** — records the product decision, the PDFsharp 6.5 / PdfPig 0.1.x capability target, the exclusions and the consequences | `docs/adr/0001-pdf-platform-boundary.md` |
| Product statement | **Updated** — README, manual preface and chapter 1, chapter 2 boundary, chapter 14 status, `docs/README.md` and `CHANGELOG.md` agree with the amendment | the same commit as this record |
| Release version | **1.1.0 planned**; `<Version>` stays `1.0.0` until the release commit, and the 1.1 entry is written with the bump (G3) | `src/Directory.Build.props`, `CHANGELOG.md` |
| 1.0 baseline | **561 tests pass on `net10.0` and `net11.0`; Release build has 0 warnings and 0 errors** at `a5d816c` | CI and the local release run |
| Parity scorecard | **Phase 0 complete** — 21 rows (16 “Must”, 5 non-goal), each with an owner, a named test and a validation command; planned rows are closed by T038/T058/T079/T096 | `docs/parity.md` |
| Parity corpus | **Phase 0 complete** — 95 deterministic fixtures (60 born-digital, 5 labelled, 14 images, 5 forms, annotations, signatures, 3 PDF/A candidates) | `tests/SharpCorePDF.Tests/Assets/parity/`, `docs/parity/README.md` |
| API review | **Phase 0 complete** — placement, immutability, naming, no new package and no `System.Drawing`, `SkiaSharp` or `PdfSharp`/`PdfPig` reference | `docs/api/1.1-api-review.md` |
| Measurement baseline | **Phase 0 complete** — creator and editor scenarios added before implementation; §9 records 14.69 ms and 3.64 ms against SC-002/SC-003 | `docs/measurements.md` §9 |

**Before Phase 1 starts**, all of the following must be true:

- [x] Constitution 2.0.0 is ratified.
- [x] ADR-001 is accepted.
- [x] README, the manual and the changelog describe the expanded boundary and the remaining exclusions.
- [x] This amendment is recorded in the release checklist.
- [x] `docs/parity.md` has no unowned “Must” row.
- [x] The parity corpus is reproducible from `docs/tools/make-fixtures.py --parity`.
- [x] The Phase 0 API review is recorded in `docs/api/1.1-api-review.md`.
- [x] The 1.0 baseline measurements are re-read and the creator/editor budgets are recorded.

The 1.1 release still clears G1–G9. CA-001 only settles **what the product is**; it does not replace
the quality, determinism, performance, documentation or publishing gates.

## The 1.1 scope decision (D3, 2026-10-22)

Recorded before `1.1.0` is tagged, and it changes what that tag has to contain, not what the product is.

| Item | State | Evidence |
| --- | --- | --- |
| Scope | **D3** — `1.1.0` ships the capability implemented and evidenced on the branch; the remaining “Must” rows move to `1.2.0` with their task numbers | [`tasks.md`](../specs/003-pdf-platform-parity/tasks.md) Gate 0, [`spec.md`](../specs/003-pdf-platform-parity/spec.md) “Scope amendment” |
| Scorecard | **Rewritten in the tag commit** — twelve rows name `1.2` in their Release cell; no row is left `Planned`, and no `1.1` row lacks a test and a command | `docs/parity.md` “1.1 scope decision” |
| The `002-page-authoring` question | **Met** — page, text, 152 × 87 RGBA PNG, in-memory merge, byte-identical rebuild, qpdf/pypdf/PyMuPDF evidence | `docs/parity.md` rows 1 and 4, `docs/measurements.md` “Issue-closure re-run” |
| Evidence | **One command** — `docs/tools/verify-cover.py` runs C1–C3, asserts the recorded values and prints the transcript for the pull request; the rehearsal on 2026-10-23 broke none of them | `docs/measurements.md` §8, `tasks.md` C5 |
| Changelog | **G3 blocks the tag** until the 1.1 entry states both what ships and what is deferred | `CHANGELOG.md`, `docs/release-checklist.md` G3 |

Two gates carry the decision into the release run: **T105** refuses a “Must” row without evidence for the
release it names, and **G3** refuses a tag whose changelog does not say what the version does not do.

## G0 — the package id, decided before the first push, not after

`SharpCorePDF` is not on nuget.org. That is the last moment at which the name is still a decision
rather than a fact, and it is the gate most likely to be waved through because nothing about it fails
a build.

The name sits one transposition away from `PdfSharpCore`, a package with 38 million downloads and a
similar purpose. On a nuget.org search page the two ids will appear side by side, and a consumer
scanning results will not read the difference. Three consequences, in ascending order of cost:

- **Discoverability.** A search for "pdfsharp core" will surface this package at random moments and
  never for the reason its author intended.
- **Trademark.** PdfSharp is empira Software's name. The .NET Foundation's CLA asks a project to
  describe its trademarks, and a name that reads as a derivative of another product is a question the
  reviewer has to ask (see `docs/foundation-readiness.md`).
- **Permanence.** The id, once pushed, is the id. `SharpCorePDF.*` is also what the trusted publishing
  policy's glob names, so changing it later means editing the policy, the five project files, the
  README's five package links, and every `dotnet add package` line anyone has written down.

Deciding here costs an hour. Deciding after the first preview costs a version and a redirect nobody
will follow.

### Decision, 2026-10-17

**The name stays, and the id claimed first is `SharpCorePDF` itself.**

The second half is what makes the first half affordable. On nuget.org a consumer should not have to work
out which of four package names to install, so `SharpCorePDF` is published as a meta-package: no assembly
of its own, a dependency on the four layers, and the README and the icon on its page. The answer to
"which package do I need" becomes the product's name.

What that buys:

- `dotnet add package SharpCorePDF` is the whole install, and it is the id someone types when they
  already know the name.
- The four layers keep their own ids, pages and API snapshots. A caller who wants only the domain model
  still takes only the domain model, and the layering stays something the compiler enforces, because the
  assemblies stay separate.

What it does not buy: the transposition is still there. `PdfSharpCore` will appear next to it in a search,
which is why `NOTICE` states the non-affiliation in one paragraph and `docs/foundation-application.md`
states it again for the reviewer. Claiming the name early is the only part of that which a repository can
do anything about.

**The other way to get one search result, and why it is not taken:** unlisting the four layers. An
unlisted package still resolves as a dependency and still installs by exact version, so `SharpCorePDF`
would work and a search for the name would return exactly one entry. It is rejected because it buys the
cleaner result by hiding the thing that makes the layering worth publishing — `SharpCorePDF.Domain` with
no dependency at all — and because the entry point's description, icon and README on the first result are
enough to make the right name the obvious one without hiding the others.

Two consequences the first push had to respect. Both were exercised on 2026-10-17, the second the hard way:

1. `SharpCorePDF` goes in the **first batch**, not in a later one. Until a version of it exists, nobody
   owns the id, and an unclaimed id named after a product is exactly what gets registered by someone else.
   The five packages went out in one `dotnet nuget push`, so the id was claimed by the same run that
   published the layers it depends on.
2. The trusted publishing policy needs **both** `SharpCorePDF` and `SharpCorePDF.*`. The glob matches the
   four layers and not the bare id; a policy holding only the glob pushes four packages and refuses the
   fifth — which is exactly what the first attempt did, `403` on `SharpCorePDF.1.0.0.nupkg`, before any
   other file was sent. Nothing was published by that attempt and no version was consumed.

## G1 — what "the surface has stopped moving" means concretely

The surface did move this week, in a way worth naming: `MergeResult.Warnings` and
`PdfDocumentInfo.Warnings` changed from `IReadOnlyList<string>` to `IReadOnlyList<PdfWarning>`.
That was the right change, and it was made before a release, which is the only time it is
cheap. It is also evidence that the surface work is not finished: the remaining stories still rewrite what
inspection reports and what encryption refuses, and several of them add enum members or read-model
properties.

A preview published today would freeze that mid-state into a baseline that the API-compatibility check
would then hold the next build against.

## G2 — the leg that 1.0 removes

The repository currently ships `net10.0` and `net11.0` in every package, and the README promises both
("Every package targets `net10.0` and `net11.0` and carries both legs"). The narrowing story deletes the
`net10.0` leg outright, and `publish.yml` stops asserting it.

A preview published before that story therefore does two things at once: it advertises .NET 10 support,
and it creates an ApiCompat baseline that contains a `lib/net10.0` asset. The removal in 1.0 then
appears in the compatibility report as a lost target framework — a true statement, but a strange way
to introduce a first stable version.

**The rule this produces:** publish the preview series *after* the leg is narrowed, or publish it knowingly
as a two-leg preview and say so in the notes. Do not discover the difference after the fact.

**What 1.0.0 did:** took the second option. It ships both legs, and the changelog and the release notes on
every package page say so — the first option stopped being available on 2026-10-15, when `preview.1`
advertised `net10.0` and `net11.0` on a public feed.

## G3, G4 — the file a consumer reads and the symbols a debugger needs

`CHANGELOG.md` exists as of 2026-10-17, and it opens with the honest version of the situation: four layer
packages at `1.0.0-preview.1` are on the feed, the entry point is not, and the versions bumped in between
never reached one. From here the rule is the one G3 states — the entry is written in the same commit that
bumps `<Version>`, and `[1.0.0]` is that entry, including the two limits a consumer should know before
installing (no symbol package, no signing) and the framework legs it does and does not carry.

Symbols: nothing is packed for a debugger today. `IncludeSymbols` is absent, so no `.snupkg` is
produced — `dotnet pack` was run on 2026-10-17 and produced five packages and zero symbol packages — and
`<Deterministic>true</Deterministic>` is the SDK default rather than a proven fact. The reproducibility
requirement is that two builds be compared byte for byte; until that comparison runs, "reproducible" is a
setting rather than a result.

## G5, G6 — the parts that live outside the repository

The trusted publishing policy is owned by the nuget.org account, not by this repository. Its four
fields (owner, repository, workflow file name, environment) and the two subjects — `SharpCorePDF` and
`SharpCorePDF.*` — are recorded in the README; what the repository cannot tell you is whether the policy
exists, whether its scope includes *pushing new packages* as opposed to only *new versions of existing
ones*, or whether `NUGET_USERNAME` is set. A wrong answer makes the first push fail informatively — which
is why G6 exists: run the workflow with `publish` left false, see the local-feed handshake succeed, and
only then spend a version number.

## G8 — after the push

1. The five package pages render the README and the icon, and the version badge stops reading `unknown`.
   `SharpCorePDF` is the one to check first: its page must show the four dependencies and no download of
   its own, which is what a meta-package looks like on nuget.org.
2. A scratch project that targets `net11.0` (and `net10.0`, while that leg exists) restores
   `SharpCorePDF` — not the DependencyInjection package — and merges two fixture documents.
3. `docs/tools/validate-pdf.py` passes on the merged output, so the file is not merely readable by the
   library that wrote it.
4. The API-compatibility report is attached to the release notes.

## The sequence, and the version numbers it produces

1. The surface stops moving (G1). **Open when 1.0.0 was cut** — 1 of 12 surface stories is in review, so
   1.0.0 ships with the surface not formally settled. That is a decision recorded here rather than an
   oversight: the alternative was a `preview.4` whose only difference from `1.0.0` is the label on it.
2. Narrow the shipped leg (G2) and land the API snapshot. **Partly** — `PublicAPI.Shipped.txt` exists and
   RS0016/RS0017 are build errors, but the packages still carry both legs, which is what `preview.1`
   advertised; a 1.0.0 that dropped `net10.0` would withdraw a target the feed has already promised.
3. Create the trusted publishing policy and `NUGET_USERNAME` (G5), then run the dry dispatch (G6). The
   policy's subject list must now contain the bare `SharpCorePDF` as well as `SharpCorePDF.*`: the first
   publish of the entry point is this one, and a 403 on it fails the run after the layers are packed.
4. Bump `<Version>`, write the changelog entry in the same commit, and push it. Wait for that commit's
   `ci.yml` run: the analysis it uploads is the one the gate is read from, so the tag has to name the commit
   that run analysed and no later one (G9).
5. Tag `v` plus that exact `<Version>` and push the tag (G7). `publish.yml` re-reads the gate for that commit
   before it packs anything, so a red gate costs the release nothing but the push. Then verify (G8), including
   that the `SharpCorePDF` page shows four dependencies and no assemblies of its own.
6. Symbols, signing and the reproducible-build comparison are what `1.0.1` or `1.1.0` still owe (G4).

The preview numbers are settled by the feed rather than by intention: `preview.1` was published, so it is
history and its four ids carry the version forward to `1.0.0`; `preview.2` and `preview.3` never reached a
feed, so they are skipped rather than reused, and nothing needs to explain them to anyone.


## What `publish.yml` holds, and what it still does not

`publish.yml` asks SonarCloud about the commit a tag names, in a `sonar-gate` job that runs before the
build, before the pack and before the OIDC exchange. Each of the three questions has been answered wrongly
here at least once:

| Question | Read from | Publishing stops when |
| --- | --- | --- |
| Is Automatic Analysis off? | `api/settings/values` → `sonar.autoscan.enabled` | it is on — the snapshot it uploads carries no coverage report, so the coverage condition is never judged |
| Is the newest analysis of `main` of this commit? | `api/project_analyses/search?branch=main` → `revision` | it is not — the green gate belongs to a different tree |
| Is the gate green, coverage included? | `api/qualitygates/project_status?branch=main` | `status` is not `OK`, or the conditions hold no `new_coverage` |

- **The SonarCloud quality gate is a gate on a release now, not only on a run.** `ci.yml` still enforces it
  as it did — `sonar.qualitygate.wait` makes a red gate a red run — and what was missing was the link from
  that run to a tag: a tag could name any commit, and the badge says nothing about which one. The gate job
  closes it by asking for the verdict on the commit being published, and the freshness check is the part
  that makes the other two mean something, because the gate API answers about the newest snapshot of `main`
  and about nothing else.
- **The cost of that check is a rule for tagging:** tag the commit whose analysis is the newest on `main`,
  not a commit that four more have landed on since. A tag on an older commit is refused before anything is
  packed, which is the point — the alternative is publishing a version whose gate was decided by a tree it
  does not contain.
- **A green `ci.yml` run is still not a gate.** `publish.yml` builds and tests the commit itself, and does
  not wait for `ci.yml`, because the two workflows answer different questions and a manual dispatch may not
  have a `ci.yml` run to wait for. What the gate job adds is narrower: the verdict *for the tagged commit*,
  which is the one a release needs.

## G9 — the quality gate, and what "90%" counts

One service holds a number about this repository, and that number is a red-run gate in `ci.yml`:

| Gate | Target | Rules live in | Measured by |
| --- | --- | --- | --- |
| SonarCloud | the project's quality gate on new code as `Sonar way` configures it — `new_coverage` ≥ 80, no new bug, duplication ≤ 3% — plus the Sonar way profile over `src/` and `tests/` | the quality gate on sonarcloud.io; the exclusions in `sonar.exclusions` in `ci.yml`; local silences in `src/.editorconfig` | `dotnet-sonarscanner begin` before the build, `end` after the tests, reading `artifacts/coverage/net11.0.xml` |

The 90% floor is this repository's, not the service's: it is measured locally by
`docs/tools/coverage-on-new-code.py` and is not entered on the quality gate, which runs Sonar way's own 80.
The scan excludes the Spec Kit tooling, `docs/`, `tools/`, `examples/`, `bin/`, `obj/` and `artifacts/`, and
test code contributes no lines to a coverage metric, so the service's number describes the four assemblies the
packages ship plus the entry point. At 1.0.0 that was 92% (`SharpCorePDF.Infrastructure` 91%,
`SharpCorePDF.Domain` 96%, `SharpCorePDF.Application` 100%, `SharpCorePDF.DependencyInjection` 100%), while the
suite that measures them sat at 99%. Counting the tests would raise the number and tell a reader nothing.

A few consequences worth stating before a release:

1. **A gate that is green is a gate that ran.** The scan cannot be skipped silently: a missing
   `SONAR_TOKEN` skips its steps, and a run where they were skipped proves nothing about the analysis. The
   badge is the evidence that the scan ran, which is why it is worth checking the run rather than the diff.
2. **The target is a floor under refactoring, not a goal.** A change that adds a hundred uncovered lines
   and leaves the project at 91% fails the new-code condition, which is the condition that would have
   caught it.
3. **The 90% is a setting, not a property of the tree.** Nothing in this repository declares it: it is
   entered on the quality gate at sonarcloud.io. At the time of writing the project is bound to `Sonar way`,
   the default gate, whose only coverage condition is `new_coverage < 80` — so until 90% is entered there,
   `sonar.qualitygate.wait` enforces 80% faithfully, and a green gate is a true statement about the wrong
   number. The same gate asks for 100% of new security hotspots reviewed, which is a click in the UI and not
   something a build can do for itself. Nor is the 90% a click on the gate as it stands: `Sonar way` is built
   in and cannot be edited, so 90% means copying it into a gate of this project's own and binding the project
   to that copy.
4. **The analysis method is a setting of the same kind, and it can stop the run before the build.** SonarCloud
   will not accept a CI analysis while the project is on Automatic Analysis, and that switch is not writable
   from here or from the API — `api/settings/set` answers "Setting `sonar.autoscan.enabled` cannot be set on a
   Project". `ci.yml` reads it first and fails on the step named *Check that Automatic Analysis is off*, which
   means a run in that state has not built or tested anything; the fix is the toggle under the project's
   Administration → Analysis Method, and the error links to it. `publish.yml` reads the same switch and stops
   before it packs, so a project left on Automatic Analysis can neither be analysed by CI nor released — which
   is the right pair of failures, because a CI analysis is the only one that carries a coverage report.
5. **The snapshot a gate was read from can be replaced after the run that produced it.** `ci.yml` uploads an
   analysis of `main` with coverage; Automatic Analysis, while it is on, uploads another one of the same branch
   without coverage, and the project keeps the newer one. That is how a green 15:43 analysis became a red 16:14
   gate on 2026-10-17, on a finding that had already been fixed: the verdict was true of a snapshot that
   described the tree without its tests. So `publish.yml` reads neither a badge nor a previous run's
   conclusion — it asks for the newest analysis of `main`, checks that its revision is the commit the tag
   names, checks that its conditions include `new_coverage`, and only then reads the verdict.

### What T103 measured, before SonarCloud is asked

The gate above is enforced by a service. T103 asks the same question of the tree, locally, from the same
report `ci.yml` uploads, so the answer is known before a run is read:

```text
./.tools/dotnet-coverage collect -f coverage -o artifacts/coverage/net11.0-final.coverage `
  "dotnet test tests/SharpCorePDF.Tests/SharpCorePDF.Tests.csproj -c Release -p:TargetFramework=net11.0"
./.tools/dotnet-coverage merge -f xml -o artifacts/coverage/net11.0-final.xml artifacts/coverage/net11.0-final.coverage
python docs/tools/coverage-on-new-code.py artifacts/coverage/net11.0-final.xml
```

The tool takes the lines `git diff --unified=0 v1.0.0 -- src` adds, intersects them with the executable lines
in that report, and reports both the whole shipped surface and the new code.

| Measurement | Result |
| --- | --- |
| Whole shipped assemblies (module totals) | Infrastructure 87.07%, Application 88.47%, Domain 79.44%, DependencyInjection 93.65% |
| **New code, the gate** | **6,842 of 8,799 added executable lines, 77.76% — below 90%** |
| Tests on the leg measured | 748 passed, 0 failed, 0 skipped |

It has been measured four times on this tree, and every move came from a test rather than from a change of
definition: 6,718 of 8,798 (76.36%) at 743 tests, 6,817 (77.48%) after three inline-image tests, 6,841
(77.76%) at 748 tests after two container-level signing tests, and 6,842 of 8,799 (77.76%) once the
quality-gate fix added a line and covered it. The 1,957 uncovered lines are concentrated in
eight files — `TrueTypeFont` (94), `PdfTextScanner` (93), `SignatureValidator` (85), `PdfARequirements` (84),
`PdfContentScanner` (74), `PdfPageContentReader.Images` (71), `PdfImageFilters` (68) and `PdfTextCollector`
(67) — and they are the refusal and malformed-input branch of each parser and validator, not the behaviour a
parity row names.

The 92% quoted above is SonarCloud's own figure for the shipped assemblies at 1.0.0. For this release the
service reports `new_coverage` **83.5%** on the pull request's new code, against its own floor of 80 — so its
coverage condition is green while the local measurement of the same added lines says 77.76%. The two disagree
because the service builds its own period and line mapping from the SCM data and its own exclusions, and the
local script asks about every executable line `git diff v1.0.0 -- src` adds. Neither number is wrong; the local
one is the stricter, and it is the one this repository's 90% floor is applied to.

**The decision that figure carried is [`ADR-002`](./adr/0002-new-code-coverage-1.1.0.md)**: `1.1.0` ships with
77.76% recorded in this section, in that record and in the release notes; the floor stays at 90% and is
re-measured on 1.2's new code; no test is written whose only effect is to execute a line; and the parsers'
refusal branches become a named 1.2 task. The record is **Accepted**: the release owner signed it on
2026-10-23, before the tag, because an unsigned waiver is the one outcome this section is written to prevent.

## The 1.1.0 run of `quickstart.md` (T104)

The run book is `specs/003-pdf-platform-parity/quickstart.md`; running it end to end is the release's own
rehearsal, and its transcript is `artifacts/t104-release-transcript.md` — ignored by Git, like every other
build output, so it travels with the pull request rather than the tree. What it establishes:

| Item | Result | Where the evidence is |
| --- | --- | --- |
| Release build | 0 warnings, 0 errors | transcript, step 1 |
| Test legs, net10.0 and net11.0 | 748 passed, 0 failed, 0 skipped on each — 743 when the run was made, plus the five tests T103 added afterwards; no 1.0 test removed | transcript, step 1; `git diff v1.0.0 -- tests` |
| Examples | 15 of 15 `ok (…)`, exit 0 | transcript, step 1 |
| Creator phase | 34 tests, `author-page`, qpdf / pypdf / PyMuPDF, 0 expectations broken | transcript, phase 1; `artifacts/c5-transcript.md` |
| Editing phase | 37 tests; insert, rotate, delete and crop read back by pypdf | transcript, phase 2 |
| Annotations and forms | not runnable — 1.2 work, marked as such in the run book | transcript, phase 3 |
| Signatures and PDF/A | 12 tests, `archive-pdfa`, qpdf clean; **veraPDF absent**, so conformance rests on the recorded 1.30.3 `PASS`; `sign-and-archive` is 1.2 | transcript, phase 4 |
| Extraction, layout, object graph | 78 tests, `inspect-objects`; the scored corpus run is T079 | transcript, phase 5 |
| Determinism | `cover.pdf` byte-identical across processes; the merged file only with `ModificationDate` pinned | transcript, step 8 |
| Independence | no new package; no PDFsharp, PdfPig, SkiaSharp or System.Drawing; no network API in `src/` | transcript, step 8 |

Two of its findings changed the documents rather than the code: `quickstart.md` now runs only commands that
exist (phases 3 and 4 had named test classes, a scenario and tool flags that were never there), and step 8 hashes
`author-page` because the merge it used to hash is not byte-stable without a pinned `/ModDate`. The run itself
is not a pass on the coverage floor — that is the table above, and it is T103's measured decision
([`ADR-002`](./adr/0002-new-code-coverage-1.1.0.md)), not T104's.

## G1–G9 at `1.1.0` (T105, 2026-10-23)

The gate table above is the 1.0.0 state of each gate. This is the same nine, asked again of the tree that
`1.1.0` is cut from, with where the evidence lives. `<Version>` is now `1.1.0` in `src/Directory.Build.props`
(`AssemblyVersion` and `FileVersion` `1.1.0.0`), and the release notes on every package page are the 1.1 text
from the same file.

| Gate | State at `1.1.0` | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | `SharpCorePDF` plus the four layers are published and immutable at `1.0.0`; `1.1.0` reuses the ids rather than claiming new ones |
| G1 — the surface has stopped moving | **Yes, for the 1.1 surface** | every addition is snapshotted in `PublicAPI.Unshipped.txt`, `RS0016`/`RS0017` are build errors, and `PublicApiSurfaceTests` pins the shape; the 1.2 rows will add members, which is why this is a per-release statement and not a permanent one |
| G2 — the shipped leg | **Unchanged: both legs ship** | `lib/net10.0` and `lib/net11.0` in every package; narrowing stays on the 1.2 backlog |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.1.0] - 2026-10-23`, written in the same commit as the bump, with a *Known limits at 1.1.0* section that names the coverage figure and the two 1.0 limits that remain |
| G4 — symbols and reproducible binaries | **Still partly** | no `.snupkg` is packed and nothing is code-signed; `<Deterministic>true</Deterministic>` is set, and T102 proves the *output* is stable run to run, which is not the two-build comparison this gate asks for |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; the 1.0.0 push proved both, and `1.1.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-10-23 — `publish: false`, run `39967722848`** | dispatched on `main` **after** the merge and **before** the tag, because its `sonar-gate` job compares `github.sha` with the newest analysis of `main` and refuses a commit `main` has not analysed. Sonar-gate, build, both legs, pack, the pre-push checks and the local-feed handshake all `success`; `NuGet login` and `Push to nuget.org` correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.1.0` on `effe5de`, `<Version>` 1.1.0** | an annotated tag whose message is `SharpCorePDF 1.1.0`, on the commit whose analysis was newest on `main`; `publish.yml` checked the equality itself before it packed anything |
| G8 — the packages install and open a document | **Yes, 2026-10-23** | all five packages resolve at `1.1.0`; an empty `net11.0` app referencing only `SharpCorePDF` merged two corpus documents (**6 pages, 6,623 bytes, PDF 1.7, 0 warnings**), the inspector read it back with 6 outline items, and `validate-pdf.py` reported `qpdf check: no problems`; the same program on `net10.0` produced **9 pages, 934,348 bytes, 0 warnings**. API compatibility is the diff that G8 asks for as a report: `PublicAPI.Shipped.txt` is unchanged since `v1.0.0` and the unshipped snapshots grow by 1,788 lines |
| G9 — the quality gate on the tagged commit | **Green on `effe5de`, the tagged commit; local new-code coverage 77.76% recorded** | T103's measurement and [`ADR-002`](./adr/0002-new-code-coverage-1.1.0.md). SonarCloud's own `new_coverage` is **84.2%** against its floor of 80, so coverage was never the failing condition; `new_reliability_rating` = 3 was, from one new bug in `PdfImageFilters`, fixed before the merge. The tag's own `publish` run (`39968375808`) re-read the gate for `effe5de` and got six `OK` conditions before it pushed |

Both of the things that stood between this table and a tag are done, and neither of them was code:

1. **ADR-002 is signed** — `Accepted`, `MPCoreDeveloper`, 2026-10-23 — so T103's box closes on the measured
   77.76% rather than on the threshold being met.
2. **The tag names the commit whose SonarCloud analysis was the newest on `main`** (G9, T106): `v1.1.0` on
   `effe5de`, cut after the merge, after that commit's CI run, and after the G6 dry run — which had to be
   dispatched on `main` for the same reason, since its `sonar-gate` job refuses a commit `main` has not analysed.

The pull request was
[#4](https://github.com/MPCoreDeveloper/SharpCorePDF/pull/4), `003-pdf-platform-parity` → `main`, twenty-one
commits, merged with `--rebase` on 2026-10-23 so that `main` stays linear and keeps the branch's commit series;
its tip became `effe5de`. The rebase rewrote the branch's SHAs, so hashes quoted earlier in this file as
"the release commit" and "the run that reported the gate green" name commits that are no longer on `main` — the
runs are still there, and the merged tree is the same tree they tested.
`artifacts/t104-release-transcript.md` is ignored by Git, so the transcript is in the body under a collapsed block
rather than attached as a file, and the body says why. It also says that the summary row reading 76.36% is the
run's own figure before the five tests the release commit adds — 77.76% is what the release ships with.

## G1–G9 at `1.2.0` (2026-10-24)

The same nine gates, asked again of the tree `1.2.0` is cut from. `<Version>`, `AssemblyVersion` and
`FileVersion` are `1.2.0` / `1.2.0.0` in `src/Directory.Build.props`, and every package page carries the 1.2
`PackageReleaseNotes` from that file.

| Gate | State at `1.2.0` | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.2.0` adds a version to an id the project already owns |
| G1 — the surface has stopped moving | **Yes, for the 1.2 surface** | the 1.2 additions moved from `PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt` in the release commit — 2,165 members in Domain, 85 in Application, 181 in Infrastructure — so "unshipped" means "not yet released" again; `RS0016`/`RS0017` are build errors and `PublicApiSurfaceTests` pins the shape |
| G2 — the shipped leg | **Unchanged: both legs ship** | `lib/net10.0` and `lib/net11.0` in every package; narrowing stays on the backlog |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.2.0] - 2026-10-24`, written in the same commit as the bump, with a *Known limits at 1.2.0* section that names the five limits this release still carries |
| G4 — symbols and reproducible binaries | **Still partly** | no `.snupkg` is packed and nothing is code-signed, exactly as at `1.1.0` |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.2.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-10-24 — `publish: false`, run `40090484274`** | dispatched on `main` after `ci.yml` finished on `5270483` and before the tag, because `sonar-gate` refuses a commit `main` has not analysed; sonar-gate, build, both legs, pack and the local-feed handshake `success`, `NuGet login` and `Push to nuget.org` correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.2.0` on `5270483`, `<Version>` 1.2.0** | an annotated tag whose message is `SharpCorePDF 1.2.0`, cut on the commit whose analysis was the newest on `main`; `publish.yml` checked the equality itself before it packed anything |
| G8 — the packages install and open a document | **Yes, 2026-10-24** | all five ids resolve at `1.2.0` from `api.nuget.org/v3-flatcontainer/<id>/index.json`; an empty `net11.0` console app referencing only `SharpCorePDF` merged two corpus documents (**5 pages, 2,522 bytes, PDF 1.7, 0 warnings**), the inspector read it back with **3** outline items, and `docs/tools/validate-pdf.py` reported `qpdf check: no problems` (5 decoded streams, 0 failed); the same program on `net10.0` produced the same five pages and bytes. G8 also found the one defect this release leaves open: `BuildServiceProvider()` needs `Microsoft.Extensions.DependencyInjection`, which the registration package does not take, so the quickstart as printed did not compile — recorded under `[Unreleased]` and fixed in chapters 3 and 10 |
| G9 — the quality gate on the tagged commit | **Green on `5270483`, the tagged commit** | `ci.yml` on `5270483` passed the gate before the tag existed, and the tag's own `publish` run (`40090696127`) re-read it for the same commit — sonar-gate `success` — before it exchanged the OIDC token; see [`ADR-002`](./adr/0002-new-code-coverage-1.1.0.md) for why the coverage figure is recorded rather than re-argued per release |

The release went out on that evidence: run `40090696127` pushed all five packages, and the manual is the
`1.2.0` edition beside the `1.1.0` one — 25 chapters, 113 pages as released, built from the sources in the
tagged commit, then rebuilt once more when the G8 finding changed two chapters (the page count did not
move). The file in `docs/` stays as that release shipped it. The rebuild that moved the build to
`tools/SharpCorePDF.Manual` and added chapter 25 is the `1.3.0` edition, at 26 chapters and 118 pages.

The `1.3.0` tree states `1.3.0` / `1.3.0.0` in `src/Directory.Build.props`, carries
`## [1.3.0] - 2026-10-24` in `CHANGELOG.md`, and generates `docs/SharpCorePDF-Manual-1.3.0.pdf` — 26
chapters, 118 pages and 222 bookmarks. The gates above are asked again at its own cut, in the section that
follows.

## G1–G9 at `1.3.0` (2026-10-24)

`1.3.0` releases the fix and the manual builder, so the surface question is answered by what did *not*
change: no `PublicAPI.*.txt` file is in the release diff.

| Gate | State at `1.3.0` | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.3.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes, unchanged from `1.2.0`** | no `PublicAPI.*.txt` file is in the release diff and all five `PublicAPI.Unshipped.txt` files hold 0 entries, so the surface `1.2.0` shipped is the surface `1.3.0` ships; the fix is inside `PdfEditEngine.Pages`, and `tools/SharpCorePDF.Manual` is `IsPackable` false and referenced by nothing |
| G2 — the shipped leg | **Unchanged: both legs ship** | `lib/net10.0` and `lib/net11.0` read out of all four layer `.nupkg` files, from the Release pack before the push and again from the packed files `publish.yml` built |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.3.0] - 2026-10-24`, written in the same commit as the bump, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the same summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Still partly** | no `.snupkg` is packed and nothing is code-signed, exactly as at `1.1.0` and `1.2.0` |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | neither the policy nor the secret was touched and `publish.yml` is unchanged in this release; the same subject list published all five ids, each answer a `201 Created` rather than a `403` |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-10-24 — `publish: false`, run `40122580163`** | dispatched on `main` after `ci.yml` (`40122260761`) finished on `71907b0`, because `sonar-gate` refuses a commit `main` has not analysed; sonar-gate, build, both test legs, pack, the package checks and the local-feed handshake `success`, `NuGet login` and `Push to nuget.org` correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.3.0` on `71907b0`, `<Version>` 1.3.0** | an annotated tag whose message is `SharpCorePDF 1.3.0`, cut on the commit whose analysis was the newest on `main`; `publish.yml` re-checked the equality itself before it packed anything |
| G8 — the packages install and open a document | **Yes, 2026-10-24** | all five ids serve `1.3.0` from `api.nuget.org/v3-flatcontainer/<id>/1.3.0/<id>.1.3.0.nupkg`; an empty `net10.0` console app referencing `SharpCorePDF` `1.3.0` and `Microsoft.Extensions.DependencyInjection` compiled Chapter 3's quickstart as printed — three inputs written with Chapter 12's builder, merged into `merged.pdf` — and printed **6 pages, 2,741 bytes**, `Primary source: cover.pdf`; PyMuPDF read the file back as PDF 1.7, 6 pages, producer `SharpCorePDF 1.3.0`, page 1 `cover 1`, page 6 `appendix 2`. `qpdf` is not installed on this machine, so the `qpdf check` of the `1.2.0` run was not repeated |
| G9 — the quality gate on the tagged commit | **Green on `71907b0`, the tagged commit** | `ci.yml` (`40122260761`) passed the gate for `71907b0`; the dry run's sonar-gate job read *"The quality gate is OK for `71907b0a822…`, with 6 conditions and coverage among them"*; the tag's own run (`40122804986`) read it again for the same commit before it exchanged the OIDC token |

The release went out on that evidence: run `40122804986` pushed all five packages — five `201 Created` — from
tag `v1.3.0` on `71907b0`. The manual beside it is the `1.3.0` edition, 26 chapters, 118 pages and 222
bookmarks, and it is the first edition the library generated itself: `docs/SharpCorePDF-Manual-1.2.0.pdf` and
`docs/SharpCorePDF-Manual-1.1.0.pdf` stay as those releases shipped them.

## G1–G9 at `1.4.0` (2026-11-04)

`1.4.0` is the first release since `1.1.0` whose surface grows, so the surface question is answered by what
did change rather than by what did not: two enum members left `PublicAPI.Unshipped.txt` for
`PublicAPI.Shipped.txt` in the release commit, and nothing shipped was removed or retyped.

| Gate | State at `1.4.0` | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.4.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes — the growth is two enum members, both declared** | `a2dff15` moves `PdfWarningKind.FormFieldDepthExceeded = 65` and `PdfSignatureProblemKind.FormFieldTreeTooDeep = 13` from `SharpCorePDF.Domain/PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt`, and all five `PublicAPI.Unshipped.txt` files hold 0 entries again; no shipped entry was removed or retyped, so the surface `1.3.0` shipped is a subset of this one; RS0016 and RS0017 are build errors, and the Release build that packed the release was clean |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack` of the release tree produced five `1.4.0` packages before the push, and `publish.yml` read `lib/net10.0` and `lib/net11.0` out of all four layer `.nupkg` files it built |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.4.0] - 2026-11-04`, written in the same commit as the bump, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the same summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Still partly** | no `.snupkg` is packed and nothing is code-signed, exactly as at `1.1.0`, `1.2.0` and `1.3.0` |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | neither the policy nor the secret was touched and `publish.yml` is unchanged in this release; the same subject list published all five ids, each answer a `201 Created` rather than a `403` |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-11-04 — `publish: false`, run `41843140247`** | dispatched on `main` after `ci.yml` (`41842529851`) finished on `a2dff15`; sonar-gate, build, both test legs, pack, the package checks and the local-feed handshake `success`, `NuGet login` and `Push to nuget.org` correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.4.0` on `a2dff15`, `<Version>` 1.4.0** | an annotated tag whose message is `SharpCorePDF 1.4.0`, cut on the commit the dry run answered for; `publish.yml` re-checked the equality itself before it packed anything |
| G8 — the packages install and open a document | **Yes, 2026-11-04** | all five ids serve `1.4.0` from `api.nuget.org/v3-flatcontainer/<id>/index.json`, read after the index caught up; an empty `net10.0` console app referencing `SharpCorePDF` `1.4.0` and `Microsoft.Extensions.DependencyInjection` built it — three inputs written with the builder, merged into `merged.pdf` — and printed **4 pages, 2,096 bytes, 0 warnings**, `Primary source: cover.pdf`; the inspector read it back as **4 pages, PDF 1.7, not encrypted**, producer `SharpCorePDF 1.4.0`, and the hardened `ReadPageDetailAsync` returned page 1 at 595.28 × 841.89 pt with 0 images and 0 warnings. `qpdf` is not installed on this machine, so the `qpdf check` of the `1.2.0` run is not repeated |
| G9 — the quality gate on the tagged commit | **Green on `a2dff15`, the tagged commit** | `ci.yml` (`41842529851`) passed the gate for `a2dff15`; the dry run's sonar-gate job read it again for the same commit; the tag's own run (`41843545643`) read it once more before it exchanged the OIDC token |

The release went out on that evidence: run `41843545643` pushed all five packages — five `201 Created` — from
tag `v1.4.0` on `a2dff15`. The manual beside it is the `1.4.0` edition, 26 chapters, 119 pages and 222
bookmarks, built from the tagged sources with `tools/SharpCorePDF.Manual`; the `1.3.0`, `1.2.0` and `1.1.0`
editions stay as those releases shipped them.






## `1.5.0` (2026-11-06, tagged and published)

The parity work of 2026-11-06 closed every open row of `docs/parity.md` — no `Partial`, no `Planned` — and
this is the first surface growth since `1.4.0`: a reusable layout session, a row-band reading order and
colour-space painting. The scan pass lowered allocations and both extraction rows, and the packages now
declare trim and Native AOT compatibility.

What shipped is in the tree as the tag names it:

| Gate | State at `1.5.0` | Evidence |
| --- | --- | --- |
| G1 — the surface | **Sixteen entries, moved into `PublicAPI.Shipped.txt` in the release commit** | four canvas calls (`PdfPageCanvas.SetFillColor`/`SetStrokeColor`/`FillPath`/`StrokePath`), nine in `Domain` (the `IPdfLayoutSession` type, its six members and `IPdfLayoutReader.OpenAsync`, beside `PdfReadingOrderStrategy.RowBands`), two in `Application` and one in `Infrastructure` (the `OpenAsync` each reader gained); nothing shipped was removed or retyped, so the shipped surface is a subset. RS0016 holds because each entry is declared; the move into `Shipped.txt` happens in the release commit, as it did at `1.4.0` |
| G3 — notes | **Written** | `CHANGELOG.md` holds `## [1.5.0] - 2026-11-06`, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the 1.5.0 summary |
| G9 — quality gate | **Green on the working tree** | 2204 tests on both legs (net10.0 and net11.0), the `Release` build clean, `validate-pdf.py` clean on the fixtures, mutation recorded per touched file (`PdfTextScanner` 59.12 %, `WordExtractor` 80.16 % after the string pass, `PdfObjectParser.Streams` + `PdfFilters.Predictors` 80.58 %, `DerEncoding` 70.51 % after the tag/length tests, `PdfPageContentReader.Glyphs` 23.81 %, `SimdByteScan` 46.24 %, each with the survivors read) |
| Native AOT and trimming | **Claimed and proven** | every package sets `IsTrimmable`/`IsAotCompatible` and builds clean under the trim, AOT and single-file analyzers; `examples/SharpCorePDF.AotSmoke` publishes with `PublishAot` and runs — win-x64 locally (3.3 MB binary, `aot=True`, exit 0) and linux-x64 in the `native-aot` job of `ci.yml`; the configuration-binding overload carries `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`, and `docs/aot.md` records the proof |
| parity | **No open row** | `docs/parity.md` reports 7 `Evidenced`, 9 `Met`, 5 out of scope, 0 `Partial`/`Planned` |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.5.0` adds a version to an id the project owns |
| G2 — the shipped leg | **Unchanged: both legs ship** | `lib/net10.0` and `lib/net11.0` in every package; narrowing stays on the backlog |
| G4 — symbols and reproducible binaries | **Still partly** | no `.snupkg` is packed and nothing is code-signed, as at every earlier release; `<Deterministic>` is set and the compiled output is stable run to run |
| G5 — trusted publishing | **Unchanged, outside the tree** | the policy and `NUGET_USERNAME` live on nuget.org and in the repository settings; `1.5.0` needed no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-11-06 — `publish: false`, run `42273034914`** | dispatched on `main` after `ci.yml` finished on `a6aec60`; sonar-gate and publish both `success`, the push steps correctly skipped |
| G7 — the tag equals `<Version>` | **Yes — `v1.5.0` on `a6aec60`, `<Version>` 1.5.0** | an annotated tag whose message is `SharpCorePDF 1.5.0`, on the commit whose analysis was the newest on `main` |
| G8 — the packages install | **Yes, 2026-11-06 — the feed serves 1.5.0 and an install works** | all five ids are listed at 1.5.0 by `v3-flatcontainer` and `registration5-semver1`; a clean `net10.0` console app that referenced `SharpCorePDF 1.5.0` authored two pages, merged them and read them back (`pages=2 bytes=1348`, `G8: ok`, exit 0). It needs `Microsoft.Extensions.DependencyInjection` for `BuildServiceProvider()`, the same finding `1.2.0`'s G8 recorded and the quickstart states |
| G9 — the quality gate on the tagged commit | **Green on `a6aec60`** | `ci.yml` run `42271813308`: sonar token, build/test/analyse, **Tests on arm64** and **Native AOT smoke** all `success` — the arm64 leg is the first execution of the AdvSimd kernel and the linux-arm64 AOT proof |

The manual beside the packages is the `1.5.0` edition: 26 chapters, **120 pages and 226 bookmarks**, built
from the tagged tree with `tools/SharpCorePDF.Manual` and checked by its own verifier (`check : ok`); the
`1.4.0`, `1.3.0`, `1.2.0` and `1.1.0` editions stay as those releases shipped them.

A review after the release corrected three statements in the manual sources — Chapter 1 now names reading
and trust among the questions the library answers, Chapter 15 states that colour-space selection arrived in
`1.5.0` rather than with the rest of the drawing surface, and Chapter 21 no longer says a session walks the
pages once per question, because it keeps the glyphs of its two most recent ranges — and added a
**Native AOT and trimming** section to Chapter 3 with the publish command, the registration an AOT
application uses and the one member outside the claim. The edition committed after the tag carries those
changes (**121 pages, 227 bookmarks**); the file in the tag is what `1.5.0` shipped.

What remains open, and is not a gate this record can close from here:

1. **The `quickstart.md` run (T104).** Follow the quickstart on the version to be shipped in a clean
   directory and record what it prints; the install half of G8 is done above.
2. **`qpdf` on the machine.** Still not installed here, so the `1.2.0` `qpdf check` was not repeated;
   `docs/tools/validate-pdf.py` drives it and would restore that step.
3. **`G4`.** No symbol package and no code signing, unchanged since `1.0.0`.
4. **The corpus population.** Seventeen documents now cover the shapes the scoreboard named — two web
   samples, a rasterised scan and a broken XFA — but a random web slice and a captured scan remain
   collection work rather than engineering.

## `1.7.0` (2026-11-14, tagged and published)

This version adds a stationery plan: a background template per page range, with a default for the pages no
assignment covers, recorded as the underlay form XObject the editor already writes.

| Gate | State at `1.7.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G1 — the surface | **Moved into `PublicAPI.Shipped.txt`** | 52 entries: `PdfStationery`, `PdfStationeryAssignment`, `PdfStationeryOperation`, `PdfEditOperationKind.ApplyStationery = 25` and `PdfEditPlan.ApplyStationery`. `RS0016` is a build error, and the snapshot test passes after the move |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack` produced five `1.7.0` packages; `SharpCorePDF.Domain`, `.Application` and `.Infrastructure` carry `lib/net10.0` and `lib/net11.0` |
| G3 — notes | **Written** | `CHANGELOG.md` holds `## [1.7.0] - 2026-11-14`, and `[Unreleased]` is empty again |
| G9 — quality gate on the tree | **Green on `5ddd935`, the tagged commit** | `ci.yml` run `43597713484`: token check, build/test/analyse, **Tests on arm64** and **Native AOT smoke** all `success`; locally `dotnet test` **1185 passed, 0 failed** on each leg |
| G4 — symbols and reproducible binaries | **Yes, 2026-11-14** | `.snupkg` is packed for all five packages and pushed to nuget.org's symbol server; `docs/tools/verify-reproducible.ps1` (the `reproducible` CI job) packs the same commit twice and compares every entry. Code signing is still not done, which the gate treats as "as appropriate" |
| G5 — trusted publishing | **Unchanged, outside the tree** | the `1.6.0` policy needed no new subject |
| G6 — a dry run on the commit to be tagged | **Not run separately** | the tag push was the publish run; `publish.yml` gates it on the SonarCloud verdict for the commit, which was green |
| G7 — the tag equals `<Version>` | **Yes — `v1.7.0` on `5ddd935`, `<Version>` 1.7.0** | the tag names the commit whose analysis was the newest on `main` |
| G8 — the packages reach the feed | **Yes, 2026-11-14 — `publish.yml` run `43598175378` pushed all five** | five `PUT …/api/v2/package` answered "Your package was pushed", one per id: `SharpCorePDF`, `.Domain`, `.Application`, `.Infrastructure` and `.DependencyInjection` at `1.7.0`; the `v3-flatcontainer` index catches up one id at a time while NuGet validates each package |

What is deliberately not in this version, and is tracked rather than implied:

- **#11 — P4, one-call diagnostics.** The roadmap intake schedules it for `1.7.0`; the stationery work took
  the number, and P4 is still blocked on the truncated roadmap text (Q1 in
  `specs/005-roadmap-intake/plan.md`).
- **#10 — P5, PDF/A-2u/-3u/-4.** Still a decision gate with a veraPDF evidence path to agree.
- **#13 — the parity row 22 fixture.** Write `PdfContentFixtures.Fonts()` to disk for the external validator.
- **#12 — G4.** A symbol package and a reproducible-build comparison.

The acceptance criteria of #6 are pinned one test each in
`tests/SharpCorePDF.Tests/PdfDocumentEditorTests.StationeryAcceptance.cs`; the external `pikepdf`/`qpdf` run on
the `stationery` example reported `qpdf check: no problems`, three pages, the three page sizes unchanged and
`3` form XObjects with `0` image XObjects. The scoped Stryker run over `PdfStationery.cs` scored **100 %**.

## G1–G9 at `1.8.0` (prepared, 2026-11-14)

This version writes what the tree had gathered since `1.7.0`: the one-call diagnostics report (P4), PDF/A-4
(ISO 19005-4), and the symbol packages with the reproducible-build comparison (G4). The tree is ready to tag;
the tag and the push are the owner's step, and the rows below say which gates are checked and which are not yet.

| Gate | State at `1.8.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.8.0` adds a version to ids the project already owns |
| G1 — the surface | **Moved into `PublicAPI.Shipped.txt`** | the diagnostics surface (`IPdfDiagnoser`, `PdfDiagnosticsReport`, `PdfDiagnoserService`) and `PdfAProfile.PdfA4` were the `[Unreleased]` additions; 23 Domain and 3 Application entries moved, `PublicAPI.Unshipped.txt` is back to `#nullable enable`, and `RS0016`/`RS0017` are build errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack` produces five `1.8.0` packages; the three layer packages carry `lib/net10.0` and `lib/net11.0` |
| G3 — notes | **Written** | `CHANGELOG.md` holds `## [1.8.0] - 2026-11-14`, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the same summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes, 2026-11-14** | every `dotnet pack` writes a `.snupkg`, `publish.yml` pushes both, and the `reproducible` CI job packs the same commit twice and compares every entry; code signing is still not done |
| G6 — a dry run on the commit to be tagged | **Not run yet** | the owner's step, after `ci.yml` and `compliance.yml` finish on the commit to be tagged |
| G9 — quality gate | **Green on the tree** | `dotnet build -c Release` → 0 warnings, 0 errors; `dotnet test` **1229 passed, 0 failed** on each leg (`net10.0` and `net11.0`) |
| G7 — the tag equals `<Version>` | **Not yet** | `<Version>` is 1.8.0; `v1.8.0` is the tag the owner pushes on the commit this section will name |
| G8 — the packages reach the feed | **Not yet** | the tag push runs `publish.yml`; the five `PUT …/api/v2/package` answers are the evidence, and they do not exist until it runs |

The manual is the `1.8.0` edition: `docs/SharpCorePDF-Manual-1.8.0.pdf`, 27 chapters, 125 pages, 236 bookmarks,
built by `tools/SharpCorePDF.Manual` from the same sources (`check: ok`).

What is deliberately not in this version, and is tracked rather than implied:

- **P5 — PDF/A-2u/-3u and -4f/-4u.** Still a decision gate with a veraPDF evidence path to agree (issue #10).
- **The image filters the reader passes through** — `DCTDecode`, `JPXDecode`, `JBIG2Decode`,
  `CCITTFaxDecode` and `RunLengthDecode` — remain `ImageFilterUnsupported`, the limit parity row 14 states.

## Since `1.8.0` was prepared (2026-11-16)

`1.8.0` is still not tagged — `v1.7.0` is the newest tag on `origin`, and the feed ends at `1.7.0` — and `main`
has gained changes the `1.8.0` section above does not describe. Tagging the tree as it stands would publish
them under that number, so the owner has two choices: cut `1.8.0` at the commit the section above names, or
amend that section and the `1.8.0` changelog entry to say what the tree holds now. This record exists so the
second choice can be made on facts instead of on a memory of 14 November.

| Gate | What changed | Consequence for the tag |
| --- | --- | --- |
| G1 — the surface | `PublicAPI.Unshipped.txt` lists four members: `PdfEngineOptions.MaxDecodedStreamBytes` and `.MaxFormPaintsPerPage` (Infrastructure) and `PdfWarningKind.PdfAFeatureRepaired` and `.FormPaintLimitExceeded` (Domain); the Application, DependencyInjection and entry-point files are empty | the `1.8.0` section says `Unshipped` is back to `#nullable enable`, which is no longer true, and new members are a minor-version change under the repository's SemVer rule: the next version is `1.9.0`, not a `1.8.x` patch, unless `1.8.0` is cut at the earlier commit. Two of the four are enum members, so a caller that switches over `PdfWarningKind` without a default sees two kinds it has not met |
| G3 — notes | `CHANGELOG.md` `[Unreleased]` holds the validation checks, the security and robustness fixes, and the four image-filter decoders (run-length, CCITT, baseline and progressive JPEG) | the `1.8.0` bullet that says those filters "remain `ImageFilterUnsupported`" is wrong for any commit after the decoders landed; move `[Unreleased]` under the version heading when it is cut, with the date |
| G9 — the gate | the suite is **1,416 tests on each leg** (`net10.0` and `net11.0`), up from 1,229 | the figure in the `1.8.0` table is a record of that day, not a current claim |
| CI | `validation.yml` and `robustness.yml` are new beside `ci.yml` and `compliance.yml`; `compliance.yml` cross-validates PDF/A-4 as well | a release commit should have all four green; `robustness.yml` runs weekly and on dispatch, not on a push, so its newest run is the evidence, not the run for the commit |
| Constitution | amendment `2.0.1` (a statement of fact about Python tools in CI) is proposed and not ratified | it needs the maintainer's approval in the pull request that carries it; nothing a release depends on |

`docs/validation.md` lists what the new checks found and what is fixed, and what is still open.

## G1–G9 at `1.8.0` (cut and published, 2026-11-28)

The gates, asked of the tree `1.8.0` is cut from. `1.8.0` was prepared on 2026-11-14 and never tagged; the
work that landed since (the security and robustness pass, the validation and robustness CI, and the
RunLength, CCITT and JPEG decoders) is now folded into the `[1.8.0] - 2026-11-28` changelog entry, and
`<Version>`, `AssemblyVersion` and `FileVersion` are `1.8.0` / `1.8.0.0` in `src/Directory.Build.props`.

| Gate | State at `1.8.0` (2026-11-28) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.8.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes, for the 1.8 surface** | the diagnostics and PDF/A-4 additions moved to `PublicAPI.Shipped.txt` when `1.8.0` was prepared; the security and image work added four more public members (`PdfEngineOptions.MaxDecodedStreamBytes`, `.MaxFormPaintsPerPage`, `PdfWarningKind.PdfAFeatureRepaired`, `.FormPaintLimitExceeded`), now in `Shipped` too, so every `PublicAPI.Unshipped.txt` is back to `#nullable enable`; `RS0016`/`RS0017` are build errors and the `Release` build after the move is 0 warnings, 0 errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack` produces five `1.8.0` packages; every layer carries `lib/net10.0` and `lib/net11.0` |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.8.0] - 2026-11-28`, written over the whole tree with the `[Unreleased]` work folded in, and `PackageReleaseNotes` carries the summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes, since 2026-11-14** | every package that carries an assembly writes a `.snupkg` (the entry point, a meta-package, ships none), `publish.yml` pushes both, and the `reproducible` CI job packs the same commit twice and compares every entry; code signing is still not done |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.8.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Not run yet** | the owner's step, after `ci.yml` and `compliance.yml` finish on the commit to be tagged |
| G7 — the tag equals `<Version>` | **Not yet** | `<Version>` is `1.8.0`; `v1.8.0` is the tag the owner pushes on the commit whose analysis is the newest on `main` |
| G8 — the packages reach the feed | **Not yet** | the tag push runs `publish.yml`; the five `PUT …/api/v2/package` answers are the evidence, and they do not exist until it runs |
| G9 — the quality gate on the tree | **Green on the tree** | `dotnet build SharpCorePDF.slnx -c Release -t:Rebuild` → 0 warnings, 0 errors; `dotnet test` **1,416 passed, 0 failed** on each leg (`net10.0` and `net11.0`); a scoped Stryker run over `SignatureValidator` scored **100%** (103 killed, 0 survived, the remainder timeouts and equivalent compile errors) |

**Published 2026-11-28.** Tag `v1.8.0` on `f153efe`; `publish.yml` run `46189877248` pushed all five `.nupkg` and four `.snupkg` (201 Created, "Your package was pushed"), and the five `v3-flatcontainer` indexes read `1.8.0` for every id. The first attempt, run `46188268748`, failed on the entry point's empty `.snupkg` (400, The package does not contain any symbol (.pdb) files) because `dotnet nuget push` sends the symbol package beside each `.nupkg`; the entry point now sets `IncludeSymbols` off so it packs none, and `publish.yml` and `verify-reproducible.ps1` expect four symbol packages beside five. The G6–G8 rows above record the state before that run.

The manual is the `1.8.0` edition: `docs/SharpCorePDF-Manual-1.8.0.pdf`, 28 chapters, 129 pages, 243 bookmarks, built by
`tools/SharpCorePDF.Manual` from the same sources. Chapter 27 is the new read-side reference for the image
decoders and the bounds that make an untrusted file safe.

What the security and robustness pass changed in the read path is in `docs/validation.md`, and the parity
scorecard's row 14 now reads that `RunLengthDecode`, `CCITTFaxDecode` and `DCTDecode` yield pixels while
`JPXDecode` and `JBIG2Decode` remain pass-through.

## G1–G9 at `1.10.0` (cut and published, 2026-12-11)

This version finishes the JPEG 2000 slice `1.9.0` opened: the samples the framing described are now reconstructed
and handed back — for the reversible codestream this build ports — through the same `DecodedPixels`/`PixelFormat`
contract `DCTDecode` has used since `1.2.0`. It adds one member to a public enum,
`PdfWarningKind.ImageFilterVariantUnsupported`, so that "this codestream is in a form this build does not
reconstruct" is a different answer from damage and from an unknown filter. Nothing else on the surface changes
shape.

| Gate | State at `1.10.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.10.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes, one additive member** | `src/SharpCorePDF.Domain/PublicAPI.Unshipped.txt` gains `PdfWarningKind.ImageFilterVariantUnsupported`; no shipped member changes shape, and the enum's own remark already said the set is open and a `switch` over it must keep a `default` arm; `RS0016`/`RS0017` are build errors and the `Release` build is 0 warnings, 0 errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack .\SharpCorePDF.slnx -c Release` writes five `1.10.0` `.nupkg` and four `.snupkg` (the entry point carries no assembly, so no symbol package); every layer carries `lib/net10.0` and `lib/net11.0` |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.10.0] - 2026-12-11` — the pixels, the new warning kind, the changed damage classification and the known limits — and `PackageReleaseNotes` in `src/Directory.Build.props` carries the same summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes, mechanism unchanged since 2026-11-14** | five `.nupkg`, four `.snupkg`; the `reproducible` CI job packs the same commit twice and compares every entry; code signing is still not done |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.10.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-12-11 — `publish: false`, run `48778816538`** | dispatched on `main` at `1a9b89e`, the commit whose analysis is the newest on `main`; sonar-gate, build, both test legs, pack and the package check all `success`, and the local-feed handshake pushed all five `.nupkg` into the runner's feed, with the two nuget.org push steps correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.10.0` on `1a9b89e`, `<Version>` 1.10.0** | `<Version>`, `AssemblyVersion` and `FileVersion` are `1.10.0` / `1.10.0.0`; the tag is annotated, its message is `SharpCorePDF 1.10.0`, it was pushed on 2026-12-11, and `publish.yml` re-checks the match against `<Version>` before it packs anything |
| G8 — the packages reach the feed | **Yes, 2026-12-11 — run `48779203123` pushed all five, and an install from the feed works** | five `PUT …/api/v2/package` answered `201 Created` and "Your package was pushed", one per id at `1.10.0`, and four `PUT …/api/v2/symbolpackage` answered the same for the `.snupkg` set; the `v3-flatcontainer` indexes then read `1.10.0` for every id, one id at a time over about ten minutes, which is NuGet validating a package after accepting it. A clean `net11.0` console app that referenced `SharpCorePDF 1.10.0` restored from the feed and ran: `PdfDocumentBuilder` wrote a 940-byte `%PDF-1.7` A4 page, `IPdfInspector` read it back as 1 page with 0 warnings, the assembly reported `1.10.0.0`, and `Enum.IsDefined(PdfWarningKind.ImageFilterVariantUnsupported)` answered `True` — so the new surface is in the package and not only in the tree |
| G9 — the quality gate on the tree | **Green on the tree** | `dotnet build SharpCorePDF.slnx -c Release --no-incremental` → 0 warnings, 0 errors; `dotnet test` **1,530 passed, 0 failed, 0 skipped** on each of `net11.0` and `net10.0`; a scoped Stryker run over `Pdf/JpxSamples.cs` scored **100.00 %** (403 killed, 0 survived — `docs/mutation-testing.md`); `docs/tools/validate-jpx.py --require-openjpeg` decodes the five committed fixtures with OpenJPEG's own command and every one agrees exactly (`docs/validation.md` check 13); the Windows AOT publish is 0 warnings and `--expect-aot` prints `aot=True pages=2 chars=26 bytes=1349`, `AOT smoke: ok`, exit 0; the examples app runs all 22 examples and exits 0 |

**Published 2026-12-11.** Tag `v1.10.0` on `1a9b89e`; `publish.yml` run `48779203123` pushed all five
`.nupkg` and four `.snupkg` (`201 Created`, "Your package was pushed"), and the five `v3-flatcontainer`
indexes read `1.10.0`. It supersedes `1.9.0`, which was tagged locally on 2026-12-10 and never pushed, so
the JPX framing `1.9.0` described reaches the feed inside this version and no `1.9.0` package exists.

The manual is the `1.10.0` edition: `docs/SharpCorePDF-Manual-1.10.0.pdf`, 28 chapters, 130 pages, 244 bookmarks,
built by `tools/SharpCorePDF.Manual` from the same sources (`check: ok`). Chapter 8's table separates the two
JPEG 2000 answers without pixels from the rest, chapter 27's "What `JPXDecode` answers today" states the subset and
the three warnings, and the preface records `1.10.0`.

Every document that names the current release moved with it: the README's capability sentence, manual link and
test count, and `docs/README.md`'s edition line. The two statements that are about the feed rather than the tree
did not move with the tree and were updated once the push had happened — `docs/cloud-savings.md`'s licence
paragraph and the README's badge note — because a version on a page is a fact about the feed. The opening table
above is the `1.0.0` baseline and stays as it was written.

What is deliberately not in this version, and is tracked rather than implied:

- **The rest of JPEG 2000.** Inverse quantization, the 5/3 and 9/7 lifting steps and the RCT/ICT transform are
  `specs/006-jpx-decode/tasks.md` T014–T016. A codestream that needs them is refused with
  `ImageFilterVariantUnsupported`, which names the form rather than leaving the caller to guess.
- **`JBIG2Decode`** remains a pass-through, the other half of the limit parity row 14 names.

## G1–G9 at `1.15.0` (cut and published, 2027-01-02)

This release integrates epics #70–#72 and issues #73–#85: automatic seek-based reading for large
seekable sources and bounded full-read materialization with lazy incremental edits, streaming navigation
and report allocation reductions with the scheduled memory-budget gate, the task-oriented `PdfTasks`
facade, uniform `PdfLimitInfo` metadata on every quota refusal, package/dependency/API footprint tracking
and task-focused quickstarts. Existing 1.14.0 APIs, exception types/messages and output are preserved;
all additions are additive and move from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in this
release (Application 1, Domain 68, Infrastructure 83 entries; 152 total; all five unshipped snapshots
return to `#nullable enable`). The default `/Producer` string carries the new 1.15.0 release version;
the pinned regression tests keep the earlier explicit producer strings. The 1.15.0 tree also folds in
the SonarCloud code-quality pass: complex report-layout, PDF decoder/scanner, authoring, editing, forms,
export, signature, facade and domain validation methods were split into cohesive private helpers,
internal parameter lists were grouped into stack-only parameter records or private state objects,
repeated literals were centralized and an always-true navigation condition was removed. No public API,
layout output, pagination, link/outline or deterministic bytes changed, and the frozen published
signatures are documented per file in `src/.editorconfig` with `// NOSONAR` on the line. The version
stayed at 1.15.0 until the packages were pushed to NuGet on 2027-01-02; subsequent releases bump from there.

| Gate | State at `1.15.0` (published 2027-01-02) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.15.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes** | 152 additive entries moved from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` (Application 1, Domain 68, Infrastructure 83); all unshipped snapshots hold only `#nullable enable`; `RS0016`/`RS0017` and `TreatWarningsAsErrors` are on |
| G2 — the shipped leg | **Unchanged: both legs ship** | every layer still targets `net10.0` and `net11.0`; Release build covers both |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.15.0] - 2027-01-01`; `PackageReleaseNotes` in `src/Directory.Build.props` summarizes the facade, limit metadata, footprint/quickstarts, low-memory reading, memory budgets and validation |
| G4 — symbols and reproducible binaries | **Yes — packed and pushed by publish.yml** | five `.nupkg` and four `.snupkg` packed by the publish workflow; local `dotnet pack` measured 2,946,742 B across the `.nupkg` set and ran NuGet package validation against `PackageValidationBaselineVersion` 1.13.0 with 0 errors; `docs/tools/verify-reproducible.ps1` was not re-run after the SonarCloud folding (it had reported `5 package(s), 4 symbol package(s), every entry identical` on the pre-refactor 1.15.0 tree); no code signing |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the nuget.org policy, `NUGET_USERNAME` and `SONAR_TOKEN` live in repository settings and enabled the publish run's OIDC exchange; no secret is stored in the tree |
| G6 — a dry run on the commit to be tagged | **Publish workflow run on the tag** | run `53253766806` on tag `v1.15.0` passed the sonar-gate job and the publish job (build, both test legs, pack, package checks, NuGet login, package/symbol push); the local-feed handshake step was skipped on the tag push because `publish` was true |
| G7 — the tag equals `<Version>` | **Yes — `v1.15.0` on `ff7fee3`** | annotated tag `v1.15.0` (tag object `769f56291efabed29268920d29b6e30a44f3c4d1`) points at `ff7fee3`; `src/Directory.Build.props` states `Version` 1.15.0 and `AssemblyVersion`/`FileVersion` 1.15.0.0 |
| G8 — the packages reach the feed | **Yes, 2027-01-02 (05:26 UTC)** | publish run `53253766806` pushed all five `1.15.0` `.nupkg` files and four `.snupkg` symbol packages to nuget.org; the log reports `Your package was pushed` for every package and symbol package |
| G9 — the quality gate on the tree | **Green — local gates green, CI and SonarCloud gate passed; published** | CI run `53188411445` on `ff7fee3` succeeded (build, both test legs, coverage and SonarCloud analysis); publish run `53253766806`'s `Check the SonarCloud quality gate` job succeeded before any package was pushed; `./build.ps1 -Target Build` → 0 warnings, 0 errors; `./build.ps1 -Target Test` → **2,072 passed, 0 failed, 0 skipped** on each of `net11.0` and `net10.0` (`win-x64`); all **25** examples ran and exited 0; manual rebuilt as `docs/SharpCorePDF-Manual-1.15.0.pdf` (30 chapters, 157 pages, 285 bookmarks, verifier `check: ok`); local independent validators passed on the example output and validation corpus (qpdf/pikepdf 10.19.0, pypdf 7.4.2 strict, pdfminer.six 20260107, MuPDF 1.28.2, PDFium 5.16.0, fontTools 4.69.1/OTS 9.2.0: `validate-pdf`, `validate-text`, `validate-report-navigation`, `validate-flow-report`, `validate-report-tables`, `validate-encryption`, `validate-incremental`, `validate-signatures`, `validate-fonts`, `render-compare` with 0 solid differing pixels, and the XLSX adapter/openpyxl/dependency checks); veraPDF 1.30.4 passed every archival example output (1b/2b/2u/3b/3u/4 and their `archive-source-*` conversions) plus both signed archive examples as 3b; 5 synthesized hostile documents were all read with no fault, crash or timeout; `tools/SharpCorePDF.Measure -- --memory-budgets` passed all 16 scenarios in `check-memory-budgets.py`; `check-large-file-budgets.py --self-test` passed and the 100 MiB both-engine run passed every gate; `validate-jpx.py` passed 20 fixtures with Pillow's OpenJPEG fallback (1 subsampled fixture skipped); `jbig2dec` and `opj_decompress` are not installed on this workstation, so their strict external-decoder readings remain container/CI-only. On the final 1.15.0 tree after the SonarCloud refactoring, `dotnet build SharpCorePDF.slnx -c Release` → 0 warnings, 0 errors; the full suite → **2,072 passed, 0 failed, 0 skipped** on each of `net11.0` and `net10.0` (`win-x64`), including the report streaming memory-budget tests; all **25** examples ran and exited 0; the manual was rebuilt as `docs/SharpCorePDF-Manual-1.15.0.pdf` and verified with `check: ok`; a local SonarAnalyzer scan of `Authoring/Reports/**` found no remaining S3776/S1192/S2589 findings and only the documented S107 silences in `src/.editorconfig`/`// NOSONAR`; the external validators were not re-run because the refactoring changes no output path |

The manual for 1.15.0 is `docs/SharpCorePDF-Manual-1.15.0.pdf`, 30 chapters, 157 pages, 285 bookmarks,
rebuilt from the same Markdown sources with `tools/SharpCorePDF.Manual` and verified by its own
`check: ok`; the `1.14.0` PDF was removed from the tree as earlier editions were and stays in repository
history. The comparison refresh records the
1.15.0-engine OpenNetPDF 0.1.0 large-file head-to-head in `docs/competitive-scoreboard.md` and
`docs/measurements.md` §24 while keeping the 1.14.0 public report link as historical evidence.

## G1–G9 at `1.14.0` (cut and published, 2027-01-01)

This release integrates epic #59 (issues #60–#66) and completes #67: rich flowable report content,
styled visual report tables, report page templates/sections/closing/composition blocks, bounded-memory
streaming report rendering with links/outlines/XMP, combined parity tests, independent validation and
measurements. Existing 1.13.0 APIs and output are preserved when the new options are unused; all public
API additions are additive and move from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in the
release commit (848 Infrastructure entries, zero in the other layers), while the shipped snapshots keep
every prior line. The default `/Producer` string carries the new 1.14.0 release version; the 1.13.0
byte-hash regression test pins `SharpCorePDF 1.13.0` explicitly.

| Gate | State at `1.14.0` (published 2027-01-01) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.14.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes** | 848 additive Infrastructure entries moved from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt`; the other layers have empty unshipped snapshots; `RS0016`/`RS0017` and `TreatWarningsAsErrors` are on and the Release build is 0 warnings, 0 errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | every layer still targets `net10.0` and `net11.0`; `dotnet build .\SharpCorePDF.slnx -c Release -p:TreatWarningsAsErrors=true` succeeds for both |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.14.0] - 2027-01-01` with the #67 evidence bullet; `PackageReleaseNotes` in `src/Directory.Build.props` summarizes rich flow, visual tables, templates/composition, streaming and validation |
| G4 — symbols and reproducible binaries | **Yes** | `docs/tools/verify-reproducible.ps1` reported 5 packages and 4 symbol packages, every entry identical; `PackageValidationBaselineVersion` is `1.13.0`, the previous published baseline; no code signing |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the nuget.org policy, `NUGET_USERNAME` and `SONAR_TOKEN` live in repository settings; `publish.yml` and its OIDC permissions are unchanged |
| G6 — a dry run on the commit to be tagged | **Release PR #68 merged; scheduled release workflow ran** | reproducible pack passed locally; `Release 1.14.0` PR #68 merged on `main` and the scheduled workflow ran `publish.yml` with `publish: true` |
| G7 — the tag equals `<Version>` | **Yes — `v1.14.0` on `bb2281e`, `<Version>` 1.14.0** | remote tag list shows annotated tag `v1.14.0` dereferencing to `bb2281ed0d23549f02bb6f32976d923b4aab65e2`; `src/Directory.Build.props` states `Version` 1.14.0 and `AssemblyVersion`/`FileVersion` 1.14.0.0 |
| G8 — the packages reach the feed | **Yes, 2027-01-01 (00:57 UTC)** | the scheduled workflow published all five packages at 1.14.0; `api.nuget.org/v3-flatcontainer/<id>/index.json` reports `1.14.0` as the latest version for `SharpCorePDF` and all four layer ids |
| G9 — the quality gate on the tree | **Local gates green; main CI/Sonar gate enforced** | Release build 0 warnings, 0 errors; full suite **2,009 passed, 0 failed, 0 skipped** on each of `net10.0` and `net11.0`; combined visual parity tests added; manual rebuilt as `docs/SharpCorePDF-Manual-1.14.0.pdf` (29 chapters, 148 pages, 278 bookmarks, verifier `check: ok`) and cross-read by qpdf/pypdf strict/MuPDF; local independent validators (qpdf/pikepdf 10.19.0, pypdf 7.4.2 strict, pdfminer.six 20260107, MuPDF 1.28.2, PDFium 5.16.0, fontTools 4.69.1/OTS 9.2.0) passed on the new corpus and outputs; veraPDF 1.30.4 passed every archival example output (1b/2b/2u/3b/3u/4, 129/144/146/146/148/109 rules), both signed archive examples as 3b, and the converted `report-streaming-navigation.pdf` as 2b (144 rules); `scheduled-release.yml` waited for the CI run on the merge commit and for SonarCloud's newest `main` analysis revision to equal that merge commit with gate OK and `new_coverage` present before tagging or dispatching publish |

The manual is the `1.14.0` edition: `docs/SharpCorePDF-Manual-1.14.0.pdf`, 29 chapters, 148 pages, 278
bookmarks, built by `tools/SharpCorePDF.Manual` (`check: ok`); the `1.13.0` PDF was removed from the tree
as earlier editions were and stays in repository history. Chapter 12 covers content compression, the
forward-only streaming writer with links/outlines/XMP, and the streaming report boundary; Chapter 28
covers rich flow, styled visual tables, page templates/sections/composition blocks and streaming;
`docs/measurements.md` section 21 records the combined visual benchmarks and the directional OpenNetPDF
0.1.0 comparison. The integrated main tree later rebuilt the same `1.14.0` edition with the epic #70–#72
documentation and chapter 29 (`docs/quickstarts.md` workflow guides, 30 chapters, 157 pages, 285 bookmarks,
verifier `check: ok`); the release evidence above records the manual as it stood when `v1.14.0` was cut.

Deliberately outside this release and recorded rather than implied:

- **The report profile remains narrow.** No HTML/CSS renderer, automatic hyphenation, text wrapped around
  arbitrary floats, nested tables or shaped/bidirectional text. The rich flow/visual-table/composition
  corpus samples use standard Helvetica/Helvetica-Bold, so PDF/A-2b conversion refuses them unless the
  caller supplies embedded faces; the navigation sample converts and passes veraPDF as 2b.
- **OpenNetPDF 0.1.0 comparison is directional.** It is in-memory text-table only, embeds a full Lato font
  instead of the SharpCorePDF subset, has no visual/rich/template/streaming equivalents and required
  raised `PdfBuildOptions` limits; the exact caveats are in `docs/measurements.md` section 21. The
  public report is [`comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md`](comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md),
  and the harness's four-engine run with n/a reasons is in
  [`competitive-scoreboard.md`](competitive-scoreboard.md).

**Published 2027-01-01 00:57 UTC.** Tag `v1.14.0` names `bb2281e`; all five `v3-flatcontainer` indexes
read `1.14.0`. The comparison report above records the same-machine 1.14.0 evidence against OpenNetPDF
0.1.0 without changing the historical baselines in `docs/competitive-scoreboard.md`.

## G1–G9 at `1.13.0` (cut and published, 2026-12-31)

This version adds four additive features: optional Flate content-stream compression for authored pages
(issue #57), a forward-only bounded-memory streaming writer for fixed-position pages (issue #55), an
optional paginated report flow layout for paragraphs and simple tables (issue #58, ADR-0007) and an
opt-in seek-based lazy read path over positioned reads and a bounded page cache (issue #56, ADR-0008).
The public additions move from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in this commit —
Application 1 member, Domain 4 and Infrastructure 174 — so every `PublicAPI.Unshipped.txt` is back to
`#nullable enable`. `PackageValidationBaselineVersion` moves to `1.12.0`, the package the feed now
serves. The manual is the `1.13.0` edition: `docs/SharpCorePDF-Manual-1.13.0.pdf`, 29 chapters, 136 pages,
255 bookmarks, built by `tools/SharpCorePDF.Manual` (`check: ok`); the `1.12.0` edition was removed from the
tree as earlier editions were and stays in the repository history at the commit that shipped it.

| Gate | State at `1.13.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.13.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes** | the 179 additive entries of issues #55–#58 moved from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in this commit (Application 1, Domain 4, Infrastructure 174), so every `PublicAPI.Unshipped.txt` is back to `#nullable enable`; `RS0016`/`RS0017` are build errors and the Release build is 0 warnings, 0 errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | every layer carries `lib/net10.0` and `lib/net11.0`; `dotnet build .\SharpCorePDF.slnx -c Release -p:TreatWarningsAsErrors=true` is clean on both |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.13.0] - 2026-12-31`, written in the same commit as the bump, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes** | five `.nupkg`, four `.snupkg`; `docs/tools/verify-reproducible.ps1` packs the commit twice and compares every entry; code signing is still not done |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.13.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Not run separately** | the tag push ran directly; publish run `52970674025` passed the Sonar gate, build, both test legs, pack and the package checks before the two nuget.org push steps succeeded |
| G7 — the tag equals `<Version>` | **Yes — `v1.13.0` on `0e06885`, `<Version>` 1.13.0** | `<Version>`, `AssemblyVersion` and `FileVersion` are `1.13.0` / `1.13.0.0`; the annotated tag message is `SharpCorePDF 1.13.0`, it was pushed on 2026-12-31, and `publish.yml` re-checked the match against `<Version>` before packing |
| G8 — the packages reach the feed | **Yes, 2026-12-31 — run `52970674025` pushed all five** | five `PUT …/api/v2/package` answered `201 Created` and "Your package was pushed", one per id at `1.13.0`, and four `PUT …/api/v2/symbolpackage` answered the same for the `.snupkg` set; the five `v3-flatcontainer` indexes then read `1.13.0` as the latest version for every id, and every `…/1.13.0/<id>.1.13.0.nupkg` URL answered `200` |
| G9 — the quality gate on the tree | **Green on the tree** | `dotnet build SharpCorePDF.slnx -c Release -p:TreatWarningsAsErrors=true` → 0 warnings, 0 errors; `dotnet test SharpCorePDF.slnx` **1,807 passed, 0 failed, 0 skipped** on each of `net10.0` and `net11.0`; CI run `52970665058` uploaded the SonarCloud analysis of `0e06885` and the gate is **OK** with `new_coverage` 85.8% (floor 80), `new_duplicated_lines_density` 0.6% (max 3), `new_security_hotspots_reviewed` 100%, and reliability/security/maintainability ratings all 1; independent validation run `52970665003`, PDF/A conformance run `52970665010` and CodeQL run `52970665171` all succeeded on the same commit; `docs/measurements.md` §14 and §15 record the new measurements and local validators; veraPDF 1.30.4 passed all archival example outputs, source conversions, compressed PDF/A profiles and signed archive; fontTools 4.69.1 and OTS 9.2.0 passed the example output and corpus fonts; the manual is rebuilt as the `1.13.0` edition — 29 chapters, 136 pages, 255 bookmarks — and its own verifier reports `check: ok` |

**Published 2026-12-31.** Tag `v1.13.0` on `0e06885`; the first tag-triggered publish attempt
(`52970674025`) stopped at the Sonar gate because the newest `main` analysis was still `618b70c`, and its
rerun succeeded after CI run `52970665058` uploaded the analysis of `0e06885` (gate `OK` for
`0e068853976fd3d9dba3b75d6cf22452067879af`). The rerun pushed all five `.nupkg` and four `.snupkg`,
and the five `v3-flatcontainer` indexes read `1.13.0` for every id. The cut commit is `0e06885`; the
tag names that commit. Chapter 12 covers content-stream compression and the forward-only streaming
writer, Chapter 28 the report layout profile, Chapters 8, 10 and 11 the seek-based lazy read path, and
the preface records `1.13.0` and what it adds.

What is deliberately not in this version, and is tracked rather than implied:

- **Report layout does not target the streaming writer.** `PdfReportLayout` emits through
  `PdfDocumentBuilder`, so its output is still held in memory before `ToArray` or `SaveAsync` returns;
  very large fixed-position reports should draw through `PdfStreamingPage`.
- **Seek-based reads are opt-in and refuse encrypted documents.** The `byte[]` path remains the default
  and fallback; recovery-damaged tables fall back only when they fit `MaxSourceBytes`, and documents
  above the parser's `int` offset range are refused on the seek path.
- **The PDF/A preflight limits recorded at `1.12.0` and the image-reader limits recorded at `1.11.0`**
  are unchanged.

## G1–G9 at `1.12.0` (cut and published, 2026-12-25)

This version brings the PDF/A preflight to agreement with the reference validator on its whole corpus.
Measured with veraPDF 1.30.4 over the pinned corpus (`bb75f4f`, 2,074 files, five profiles) on 2026-12-25:
false successes 148 → 0 and over-refusals 32 → 15, with no fault, crash or timeout (`docs/validation.md`
records the table). The clauses it reads now are the ones it never tested — the embedding requirement as the
text-showing operators state it, named resources, the output intent's profile and the `/N` of an `ICCBased`
stream, part 4's copy of the intent's or blending profile, rendering intents, overprint mode 1, device colour
in Type 3 glyph procedures, the `/CharSet` and `/CIDSet` of a subset, glyph names through the Adobe Glyph
List (the one third-party table in the tree, BSD-3-Clause, notice in `NOTICE`), the JPEG 2000 header boxes,
`ToUnicode` values of zero or a byte order mark, the syntax inside content streams, part 4's own clauses and
an embedded file's own conformance — and it refuses fewer conforming files: the whitelist each part states
takes the place of a blacklist, part 1's own limits apply, and a zero-size annotation rectangle, a Link and a
Popup need no appearance. No public member is added; one enum member,
`PdfSignatureProblemKind.TimestampTrustUnsupported`, moves from `PublicAPI.Unshipped.txt` to
`PublicAPI.Shipped.txt` in this commit. Two options that had no effect (`PdfTrustOptions.CheckTimestampTrust`
and `PdfLayoutOptions.IncludeImages`) now default to `false`, which is the state the engine is in.

| Gate | State at `1.12.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.12.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes** | `PdfSignatureProblemKind.TimestampTrustUnsupported = 14` moved from `SharpCorePDF.Domain/PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in this commit, so every `PublicAPI.Unshipped.txt` is back to `#nullable enable`; `RS0016`/`RS0017` are build errors and the Release build is 0 warnings, 0 errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | every layer carries `lib/net10.0` and `lib/net11.0`; `dotnet build .\SharpCorePDF.slnx -c Release -p:TreatWarningsAsErrors=true` is clean on both |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.12.0] - 2026-12-25`, written in the same commit as the bump, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes, mechanism unchanged since 2026-11-14** | five `.nupkg`, four `.snupkg`; the `reproducible` CI job packs the same commit twice and compares every entry; code signing is still not done |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.12.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-12-25 — `publish: false`, run `51839072711`** | dispatched on `main` at `9cf7576`, the commit whose analysis is the newest on `main`; sonar-gate, build, both test legs, pack and the package check all `success`, and the local-feed handshake pushed all five `.nupkg` into the runner's feed, with the two nuget.org push steps correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.12.0` on `9cf7576`, `<Version>` 1.12.0** | `<Version>`, `AssemblyVersion` and `FileVersion` are `1.12.0` / `1.12.0.0`; the tag is annotated, its message is `SharpCorePDF 1.12.0`, it was pushed on 2026-12-25, and `publish.yml` re-checks the match against `<Version>` before it packs anything |
| G8 — the packages reach the feed | **Yes, 2026-12-25 — run `51839493224` pushed all five, and an install from the feed works** | five `PUT …/api/v2/package` answered `201 Created` and "Your package was pushed", one per id at `1.12.0`, and four `PUT …/api/v2/symbolpackage` answered the same for the `.snupkg` set; the `v3-flatcontainer` indexes then read `1.12.0` for every id, one id at a time over a few minutes, which is NuGet validating a package after accepting it. A clean `net11.0` console app that referenced `SharpCorePDF 1.12.0` restored from the feed and ran: `PdfDocumentBuilder` wrote a 907-byte `%PDF-1.7` A4 page, `PdfDocumentReader` read it back as 1 page with 0 warnings, the assemblies reported `1.12.0.0`, and `Enum.IsDefined(PdfSignatureProblemKind.TimestampTrustUnsupported)` answered `True` |
| G9 — the quality gate on the tree | **Green on the tree** | `dotnet build SharpCorePDF.slnx -c Release -p:TreatWarningsAsErrors=true` → 0 warnings, 0 errors; `dotnet test SharpCorePDF.slnx` **1,721 passed, 0 failed, 0 skipped** on each of `net10.0` and `net11.0`; the corpus measurement above was run on the tree and its report is the one `docs/validation.md` states; the manual is rebuilt as the `1.12.0` edition — 28 chapters, 130 pages, 245 bookmarks — and its own verifier reports `check: ok` |

**Published 2026-12-25.** Tag `v1.12.0` on `9cf7576`; `publish.yml` run `51839493224` pushed all five
`.nupkg` and four `.snupkg` (`201 Created`, "Your package was pushed"), and the five `v3-flatcontainer`
indexes read `1.12.0`. The cut commit is `675da3f`; the tag names `9cf7576`, one commit later, which turns
the always-true condition SonarCloud reported in `CffFont` (S2583) into an early return, so the quality
gate on `main` is green. The manual is the `1.12.0` edition: `docs/SharpCorePDF-Manual-1.12.0.pdf`,
28 chapters, 130 pages, 245 bookmarks, built by `tools/SharpCorePDF.Manual` from the same sources (`check: ok`).
Chapter 24 states the preflight's agreement with veraPDF and what it still does not read, the preface records
`1.12.0` and what it added, and the `1.11.0` edition was removed from the tree as earlier editions were and
stays in the repository history at the commit that shipped it.

What is deliberately not in this version, and is tracked rather than implied:

- **The two things the PDF/A preflight still does not read** — the Unicode value a character collection's own
  table gives a CID (a composite font whose CMap names one and states no `/ToUnicode` map is left unjudged) and
  a schema declaration's own soundness (the writer carries or drops a declaration as the packet that uses it
  needs it) — are recorded in `docs/validation.md` beside the 15 conforming corpus files the analysis still
  refuses; the veraPDF false-success ratchet stands at 0.
- **The image-reader limits `1.11.0` named** — the JBIG2 and JPEG 2000 forms that are reported as
  `ImageFilterVariantUnsupported` rather than decoded — are unchanged.

## G1–G9 at `1.11.0` (cut and published, 2026-12-15)

This version completes the image readers and the PDF/A preflight the `1.10.0` section left open: JBIG2
(`JBIG2Decode`) decodes MMR and arithmetic generic regions (templates 0-3, with and without typical
prediction), arithmetic symbol dictionaries and text regions, generic refinement, several regions composed
onto the page and `/DecodeParms /JBIG2Globals`; JPEG 2000 (`JPXDecode`) decodes the inverse 5/3 and 9/7
wavelets over every decomposition level, the inverse RCT/ICT colour transforms and the lossy path, and names
every codestream outside its subset with `PdfWarningKind.ImageFilterVariantUnsupported`; and the PDF/A
conversion checks the XObject entries, halftone transfer functions, `Separation`/`DeviceN` colorant rules,
the remaining font dictionary, CMap and TrueType encoding rules, Type 3 glyph operators, the syntax bounds of
6.1.6/6.1.13 and the page boundaries. No public member is added; one enum member,
`PdfWarningKind.ImageFilterVariantUnsupported`, moves from `PublicAPI.Unshipped.txt` to
`PublicAPI.Shipped.txt` in this commit. Two lines that start on one baseline are also read left to right
deterministically (`PdfPageContentReader.ReadingOrder`), which is what makes the manual's own heading check
stable.

| Gate | State at `1.11.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.11.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes** | `PdfWarningKind.ImageFilterVariantUnsupported = 70` moved from `SharpCorePDF.Domain/PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in this commit, so every `PublicAPI.Unshipped.txt` is back to `#nullable enable`; nothing else on the surface was added or changed shape since `1.10.0`, and `RS0016`/`RS0017` are build errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet build .\SharpCorePDF.slnx -c Release` is clean; every layer carries `lib/net10.0` and `lib/net11.0` |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.11.0] - 2026-12-15`, written in the same commit as the bump, and `PackageReleaseNotes` in `src/Directory.Build.props` carries the summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes, mechanism unchanged since 2026-11-14** | five `.nupkg`, four `.snupkg`; the `reproducible` CI job packs the same commit twice and compares every entry; code signing is still not done |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.11.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-12-15 — `publish: false`, run `49643332662`** | dispatched on `main` at `ff1a3ae`, the commit whose analysis is the newest on `main`; sonar-gate, build, both test legs, pack and the package check all `success`, and the local-feed handshake pushed all five `.nupkg` into the runner's feed, with the two nuget.org push steps correctly `skipped` |
| G7 — the tag equals `<Version>` | **Yes — `v1.11.0` on `ff1a3ae`, `<Version>` 1.11.0** | `<Version>`, `AssemblyVersion` and `FileVersion` are `1.11.0` / `1.11.0.0`; the tag is annotated, its message is `SharpCorePDF 1.11.0`, it was pushed on 2026-12-15, and `publish.yml` re-checks the match against `<Version>` before it packs anything |
| G8 — the packages reach the feed | **Yes, 2026-12-15 — run `49643772415` pushed all five, and an install from the feed works** | five `PUT …/api/v2/package` answered `201 Created` and "Your package was pushed", one per id at `1.11.0`, and four `PUT …/api/v2/symbolpackage` answered the same for the `.snupkg` set; the `v3-flatcontainer` indexes then read `1.11.0` for every id, one id at a time over about ten minutes, which is NuGet validating a package after accepting it. A clean `net11.0` console app that referenced `SharpCorePDF 1.11.0` restored from the feed and ran: `PdfDocumentBuilder` wrote a 903-byte `%PDF-1.7` A4 page, `PdfDocumentReader` read it back as 1 page with 0 warnings, the assemblies reported `1.11.0.0`, and `Enum.IsDefined(PdfWarningKind.ImageFilterVariantUnsupported)` answered `True` |
| G9 — the quality gate on the tree | **Green on the tree** | `dotnet build SharpCorePDF.slnx -c Release` → 0 warnings, 0 errors; `dotnet test SharpCorePDF.slnx` **1,660 passed, 0 failed, 0 skipped** on each of `net10.0` and `net11.0`; the scoped Stryker run over the seven PDF/A preflight files scored **100.00%** (1,262 detected, 0 survivors — `docs/mutation-testing.md`), the text line order fix is recorded there beside the JBIG2 runs, `validate-jpx.py --require-openjpeg` reads all 20 JPEG 2000 fixtures with 0 differences in the validation container and `validate-jbig2.py --require-jbig2dec` all 14 JBIG2 fixtures (`docs/validation.md` checks 13 and 14); the examples app runs all 22 examples and exits 0; the manual is rebuilt as the `1.11.0` edition — 28 chapters, 130 pages, 245 bookmarks — and its own verifier reports `check: ok` |

**Published 2026-12-15.** Tag `v1.11.0` on `ff1a3ae`; `publish.yml` run `49643772415` pushed all five
`.nupkg` and four `.snupkg` (`201 Created`, "Your package was pushed"), and the five `v3-flatcontainer`
indexes read `1.11.0`.

The manual is the `1.11.0` edition: `docs/SharpCorePDF-Manual-1.11.0.pdf`, 28 chapters, 130 pages, 245
bookmarks, built by `tools/SharpCorePDF.Manual` from the same sources (`check: ok`). Chapter 27 gained the
JBIG2 section and the JPEG 2000 subset state, chapter 24 the remaining preflight limits, and the preface
records `1.11.0`. The `1.10.0` edition was removed from the tree as earlier editions were, and stays in the
repository history at the commit that shipped it.

What is deliberately not in this version, and is tracked rather than implied:

- **The remaining PDF/A preflight limits** — the Unicode value a character collection's own table gives a CID
  (a composite font whose CMap names one and that states no `/ToUnicode` map is left unjudged) and a schema
  declaration's own soundness, which the writer carries or drops as the packet that uses it needs it — stay
  unread; `docs/validation.md` records them and the veraPDF false-success ratchet stands at 0.
- **The JBIG2 forms the decoder refuses** — Huffman-compressed symbol dictionaries and text regions,
  refinement/aggregate symbols, pattern dictionaries, halftone regions, striped pages and typical prediction
  over non-standard adaptive template pixels for template 0 — are named by `ImageFilterVariantUnsupported`,
  not decoded.
- **The JPEG 2000 forms the decoder refuses** — precincts, another progression order, a code-block style
  beyond the default, subsampled components, a non-zero image/tile origin, a second tile-part for one tile and
  a component transform over anything but three components — are named by `ImageFilterVariantUnsupported`, not
  decoded.

## G1–G9 at `1.9.0` (prepared, 2026-12-10)

This version writes what the tree gathered since `1.8.0`: the first slice of `JPXDecode` — the JP2 container
and the codestream main header, with a broken payload classified as damage rather than as an unknown filter —
and a refresh of every external package in the repository. No public member is added, so the number moves on
behaviour and on a consumer-visible dependency floor rather than on surface; the `[1.9.0]` changelog entry
states the second part per leg, because `Microsoft.Extensions.*` sits in the `Microsoft.NETCore.App` shared
framework on .NET 11 and does not on .NET 10.

| Gate | State at `1.9.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G0 — the id | **Closed** | the five ids are unchanged since `1.0.0`; `1.9.0` adds a version to ids the project already owns |
| G1 — the surface has stopped moving | **Yes, and it did not move** | every `PublicAPI.Unshipped.txt` holds zero entries (`#nullable enable` only) — the JPX parser is internal and no shipped signature changed; `RS0016`/`RS0017` are build errors and the `Release` build is 0 warnings, 0 errors |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack .\SharpCorePDF.slnx -c Release` writes five `1.9.0` `.nupkg` and four `.snupkg` (the entry point carries no assembly, so no symbol package); every layer carries `lib/net10.0` and `lib/net11.0` |
| G3 — notes a consumer can read | **Yes** | `CHANGELOG.md` holds `## [1.9.0] - 2026-12-10` — the JPX framing, the package refresh and the `S2365` decision — and `PackageReleaseNotes` in `src/Directory.Build.props` carries the same summary onto all five package pages |
| G4 — symbols and reproducible binaries | **Yes, mechanism unchanged since 2026-11-14** | five `.nupkg`, four `.snupkg`; the `reproducible` CI job packs the same commit twice and compares every entry; code signing is still not done |
| G5 — trusted publishing and `NUGET_USERNAME` | **Unchanged, outside the tree** | the policy and the secret live on nuget.org and in the repository settings; `1.9.0` needs no new subject |
| G6 — a dry run on the commit to be tagged | **Not run** | the owner's step, after `ci.yml` and `compliance.yml` finish on the commit the tag points at |
| G7 — the tag equals `<Version>` | **Yes, locally** | `<Version>`, `AssemblyVersion` and `FileVersion` are `1.9.0` / `1.9.0.0`, and `v1.9.0` is tagged on the release commit; pushing it is the owner's step |
| G8 — the packages reach the feed | **Never — the tag stayed local** | the tag push was the owner's step and it did not happen, so `publish.yml` never ran for `1.9.0`, no `PUT …/api/v2/package` exists, and the feed stayed at `1.8.0`. The tree's content, the JPX framing included, reached the feed inside `1.10.0` on 2026-12-11 |
| G9 — the quality gate on the tree | **Green on the tree** | `dotnet build SharpCorePDF.slnx -c Release --no-incremental` → 0 warnings, 0 errors; `dotnet test` **1,494 passed, 0 failed, 0 skipped** on each leg, run twice per leg and a fifth time under `dotnet-coverage collect` in the shape `ci.yml` uses; a scoped Stryker run over `Pdf/JpxCodestream.cs` scored **100.00%** (120 killed, 0 survived, 93 timeouts — `docs/mutation-testing.md`); `docs/tools/verify-reproducible.ps1` reports `5 package(s), 4 symbol package(s), every entry identical`; the Windows AOT publish is 0 warnings and `expect-aot` prints `aot=True pages=2 chars=26 bytes=1348`, `AOT smoke: ok`, exit 0; the examples app runs all 22 examples and exits 0 |

The manual is the `1.9.0` edition: `docs/SharpCorePDF-Manual-1.9.0.pdf`, 28 chapters, 130 pages, 244
bookmarks, built by `tools/SharpCorePDF.Manual` from the same sources (`check: ok`). Chapter 8's filter table
now says `JPXDecode` is recognised and framed, and chapter 27 gained the subsection that describes what
`JPXDecode` answers today.

Every document that names the current release moved with it: the README's badge note, capability sentence and
manual link, `docs/README.md`'s edition and page count, `docs/cloud-savings.md`'s feed line, the manual's
preface and the availability note of chapter 27. The sections above that name `1.8.0` are the record of that
release and were left as they were written.

What is deliberately not in this version, and is tracked rather than implied:

- **The JPX samples.** Tier-1, tier-2, the inverse 5/3 and 9/7 wavelets and the colour transform are
  `specs/006-jpx-decode/tasks.md` T012–T019; a well-formed `JPXDecode` payload is still handed back
  undecoded, which parity row 14 states.
- **`JBIG2Decode`** remains a pass-through, the other half of the limit that row names.


## `1.6.0` (2026-11-14, tagged and published)

This version is about archival evidence rather than new pages: the PDF/A output is checked by a pinned
validator on every push, read by two more implementations, and the writer gained the two level-U profiles, a
caller-supplied output intent and the `/AF` association PDF/A-3 requires. The rest of the tree carries work
that was already in review — transparency states, a font inspector, one read per source and an AOT-safe
configuration binding.

| Gate | State at `1.6.0` (in the working tree) | Evidence |
| --- | --- | --- |
| G1 — the surface | **Moved into `PublicAPI.Shipped.txt`** | 123 entries: 110 in `Domain` (`PdfOutputIntent`, `PdfAssociatedFileRelationship`, `PdfAProfile.PdfA2U`/`PdfA3U` and the rest of the new surface), 7 in `Application` and 6 in `Infrastructure`. `RS0016` is a build error, and the `Release` build after the move is clean, so nothing undeclared or unsorted slipped through |
| G2 — the shipped leg | **Unchanged: both legs ship** | `dotnet pack` produced five `1.6.0` packages, and `SharpCorePDF.Domain`, `.Application` and `.Infrastructure` each carry `lib/net10.0` and `lib/net11.0` with their XML documentation |
| G3 — notes | **Written** | `CHANGELOG.md` holds `## [1.6.0] - 2026-11-14`, including a *Not in this version* section that names the follow-ups, and `PackageReleaseNotes` carries the summary |
| G9 — quality gate on the tree | **Green on `1a533aa`, the tagged commit** | `ci.yml` run `43582110425`: token check, build/test/analyse, **Tests on arm64** and **Native AOT smoke** all `success`, and the analysis passed the gate for the commit. Locally: `dotnet build -c Release` 0 warnings 0 errors and `dotnet test` **2330 passed, 0 failed** (1165 on each leg), with new-code coverage **86.4 %** against the 80 % the gate asks for |
| G4 — symbols and reproducible binaries | **Still partly** | no `.snupkg` and no code signing, unchanged since `1.0.0` |
| G5 — trusted publishing | **Unchanged, outside the tree** | the policy and `NUGET_USERNAME` live on nuget.org and in the repository settings; `1.6.0` needed no new subject |
| G6 — a dry run on the commit to be tagged | **Yes, 2026-11-14 — `publish: false`, run `43582499540`** | dispatched on `main` at `1a533aa` after `ci.yml` and `compliance.yml` finished on it; sonar-gate, build, tests, pack and the package check all `success`, with the push steps correctly skipped |
| G7 — the tag equals `<Version>` | **Yes — `v1.6.0` on `1a533aa`, `<Version>` 1.6.0** | an annotated tag whose message is `SharpCorePDF 1.6.0`, on the commit whose analysis was the newest on `main` |
| G8 — the packages install | **Yes, 2026-11-14 — `publish.yml` run `43582707855` pushed all five, and an install from the feed works** | five `PUT …/api/v2/package` answered `201 Created` and "Your package was pushed", one per id: `SharpCorePDF`, `.Domain`, `.Application`, `.Infrastructure`, `.DependencyInjection` at `1.6.0`. The `v3-flatcontainer` index then caught up one id at a time over about fifteen minutes, which is NuGet validating a package after accepting it. A clean `net11.0` console app that referenced `SharpCorePDF 1.6.0` restored from the feed, printed `PdfA2U PdfA3U`, ran `PdfOutputIntent.Validate()` (one problem, correctly, for a profile with no `acsp`) and authored a page — `894 bytes`, `G8: ok`, exit 0 — so the new surface is in the package and not only in the tree |

The archival evidence this version adds, because that is what the release is about:

- `compliance.yml` installs veraPDF **1.30.4** unattended, writes the five profiles of an authored page and of
  the six-page `SafeWebCore.pdf`, validates each document against its own profile, then cross-checks the same
  files with Apache PDFBox preflight **3.0.8** and Ghostscript under `--strict-tools`, and uploads the
  machine-readable reports. It runs on a push, on a pull request, on a manual dispatch and once a week,
  because a validator upgrade changes the answer without this repository changing a byte.
- On 2026-11-13, locally, all **ten** documents reported `PASS` under veraPDF 1.30.4. A `2b` file judged as
  `1b` is rejected by veraPDF (`6.7.11-2`) and by PDFBox (`7.11.2`) independently, which is what makes the
  second and third implementation worth running.
- Mutation, per touched file: `PdfOutputIntent` **100.00 %**; the new regions of `PdfEditEngine.Document`
  **20 killed, 0 with no coverage**, with three survivors that are equivalent or reachable only through a
  malformed or 33-level name tree; `PdfAProfileRules` **77.27 %** and the two option types **95.65 %**, the
  remainder being `_ => throw` messages in arms the public API cannot reach.

What the gates caught before the tag, in the order they caught it — worth recording, because it is the reason
the workflows run on every push rather than only before a release:

1. **`compliance.yml` failed on its first run** (run `43581649868`, 23 s): the install step removed the
   IzPack lock file from `$TMPDIR`, and the runner does not export it while the script runs under
   `set -u` — `TMPDIR: unbound variable`. Fixed in `fe48db4` by defaulting it (`${TMPDIR:-/tmp}`).
2. **The quality gate failed on new code** (run `43581743263`): `new_security_rating` was 3 against a
   threshold of 1, from two `githubactions:S6506` findings — both `curl` calls in `compliance.yml` fetched
   over HTTPS without restricting the protocol. Fixed in `1a533aa` with
   `--proto '=https' --proto-redir '=https' --tlsv1.2`. Coverage (`86.4 %`), duplication (`0.7 %`) and the
   reliability rating were already inside the gate, so the release was never blocked by the code itself.

Both fixes are in the tagged commit, and both runs are green on it (`ci.yml` `43582110425`,
`compliance.yml` `43582110459`).
