using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Runs the counting and emission passes of a streaming report render.</summary>
internal static class PdfReportStreamingRenderer
{
    /// <summary>Renders a report to a caller-owned stream through a new forward-only writer.</summary>
    /// <param name="elements">The report elements in order.</param>
    /// <param name="layoutOptions">The page geometry and bands.</param>
    /// <param name="destination">The stream that receives the PDF.</param>
    /// <param name="options">The streaming options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the render.</param>
    /// <returns>A task that completes when the PDF is valid and flushed.</returns>
    public static async Task RenderToStreamAsync(
        IReadOnlyList<IPdfReportElement> elements,
        PdfReportLayoutOptions layoutOptions,
        Stream destination,
        PdfReportStreamingOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(layoutOptions);
        ArgumentNullException.ThrowIfNull(destination);

        var (effective, scan) = ValidateRequest(elements, layoutOptions, options);
        cancellationToken.ThrowIfCancellationRequested();

        var writer = PdfStreamingDocumentWriter.Create(destination, effective.WriterOptions);
        using var guard = new PdfReportRenderGuard(effective.Deadline, cancellationToken);

        try
        {
            await RenderPagesAsync(writer, elements, layoutOptions, effective, scan, guard).ConfigureAwait(false);
            guard.ThrowIfStopped();
            await writer.CompleteAsync(guard.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && guard.DeadlineExpired)
        {
            throw guard.CreateDeadlineException(exception);
        }
        finally
        {
            await writer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Renders a report's pages into an existing forward-only writer without completing it.</summary>
    /// <param name="elements">The report elements in order.</param>
    /// <param name="layoutOptions">The page geometry and bands.</param>
    /// <param name="writer">The writer that receives the pages.</param>
    /// <param name="options">The streaming options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the render.</param>
    /// <returns>A task that completes when every report page was written.</returns>
    public static async Task RenderToWriterAsync(
        IReadOnlyList<IPdfReportElement> elements,
        PdfReportLayoutOptions layoutOptions,
        PdfStreamingDocumentWriter writer,
        PdfReportStreamingOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(layoutOptions);
        ArgumentNullException.ThrowIfNull(writer);

        var (effective, scan) = ValidateRequest(elements, layoutOptions, options);
        cancellationToken.ThrowIfCancellationRequested();
        using var guard = new PdfReportRenderGuard(effective.Deadline, cancellationToken);

        try
        {
            await RenderPagesAsync(writer, elements, layoutOptions, effective, scan, guard).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && guard.DeadlineExpired)
        {
            throw guard.CreateDeadlineException(exception);
        }
    }

    private static (PdfReportStreamingOptions Options, PdfReportPlanScan Scan) ValidateRequest(
        IReadOnlyList<IPdfReportElement> elements,
        PdfReportLayoutOptions layoutOptions,
        PdfReportStreamingOptions? options)
    {
        var effective = options ?? PdfReportStreamingOptions.Default;
        var problems = effective.Validate();

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The report streaming options are not usable: {string.Join(" ", problems)}");
        }

        var scan = PdfReportFlowAnalysis.Scan(elements, layoutOptions);

        if (effective.Mode == PdfReportStreamingMode.SinglePass && RequiresPageCount(layoutOptions))
        {
            throw new InvalidOperationException(
                "Single-pass report streaming cannot render a report whose header or footer band or page template depends on the total page count (a {pages} placeholder, a custom band callback or a page template painter). Use PdfReportStreamingMode.TwoPass or PdfReportStreamingMode.Auto, or remove the total-dependent band or painter.");
        }

        if (effective.Mode == PdfReportStreamingMode.SinglePass && scan.RequiresAnchorResolution)
        {
            throw new InvalidOperationException(
                "Single-pass report streaming cannot render a table of contents or an internal anchor link because their page numbers are only known after the counting pass. Use PdfReportStreamingMode.TwoPass or PdfReportStreamingMode.Auto, or remove the table of contents and anchor links.");
        }

        return (effective, scan);
    }

    private static bool RequiresPageCount(PdfReportLayoutOptions options) =>
        PdfReportTemplateSet.Create(options).RequiresPageCount;

    private static async Task RenderPagesAsync(
        PdfStreamingDocumentWriter writer,
        IReadOnlyList<IPdfReportElement> elements,
        PdfReportLayoutOptions layoutOptions,
        PdfReportStreamingOptions options,
        PdfReportPlanScan scan,
        PdfReportRenderGuard guard)
    {
        var pageOffset = writer.PageCount;
        var effectiveLayout = ApplyPageLimit(layoutOptions, writer);
        var twoPass = options.Mode == PdfReportStreamingMode.TwoPass
            || (options.Mode == PdfReportStreamingMode.Auto && (RequiresPageCount(effectiveLayout) || scan.RequiresAnchorResolution));

        if (twoPass)
        {
            var countingTarget = new PdfReportCountingTarget();
            var countingPlanner = new PdfReportPlanner(
                effectiveLayout,
                guard,
                options.MaxWork,
                options.MaxPlanBytes,
                knownAnchors: null,
                pageOffset: pageOffset);
            await countingPlanner.PlanToAsync(elements, countingTarget, scan).ConfigureAwait(false);
            guard.ThrowIfStopped();

            if (options.Metadata is { } metadata)
            {
                writer.WithMetadata(metadata);
            }

            var expectedPageCount = countingTarget.PageCount;
            var emissionPlanner = new PdfReportPlanner(
                effectiveLayout,
                guard,
                options.MaxWork,
                options.MaxPlanBytes,
                knownAnchors: countingPlanner.Anchors,
                pageOffset: pageOffset);
            await EmitAsync(writer, elements, options, emissionPlanner, scan, expectedPageCount, guard)
                .ConfigureAwait(false);
            return;
        }

        if (options.Metadata is { } singlePassMetadata)
        {
            writer.WithMetadata(singlePassMetadata);
        }

        var planner = new PdfReportPlanner(
            effectiveLayout,
            guard,
            options.MaxWork,
            options.MaxPlanBytes,
            knownAnchors: null,
            pageOffset: pageOffset);
        await EmitAsync(writer, elements, options, planner, scan, expectedPageCount: null, guard)
            .ConfigureAwait(false);
    }

    private static async Task EmitAsync(
        PdfStreamingDocumentWriter writer,
        IReadOnlyList<IPdfReportElement> elements,
        PdfReportStreamingOptions options,
        PdfReportPlanner planner,
        PdfReportPlanScan scan,
        int? expectedPageCount,
        PdfReportRenderGuard guard)
    {
        var previousLimit = writer.ResourceLimit;

        if (options.MaxResources is { } maxResources)
        {
            if (writer.ResourceCount > maxResources)
            {
                throw PdfLimitInfo.Attach(
                    new InvalidOperationException(
                        $"The document already holds {writer.ResourceCount} resource(s), more than the MaxResources limit of {maxResources}."),
                    new PdfLimitInfo
                    {
                        LimitName = PdfLimitNames.MaxResources,
                        Stage = PdfLimitStages.ReportStream,
                        Operation = "render report",
                        ActualValue = writer.ResourceCount,
                        ConfiguredLimit = maxResources,
                        Unit = "resources",
                        Remedy = "Raise PdfReportStreamingOptions.MaxResources or reuse fonts and images.",
                    });
            }

            writer.ResourceLimit = maxResources;
        }

        try
        {
            var target = new PdfReportStreamingTarget(writer, expectedPageCount, guard);
            await planner.PlanToAsync(elements, target, scan).ConfigureAwait(false);

            if (expectedPageCount is { } expected && target.EmittedPages != expected)
            {
                throw new InvalidOperationException(
                    $"The report emission wrote {target.EmittedPages} page(s) but the counting pass counted {expected} page(s); the report model must be deterministic and replayable.");
            }
        }
        finally
        {
            writer.ResourceLimit = previousLimit;
        }
    }

    private static PdfReportLayoutOptions ApplyPageLimit(PdfReportLayoutOptions layoutOptions, PdfStreamingDocumentWriter writer)
    {
        var remaining = writer.Options.MaxPages - writer.PageCount;

        if (remaining <= 0)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document has reached the limit of {writer.Options.MaxPages} pages set by PdfStreamingWriterOptions.MaxPages."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxPages,
                    Stage = PdfLimitStages.ReportStream,
                    Operation = "render report",
                    ActualValue = writer.PageCount + 1L,
                    ConfiguredLimit = writer.Options.MaxPages,
                    Unit = "pages",
                    Remedy = "Raise PdfStreamingWriterOptions.MaxPages or split the report.",
                });
        }

        var effective = layoutOptions.MaxPages is { } maxPages ? Math.Min(maxPages, remaining) : remaining;
        return layoutOptions with { MaxPages = effective };
    }
}
