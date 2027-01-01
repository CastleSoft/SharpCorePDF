# Third-party comparison subjects

This project exists only to run reproducible comparisons. It is not packed, is not referenced by any
SharpCorePDF package, and is intentionally absent from `SharpCorePDF.slnx` and the unit-test project.

Pinned comparison subjects:

| Package | Version | Upstream licence | Use here |
| --- | --- | --- | --- |
| OpenNetPdf | 0.1.0 | MIT | Independent adapter invoked on shared fixtures; `OpenNetPdf.Layout` 0.1.0 is not referenced because the harness has no cross-engine report-layout scenario |
| PdfPig | 0.1.16 | Apache-2.0, with upstream attribution in its licence file | Independent adapter invoked on shared fixtures |
| PDFsharp | 6.5.1 | AGPL-3.0-or-later or a commercial licence from empira | Independent adapter invoked on shared fixtures |

PDFsharp 6.5.1 also brings `empira.License` 7.0.0 as a transitive package: empira's own closed-source
support package (its `LICENSE.md` states only "Copyright empira Software GmbH") that carries the
`PdfSharpLicense` API the adapter selects the AGPL option with. It restores with PDFsharp and is subject
to empira's terms, not to SharpCorePDF's MIT licence.

The adapters contain original glue code written against public APIs. No PdfPig or PDFsharp implementation
code is copied into SharpCorePDF. The packages are restored from nuget.org and remain subject to their own
licences; this file is not legal advice and does not grant any right those licences do not grant.

Before redistributing this harness or its restored binaries, review the obligations that apply to that
distribution, particularly PDFsharp's AGPL/commercial dual licence. An organisation that does not want to
redistribute a harness linked to PDFsharp can run that adapter in a separate repository and publish only its
methodology and measurements. SharpCorePDF's MIT licence does not change a comparison subject's licence.

OpenNetPdf 0.1.0 has no transitive NuGet dependencies; its package targets `net10.0` and carries the
MIT licence text in the nupkg. The harness's OpenNetPDF adapter is original glue code against the
public API; OpenNetPDF's stable support matrix restricts reading to admitted static TrueType resources,
creation to registered static TrueType fonts, and `ImportPages` to its tested resource closure. Those
limits are why several rows are reported as n/a or measured on the separate TrueType fixture profile.

Upstream licence references:

- <https://github.com/leonibr/OpenNetPDF/blob/main/LICENSE>
- <https://github.com/leonibr/OpenNetPDF/blob/main/docs/milestone-4-support-matrix.md>
- <https://github.com/UglyToad/PdfPig/blob/master/LICENSE>
- <https://github.com/empira/PDFsharp/blob/master/LICENSE>
- <https://docs.pdfsharp.net/General/History/README-v6.5.html>
