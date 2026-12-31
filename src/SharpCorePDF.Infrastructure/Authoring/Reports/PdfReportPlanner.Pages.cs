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

    /// <summary>Ends the active page and starts the next one, enforcing the page limit.</summary>
    /// <returns>A task that completes when the next page is active.</returns>
    /// <exception cref="InvalidOperationException">The new page would exceed <see cref="PdfReportLayoutOptions.MaxPages"/>.</exception>
    private async ValueTask NewPageAsync()
    {
        EnforcePageLimit();
        guard?.ThrowIfStopped();
        await EndCurrentPageAsync().ConfigureAwait(false);
        StartPage();
        guard?.ThrowIfStopped();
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

        var info = new PdfReportPageInfo(
            layoutOptions.PageSize,
            template,
            pageCount,
            display,
            sectionStyle,
            sectionSuppress,
            sectionNumber,
            sectionTitle,
            layoutOptions.Title ?? string.Empty);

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
            throw new InvalidOperationException(
                $"The report needs more than the {maxPages} page(s) allowed by MaxPages.");
        }
    }
}
