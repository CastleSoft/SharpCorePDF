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
    /// <summary>Gets the page metadata and resolved template.</summary>
    public PdfReportPageInfo Info { get; set; } = null!;

    /// <summary>Gets the text lines of a page that has no non-text drawing operations, in drawing order.</summary>
    public List<PdfReportTextOperation> Text { get; } = [];

    /// <summary>Gets all drawing operations in drawing order, or <see langword="null"/> when the page is text only.</summary>
    public List<PdfReportPageOperation>? Operations { get; private set; }

    /// <summary>Adds one placed text line to the page.</summary>
    /// <param name="operation">The text line.</param>
    public void AddText(PdfReportTextOperation operation)
    {
        if (Operations is null)
        {
            Text.Add(operation);
            return;
        }

        Operations.Add(PdfReportPageOperation.FromText(operation));
    }

    /// <summary>Adds one non-text drawing operation, switching the page to an ordered operation list.</summary>
    /// <param name="operation">The drawing operation.</param>
    public void AddDrawing(PdfReportPageOperation operation)
    {
        if (Operations is null)
        {
            Operations = new List<PdfReportPageOperation>(Text.Count + 1);

            foreach (var text in Text)
            {
                Operations.Add(PdfReportPageOperation.FromText(text));
            }

            Text.Clear();
        }

        Operations.Add(operation);
    }
}
