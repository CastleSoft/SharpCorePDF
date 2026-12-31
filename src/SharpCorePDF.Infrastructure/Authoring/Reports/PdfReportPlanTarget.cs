namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Receives report pages and placed text lines as a deterministic planner produces them.</summary>
internal interface IPdfReportPageTarget
{
    /// <summary>Starts a page with its one-based page number.</summary>
    /// <param name="pageNumber">The one-based page number.</param>
    void BeginPage(int pageNumber);

    /// <summary>Receives one placed text line of the active page.</summary>
    /// <param name="operation">The placed text line.</param>
    void AddLine(PdfReportTextOperation operation);

    /// <summary>Finishes the active page.</summary>
    void EndPage();
}

/// <summary>Collects planned pages and their placed lines in memory for the builder render path.</summary>
internal sealed class PdfReportCollectingTarget : IPdfReportPageTarget
{
    private readonly List<PdfReportPlannedPage> pages = [];
    private PdfReportPlannedPage? current;

    /// <summary>Gets the collected pages, in order.</summary>
    public IReadOnlyList<PdfReportPlannedPage> Pages => pages;

    public void BeginPage(int pageNumber)
    {
        _ = pageNumber;
        current = new PdfReportPlannedPage();
        pages.Add(current);
    }

    public void AddLine(PdfReportTextOperation operation)
    {
        if (current is null)
        {
            throw new InvalidOperationException("No page is active.");
        }

        current.Text.Add(operation);
    }

    public void EndPage() => current = null;
}
