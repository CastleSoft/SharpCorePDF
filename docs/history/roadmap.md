# Roadmap and feature history

This is the index of the feature workstreams the repository has run, and what each one left behind. It is
the one place to look before proposing a feature: a capability may already have shipped, be half-shipped with a
named remaining slice, or be an out-of-scope non-goal.

The detailed spec, plan and task list for each workstream stay under `specs/00N-*` as the historical record —
they are frozen once the work ships, so they cost nothing to keep and everything to re-home (their paths are
cited across the ADRs, the parity scorecard and the mutation record). The **durable** decisions live in
[`docs/adr/`](../adr/), the release notes in [`CHANGELOG.md`](../../CHANGELOG.md), and the live capability
scorecard in [`docs/parity.md`](../parity.md).

## The workstreams

| Spec | What it delivered | Where it lives now | Status |
| --- | --- | --- | --- |
| [`001-pdf-content-inspection`](../../specs/001-pdf-content-inspection/spec.md) | The read side: `IPdfInspector`, `IPdfContentReader`, the read models and the payload budget. | `Domain/Ports`, `Infrastructure/PdfPageContentReader*`; manual chapters 8 and 20. | Shipped (1.0–1.1) |
| [`002-page-authoring`](../../specs/002-page-authoring/spec.md) | `PdfDocumentBuilder`, `PdfPageCanvas`, standard and embedded fonts, images, the text layouter. | `Infrastructure/Authoring`; manual chapters 12, 15, 16, 17. | Shipped (1.1) |
| [`003-pdf-platform-parity`](../../specs/003-pdf-platform-parity/spec.md) | The capability matrix against PDFsharp 6.5 / PdfPig 0.1.x, and the editing, annotations, forms and incremental-update rows. | The scorecard is [`docs/parity.md`](../parity.md); a row closes with a named test and an external command. | Shipped (1.1–1.2); scorecard maintained |
| [`004-harden-extension-conveniences`](../../specs/004-harden-extension-conveniences/spec.md) | Hardening of the extension methods and the async enumerator, and the mutation reading that forced it. | `Application/Extensions`; recorded in [`docs/mutation-testing.md`](../mutation-testing.md). | Shipped |
| [`005-roadmap-intake`](../../specs/005-roadmap-intake/plan.md) | Triage of a nine-item feedback roadmap into shipped / duplicate / missing; two gaps built (`SetAlpha`, `IPdfFontInspector`). | [`docs/roadmap-gap-analysis.md`](../roadmap-gap-analysis.md). | Shipped (1.6–1.7) |
| [`006-jpx-decode`](../../specs/006-jpx-decode/spec.md) | JPEG 2000 `JPXDecode`: framing (1.9.0), the reversible 5/3 codestream to pixels (1.10.0) and the inverse 5/3 lifting over any decomposition level (2026-12-14). | `Jpx*.cs`, [`ADR-005`](../adr/0005-image-filter-decoders.md). Remaining: inverse quantization, the 9/7 lifting, RCT/ICT, and the T013b variants. | Partial — reversible 5/3 with its wavelet shipped; lossy path open |
| [`007-jbig2-decode`](../../specs/007-jbig2-decode/spec.md) | JBIG2 `JBIG2Decode`: MMR, arithmetic templates 0–3, typical prediction; an in-repo MQ encoder for the fixtures. | `Jbig2Segments.cs`, `Jbig2ArithDecoder.cs`, [`ADR-005`](../adr/0005-image-filter-decoders.md). Remaining: symbol dictionaries, text regions, refinement, `JBIG2Globals`. | Partial — generic region shipped; symbol/text open |
| [`008-xlsx-font-metrics`](../../specs/008-xlsx-font-metrics/spec.md) | Font metrics for XLSX auto-fit: consumer-side ClosedXML adapter proof, measurement/vertical-metric record, and the SixLabors removal requirement (M1/M2). | `examples/SharpCorePDF.XlsxFontAdapter` + `examples/SharpCorePDF.XlsxOpenXmlPrototype`, [`measurements.md`](../../specs/008-xlsx-font-metrics/measurements.md), [`api-decision.md`](../../specs/008-xlsx-font-metrics/api-decision.md), [`dependencies.md`](../../specs/008-xlsx-font-metrics/dependencies.md), [`ADR-006`](../adr/0006-font-metrics-consumers.md). | Shipped as example/proof; upstream issue [#2921](https://github.com/ClosedXML/ClosedXML/issues/2921); production migration open |
| Report pipeline (issues #59–#67) | The optional paginated report layer: flow layout (1.13), bounded-memory streaming with two-pass page numbers, links/outlines/XMP, styled visual tables, rich flowable content, page templates/sections/composition blocks and combined parity/measurement evidence (1.14). | `Infrastructure/Authoring/Reports`; ADRs 0007, 0009, 0010, 0011 and 0012; manual Chapters 12 and 28; [`parity.md`](../parity.md#additive-114-report-surface); [`measurements.md`](../measurements.md) §16–§21. | Shipped (1.13–1.14) |

## When a spec is worth writing

A change leaves a durable record through an [ADR](../adr/) for an architectural decision and a `CHANGELOG.md`
entry for a release. A `specs/00N-*` workstream (spec, plan, tasks) earned its place for the large, multi-session
efforts above — a whole capability with a parity matrix behind it — and is not required for a fix, a small
addition, or a one-file decoder slice. Write one when the work spans many sessions or several layers and a
reviewer needs the design before the diff; otherwise the ADR, the tests and the changelog are the record.

## Non-goals, restated

The product boundary is [`ADR-001`](../adr/0001-pdf-platform-boundary.md): rendering, conversion, OCR,
conformance validation, a service and a CLI stay out. A proposal to add one is a change of product, not a
feature.
