# Architecture decision records

An architecture decision record (ADR) captures a decision that changes the shape of the product or
the constraints its code must respect. It records why the decision was taken, what it rules out and
what it obliges later work to prove; it does not restate the implementation.

| ADR | Status | Decision |
| --- | --- | --- |
| [0001](0001-pdf-platform-boundary.md) | Accepted | SharpCorePDF is a dependency-free PDF creation, editing and reading library, targeting capability parity with PDFsharp 6.5 and PdfPig 0.1.x while keeping rendering, conversion, OCR, conformance validation, services and CLIs outside the product. |
| [0002](0002-new-code-coverage-1.1.0.md) | Accepted | `1.1.0` ships with its new-code coverage measured at 77.76% against the 90% floor, recorded rather than waived; no test is written to move the number, and a named `1.2` task closes the gap on the parsers' refusal branches. |
| [0003](0003-per-letter-read-model.md) | Accepted | The per-letter read model (`PdfGlyph`, `PdfLetter`, `PdfRectangle`) stays a record graph in 1.x: the struct conversion was measured and raised allocations, because `PdfWord` stores its own copies. The 2.0 candidate is slices over one array plus structs, to be measured before adoption. |
| [0004](0004-buffer-model.md) | Accepted, partially superseded by ADR-007 | The document model stays one `byte[]` and `System.IO.Pipelines`/`ReadOnlySequence<byte>` are not adopted in 1.x: the read path was measured at 1.00× input and a file-backed merge at 2.04×, because the application layer reads each source once to resolve the selection and the engine reads it again. The recommendation is to hand the inspected bytes to the engine (B1), which needs a maintainer's approval before any code moves. |
| [0005](0005-image-filter-decoders.md) | Accepted | The image filters the reader passes through are decoded in-house, one release slice each: `RunLengthDecode` (done, 2026-11-14), `CCITTFaxDecode` (done, 2026-11-15), `DCTDecode` (done, 2026-11-15), `JPXDecode` (the reversible 5/3 slice done, 2026-12-11) and `JBIG2Decode` (the generic region, all four templates, done, 2026-12-13). No package reference is added, and each slice lands with an independent-decoder comparison and a scoped mutation record. |
| [0006](0006-font-metrics-consumers.md) | Accepted | Font metrics for non-PDF consumers stay in a consumer-side adapter over the shipped `PdfTypeface` API (`examples/`, non-packed): no ClosedXML or SixLabors dependency in the shipped packages, additive public API only for a demonstrated gap, and the SixLabors removal requirement is its own path (upstream ClosedXML optional backend or `DocumentFormat.OpenXml` replacement) proven by restore, publish and SBOM output. |
| [0007](0007-seek-based-lazy-reader.md) | Accepted | Add an opt-in seek-based lazy read path (`PdfEngineOptions.UseSeekBasedRead`) over a bounded 64 KiB page cache with positioned reads, budget/deadline/cancellation limits and deferred stream bodies; the `byte[]` path stays the default and fallback. Encrypted files are refused by the seek path, recovery-damaged tables fall back to the full-read path when they fit `MaxSourceBytes`, and linearized files work through the ordinary cross-reference chain. A 600 MiB padded fixture opens and inspects in 0.2 MB allocated / 7 ms with 0.3 MB live heap. |

New records use the next four-digit number and are added to this table in the same pull request. A
record is superseded, not rewritten: a later ADR states which decision replaces it and why.
