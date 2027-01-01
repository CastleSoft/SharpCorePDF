using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The rich paragraph, heading, link, outline and footnote flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    private const double FootnoteSeparatorGapBefore = 4d;
    private const double FootnoteSeparatorThickness = 0.5d;
    private const double FootnoteSeparatorGapAfter = 2d;
    private const double FootnoteSeparatorHeight = FootnoteSeparatorGapBefore + FootnoteSeparatorThickness + FootnoteSeparatorGapAfter;
    private static readonly PdfStroke FootnoteSeparatorStroke = new(new PdfPaint(new PdfColor(120, 120, 120)), FootnoteSeparatorThickness);

    private double PageHeight => layoutOptions.PageSize.HeightPoints;

    private readonly record struct PageFootnote(int Number, IReadOnlyList<PdfReportRichLine> Lines, long EstimatedBytes);

    private sealed class RichFirstLineState
    {
        public bool Invoked { get; set; }
    }

    private sealed class RichLinkSpan
    {
        public string? Uri { get; set; }

        public string? Anchor { get; set; }

        public double Left { get; set; }

        public double Right { get; set; }

        public double Top { get; set; }

        public double Bottom { get; set; }

        public bool HasSpan { get; set; }
    }

    private async ValueTask PlanRichParagraphAsync(PdfReportRichParagraphElement paragraph)
    {
        var layout = richWorkspace.Layout(
            paragraph.Inlines,
            paragraph.Options,
            ContentWidth,
            StopCheck);
        await PlaceRichLayoutAsync(
            layout,
            paragraph.Options,
            ContentLeft,
            ContentWidth,
            RichFirstLineAction.None,
            applySpaceAfter: true).ConfigureAwait(false);
    }

    private async ValueTask PlanHeadingAsync(PdfReportHeadingElement heading, IPdfReportElement? next)
    {
        var left = ContentLeft;
        var layout = richWorkspace.Layout(
            heading.Inlines,
            heading.Options,
            ContentWidth,
            StopCheck);
        var lines = layout.Lines;
        var headingHeight = 0d;

        for (var index = 0; index < lines.Count; index++)
        {
            headingHeight += lines[index].Height;
        }

        if (heading.KeepWithNext && next is not null && !IsFreshPage)
        {
            var nextHeight = MinimumFirstChunkHeight(next);

            if (headingHeight + heading.Options.SpaceAfter + nextHeight > Remaining + Tolerance
                && headingHeight + heading.Options.SpaceAfter <= ContentHeight + Tolerance
                && headingHeight + heading.Options.SpaceAfter + nextHeight <= ContentHeight + Tolerance)
            {
                await NewPageAsync().ConfigureAwait(false);
                left = ContentLeft;
            }
        }

        var anchor = TracksAnchors ? heading.Anchor ?? $"heading-{++autoHeadingOrdinal}" : null;
        var firstLine = new RichFirstLineAction
        {
            Kind = RichFirstLineKind.Heading,
            Heading = heading,
            Anchor = anchor,
        };

        await PlaceRichLayoutAsync(
            layout,
            heading.Options,
            left,
            ContentWidth,
            firstLine,
            applySpaceAfter: true).ConfigureAwait(false);
    }

    /// <summary>Places a laid-out rich paragraph across pages, columns and footnotes.</summary>
    /// <param name="layout">The laid-out lines.</param>
    /// <param name="options">The alignment, spacing and break policy.</param>
    /// <param name="left">The x coordinate of the paragraph's left edge.</param>
    /// <param name="width">The width the paragraph was laid out in.</param>
    /// <param name="firstLineAction">The action to invoke with the top of the first placed line.</param>
    /// <param name="applySpaceAfter">Whether to add the paragraph's trailing space.</param>
    /// <returns>A task that completes when the paragraph was placed.</returns>
    private async ValueTask PlaceRichLayoutAsync(
        PdfReportRichLayout layout,
        PdfReportParagraphOptions options,
        double left,
        double width,
        RichFirstLineAction firstLineAction,
        bool applySpaceAfter)
    {
        _ = width;
        var leftInset = left - ContentLeft;
        budget.Reserve(layout.EstimatedBytes, "rich paragraph lines");

        try
        {
            var lines = layout.Lines;
            var lineCount = lines.Count;

            if (lineCount == 0)
            {
                if (applySpaceAfter)
                {
                    CursorY += options.SpaceAfter;
                }

                return;
            }

            ValidateRichLineHeights(lines);
            var index = 0;
            var firstLineState = new RichFirstLineState();

            while (index < lineCount)
            {
                var take = await ResolveRichChunkAsync(lines, index, options).ConfigureAwait(false);

                if (take == 0)
                {
                    continue;
                }

                var placed = 0;

                while (placed < take)
                {
                    if (!await TryPlaceRichLineAsync(lines, index, placed, leftInset, firstLineAction, firstLineState).ConfigureAwait(false))
                    {
                        break;
                    }

                    index++;
                    placed++;
                }
            }

            if (applySpaceAfter)
            {
                CursorY += options.SpaceAfter;
            }
        }
        finally
        {
            budget.Release(layout.EstimatedBytes);
        }
    }

    private bool FreshPageCannotBreak => IsFreshPage && !(inColumns && !columnExpanded);

    private void ValidateRichLineHeights(IReadOnlyList<PdfReportRichLine> lines)
    {
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            if (lines[lineIndex].Height > ContentHeight + Tolerance)
            {
                throw new InvalidOperationException(
                    $"A rich paragraph line is {lines[lineIndex].Height:0.###} points high and does not fit the {ContentHeight:0.###} point report content area.");
            }
        }
    }

    private async ValueTask<int> ResolveRichChunkAsync(
        IReadOnlyList<PdfReportRichLine> lines,
        int index,
        PdfReportParagraphOptions options)
    {
        var capacity = RichLinesThatFit(lines, index, Remaining);

        if (capacity <= 0)
        {
            ThrowIfRichLineCannotAdvance(lines[index].Height, Remaining);
            await NewPageAsync().ConfigureAwait(false);
            return 0;
        }

        var remaining = lines.Count - index;
        var take = remaining <= capacity
            ? remaining
            : ChooseParagraphChunk(options.BreakPolicy, remaining, capacity, RichLinesThatFit(lines, index, ContentHeight));

        if (take >= 0)
        {
            return take;
        }

        if (!FreshPageCannotBreak)
        {
            await NewPageAsync().ConfigureAwait(false);
            return 0;
        }

        return Math.Max(1, capacity);
    }

    private void ThrowIfRichLineCannotAdvance(double lineHeight, double remaining)
    {
        if (FreshPageCannotBreak)
        {
            throw new InvalidOperationException(
                $"A rich paragraph line is {lineHeight:0.###} points high and does not fit the {remaining:0.###} points left in the content area.");
        }
    }

    private async ValueTask<bool> TryPlaceRichLineAsync(
        IReadOnlyList<PdfReportRichLine> lines,
        int index,
        int placed,
        double leftInset,
        RichFirstLineAction firstLineAction,
        RichFirstLineState firstLineState)
    {
        var line = lines[index];
        var top = CursorY;

        if (!TryPrepareLineFootnotes(line, top, out var entries, out var markerNumbers, out var delta))
        {
            if (placed == 0 && FreshPageCannotBreak)
            {
                throw new InvalidOperationException(
                    $"Page {pageCount} cannot hold the line and its footnote in the {ContentHeight:0.###} point content area.");
            }

            await NewPageAsync().ConfigureAwait(false);
            return false;
        }

        var currentLeft = ContentLeft + leftInset;

        if (!firstLineState.Invoked)
        {
            firstLineState.Invoked = true;
            InvokeRichFirstLine(firstLineAction, currentLeft, top);
        }

        CommitLineFootnotes(entries, delta);
        EmitRichLine(line, currentLeft, top, markerNumbers);
        RecordWork();
        CursorY = top + line.Height;
        return true;
    }

    private static int RichLinesThatFit(IReadOnlyList<PdfReportRichLine> lines, int start, double height)
    {
        var used = 0d;
        var count = 0;

        for (var index = start; index < lines.Count; index++)
        {
            var next = used + lines[index].Height;

            if (next > height + Tolerance)
            {
                break;
            }

            used = next;
            count++;
        }

        return count;
    }

    private bool TryPrepareLineFootnotes(
        PdfReportRichLine line,
        double top,
        out List<PageFootnote>? entries,
        out IReadOnlyDictionary<int, int>? markerNumbers,
        out double delta)
    {
        entries = null;
        markerNumbers = null;
        delta = 0d;
        var startWorkspaces = footnoteWorkspaceInUse;
        preparedFootnotes.Clear();
        footnoteMarkers.Clear();
        List<PageFootnote>? prepared = null;

        for (var index = 0; index < line.Fragments.Count; index++)
        {
            if (line.Fragments[index].Footnote is not { } footnote)
            {
                continue;
            }

            if (inColumns)
            {
                throw new InvalidOperationException(
                    "Footnote references are not supported inside a column section; place the footnote in top-level flow content instead.");
            }

            var number = pageFootnotes.Count + (prepared?.Count ?? 0) + 1;
            var style = footnote.Style!;
            var bodyText = string.Create(CultureInfo.InvariantCulture, $"{number}. {footnote.Content}");
            var body = AcquireFootnoteWorkspace().Layout(
                [PdfReportInline.Text(bodyText, style, uri: null, anchor: null)],
                FootnoteParagraphOptions(style.HorizontalAlignment),
                pageContentWidth,
                StopCheck);
            prepared ??= preparedFootnotes;
            prepared.Add(new PageFootnote(number, body.Lines, body.EstimatedBytes));
            footnoteMarkers[index] = number;
        }

        if (prepared is null)
        {
            return top + line.Height <= FlowBottom + Tolerance;
        }

        if (pageFootnotes.Count + prepared.Count > layoutOptions.MaxFootnotesPerPage)
        {
            footnoteWorkspaceInUse = startWorkspaces;

            if (pageFootnotes.Count == 0)
            {
                throw PdfLimitInfo.Attach(
                    new InvalidOperationException(
                        $"Page {pageCount} has {prepared.Count} footnote(s), more than the MaxFootnotesPerPage limit of {layoutOptions.MaxFootnotesPerPage}."),
                    new PdfLimitInfo
                    {
                        LimitName = PdfLimitNames.MaxFootnotesPerPage,
                        Stage = PdfLimitStages.ReportPlan,
                        Operation = "plan page footnotes",
                        ActualValue = prepared.Count,
                        ConfiguredLimit = layoutOptions.MaxFootnotesPerPage,
                        Unit = "footnotes",
                        Remedy = "Raise PdfReportLayoutOptions.MaxFootnotesPerPage or split the footnotes across pages.",
                    });
            }

            return false;
        }

        var added = 0d;

        foreach (var entry in prepared)
        {
            foreach (var part in entry.Lines)
            {
                added += part.Height;
            }
        }

        added += pageFootnotes.Count == 0 ? FootnoteSeparatorHeight : 0d;

        if (top + line.Height > ContentBottom - (footnoteAreaHeight + added) + Tolerance)
        {
            footnoteWorkspaceInUse = startWorkspaces;
            return false;
        }

        entries = prepared;
        markerNumbers = footnoteMarkers;
        delta = added;
        return true;
    }

    private PdfReportRichTextWorkspace AcquireFootnoteWorkspace()
    {
        if (footnoteWorkspaceInUse == footnoteWorkspaces.Count)
        {
            footnoteWorkspaces.Add(new PdfReportRichTextWorkspace());
        }

        return footnoteWorkspaces[footnoteWorkspaceInUse++];
    }

    private void CommitLineFootnotes(List<PageFootnote>? entries, double delta)
    {
        if (entries is null || entries.Count == 0)
        {
            return;
        }

        long estimated = 0;

        foreach (var entry in entries)
        {
            pageFootnotes.Add(entry);
            estimated += entry.EstimatedBytes;
        }

        footnoteAreaHeight += delta;

        if (estimated > 0)
        {
            budget.Reserve(estimated, "page footnotes");
            footnoteBudget += estimated;
        }
    }

    private ValueTask FlushFootnotesAsync()
    {
        if (pageFootnotes.Count == 0)
        {
            ReleaseFootnoteBudget();
            return ValueTask.CompletedTask;
        }

        var top = ContentBottom - footnoteAreaHeight;
        var separatorWidth = Math.Min(180d, pageContentWidth * 0.35d);

        if (separatorWidth > 0d && target is not null && target.RequiresLineContent)
        {
            target.AddOperation(new PdfReportLineOperation(
                new PdfPoint(pageContentLeft, top + FootnoteSeparatorGapBefore),
                new PdfPoint(pageContentLeft + separatorWidth, top + FootnoteSeparatorGapBefore),
                FootnoteSeparatorStroke));
        }

        var cursor = top + FootnoteSeparatorHeight;

        foreach (var entry in pageFootnotes)
        {
            foreach (var line in entry.Lines)
            {
                EmitRichLine(line, pageContentLeft, cursor, markerNumbers: null);
                RecordWork();
                cursor += line.Height;
            }
        }

        pageFootnotes.Clear();
        footnoteAreaHeight = 0d;
        footnoteWorkspaceInUse = 0;
        ReleaseFootnoteBudget();
        return ValueTask.CompletedTask;
    }

    private void ReleaseFootnoteBudget()
    {
        if (footnoteBudget > 0)
        {
            budget.Release(footnoteBudget);
            footnoteBudget = 0;
        }
    }

    private void EmitRichLine(
        PdfReportRichLine line,
        double left,
        double top,
        IReadOnlyDictionary<int, int>? markerNumbers)
    {
        if (target is null || !target.RequiresLineContent)
        {
            return;
        }

        var baseline = top + line.Ascent;
        EmitRichFragmentBackgrounds(line, left, baseline);
        EmitRichImages(line, left, baseline);
        EmitRichFragments(line, left, baseline, markerNumbers);
        EmitRichFragmentDecorations(line, left, baseline);
        EmitRichLinkSpans(line, left, baseline);
        EmitRichImageLinks(line, left, baseline);
    }

    private void EmitRichFragmentBackgrounds(PdfReportRichLine line, double left, double baseline)
    {
        for (var index = 0; index < line.Fragments.Count; index++)
        {
            var fragment = line.Fragments[index];

            if (fragment.SourceStyle.Background.IsNone || fragment.Width <= 0d)
            {
                continue;
            }

            var backgroundTop = baseline - fragment.Ascent;
            var backgroundBottom = baseline + fragment.Descent;
            var bounds = new PdfRectangle(left + fragment.X, backgroundTop, left + fragment.X + fragment.Width, backgroundBottom);

            if (bounds.Height > 0d)
            {
                target!.AddOperation(new PdfReportRectangleOperation(bounds, fragment.SourceStyle.Background.ToPaint(), null));
            }
        }
    }

    private void EmitRichImages(PdfReportRichLine line, double left, double baseline)
    {
        foreach (var image in line.Images)
        {
            target!.AddOperation(new PdfReportImageOperation(
                image.Image,
                left + image.X,
                baseline - image.Height,
                image.Width,
                image.Height));
        }
    }

    private void EmitRichFragments(
        PdfReportRichLine line,
        double left,
        double baseline,
        IReadOnlyDictionary<int, int>? markerNumbers)
    {
        for (var index = 0; index < line.Fragments.Count; index++)
        {
            var fragment = line.Fragments[index];

            if (fragment.Footnote is not null)
            {
                var markerNumber = 1;

                if (markerNumbers is not null && markerNumbers.TryGetValue(index, out var assigned))
                {
                    markerNumber = assigned;
                }

                EmitFootnoteMarker(
                    markerNumber,
                    left + fragment.X,
                    baseline,
                    fragment.DrawStyle);
            }
            else if (fragment.TextLength > 0)
            {
                EmitStyledText(fragment.TextSpan, left + fragment.X, baseline, fragment.DrawStyle);
            }
        }
    }

    private void EmitRichFragmentDecorations(PdfReportRichLine line, double left, double baseline)
    {
        foreach (var fragment in line.Fragments)
        {
            if (fragment.Width <= 0d || (!fragment.SourceStyle.Underline && !fragment.SourceStyle.StrikeThrough))
            {
                continue;
            }

            var thickness = Math.Max(0.5d, fragment.DrawStyle.FontSize * 0.07d);
            var paint = ForegroundPaint(fragment.SourceStyle.ForegroundColor);

            if (fragment.SourceStyle.Underline)
            {
                var underlineTop = baseline + (fragment.DrawStyle.FontSize * 0.12d);
                target!.AddOperation(new PdfReportRectangleOperation(
                    new PdfRectangle(left + fragment.X, underlineTop, left + fragment.X + fragment.Width, underlineTop + thickness),
                    paint,
                    null));
            }

            if (fragment.SourceStyle.StrikeThrough)
            {
                var strikeTop = baseline - (fragment.DrawStyle.FontSize * 0.3d) - (thickness / 2d);
                target!.AddOperation(new PdfReportRectangleOperation(
                    new PdfRectangle(left + fragment.X, strikeTop, left + fragment.X + fragment.Width, strikeTop + thickness),
                    paint,
                    null));
            }
        }
    }

    private void EmitRichLinkSpans(PdfReportRichLine line, double left, double baseline)
    {
        var span = new RichLinkSpan();

        for (var index = 0; index < line.Fragments.Count; index++)
        {
            AccumulateRichLinkSpan(span, line.Fragments[index], left, baseline);
        }

        FlushRichLinkSpan(span);
    }

    private void AccumulateRichLinkSpan(
        RichLinkSpan span,
        PdfReportRichFragment fragment,
        double left,
        double baseline)
    {
        if (fragment.Width <= 0d || (fragment.Uri is null && fragment.Anchor is null))
        {
            FlushRichLinkSpan(span);
            return;
        }

        var topY = baseline - fragment.Ascent;
        var bottomY = baseline + Math.Max(fragment.Descent, 0.5d);
        var fragmentLeft = left + fragment.X;
        var fragmentRight = fragmentLeft + fragment.Width;

        if (span.HasSpan
            && span.Uri == fragment.Uri
            && span.Anchor == fragment.Anchor
            && Math.Abs(fragmentLeft - span.Right) <= 0.01d)
        {
            span.Right = fragmentRight;
            span.Top = Math.Min(span.Top, topY);
            span.Bottom = Math.Max(span.Bottom, bottomY);
        }
        else
        {
            FlushRichLinkSpan(span);
            span.Uri = fragment.Uri;
            span.Anchor = fragment.Anchor;
            span.Left = fragmentLeft;
            span.Right = fragmentRight;
            span.Top = topY;
            span.Bottom = bottomY;
            span.HasSpan = true;
        }
    }

    private void FlushRichLinkSpan(RichLinkSpan span)
    {
        if (!span.HasSpan)
        {
            return;
        }

        var rectangle = new PdfRectangle(
            span.Left,
            PageHeight - span.Bottom,
            span.Right,
            PageHeight - span.Top);
        target!.AddOperation(new PdfReportAnnotationOperation(CreateLinkAnnotation(rectangle, span.Uri, span.Anchor)));
        span.HasSpan = false;
    }

    private void EmitRichImageLinks(PdfReportRichLine line, double left, double baseline)
    {
        foreach (var image in line.Images)
        {
            if (image.Uri is null && image.Anchor is null)
            {
                continue;
            }

            var rectangle = new PdfRectangle(
                left + image.X,
                PageHeight - baseline,
                left + image.X + image.Width,
                PageHeight - (baseline - image.Height));
            target!.AddOperation(new PdfReportAnnotationOperation(CreateLinkAnnotation(rectangle, image.Uri, image.Anchor)));
        }
    }

    private void EmitFootnoteMarker(int number, double x, double y, PdfTextStyle style)
    {
        if (target is null || !target.RequiresLineContent)
        {
            return;
        }

        Span<char> buffer = stackalloc char[16];

        if (number.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture))
        {
            EmitStyledText(buffer[..written], x, y, style);
            return;
        }

        EmitStyledText(number.ToString(CultureInfo.InvariantCulture), x, y, style);
    }

    private void EmitStyledText(string text, double x, double y, PdfTextStyle style)
    {
        if (target is null || !target.RequiresLineContent || text.Length == 0)
        {
            return;
        }

        if (target is IPdfReportDirectTextTarget direct)
        {
            direct.AddSpanLine(style, text.AsSpan(), x, y);
            return;
        }

        target.AddOperation(new PdfReportStyledTextOperation(text, x, y, style));
    }

    private void EmitStyledText(ReadOnlySpan<char> text, double x, double y, PdfTextStyle style)
    {
        if (target is null || !target.RequiresLineContent || text.IsEmpty)
        {
            return;
        }

        if (target is IPdfReportDirectTextTarget direct)
        {
            direct.AddSpanLine(style, text, x, y);
            return;
        }

        target.AddOperation(new PdfReportStyledTextOperation(text.ToString(), x, y, style));
    }

    private PdfAnnotation CreateLinkAnnotation(PdfRectangle rectangle, string? uri, string? anchor)
    {
        if (uri is not null)
        {
            return PdfAnnotations.Link(rectangle, uri);
        }

        return PdfAnnotations.Link(rectangle, ResolveAnchorDestination(anchor!));
    }

    private PdfDestination ResolveAnchorDestination(string anchor)
    {
        if (knownAnchors is not null && knownAnchors.TryGetValue(anchor, out var anchorInfo))
        {
            return anchorInfo.Destination;
        }

        if (discoveredAnchors.TryGetValue(anchor, out var local))
        {
            return local.Destination;
        }

        throw new InvalidOperationException(
            $"The report links to the anchor '{anchor}' before it is defined; internal anchor links require two-pass planning.");
    }

    private void RecordAnchor(string name, double left, double top)
    {
        if (!TracksAnchors)
        {
            return;
        }

        var corner = new PdfRectangle(left, PageHeight - top, left, PageHeight - top);
        var destination = new PdfDestination
        {
            PageNumber = pageOffset + pageCount,
            Area = corner,
        };
        discoveredAnchors[name] = new PdfReportAnchor(pageCount, destination);
    }

    private void EmitOutline(PdfReportHeadingElement heading, double left, double top)
    {
        if (measurementOnly || target is not IPdfReportNavigationTarget navigation)
        {
            return;
        }

        var level = heading.Level - 1;

        if (lastOutlineLevel < 0)
        {
            level = 0;
        }
        else
        {
            level = Math.Min(level, lastOutlineLevel + 1);
        }

        lastOutlineLevel = level;
        var corner = new PdfRectangle(left, PageHeight - top, left, PageHeight - top);
        navigation.AddOutline(new PdfReportOutlineEntry(
            level,
            heading.Title,
            new PdfDestination { PageNumber = pageOffset + pageCount, Area = corner },
            heading.IsBookmarkOpen));
    }

    private double MinimumFirstChunkHeight(IPdfReportElement? next)
    {
        if (next is null)
        {
            return 0d;
        }

        return next switch
        {
            PdfReportParagraphElement paragraph => LineHeight(paragraph.Style),
            PdfReportRichParagraphElement rich => FirstInlineHeight(rich.Inlines, rich.Options.Alignment),
            PdfReportHeadingElement heading => FirstInlineHeight(heading.Inlines, heading.Options.Alignment),
            PdfReportListElement list => list.Items.Count > 0 ? FirstInlineHeight(list.Items[0].Inlines, list.Items[0].ParagraphOptions.Alignment) : 0d,
            PdfReportTableElement table => LineHeight(table.Options.HeaderStyle) + LineHeight(table.Options.CellStyle),
            PdfReportCalloutElement callout => FirstInlineHeight(callout.Body, callout.ParagraphOptions.Alignment) + callout.Style.Padding.Top + callout.Style.Padding.Bottom + (callout.Style.Border.Top.Width),
            PdfReportBlockQuoteElement quote => FirstInlineHeight(quote.Body, quote.ParagraphOptions.Alignment) + quote.Style.Padding.Top + quote.Style.Padding.Bottom + (quote.Style.Border.Top.Width),
            PdfReportFigureElement figure => Math.Min(ContentHeight, NaturalFigureHeight(figure)),
            PdfReportSummaryPanelElement panel => LineHeight(panel.LabelStyle.ResolveTextStyle()),
            PdfReportRuleElement rule => rule.Options.SpaceBefore + rule.Options.SpaceAfter + Math.Max(0.5d, rule.Options.Line.Width),
            PdfReportColumnsElement columns => columns.Columns.Elements.Count > 0 ? MinimumFirstChunkHeight(columns.Columns.Elements[0]) : 0d,
            PdfReportTableOfContentsElement toc => LineHeight(toc.Options.Style.ResolveTextStyle()),
            PdfReportBlockElement block => MeasureBlockHeight(block.Block),
            _ => 0d,
        };
    }

    private double FirstInlineHeight(IReadOnlyList<PdfReportInline> inlines, PdfTextAlignment alignment)
    {
        _ = alignment;

        foreach (var inline in inlines)
        {
            if (inline.Kind == PdfReportInlineKind.Image)
            {
                return inline.Height;
            }

            if (inline.Style is { } style)
            {
                var script = inline.Kind == PdfReportInlineKind.Footnote ? PdfReportTextScript.Superscript : inline.Script;
                var effective = richWorkspace.EffectiveStyle(style, script);
                return PdfReportRichTextLayouter.EffectiveLineHeight(style, effective);
            }
        }

        return 0d;
    }
}
