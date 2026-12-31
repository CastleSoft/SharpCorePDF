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
    private readonly PdfReportTemplateSet templates;
    private readonly PdfReportRenderGuard? guard;
    private readonly long? maxWork;
    private readonly PdfReportPlanBudget budget;
    private readonly PdfReportParagraphWalker walker = new();
    private readonly PdfReportParagraphWalker measureWalker = new();
    private IPdfReportPageTarget? target;
    private PdfReportPageInfo? currentPage;
    private int pageCount;
    private long work;
    private long paragraphBudget;
    private bool pageOpen;
    private bool pageHasContent;
    private bool pendingBreak;
    private bool sectionDeclared;
    private int sectionNumber = 1;
    private string sectionTitle = string.Empty;
    private PdfReportPageNumberStyle sectionStyle;
    private bool sectionSuppress;
    private int nextDisplayNumber;

    /// <summary>Initializes a new instance of the <see cref="PdfReportPlanner"/> class.</summary>
    /// <param name="options">The page geometry, bands and guard rails.</param>
    /// <param name="guard">Cancellation and deadline observer, or <see langword="null"/> for none.</param>
    /// <param name="maxWork">Maximum placed lines per planning pass, or <see langword="null"/> for none.</param>
    /// <param name="maxPlanBytes">Maximum plan state bytes held at once, or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The options leave no positive content area.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The page size is not positive or <see cref="PdfReportLayoutOptions.MaxPages"/> is not positive.</exception>
    public PdfReportPlanner(
        PdfReportLayoutOptions options,
        PdfReportRenderGuard? guard = null,
        long? maxWork = null,
        int? maxPlanBytes = null)
    {
        ArgumentNullException.ThrowIfNull(options);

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

        if (!Enum.IsDefined(options.PageNumberStyle))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.PageNumberStyle,
                "The page-number style is not one the report layout defines.");
        }

        if (options.PageNumberStart <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.PageNumberStart,
                "The first page number must be greater than zero.");
        }

        templates = PdfReportTemplateSet.Create(options);

        foreach (var template in templates.All)
        {
            ValidateGeometry(options, template);
        }

        layoutOptions = options;
        this.guard = guard;
        this.maxWork = maxWork;
        budget = new PdfReportPlanBudget(maxPlanBytes);
        ApplyGeometry(templates.Default);
    }

    /// <summary>Gets the x coordinate of the left edge of the content area.</summary>
    private double ContentLeft { get; set; }

    /// <summary>Gets the y coordinate of the top of the content area.</summary>
    private double ContentTop { get; set; }

    /// <summary>Gets the y coordinate of the bottom of the content area.</summary>
    private double ContentBottom { get; set; }

    /// <summary>Gets the width of the content area.</summary>
    private double ContentWidth { get; set; }

    /// <summary>Gets the height of the content area.</summary>
    private double ContentHeight { get; set; }

    /// <summary>Gets the vertical position the next flow element starts at.</summary>
    private double CursorY { get; set; }

    /// <summary>Gets a value indicating whether the current page has no flow content yet.</summary>
    private bool IsFreshPage => CursorY <= ContentTop + Tolerance;

    /// <summary>Gets the space left below the cursor on the current page.</summary>
    private double Remaining => ContentBottom - CursorY;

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

    /// <summary>Plans every element in order and forwards each page asynchronously to a target.</summary>
    /// <param name="elements">The elements to flow.</param>
    /// <param name="pageTarget">The target that receives pages and placed lines as they are produced.</param>
    /// <returns>A task that completes when the last page was finished.</returns>
    public async ValueTask PlanToAsync(IReadOnlyList<IPdfReportElement> elements, IPdfReportPageTarget pageTarget)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(pageTarget);

        target = pageTarget;
        pageCount = 0;
        currentPage = null;
        work = 0;
        paragraphBudget = 0;
        pageOpen = false;
        pageHasContent = false;
        pendingBreak = false;
        sectionDeclared = false;
        sectionNumber = 1;
        sectionTitle = string.Empty;
        sectionStyle = layoutOptions.PageNumberStyle;
        sectionSuppress = layoutOptions.SuppressPageNumbers;
        nextDisplayNumber = layoutOptions.PageNumberStart;
        CursorY = ContentTop;
        guard?.ThrowIfStopped();

        try
        {
            var sequence = BuildSequence(elements);

            for (var index = 0; index < sequence.Count; index++)
            {
                var element = sequence[index];

                switch (element)
                {
                    case PdfReportParagraphElement paragraph:
                        await PrepareFlowElementAsync().ConfigureAwait(false);
                        await PlanParagraphAsync(paragraph).ConfigureAwait(false);
                        break;

                    case PdfReportTableElement table:
                        await PrepareFlowElementAsync().ConfigureAwait(false);
                        await PlanTableAsync(table).ConfigureAwait(false);
                        break;

                    case PdfReportBlockElement block:
                        await PlanBlockAsync(block.Block, sequence, index).ConfigureAwait(false);
                        break;

                    case PdfReportSectionElement section:
                        PlanSection(section.Section);
                        break;

                    case PdfReportPageBreakElement:
                        PlanPageBreak();
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"The report element type '{element.GetType().Name}' is not one the planner knows.");
                }
            }

            await FinalizePagesAsync().ConfigureAwait(false);
        }
        finally
        {
            ReleaseWalkerBudget();
            target = null;
        }
    }

    /// <summary>Builds the planning sequence, appending the closing block's blocks after the report elements.</summary>
    /// <param name="elements">The report elements.</param>
    /// <returns>The sequence to plan.</returns>
    private IReadOnlyList<IPdfReportElement> BuildSequence(IReadOnlyList<IPdfReportElement> elements)
    {
        if (layoutOptions.ClosingBlock is not { } closing)
        {
            return elements;
        }

        var sequence = new List<IPdfReportElement>(elements.Count + closing.Blocks.Count);
        sequence.AddRange(elements);

        foreach (var block in closing.Blocks)
        {
            sequence.Add(new PdfReportBlockElement(block));
        }

        return sequence;
    }

    /// <summary>Validates that one resolved template leaves a positive content area.</summary>
    /// <param name="options">The layout options, for the exception parameter name.</param>
    /// <param name="template">The template to validate.</param>
    private static void ValidateGeometry(PdfReportLayoutOptions options, PdfReportResolvedTemplate template)
    {
        var width = options.PageSize.WidthPoints - template.Margins.Left - template.Margins.Right;
        var top = template.Margins.Top + (template.Header?.Height ?? 0d);
        var bottom = options.PageSize.HeightPoints - template.Margins.Bottom - (template.Footer?.Height ?? 0d);
        var height = bottom - top;

        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0d || height <= 0d)
        {
            throw new ArgumentException(
                "The page size, margins and bands leave no positive content area for the report.",
                nameof(options));
        }
    }

    /// <summary>Applies a resolved template's content geometry to the planner.</summary>
    /// <param name="template">The template of the active page.</param>
    private void ApplyGeometry(PdfReportResolvedTemplate template)
    {
        ContentLeft = template.Margins.Left;
        ContentTop = template.Margins.Top + (template.Header?.Height ?? 0d);
        ContentBottom = layoutOptions.PageSize.HeightPoints - template.Margins.Bottom - (template.Footer?.Height ?? 0d);
        ContentWidth = layoutOptions.PageSize.WidthPoints - template.Margins.Left - template.Margins.Right;
        ContentHeight = ContentBottom - ContentTop;
        CursorY = ContentTop;
    }

    /// <summary>Records one non-text drawing operation on the current page.</summary>
    /// <param name="operation">The drawing operation.</param>
    private void AddDrawing(PdfReportPageOperation operation)
    {
        RecordWork();

        if (target!.RequiresLineContent)
        {
            target.AddDrawing(operation);
        }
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
        pageHasContent = true;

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
