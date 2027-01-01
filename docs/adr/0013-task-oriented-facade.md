# 0013. Task-oriented facade placement and scope

- **Status:** Accepted
- **Recorded:** 2027-01-01

## Context

Epic #72 asks for a small API for the original production workflow: merge up to roughly 100 PDFs per
session and put a cover page with a logo in front of them. SharpCorePDF already offers a layered,
dependency-injection-first API (`MergePlan`, `IPdfMerger`, `IPdfInspector`, `IPdfContentReader`,
`PdfReportLayout`), but a caller who only wants that workflow has to assemble several services, a plan,
an authoring builder for the cover, and the low-memory reader option.

The facade must not fork into a second PDF engine or drift from the layered API, must keep the existing
five package IDs and public API backwards compatible, and must not add a runtime dependency (issue #82).
The placement also has to fit the packaging decision in #83: `SharpCorePDF.Infrastructure` is already
the package with no `Microsoft.Extensions.*` dependency, and the `SharpCorePDF` meta package already
composes all four layers.

## Decision

Add an additive static facade in the `SharpCorePDF.Infrastructure` assembly under the
`SharpCorePDF.Facade` namespace:

- `PdfTasks` exposes merge (files or content sources, file/stream/byte destinations, async and sync
  path entry points, optional `PdfCoverPage`), inspect (file/stream/source, async and sync file),
  selected-page text (file/stream/source), and bounded-memory streaming report rendering
  (`RenderReportAsync`, `RenderReportToFileAsync`).
- `PdfCoverPage` describes the generated cover (title, subtitle, body, logo path or bytes, page size and
  metadata). It is rendered by the existing `PdfDocumentBuilder` with standard Helvetica faces, then
  merged as the first source through the existing `PdfMergerService` and `PdfMergeEngine`.
- `PdfFacadeOptions` carries explicit limits (`MaxFiles = 100`, `MaxTotalPages = 100_000`,
  `MaxTotalInputBytes = 2 GiB`), the underlying `PdfEngineOptions`, low-memory read default, authoring
  options and `MergeOutputOptions`. The page and byte limits are enforced by a reader wrapper while the
  existing merger reads the sources, so a refusal happens before the destination is written.
- Inspect and text reads default to the seek-based reader (`LowMemoryReads = true`) while merges keep the
  caller's engine options. An encrypted source handed to the seek-based read falls back to the
  full-read path automatically instead of surfacing the seek path's encrypted-document refusal.
- The facade throws the same exception types as the layered API for plan, source, encryption,
  cancellation and engine limits. Facade-only cumulative limits throw `InvalidOperationException` with
  the limit name and value; issue #84 attaches the uniform machine-readable limit metadata to them
  without changing the exception type.

No new package, assembly, namespace change to existing types, or runtime dependency is introduced. The
facade is reached by installing `SharpCorePDF` (the existing meta package) or
`SharpCorePDF.Infrastructure` (the zero-`Microsoft.Extensions` slim path).

## Rejected alternatives

- **A new `SharpCorePDF.Tasks` package.** It would raise the package count to six, add a new package
  validation baseline and a new release/publish entry, and duplicate the slim path that
  `SharpCorePDF.Infrastructure` already gives. Keeping the facade in Infrastructure delivers the same
  zero-`Microsoft.Extensions` dependency graph without another package ID.
- **Putting the facade in `SharpCorePDF.Application`.** The facade constructs the engine reader,
  merger and cover builder; the application layer has no reference to Infrastructure or a builder and
  must stay engine-agnostic.
- **Reimplementing a fast merge/cover path.** A second implementation would be a second engine to test
  and would drift on warnings, quotas, metadata and cancellation. Every facade call delegates to the
  existing services and engine.
- **Changing the defaults of `PdfEngineOptions` or `PdfStreamingWriterOptions`.** Existing callers rely
  on the current defaults; the facade's low-memory read default is scoped to the new entry points.

## Consequences

- The five package IDs, namespaces and existing public APIs are unchanged; the additions are listed in
  `SharpCorePDF.Infrastructure/PublicAPI.Unshipped.txt`.
- A merge with a logo cover is a few lines and produces the same bytes, warnings and source summaries as
  the equivalent layered plan, tested byte for byte with fixed identity.
- The generated cover uses standard fonts (Windows-1252 text) and the image formats the builder supports
  (PNG, JPEG, BMP, GIF); callers needing embedded fonts or bespoke layout use `PdfDocumentBuilder`
  directly and merge the result through either API.
- The facade is deliberately narrow: it does not replace editing, signing, PDF/A, forms, layout
  analysis or rich report authoring, all of which remain on the layered API.
