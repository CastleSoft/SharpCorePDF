using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The table of contents flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    private sealed record TocEntryLayout(string Anchor, string Title, int Level);

    private async ValueTask PlanTableOfContentsAsync(PdfReportTableOfContentsElement toc)
    {
        var options = toc.Options;
        var planScan = this.scan
            ?? throw new InvalidOperationException(
                "A table of contents requires the report scan and the two-pass anchor pass; it cannot be measured in isolation.");
        var descriptors = BuildTocEntries(options, planScan);

        if (descriptors.Count == 0)
        {
            CursorY += options.SpaceAfter;
            return;
        }

        var drawStyle = options.Style.ResolveTextStyle();
        var pageNumberReserve = PdfReportRichTextLayouter.Advance("000000", drawStyle) + options.PageNumberGap;

        foreach (var entry in descriptors)
        {
            var indent = (entry.Level - 1) * options.IndentPerLevel;
            var titleWidth = ContentWidth - indent - pageNumberReserve;

            if (!double.IsFinite(titleWidth) || titleWidth <= 0d)
            {
                throw new InvalidOperationException(
                    $"Table of contents entry '{entry.Anchor}' is indented by {indent:0.###} points, which leaves no positive title width beside the page number column.");
            }

            var titleLayout = richWorkspace.Layout(
                [PdfReportInline.Text(entry.Title, options.Style)],
                new PdfReportParagraphOptions(PdfTextAlignment.Left, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether),
                titleWidth,
                StopCheck);
            budget.Reserve(titleLayout.EstimatedBytes, "table of contents entry");

            try
            {
                await PlaceTocEntryAsync(
                    entry,
                    titleLayout,
                    options,
                    drawStyle,
                    indent,
                    pageNumberReserve).ConfigureAwait(false);
            }
            finally
            {
                budget.Release(titleLayout.EstimatedBytes);
            }
        }

        CursorY += options.SpaceAfter;
    }

    private List<TocEntryLayout> BuildTocEntries(
        PdfReportTableOfContentsOptions options,
        PdfReportPlanScan scan)
    {
        var titlesByAnchor = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var heading in scan.Headings)
        {
            titlesByAnchor[heading.Anchor] = heading.Title;
        }

        var entries = new List<TocEntryLayout>();

        if (options.Entries is { } explicitEntries)
        {
            foreach (var entry in explicitEntries)
            {
                var title = entry.Title
                    ?? (titlesByAnchor.TryGetValue(entry.Anchor, out var headingTitle)
                        ? headingTitle
                        : throw new InvalidOperationException(
                            $"The table of contents entry for anchor '{entry.Anchor}' needs a title because the anchor is not a heading."));
                entries.Add(new TocEntryLayout(entry.Anchor, title, entry.Level));
            }
        }
        else
        {
            foreach (var heading in scan.Headings)
            {
                if (heading.IncludeInTableOfContents && heading.Level <= options.MaxLevel)
                {
                    entries.Add(new TocEntryLayout(heading.Anchor, heading.Title, heading.Level));
                }
            }
        }

        if (entries.Count > layoutOptions.MaxTocEntries)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The table of contents has {entries.Count} entries, more than the MaxTocEntries limit of {layoutOptions.MaxTocEntries}."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxTocEntries,
                    Stage = PdfLimitStages.ReportPlan,
                    Operation = "plan table of contents",
                    ActualValue = entries.Count,
                    ConfiguredLimit = layoutOptions.MaxTocEntries,
                    Unit = "entries",
                    Remedy = "Raise PdfReportLayoutOptions.MaxTocEntries or reduce the table of contents.",
                });
        }

        return entries;
    }

    private async ValueTask PlaceTocEntryAsync(
        TocEntryLayout entry,
        PdfReportRichLayout titleLayout,
        PdfReportTableOfContentsOptions options,
        PdfTextStyle drawStyle,
        double indent,
        double pageNumberReserve)
    {
        _ = pageNumberReserve;
        var entryHeight = TotalLineHeight(titleLayout);
        await EnsureTocEntryFitsAsync(entry, entryHeight).ConfigureAwait(false);

        var titleLeft = ContentLeft + indent;
        var top = CursorY;
        var cursor = top;
        var hasContent = target is not null && target.RequiresLineContent;
        var anchorInfo = hasContent ? ResolveTocAnchor(entry.Anchor) : null;
        var pageText = anchorInfo is null
            ? "0"
            : anchorInfo.ReportPageNumber.ToString(CultureInfo.InvariantCulture);
        var pageNumberWidth = PdfReportRichTextLayouter.Advance(pageText, drawStyle);
        var pageNumberX = ContentLeft + ContentWidth - pageNumberWidth;

        for (var index = 0; index < titleLayout.Lines.Count; index++)
        {
            var line = titleLayout.Lines[index];
            EmitRichLine(line, titleLeft, cursor, markerNumbers: null);
            RecordWork();

            if (index == titleLayout.Lines.Count - 1 && hasContent)
            {
                var baseline = cursor + line.Ascent;
                EmitStyledText(pageText, pageNumberX, baseline, drawStyle);
                DrawTocDotLeaders(
                    options,
                    drawStyle,
                    titleLeft + line.NaturalWidth + 2d,
                    pageNumberX - options.PageNumberGap,
                    baseline);
            }

            cursor += line.Height;
        }

        if (anchorInfo is not null)
        {
            AddTocLink(anchorInfo, top, cursor);
        }

        CursorY = cursor;
    }

    private static double TotalLineHeight(PdfReportRichLayout layout)
    {
        var height = 0d;

        foreach (var line in layout.Lines)
        {
            height += line.Height;
        }

        return height;
    }

    private async ValueTask EnsureTocEntryFitsAsync(TocEntryLayout entry, double entryHeight)
    {
        if (entryHeight > ContentHeight + Tolerance)
        {
            throw CreateTocEntryTooHighException(entry.Anchor, entryHeight);
        }

        if (!(entryHeight > Remaining + Tolerance))
        {
            return;
        }

        await PageBreakForTocEntryAsync(entry, entryHeight).ConfigureAwait(false);
    }

    private async ValueTask PageBreakForTocEntryAsync(TocEntryLayout entry, double entryHeight)
    {
        if (IsFreshPage && !(inColumns && !columnExpanded))
        {
            await NewPageAsync().ConfigureAwait(false);

            if (entryHeight > Remaining + Tolerance)
            {
                throw CreateTocEntryTooHighException(entry.Anchor, entryHeight);
            }

            return;
        }

        await NewPageAsync().ConfigureAwait(false);
        await AdvanceTocEntryPagesAsync(entry, entryHeight).ConfigureAwait(false);
    }

    private async ValueTask AdvanceTocEntryPagesAsync(TocEntryLayout entry, double entryHeight)
    {
        while (entryHeight > Remaining + Tolerance)
        {
            if (IsFreshPage && ColumnTop + ContentHeight <= ContentBottom + Tolerance && !inColumns)
            {
                throw CreateTocEntryTooHighException(entry.Anchor, entryHeight);
            }

            await NewPageAsync().ConfigureAwait(false);
        }
    }

    private InvalidOperationException CreateTocEntryTooHighException(string anchor, double entryHeight) =>
        new(
            $"Table of contents entry '{anchor}' is {entryHeight:0.###} points high and does not fit the {ContentHeight:0.###} point content area.");

    private PdfReportAnchor ResolveTocAnchor(string anchor)
    {
        PdfReportAnchor? anchorInfo = null;

        if (knownAnchors is not null)
        {
            knownAnchors.TryGetValue(anchor, out anchorInfo);
        }

        if (anchorInfo is null && discoveredAnchors.TryGetValue(anchor, out var local))
        {
            anchorInfo = local;
        }

        return anchorInfo
            ?? throw new InvalidOperationException(
                $"The table of contents anchor '{anchor}' has no resolved page number; table of contents page numbers require two-pass planning.");
    }

    private void DrawTocDotLeaders(
        PdfReportTableOfContentsOptions options,
        PdfTextStyle drawStyle,
        double titleEnd,
        double leaderEnd,
        double baseline)
    {
        if (!options.DotLeaders || leaderEnd - titleEnd <= 1d)
        {
            return;
        }

        var leaderStroke = new PdfStroke(
            new PdfPaint(options.Style.ForegroundColor),
            0.5d,
            dashArray: [0.5d, 2.5d]);
        var y = baseline - (drawStyle.FontSize * 0.25d);
        target!.AddOperation(new PdfReportLineOperation(
            new PdfPoint(titleEnd, y),
            new PdfPoint(leaderEnd, y),
            leaderStroke));
    }

    private void AddTocLink(PdfReportAnchor anchorInfo, double topY, double bottomY)
    {
        var topLeft = new PdfRectangle(ContentLeft, topY, ContentLeft + ContentWidth, bottomY);
        var annotationRectangle = new PdfRectangle(
            topLeft.Left,
            PageHeight - topLeft.Top,
            topLeft.Right,
            PageHeight - topLeft.Bottom);
        target!.AddOperation(new PdfReportAnnotationOperation(
            PdfAnnotations.Link(annotationRectangle, anchorInfo.Destination)));
    }
}
