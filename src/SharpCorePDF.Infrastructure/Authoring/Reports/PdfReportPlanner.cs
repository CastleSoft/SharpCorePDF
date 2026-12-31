using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// Paginates the elements of a report into pages of placed text lines, without drawing anything yet.
/// </summary>
/// <remarks>
/// Planning finishes before a page is emitted, so the total page count is known when a band draws its
/// <c>{pages}</c> placeholder and a page limit fails before the builder has been given any page.
/// </remarks>
internal sealed partial class PdfReportPlanner
{
    private const double Tolerance = 1e-6;
    private readonly PdfReportLayoutOptions layoutOptions;
    private readonly PdfReportRenderGuard? guard;
    private readonly long? maxWork;
    private readonly PdfReportPlanBudget budget;
    private readonly PdfReportParagraphWalker walker = new();
    private readonly IReadOnlyDictionary<string, PdfReportAnchor>? knownAnchors;
    private readonly Dictionary<string, PdfReportAnchor> discoveredAnchors = new(StringComparer.Ordinal);
    private readonly int pageOffset;
    private readonly bool measurementOnly;
    private readonly List<PageFootnote> pageFootnotes = [];
    private PdfReportPlanScan? scan;
    private IPdfReportPageTarget? target;
    private int pageCount;
    private long work;
    private long paragraphBudget;
    private long footnoteBudget;
    private double footnoteAreaHeight;
    private double pageContentLeft;
    private double pageContentWidth;
    private int autoHeadingOrdinal;
    private int lastOutlineLevel = -1;
    private bool inColumns;
    private int columnCount = 1;
    private int currentColumnIndex;
    private double columnGap;
    private double columnWidth;
    private double columnTop;
    private double columnLimitBottom;
    private bool columnExpanded;
    private PdfReportColumnFill columnFill;
    private double columnPageMaxBottom;
    private double outerColumnLeft;
    private double outerColumnWidth;
    private List<double>? balancedTargets;
    private int balancedTargetIndex;

    /// <summary>Initializes a new instance of the <see cref="PdfReportPlanner"/> class.</summary>
    /// <param name="options">The page geometry, bands and guard rails.</param>
    /// <param name="guard">Cancellation and deadline observer, or <see langword="null"/> for none.</param>
    /// <param name="maxWork">Maximum placed lines per planning pass, or <see langword="null"/> for none.</param>
    /// <param name="maxPlanBytes">Maximum plan state bytes held at once, or <see langword="null"/> for none.</param>
    /// <param name="knownAnchors">Resolved anchors from an earlier counting pass, or <see langword="null"/> for none.</param>
    /// <param name="pageOffset">The number of document pages that precede the report's first page.</param>
    /// <param name="measurementOnly">Whether the planner measures column content height without recording navigation or painting.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The options leave no positive content area.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The page size is not positive or <see cref="PdfReportLayoutOptions.MaxPages"/> is not positive.</exception>
    public PdfReportPlanner(
        PdfReportLayoutOptions options,
        PdfReportRenderGuard? guard = null,
        long? maxWork = null,
        int? maxPlanBytes = null,
        IReadOnlyDictionary<string, PdfReportAnchor>? knownAnchors = null,
        int pageOffset = 0,
        bool measurementOnly = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        PdfReportFlowAnalysis.ValidateLimits(options);

        if (options.MaxPages is { } maxPages && maxPages <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                maxPages,
                "The maximum page count must be greater than zero when it is set.");
        }

