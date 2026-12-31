# 0010. Report page templates, sections and composition blocks

- **Status:** Accepted
- **Recorded:** 2026-12-31

## Context

ADR-0007 defined one header band and one footer band for every page of `PdfReportLayout`, and the flow
model held only paragraphs and text tables. ADR-0009 added the shared page surface and bounded-memory
streaming, so the same report can paint through `PdfDocumentBuilder` or `PdfStreamingDocumentWriter`.

Issue #64 asks for the page composition that a real invoice or statement needs: distinct first, odd, even
and default pages; per-template margins and bands; page backgrounds, watermarks and custom painters;
page-number formats, restarts and suppression for report-local sections; a closing/summary block that
flows after the final content; headings, horizontal rules, spacers, figures, callout panels and explicit
breaks, with keep-with-next and keep-with-previous constraints. Every feature has to render in both
backends, and all 1.13.0 report output must remain byte-identical when none of it is used.

## Decision

Add these capabilities to `SharpCorePDF.Infrastructure.Authoring.Reports` as additive public types and
members on `PdfReportLayout` and `PdfReportLayoutOptions`:

- **Page templates.** `PdfReportPageTemplate` carries optional margins, header, footer, `BackgroundPainter`
  and `WatermarkPainter`. `PdfReportLayoutOptions` gains `DefaultPageTemplate`, `FirstPageTemplate`,
  `OddPageTemplate` and `EvenPageTemplate`. A template overlays the layout defaults and the default
  template; a null value inherits and `PdfReportBand.None` suppresses an inherited band. Selection uses the
  report-local physical page number starting at one: page one uses the first template when set, otherwise
  the odd template; later odd/even pages use their template, falling back to default. A section restart
  changes the displayed number but not template parity, and builder pages before `Render` do not shift the
  report's own numbering.
- **Shared-surface painters.** Template painters receive `PdfReportPageSurface` and `PdfReportPageContext`
  (page size, resolved margins, content geometry, physical and displayed page numbers, formatted labels,
  suppression flag, numbering style, template kind, section number/title and report title). The background
  runs before the header and flow content; the watermark runs after the content and before the footer.
  Both backends call the same painter once per emitted page. A template painter is treated as
  total-page-dependent because its context carries the final page count, so `Auto` uses two-pass counting
  and single-pass refuses it before touching the destination; the counting pass never invokes a painter.
- **Report-local sections and page numbering.** `PdfReportSection` starts a report-local section with a
  title, optional numbering style, optional restart page number, optional suppression and a new-page flag.
  `PdfReportPageNumberStyle` is `Decimal`, `LowerRoman`, `UpperRoman`, `LowerAlphabetic` or
  `UpperAlphabetic`. A section at the start configures page one without a blank page, a section at the end
  adds no blank page, and a section with `StartOnNewPage = false` changes state for pages started after it.
  `{page}` renders the page's formatted section-local label, `{pages}` formats the final report page count
  in the page's style, `{section}` renders the section title and `{title}` renders the report title.
  `PdfReportBandContext` gains the formatted labels, display number, style, kind, suppression flag and
  section/title properties; its existing `PageNumber`, `PageCount` and geometry members keep their
  meaning. `PdfReportBand.Text` keeps the legacy `{page}`/`{pages}` behavior and output.
- **Closing block.** `PdfReportClosingBlock` holds one or more composition blocks planned once after all
  flow elements, before the last page is finished. It flows to a new page when it does not fit, applies the
  active page template and numbering to that page, and renders on page one for an empty report.
- **Composition blocks.** `PdfReportBlock` is a closed hierarchy: `PdfReportHeading` (level 1–6, spacing,
  optional outline title), `PdfReportHorizontalRule` (stroke, width fraction), `PdfReportSpacer`,
  `PdfReportTextBlock` (flowing paragraph), `PdfReportFigure` (image, DPI-based natural size, fit,
  alignment, maximum dimensions, aspect-preserving auto box, optional wrapped caption and clip for
  `Cover`) and `PdfReportCallout` (background, per-edge border, padding, corner radius and wrapped text).
  `PdfReportBlockOptions` states before/after spacing, keep-with-next/previous and
  `PdfReportBreakPolicy` (`Auto`, `Avoid`, `Force`). `PdfReportLayout` gains `AddBlock`, `AddHeading`,
  `AddHorizontalRule`, `AddSpacer`, `AddFigure`, `AddCallout`, `AddPageBreak` and `AddSection`.
  Atomic blocks are kept whole; a block taller than a content area is refused. Keep-with-next considers
  the following block or the first one or two lines of a following paragraph/table; a following block's
  keep-with-previous is honored while placing the preceding block. Forced breaks at the end of a report do
  not add a trailing blank page.
- **Outline hint hook.** A placed heading reports `PdfReportOutlineHint` (title, level, physical page, x,
  y) to `PdfReportLayoutOptions.OutlineHintHandler` once per emission pass, and never during counting.
  Links, outlines and the TOC remain the work of issues #65 and #66.

The planner still finishes before painting, so a report limit or block refusal fails before
`PdfDocumentBuilder` receives a page, and the streaming counting pass fails before the destination is
touched. Page operations are an ordered union of text lines and drawings; paragraphs and tables still use
the text-only collector path so the 1.13.0 bytes do not move. Custom block drawing goes through the shared
`PdfReportPageSurface` operations (`DrawLine`, `DrawRectangle`, `DrawPath`, clipped `DrawImage`), which
both adapters implement with identical operators.

## Consequences

- The six template, band, section, closing, block and painter capabilities work through both backends and
  stream in bounded memory. The 1,000-page templated statement with first/odd/even headers, a closing
  callout and Flate allocates 1,267 KB in the handler (median of three rounds) and produces
  `docs/measurements.md` section 17's deterministic output.
- Existing 1.13.0 reports are unchanged: the byte-hash regression test in
  `PdfReportStreamingTests.Edges` still passes, and an empty `DefaultPageTemplate` produces byte-identical
  output. All public additions are in `PublicAPI.Unshipped.txt`; no shipped entry changes.
- The composition profile stays narrow. Table styling and spans remain issue #63; inline runs, columns,
  links, TOC/outlines and tagged structure remain later issues. Template margins can vary per page, but a
  single paragraph or table that crosses onto a differently sized template keeps its initial wrap width;
  callout and figure blocks are atomic, not split across pages.
- The validation corpus adds `report-composition.pdf` and `report-composition-streaming.pdf`, which are
  byte-identical (9,950 bytes, SHA-256 `3AE60853…B67B`) and validated by qpdf, pypdf, pdfminer.six, MuPDF,
  fontTools/OTS and the PDFium/MuPDF render comparison.
