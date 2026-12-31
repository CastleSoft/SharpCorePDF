using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>An element added to a flow report, before it is paginated.</summary>
internal interface IPdfReportElement;

/// <summary>A paragraph to wrap and flow across pages.</summary>
/// <param name="Text">The text, which may contain line breaks.</param>
/// <param name="Style">The style the text is drawn with.</param>
/// <param name="Options">The alignment, spacing and break policy.</param>
internal sealed record PdfReportParagraphElement(
    string Text,
    PdfTextStyle Style,
    PdfReportParagraphOptions Options) : IPdfReportElement;

/// <summary>A table to place row by row across pages.</summary>
/// <param name="Table">The columns and rows.</param>
/// <param name="Options">The styles, padding and break policy.</param>
internal sealed record PdfReportTableElement(
    PdfReportTable Table,
    PdfReportTableOptions Options) : IPdfReportElement;
