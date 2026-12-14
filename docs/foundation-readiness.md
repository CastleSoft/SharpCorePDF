# .NET Foundation readiness

The .NET Foundation's [eligibility criteria](https://github.com/dotnet-foundation/projects#eligibility-criteria)
taken seriously as a description of a healthy project, rather than as a form to fill in. This document
maps every criterion to a repository artifact, names the gap where there is one, and records the
decisions only the owner can make.

`docs/release-checklist.md` is the sibling document: it gates a version of the package, this one gates
the project's public posture. `docs/foundation-application.md` is the third and the last: it holds the
gate that decides *when* an application is filed, and the answers that go into it.

## Verdict, 2026-10-17

**Eligibility: passes on paper — and since 2026-10-17 the three documents the criteria name exist at the
repository root, with a `NOTICE` beside them that states who holds the copyright and what third-party
material exists. Activity: thin, and honestly so.**

The Foundation evaluates the two separately, and its own application form says what happens in exactly
this case:

> A project that passes Eligibility but hasn't yet built Activity is onboarded at the **Seed** level
> rather than rejected, and is automatically re-evaluated each quarter — so applying early is never a
> dead end.

So an application today would not be refused; it would be filed under Seed, which is a reasonable place
for a library that has never published a package. The same form suggests, without making it a gate,
that a pre-traction project gets more value from the [Foundation Discord](https://discord.gg/dotnet-foundation)
first — because stars, forks and outside issues are what the committee reads as evidence of a community.

### The activity metrics, as anyone can read them

| Metric | Value on 2026-10-17 | Read |
| --- | --- | --- |
| Age | repository created **2026-10-15** | two days |
| Stars | 0 | — |
| Watchers / subscribers | 0 / 0 | — |
| Forks | 0 | — |
| Contributors | 1 | no outside contribution yet |
| Commits | one authored line of history plus checkpoint commits | young, and produced in bursts |
| Issues open / closed | 0 / 0 | the tracker is public but has not been used |
| Pull requests open / closed | 0 / 0 | — |
| Releases | 2 tags (`v1.0.0-preview.1`, `v1.0.0`), **5 packages at `1.0.0`** | the first stable release landed 2026-10-17, two days after the preview |
| Packages | 5 ids on nuget.org — `SharpCorePDF` plus `.Domain`, `.Application`, `.Infrastructure`, `.DependencyInjection` | the entry point exists, and the four layers still carry `1.0.0-preview.1` beside it |

None of this is a defect in the code; it is the arithmetic of a project that started two days ago. It
is also the reason an application now would be judged on intent rather than on evidence.

### Where it stands on 2026-11-14

The verdict above is the 2026-10-17 snapshot and stays as it was written. Four weeks later the second half
of it — activity — has moved, and the gap is no longer "never published a package":

| Metric | Value on 2026-11-14 | Read |
| --- | --- | --- |
| Age | repository created **2026-10-15** | thirty days |
| Commits | 107 on `main` | still a small project, but no longer a single line of history |
| Issues open / closed | 0 / 5 | the tracker is in use: an outside report (#6) became a shipped feature (#9) |
| Pull requests open / closed | 0 / 13 | every merge goes through the pull-request workflow |
| Releases | 9 tags (`v1.0.0-preview.1`, `v1.0.0`, `v1.1.0` … `v1.7.0`) | a release every few days, each with notes and a gate record |
| Packages | 5 ids on nuget.org, at `1.7.0` | the entry point and the four layers move together |
| Stars / watches / forks | 0 / 0 / 0 | unchanged, and the honest read of "activity" for a Foundation application |

The three documents still exist, and now so does `docs/release-checklist.md`'s per-version record through
`1.7.0`. On 2026-11-14 what was still missing was two settings and one outside commit: **GitHub Discussions**,
**private vulnerability reporting**, and a commit from someone other than the owner. Verified 2026-12-14:
GitHub Discussions and private vulnerability reporting are enabled, as are Dependabot alerts and security
updates; issue #6 (enijburg) and merged pull requests #32 and #37 (CastleSoft, 17 commits) supply the outside
contribution. A stable release has not aged ninety days yet — `1.0.0` landed 2026-10-17, so it reaches that
mark on 2027-01-15.

## Eligibility criteria, one row each

### Open

| Criterion | State | Where it lives or what closes it |
| --- | --- | --- |
| Permissive OSI licence (MIT, Apache 2.0, BSD) | **Met** — MIT | `LICENSE`, and `PackageLicenseExpression=MIT` in `src/Directory.Build.props` |
| Dual licensing permitted | n/a — nothing to dual-license | — |
| Mandatory dependencies under a permissive licence | **Met** — Domain has no third-party code; `Microsoft.Extensions.*` is MIT | the four `.csproj` files |
| Committers bound by a CLA | **No** — none exists | the Foundation configures the CLA bot after acceptance; nothing to do now |
| Copyright ownership clearly defined and documented | **Met** — `LICENSE` names "Copyright (c) 2026 MPCoreDeveloper", `NOTICE` (2026-10-17) states it in one page together with what third-party material exists (no source code; three `Microsoft.Extensions.*` packages in DependencyInjection only; fixtures generated by `docs/tools/make-fixtures.py`) and what the name is not | `LICENSE`, `NOTICE` |

### Quality

| Criterion | State | Where it lives or what closes it |
| --- | --- | --- |
| Open and honest about the quality of its code | **Met** | `docs/measurements.md` records measured numbers *and* what they do not prove; README lists what the library refuses to do |
| Public issue tracker where a defect's status is obtainable | **Met** — Issues enabled | `github.com/MPCoreDeveloper/SharpCorePDF/issues` |
| High priority on producing secure software | **Met** — no third-party runtime dependency in Domain, no network, no logging, secrets used once and never stored; `.github/dependabot.yml` schedules version updates, Dependabot alerts and security updates are enabled, and `.github/workflows/codeql.yml` runs `security-extended` analysis (verified 2026-12-14) | `SECURITY.md`, `.github/dependabot.yml`, `.github/workflows/codeql.yml`, repository security settings |
| Published Security Policy | **Met** — `SECURITY.md`, 2026-10-17 | scope, two private channels, a 7-day acknowledgement and a safe-harbour paragraph. Private vulnerability reporting is enabled (verified 2026-12-14), so the first channel resolves |

### Community

| Criterion | State | Where it lives or what closes it |
| --- | --- | --- |
| Home page with status and purpose | **Met** — the repository description states purpose in one sentence, and the README is the page: status, install, measured numbers | README, plus the GitHub repository description. `homepage` is still empty, which costs nothing |
| Welcomes contributions and embraces diversity | **Met** — `CONTRIBUTING.md` invites them explicitly and says what a change must clear; `CODE_OF_CONDUCT.md` says who is welcome | `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`. The Code of Conduct carries the diversity clause verbatim |
| Grants more rights to contributors who add value | **Met** — the ladder is published (contributor → triage → reviewer → committer, with the evidence each step needs) | `CONTRIBUTING.md`. CastleSoft's merged pull requests #32 and #37 (17 commits) are the first outside contribution; nobody has climbed the ladder yet |
| Public communication channel | **Met** — GitHub Discussions is enabled (verified 2026-12-14); no chat, no mailing list | GitHub Discussions |
| Adheres to and enforces the Foundation Code of Conduct | **Met** — Contributor Covenant 2.1, and an enforcement section with two private channels and a stated response time | `CODE_OF_CONDUCT.md`. The enforcement paragraph is the part that counts, and it names GitHub's abuse reporting for a report *about* the maintainer |
| Public documentation location | **Met** | README, `examples/README.md`, `docs/`. Note that the planning notes are gitignored, so the planning chain is *not* part of the public documentation and cannot be cited as one |

## The technical checklist in the application form

Section 5 of the [application](https://github.com/dotnet-foundation/projects/issues/new?template=application.yml)
is a checklist rather than a set of questions, and it is worth reading as a release bar of its own.
The entries that apply here, with this repository's answer:

| Item from the form | State | Notes |
| --- | --- | --- |
| reproducible build settings in its toolchain | **Partly** | `<Deterministic>true</Deterministic>` is set; nobody has compared two builds on two machines |
| uses Source Link | **Yes** | `RepositoryUrl` is set and every package that carries an assembly ships a `.snupkg` (since 1.8.0), pushed by `publish.yml` to nuget.org's symbol server; `ContinuousIntegrationBuild` is on in CI |
| embedded PDBs, or symbol packages published to NuGet | **Symbol packages published** (not embedded PDBs) | `IncludeSymbols` and `SymbolPackageFormat=snupkg` in `src/Directory.Build.props`; `dotnet pack` writes four `.snupkg` beside five `.nupkg` (the entry point has no assemblies), and `publish.yml` pushes them. Symbols are not code-signed |
| code signs its artifacts as appropriate | **No** | no Authenticode or strong-name signing; the Foundation treats this as "as appropriate" |
| the project organization has 2FA enabled | **Owner's to confirm** | the owner account is a **User**, not an Organization, and it stays one (decided 2026-10-17), so there is no organization-wide switch: the item resolves to the account's own 2FA setting. This document does not read that setting and does not claim it |
| mandatory dependencies under a permissive licence | **Met** | no runtime third-party code in Domain; `Microsoft.Extensions.*` (MIT) only in DependencyInjection |
| committers bound by a CLA | **Willing** | no CLA today; `CONTRIBUTING.md` states inbound = outbound and that a CLA would be announced before it applies |
| copyright ownership clearly defined and documented | **Met** — `NOTICE`, 2026-10-17 | `LICENSE` + `NOTICE`: copyright holder, no third-party source code, the licence of the three runtime dependencies, and the non-affiliation statement about the name |
| public issue tracker | **Met** | Issues enabled |
| published Security Policy | **Met** | `SECURITY.md`, 2026-10-17 |
| home page describing status and purpose | **Met** | README; the repository description states the purpose in one sentence |
| public communication channel | **Met** | GitHub Discussions enabled (verified 2026-12-14) |
| public location to review and contribute documentation | **Met** | README, `examples/`, `docs/` |

## The five decisions only the owner can make

Two of the five were answered on 2026-10-17 and are recorded here as decisions rather than as notes. The
three that remain are the ones that need a legal answer or a person's signature.

1. **The package id** — **answered 2026-10-17: it stays, and `SharpCorePDF` itself is claimed first.**
   The transposition away from `PdfSharpCore` is real, and the response is not to rename but to publish the
   product's name as an entry point: `SharpCorePDF` is a meta-package that depends on the four layers, so a
   consumer types the name they already know instead of working out which of four layer names a merge
   needs. `NOTICE` states the non-affiliation in one paragraph; `docs/release-checklist.md` G0 holds the
   reasoning and the two consequences for the first push.
2. **Contribution model or Assignment model** — the Foundation offers both. Assignment transfers
   ownership of the project's intellectual property and grants a licence back; contribution keeps the
   copyright and grants the Foundation a broad licence. The second is what most libraries assume, but it
   is a decision, not a formality.
3. **Trademarks: Licensed or Disclaimed** — the CLA defaults to *Licensed*: the project keeps the
   trademark and licenses the Foundation to use it. A name that resembles another product's makes this
   conversation longer whichever option is chosen.
4. **The signatories** — the top one to five contributors, with contact addresses, because the CLA goes
   out through DocuSign. Today that list has one name on it.
5. **Which account holds the project afterwards** — **answered 2026-10-17: the personal account stays.**
   An Organization would be a structure with a single member and no second public face to put behind it
   (the maintainer's other work is private), so the project is filed and administered as a User account.
   The consequence to keep in mind is that the nuget.org trusted publishing policy is owned by that
   personal account, and the bus factor in the verdict below stays at one until a second committer exists.

## The process, from the Foundation's side

1. **Application** — a public issue from the template, eight sections. Section 6 ("why are you
   applying") is the only required free-text answer.
2. **Review** — the Project Committee reads it and follows up with questions; the questionnaire then
   goes to the Board with a recommendation.
3. **Board vote** — the Board meets monthly, which is the only fixed delay in the process.
4. **CLA** — DocuSign, all signatories, with the trademark choice recorded.
5. **Onboarding** — a checklist: CLA bot, project-leader mailing list and Slack, licence moved to MIT
   (already MIT), the Code of Conduct added to the README, the project list on the Foundation site,
   project layout, README and website updates.
6. **Re-evaluation** — quarterly, which is why Seed membership is worth having rather than waiting.

## When an application is filed

The owner's decision, taken 2026-10-17: **the application is filed as soon as the eight conditions in
[`docs/foundation-application.md`](foundation-application.md) are all true** — not before, and not "someday".
That document holds the checklist, the state of each condition, and the answers to the form, so that filing
costs an hour rather than a week of reconstruction.

As of 2026-12-14 the picture is: the three documents exist; the five ids are published, and Dependabot
alerts and security updates, GitHub Discussions and private vulnerability reporting are enabled; merged
pull requests #32 and #37 from CastleSoft (17 commits) and issue #6 from enijburg supply the outside
contribution. The package id and account shape were decided on 2026-10-17; the CLA, the three remaining
owner decisions and the 90-day mark (`1.0.0` reaches it on 2027-01-15) are what remain before filing.

## What to do now, in the order that also serves the release

None of the following is speculative work for an application. Every item is something the first consumer
needs whether or not an application is ever filed:

1. **`CHANGELOG.md`** — **done, 2026-10-17.** Keep a Changelog format, an `[Unreleased]` entry that states
   what the tree contains and what it deliberately does not, and the honest opening that no version has
   been published. It is G3 in `docs/release-checklist.md`, and from here it is kept current in the commit
   that bumps `<Version>`.
2. **`SECURITY.md`** — **done, 2026-10-17.** Scope, two private channels (no address to publish), a 7-day
   acknowledgement, and a safe-harbour paragraph, because a project that parses untrusted bytes should say
   what it wants reported.
3. **`CODE_OF_CONDUCT.md`** — **done, 2026-10-17.** Contributor Covenant 2.1 verbatim, with the
   `[INSERT CONTACT METHOD]` replaced by two real channels: the criterion is "adheres to, *and enforces*",
   and an unenforceable contact line is where most projects fail it.
4. **`CONTRIBUTING.md`** — **done, 2026-10-17.** The two SDKs and the per-framework test invocations, the
   bar a change clears (a test that fails when reverted, the API snapshot in the same commit, zero
   warnings), and the published ladder from contributor to committer.
5. **Enable GitHub Discussions** — the cheapest public communication channel available, and the one a
   NuGet consumer already has an account for. It is condition 3, and `CONTRIBUTING.md` promises to reword
   itself on the day it happens. **Done, verified 2026-12-14:** Discussions is enabled.
6. **Dependabot alerts, or CodeQL** — the half of "high priority on producing secure software" that a
   document cannot supply. A policy describes the process; a scanner watches the dependencies.
   **Partly done, 2026-10-17:** `.github/dependabot.yml` schedules version updates for the NuGet packages
   and the workflow actions, with the project folders listed one by one because the updater does not read
   a `.slnx`. **CodeQL added, 2026-11-14:** `.github/workflows/codeql.yml` runs the C# extractor over the
   real Release build (both target frameworks) on every push to `main`, on pull requests, and once a week,
   and uploads SARIF to the Security tab; the `security-extended` query pack is the reason a byte parser is
   worth a second engine. **Verified 2026-12-14:** Dependabot alerts and security updates are enabled on
   the repository as well.

## What not to do

- **Do not file the application to manufacture legitimacy.** Activity is measured, and a package with
  no downloads does not become a community because an issue was opened.
- **Do not cite the planning chain.** The local planning notes are gitignored, so the PRD, the epics and
  the architecture spine are not public documentation; a reviewer who follows the links finds nothing.
- **Do not claim a differentiator without its caveat** — the README and `docs/measurements.md` already
  state what is measured and what is not, and that habit is itself one of the criteria ("open and
  honest about the quality of its code").