        if (maxWork is { } workLimit && workLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxWork), workLimit, "The work limit must be greater than zero when it is set.");
        }

        if (maxPlanBytes is { } planLimit && planLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPlanBytes), planLimit, "The plan byte limit must be greater than zero when it is set.");
        }

        var pageWidth = options.PageSize.WidthPoints;
        var pageHeight = options.PageSize.HeightPoints;

        if (!double.IsFinite(pageWidth) || !double.IsFinite(pageHeight) || pageWidth <= 0d || pageHeight <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.PageSize,
                "A report page needs a finite width and height greater than zero.");
        }

        pageContentLeft = options.Margins.Left;
        pageContentWidth = pageWidth - options.Margins.Left - options.Margins.Right;
        ContentLeft = pageContentLeft;
        ContentTop = options.Margins.Top + (options.Header?.Height ?? 0d);
        ContentBottom = pageHeight - options.Margins.Bottom - (options.Footer?.Height ?? 0d);
        ContentWidth = pageContentWidth;
        ContentHeight = ContentBottom - ContentTop;

        if (!double.IsFinite(ContentWidth) || !double.IsFinite(ContentHeight) || ContentWidth <= 0d || ContentHeight <= 0d)
        {
            throw new ArgumentException(
                "The page size, margins and bands leave no positive content area for the report.",
                nameof(options));
        }

        layoutOptions = options;
        this.guard = guard;
        this.maxWork = maxWork;
        this.knownAnchors = knownAnchors;
        this.pageOffset = pageOffset;
        this.measurementOnly = measurementOnly;
        budget = new PdfReportPlanBudget(maxPlanBytes);
        CursorY = ContentTop;
    }

    /// <summary>Gets the anchors discovered during this planning pass.</summary>
    public IReadOnlyDictionary<string, PdfReportAnchor> Anchors => discoveredAnchors;

    /// <summary>Gets the total flow height consumed by the last pass, used by column measurement.</summary>
    public double LastFlowHeight { get; private set; }

    /// <summary>Gets the cancellation and deadline callback, or <see langword="null"/> when there is no guard.</summary>
    private Action? StopCheck => guard is null ? null : guard.ThrowIfStopped;

    /// <summary>Gets the x coordinate of the left edge of the content area.</summary>
    private double ContentLeft { get; set; }

    /// <summary>Gets the y coordinate of the top of the content area.</summary>
    private double ContentTop { get; }

    /// <summary>Gets the y coordinate of the bottom of the content area.</summary>
    private double ContentBottom { get; }

    /// <summary>Gets the width of the content area.</summary>
    private double ContentWidth { get; set; }

    /// <summary>Gets the height of the content area.</summary>
    private double ContentHeight { get; }

    /// <summary>Gets the vertical position the next flow element starts at.</summary>
    private double CursorY { get; set; }

    /// <summary>Gets the bottom of the current column limit or the page content area, less footnotes.</summary>
    private double FlowBottom => inColumns ? columnLimitBottom : ContentBottom - footnoteAreaHeight;

    /// <summary>Gets the y coordinate of the top of the current column flow.</summary>
    private double ColumnTop => inColumns ? columnTop : ContentTop;

    /// <summary>Gets a value indicating whether the current page or column has no flow content yet.</summary>
    private bool IsFreshPage => CursorY <= ColumnTop + Tolerance;

    /// <summary>Gets the space left below the cursor on the current page or column.</summary>
    private double Remaining => FlowBottom - CursorY;

    /// <summary>Plans every element in order into a collected list of pages.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <returns>The planned pages, at least one.</returns>
    public IReadOnlyList<PdfReportPlannedPage> Plan(IReadOnlyList<IPdfReportElement> elements)
    {
        var collector = new PdfReportCollectingTarget();
        PlanTo(elements, collector);
        return collector.Pages;
    }

    /// <summary>Plans every element in order and forwards each page and placed line to a target.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <param name="pageTarget">The target that receives pages and placed lines as they are produced.</param>
    public void PlanTo(IReadOnlyList<IPdfReportElement> elements, IPdfReportPageTarget pageTarget) =>
        PlanToAsync(elements, pageTarget).AsTask().GetAwaiter().GetResult();

    /// <summary>Plans every element in order and forwards each page to a target, using a validated scan.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <param name="pageTarget">The target that receives pages and placed lines as they are produced.</param>
    /// <param name="reportScan">The validated flow scan, or <see langword="null"/> to scan the elements now.</param>
    public void PlanTo(IReadOnlyList<IPdfReportElement> elements, IPdfReportPageTarget pageTarget, PdfReportPlanScan? reportScan) =>
        PlanToAsync(elements, pageTarget, reportScan).AsTask().GetAwaiter().GetResult();

    /// <summary>Plans every element in order and forwards each page asynchronously to a target.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <param name="pageTarget">The target that receives pages and placed lines as they are produced.</param>
    /// <returns>A task that completes when the last page was finished.</returns>
    public ValueTask PlanToAsync(IReadOnlyList<IPdfReportElement> elements, IPdfReportPageTarget pageTarget) =>
        PlanToAsync(elements, pageTarget, reportScan: null);

    /// <summary>Plans every element in order and forwards each page asynchronously to a target.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <param name="pageTarget">The target that receives pages and placed lines as they are produced.</param>
    /// <param name="reportScan">The validated flow scan, or <see langword="null"/> to scan the elements now.</param>
    /// <returns>A task that completes when the last page was finished.</returns>
    public async ValueTask PlanToAsync(
        IReadOnlyList<IPdfReportElement> elements,
        IPdfReportPageTarget pageTarget,
        PdfReportPlanScan? reportScan)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(pageTarget);

        scan = measurementOnly ? null : reportScan ?? PdfReportFlowAnalysis.Scan(elements, layoutOptions);
        target = pageTarget;
        pageCount = 0;
        work = 0;
        paragraphBudget = 0;
        footnoteBudget = 0;
        CursorY = ContentTop;
        ContentLeft = pageContentLeft;
        ContentWidth = pageContentWidth;
        inColumns = false;
        columnCount = 1;
        currentColumnIndex = 0;
        pageFootnotes.Clear();
        footnoteAreaHeight = 0d;
        discoveredAnchors.Clear();
        autoHeadingOrdinal = 0;
        lastOutlineLevel = -1;
        guard?.ThrowIfStopped();
        pageCount = 1;
        target.BeginPage(pageCount);

        try
        {
            await PlanElementsAsync(elements).ConfigureAwait(false);
            LastFlowHeight = CursorY - ContentTop;
            await FlushFootnotesAsync().ConfigureAwait(false);
            await target.EndPageAsync().ConfigureAwait(false);
        }
        finally
        {
            ReleaseWalkerBudget();
            ReleaseFootnoteBudget();
            target = null;
        }
    }

    /// <summary>Plans a list of elements in order, giving headings their next element for keep-with-next.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <returns>A task that completes when every element was placed.</returns>
    private async ValueTask PlanElementsAsync(IReadOnlyList<IPdfReportElement> elements)
    {
        for (var index = 0; index < elements.Count; index++)
        {
            var next = index + 1 < elements.Count ? elements[index + 1] : null;
            await PlanElementAsync(elements[index], next).ConfigureAwait(false);

            if (inColumns)
            {
                columnPageMaxBottom = Math.Max(columnPageMaxBottom, CursorY);
            }
        }
    }

    /// <summary>Plans one flow element.</summary>
    /// <param name="element">The element to plan.</param>
    /// <param name="next">The next sibling element, or <see langword="null"/> at the end.</param>
    /// <returns>A task that completes when the element was placed.</returns>
    private async ValueTask PlanElementAsync(IPdfReportElement element, IPdfReportElement? next)
    {
        switch (element)
        {
            case PdfReportParagraphElement paragraph:
                await PlanParagraphAsync(paragraph).ConfigureAwait(false);
                break;

            case PdfReportTableElement table:
                await PlanTableAsync(table).ConfigureAwait(false);
                break;

            case PdfReportRichParagraphElement rich:
                await PlanRichParagraphAsync(rich, onFirstLine: null).ConfigureAwait(false);
                break;

            case PdfReportHeadingElement heading:
                await PlanHeadingAsync(heading, next).ConfigureAwait(false);
                break;

            case PdfReportAnchorElement anchor:
                RecordAnchor(anchor.Name, ContentLeft, CursorY);
                break;

            case PdfReportListElement list:
                await PlanListAsync(list).ConfigureAwait(false);
                break;

            case PdfReportColumnsElement columns:
                await PlanColumnsAsync(columns.Columns).ConfigureAwait(false);
                break;

            case PdfReportCalloutElement callout:
                await PlanBoxAsync(callout.Title, callout.Body, callout.Style, callout.ParagraphOptions).ConfigureAwait(false);
                break;

            case PdfReportBlockQuoteElement quote:
                await PlanBoxAsync(title: null, quote.Body, quote.Style, quote.ParagraphOptions).ConfigureAwait(false);
                break;

            case PdfReportFigureElement figure:
                await PlanFigureAsync(figure).ConfigureAwait(false);
                break;

            case PdfReportSummaryPanelElement panel:
                await PlanSummaryPanelAsync(panel).ConfigureAwait(false);
                break;

            case PdfReportRuleElement rule:
                await PlanRuleAsync(rule).ConfigureAwait(false);
                break;

            case PdfReportTableOfContentsElement toc:
                await PlanTableOfContentsAsync(toc).ConfigureAwait(false);
                break;

            default:
                throw new InvalidOperationException(
                    $"The report element type '{element.GetType().Name}' is not one the planner knows.");
        }
    }

    /// <summary>Starts a new page, or the next column when a column section is active.</summary>
    /// <returns>A task that completes when the next flow area began.</returns>
    /// <exception cref="InvalidOperationException">The new page would exceed <see cref="PdfReportLayoutOptions.MaxPages"/>.</exception>
    private ValueTask NewPageAsync() =>
        inColumns ? AdvanceColumnAsync() : BreakPageAsync();

    /// <summary>Starts a new page and enforces the page limit.</summary>
    /// <returns>A task that completes when the previous page ended and the new one began.</returns>
    /// <exception cref="InvalidOperationException">The new page would exceed <see cref="PdfReportLayoutOptions.MaxPages"/>.</exception>
    private async ValueTask BreakPageAsync()
    {
        if (layoutOptions.MaxPages is { } maxPages && pageCount >= maxPages)
        {
            throw new InvalidOperationException(
                $"The report needs more than the {maxPages} page(s) allowed by MaxPages.");
        }

        guard?.ThrowIfStopped();
        await FlushFootnotesAsync().ConfigureAwait(false);
        await target!.EndPageAsync().ConfigureAwait(false);
        pageCount++;
        target.BeginPage(pageCount);
        CursorY = ContentTop;
        footnoteAreaHeight = 0d;
        pageFootnotes.Clear();
        ReleaseFootnoteBudget();
        guard?.ThrowIfStopped();
    }

    /// <summary>Computes how many whole lines of a height fit in the available height.</summary>
    /// <param name="height">The space available, in points.</param>
    /// <param name="lineHeight">The height of one line, in points.</param>
    /// <returns>The number of lines that fit; zero when even one does not.</returns>
    private static int LinesThatFit(double height, double lineHeight)
    {
        var count = (height + Tolerance) / lineHeight;

        if (count < 1d)
        {
            return 0;
        }

        return count >= int.MaxValue ? int.MaxValue : (int)Math.Floor(count);
    }

    /// <summary>Gets the distance from the top of a line to its baseline for a style.</summary>
    /// <param name="style">The style.</param>
    /// <returns>The ascent in points.</returns>
    private static double Ascent(PdfTextStyle style) =>
        style.Typeface.Metrics.Ascent * style.FontSize / style.Typeface.Metrics.UnitsPerEm;

    /// <summary>Gets the line height a style lays out with.</summary>
    /// <param name="style">The style.</param>
    /// <returns>The line height in points.</returns>
    private static double LineHeight(PdfTextStyle style) =>
        style.Leading > 0d ? style.Leading : style.Typeface.Metrics.LineHeight(style.FontSize);

    /// <summary>Records one laid-out line on the current page.</summary>
    /// <param name="style">The style the line is drawn with.</param>
    /// <param name="line">The line, whose baseline is in its layout's own space.</param>
    /// <param name="left">The x coordinate of the layout's left edge on the page.</param>
    /// <param name="baseline">The baseline y coordinate the line should land on, in canvas coordinates.</param>
    private void AddLine(PdfTextStyle style, PdfTextLine line, double left, double baseline)
    {
        RecordWork();

        if (!target!.RequiresLineContent)
        {
            return;
        }

        target.AddLine(new PdfReportTextOperation(style, line, new PdfPoint(left, baseline - line.Baseline)));
    }

    /// <summary>Records one placed line against the work quota and observes cancellation.</summary>
    /// <exception cref="InvalidOperationException">The report exceeds <c>MaxWork</c>.</exception>
    private void RecordWork()
    {
        work++;

        if (maxWork is { } limit && work > limit)
        {
            throw new InvalidOperationException(
                $"The report exceeded the MaxWork limit of {limit} placed line(s) while planning.");
        }

        guard?.ThrowIfStopped();
    }

    /// <summary>Updates the plan-state budget with the walker's current reusable buffers.</summary>
    /// <param name="paragraphWalker">The paragraph walker.</param>
    private void ChargeWalkerBudget(PdfReportParagraphWalker paragraphWalker)
    {
        var estimate = paragraphWalker.EstimatedBytes;

        if (estimate > paragraphBudget)
        {
            budget.Reserve(estimate - paragraphBudget, "paragraph line buffer");
            paragraphBudget = estimate;
        }
    }

    /// <summary>Releases the paragraph walker's plan-state charge.</summary>
    private void ReleaseWalkerBudget()
    {
        if (paragraphBudget > 0)
        {
            budget.Release(paragraphBudget);
            paragraphBudget = 0;
        }
    }
}
