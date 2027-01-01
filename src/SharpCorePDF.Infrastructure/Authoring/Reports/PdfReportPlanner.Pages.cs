using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The page lifecycle, sections and closing flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    /// <summary>Applies a pending forced break and starts the page a flow element will use.</summary>
    /// <returns>A task that completes when the page is active.</returns>
    private async ValueTask PrepareFlowElementAsync()
    {
        if (pendingBreak)
        {
            pendingBreak = false;

            if (pageOpen && pageHasContent)
            {
                await NewPageAsync().ConfigureAwait(false);
            }
        }

        EnsurePageStarted();
    }

    /// <summary>Starts the first page of the report when none is active yet.</summary>
    private void EnsurePageStarted()
    {
        if (!pageOpen)
        {
            StartPage();
        }
    }

    /// <summary>Starts a page and forwards its metadata to the page target.</summary>
    private void StartPage()
    {
        EnforcePageLimit();
        guard?.ThrowIfStopped();

        pageCount++;
        var template = templates.Select(pageCount);
        var display = nextDisplayNumber;
        nextDisplayNumber++;

        var info = new PdfReportPageInfo(new PdfReportPageInfoParameters(
            layoutOptions.PageSize,
            template,
            pageCount,
            display,
            sectionStyle,
            sectionSuppress,
            sectionNumber,
            sectionTitle,
            layoutOptions.Title ?? string.Empty));

        ApplyGeometry(template);
        pageOpen = true;
        pageHasContent = false;
        currentPage = info;
        target!.BeginPage(info);
    }

    /// <summary>Finishes the active page when there is one.</summary>
    /// <returns>A task that completes when the page target finished the page.</returns>
    private async ValueTask EndCurrentPageAsync()
    {
        if (!pageOpen)
        {
            return;
        }

        await target!.EndPageAsync().ConfigureAwait(false);
        pageOpen = false;
        pageHasContent = false;
        currentPage = null;
    }

    /// <summary>Finishes the report, emitting one empty page when it has no content and otherwise ending the active page.</summary>
    /// <returns>A task that completes when the last page was finished.</returns>
    private async ValueTask FinalizePagesAsync()
    {
        if (pageCount == 0)
        {
            EnsurePageStarted();
        }

        await EndCurrentPageAsync().ConfigureAwait(false);
    }

    /// <summary>Applies a report-local section's title and numbering state.</summary>
    /// <param name="section">The section marker.</param>
    private void PlanSection(PdfReportSection section)
    {
        if (sectionDeclared)
        {
            sectionNumber++;
        }
        else
        {
            sectionDeclared = true;
            sectionNumber = 1;
        }

        sectionTitle = section.Title;
        sectionStyle = section.PageNumberStyle ?? sectionStyle;
        sectionSuppress = section.SuppressPageNumbers ?? sectionSuppress;

        if (section.StartPageNumber is { } restart)
        {
            nextDisplayNumber = restart;
        }

        if (section.StartOnNewPage && pageHasContent)
        {
            pendingBreak = true;
        }
    }

    /// <summary>Marks a forced break for the next content when the current page has content.</summary>
    private void PlanPageBreak()
    {
        if (pageHasContent)
        {
            pendingBreak = true;
        }
    }

    /// <summary>Throws when another page would pass the configured limit.</summary>
    /// <exception cref="InvalidOperationException">The page limit has been reached.</exception>
    private void EnforcePageLimit()
    {
        if (layoutOptions.MaxPages is { } maxPages && pageCount >= maxPages)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The report needs more than the {maxPages} page(s) allowed by MaxPages."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxPages,
                    Stage = PdfLimitStages.ReportPlan,
                    Operation = "place report page",
                    ActualValue = pageCount + 1L,
                    ConfiguredLimit = maxPages,
                    Unit = "pages",
                    Remedy = "Raise PdfReportLayoutOptions.MaxPages or split the report.",
                });
        }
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
        pageContentLeft = template.Margins.Left;
        pageContentWidth = layoutOptions.PageSize.WidthPoints - template.Margins.Left - template.Margins.Right;
        ContentLeft = pageContentLeft;
        ContentTop = template.Margins.Top + (template.Header?.Height ?? 0d);
        ContentBottom = layoutOptions.PageSize.HeightPoints - template.Margins.Bottom - (template.Footer?.Height ?? 0d);
        ContentWidth = pageContentWidth;
        ContentHeight = ContentBottom - ContentTop;
        CursorY = ContentTop;
    }

    /// <summary>Records one composition drawing operation on the current page.</summary>
    /// <param name="operation">The drawing operation.</param>
    private void AddDrawing(PdfReportPageOperation operation)
    {
        RecordWork();

        if (target!.RequiresLineContent)
        {
            target.AddDrawing(operation);
        }
    }
}
