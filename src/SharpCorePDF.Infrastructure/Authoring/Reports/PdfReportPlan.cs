using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One text line placed on a planned report page, ready to be drawn through the canvas.</summary>
/// <param name="Style">The style the line is drawn with.</param>
/// <param name="Line">The laid-out line, whose runs carry their positions relative to its own baseline.</param>
/// <param name="Origin">The point the line's runs are offset from on the canvas.</param>
internal readonly record struct PdfReportTextOperation(PdfTextStyle Style, PdfTextLine Line, PdfPoint Origin);

/// <summary>One page of content the planner has placed, before it is emitted through the builder.</summary>
internal sealed class PdfReportPlannedPage
{
    /// <summary>Gets the text lines of the page in drawing order.</summary>
    public List<PdfReportTextOperation> Text { get; } = [];

    /// <summary>Gets the rich, shape, image and annotation operations of the page in drawing order.</summary>
    public List<IPdfReportPageOperation> Operations { get; } = [];
}
