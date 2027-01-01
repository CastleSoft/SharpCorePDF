namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Receives report pages and placed content as a deterministic planner produces them.</summary>
internal interface IPdfReportPageTarget
{
    /// <summary>Gets a value indicating whether the target needs placed line and operation objects.</summary>
    bool RequiresLineContent { get; }

    /// <summary>Starts a page with its metadata and resolved template.</summary>
    /// <param name="page">The page metadata.</param>
    void BeginPage(PdfReportPageInfo page);

    /// <summary>Receives one placed text line of the active page.</summary>
    /// <param name="operation">The placed text line.</param>
    void AddLine(PdfReportTextOperation operation);

    /// <summary>Receives one rich, shape, image or annotation operation of the active page.</summary>
    /// <param name="operation">The operation to paint.</param>
    void AddOperation(IPdfReportPageOperation operation);

    /// <summary>Receives one visual drawing operation of the active page.</summary>
    /// <param name="operation">The visual operation.</param>
    void AddVisual(IPdfReportVisualOperation operation);

    /// <summary>Receives one composition drawing operation of the active page.</summary>
    /// <param name="operation">The drawing operation.</param>
    void AddDrawing(PdfReportPageOperation operation);

    /// <summary>Finishes the active page.</summary>
    ValueTask EndPageAsync();
}

/// <summary>A target that receives heading bookmarks while the report is planned.</summary>
internal interface IPdfReportNavigationTarget
{
    /// <summary>Receives one heading bookmark.</summary>
    /// <param name="entry">The bookmark.</param>
    void AddOutline(PdfReportOutlineEntry entry);
}

/// <summary>A target that can paint a plain single-run line directly from a span.</summary>
internal interface IPdfReportDirectTextTarget : IPdfReportPageTarget
{
    /// <summary>Paints one non-justified line at a baseline.</summary>
    /// <param name="style">The style the line is drawn with.</param>
    /// <param name="text">The characters of the line; empty lines are not passed.</param>
    /// <param name="x">The x coordinate of the start of the baseline.</param>
    /// <param name="baseline">The y coordinate of the baseline.</param>
    void AddSpanLine(PdfTextStyle style, ReadOnlySpan<char> text, double x, double baseline);
}

/// <summary>Collects planned pages and their placed content in memory for the builder render path.</summary>
internal sealed class PdfReportCollectingTarget : IPdfReportPageTarget, IPdfReportNavigationTarget
{
    private const string NoActivePageMessage = "No page is active.";

    private readonly List<PdfReportPlannedPage> pages = [];
    private readonly List<PdfReportOutlineEntry> outline = [];
    private PdfReportPlannedPage? current;

    /// <summary>Gets the collected pages, in order.</summary>
    public IReadOnlyList<PdfReportPlannedPage> Pages => pages;

    /// <summary>Gets the collected heading bookmarks, in order.</summary>
    public IReadOnlyList<PdfReportOutlineEntry> Outline => outline;

    public bool RequiresLineContent => true;

    public void BeginPage(PdfReportPageInfo page)
    {
        ArgumentNullException.ThrowIfNull(page);
        current = new PdfReportPlannedPage { Info = page };
        pages.Add(current);
    }

    public void AddLine(PdfReportTextOperation operation)
    {
        if (current is null)
        {
            throw new InvalidOperationException(NoActivePageMessage);
        }

        current.AddText(operation);
    }

    public void AddVisual(IPdfReportVisualOperation operation)
    {
        if (current is null)
        {
            throw new InvalidOperationException(NoActivePageMessage);
        }

        current.AddVisual(operation);
    }

    public void AddOperation(IPdfReportPageOperation operation)
    {
        if (current is null)
        {
            throw new InvalidOperationException(NoActivePageMessage);
        }

        current.AddOperation(operation);
    }

    public void AddDrawing(PdfReportPageOperation operation)
    {
        if (current is null)
        {
            throw new InvalidOperationException(NoActivePageMessage);
        }

        current.AddDrawing(operation);
    }

    public void AddOutline(PdfReportOutlineEntry entry) => outline.Add(entry);

    public ValueTask EndPageAsync()
    {
        current = null;
        return default;
    }
}

/// <summary>Counts planned pages and lines for the counting pass without retaining any drawing state.</summary>
internal sealed class PdfReportCountingTarget : IPdfReportDirectTextTarget
{
    public int PageCount { get; private set; }

    public bool RequiresLineContent => false;

    public void BeginPage(PdfReportPageInfo page)
    {
        _ = page;
        PageCount++;
    }

    public void AddLine(PdfReportTextOperation operation) => _ = operation;

    public void AddOperation(IPdfReportPageOperation operation) => _ = operation;

    public void AddVisual(IPdfReportVisualOperation operation) => _ = operation;

    public void AddDrawing(PdfReportPageOperation operation) => _ = operation;

    public void AddSpanLine(PdfTextStyle style, ReadOnlySpan<char> text, double x, double baseline)
    {
        _ = style;
        _ = text;
        _ = x;
        _ = baseline;
    }

    public ValueTask EndPageAsync() => default;
}
