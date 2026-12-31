using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The composition block flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    /// <summary>Plans one composition block in the flow.</summary>
    /// <param name="block">The block to place.</param>
    /// <param name="sequence">The complete planning sequence for keep-with-next lookahead.</param>
    /// <param name="index">The block's index in the sequence.</param>
    /// <returns>A task that completes when the block was placed.</returns>
    private async ValueTask PlanBlockAsync(
        PdfReportBlock block,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        switch (block)
        {
            case PdfReportHeading heading:
                await PlanHeadingAsync(heading, sequence, index).ConfigureAwait(false);
                break;

            case PdfReportHorizontalRule rule:
                await PlanHorizontalRuleAsync(rule, sequence, index).ConfigureAwait(false);
                break;

            case PdfReportSpacer spacer:
                await PlanSpacerAsync(spacer, sequence, index).ConfigureAwait(false);
                break;

            case PdfReportTextBlock text:
                await PlanTextBlockAsync(text).ConfigureAwait(false);
                break;

            case PdfReportFigure figure:
                await PlanFigureAsync(figure, sequence, index).ConfigureAwait(false);
                break;

            case PdfReportCallout callout:
                await PlanCalloutAsync(callout, sequence, index).ConfigureAwait(false);
                break;

            default:
                throw new InvalidOperationException(
                    $"The report block type '{block.GetType().Name}' is not one the planner knows.");
        }
    }

    /// <summary>Applies a pending break and starts the page a block will be placed on.</summary>
    /// <param name="options">The block options.</param>
    /// <returns>A task that completes when the page is active.</returns>
    private async ValueTask PrepareBlockAsync(PdfReportBlockOptions options)
    {
        if (options.BreakBefore == PdfReportBreakPolicy.Force && pageOpen && pageHasContent)
        {
            pendingBreak = true;
        }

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

    /// <summary>Gets the spacing inserted before a block on the active page.</summary>
    /// <param name="options">The block options.</param>
    /// <returns>The spacing in points; zero at the top of a fresh page.</returns>
    private double LeadingSpace(PdfReportBlockOptions options) =>
        pageHasContent ? options.SpaceBefore : 0d;

    /// <summary>Gets the height required after a block to keep it with the following content.</summary>
    /// <param name="block">The current block.</param>
    /// <param name="sequence">The planning sequence.</param>
    /// <param name="index">The current block's index.</param>
    /// <returns>The required height after the block, or zero when no keep applies.</returns>
    private double KeepHeightAfter(
        PdfReportBlock block,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        if (block.Options.BreakAfter == PdfReportBreakPolicy.Force)
        {
            return 0d;
        }

        var nextIndex = index + 1;

        if (nextIndex >= sequence.Count)
        {
            return 0d;
        }

        var next = sequence[nextIndex];
        var nextBlock = next as PdfReportBlockElement;
        var linked = block.Options.WantsKeepWithNext
            || (nextBlock is not null && nextBlock.Block.Options.WantsKeepWithPrevious);

        if (!linked)
        {
            return 0d;
        }

        var gap = block.Options.SpaceAfter;

        switch (next)
        {
            case PdfReportSectionElement:
            case PdfReportPageBreakElement:
                return 0d;

            case PdfReportParagraphElement paragraph:
                return gap + MeasureParagraphMinimumHeight(paragraph);

            case PdfReportTableElement table:
                return gap + MeasureTableMinimumHeight(table);

            case PdfReportBlockElement following:
                if (following.Block.Options.BreakBefore == PdfReportBreakPolicy.Force)
                {
                    return 0d;
                }

                return gap
                    + following.Block.Options.SpaceBefore
                    + MeasureBlockHeight(following.Block)
                    + KeepHeightAfter(following.Block, sequence, nextIndex);

            default:
                return 0d;
        }
    }

    /// <summary>Measures the minimum height of a block for keep-with-next lookahead.</summary>
    /// <param name="block">The following block.</param>
    /// <returns>The height in points.</returns>
    private double MeasureBlockHeight(PdfReportBlock block)
    {
        switch (block)
        {
            case PdfReportHeading heading:
                return LayoutLines(heading.Text, heading.Style, PdfTextAlignment.Left, ContentWidth).LineCount
                    * LineHeight(heading.Style);

            case PdfReportHorizontalRule rule:
                return rule.Line.Width;

            case PdfReportSpacer spacer:
                return spacer.Height;

            case PdfReportTextBlock text:
                return MeasureParagraphMinimumLines(text.Text, text.Style, text.ParagraphOptions)
                    * LineHeight(text.Style);

            case PdfReportFigure figure:
                return MeasureFigure(figure).TotalHeight;

            case PdfReportCallout callout:
                return MeasureCallout(callout).PanelHeight;

            default:
                throw new InvalidOperationException(
                    $"The report block type '{block.GetType().Name}' is not one the planner knows.");
        }
    }

    /// <summary>Measures the minimum height of a paragraph for keep-with-next lookahead.</summary>
    /// <param name="paragraph">The following paragraph.</param>
    /// <returns>The height of one or two lines in points.</returns>
    private double MeasureParagraphMinimumHeight(PdfReportParagraphElement paragraph) =>
        MeasureParagraphMinimumLines(paragraph.Text, paragraph.Style, paragraph.Options)
        * LineHeight(paragraph.Style);

    /// <summary>Counts up to two wrapped lines of a paragraph without retaining them.</summary>
    /// <param name="text">The paragraph text.</param>
    /// <param name="style">The paragraph style.</param>
    /// <param name="options">The paragraph options.</param>
    /// <returns>The minimum line count, from one to two.</returns>
    private int MeasureParagraphMinimumLines(
        string text,
        PdfTextStyle style,
        PdfReportParagraphOptions options)
    {
        var lineHeight = LineHeight(style);
        Action? stopCheck = guard is null ? null : guard.ThrowIfStopped;
        measureWalker.Reset(text, style, options.Alignment, ContentWidth, lineHeight, stopCheck);

        var first = measureWalker.NextLine();
        var second = first && measureWalker.NextLine();
        var estimated = measureWalker.EstimatedBytes;
        budget.Reserve(estimated, "paragraph lookahead");
        budget.Release(estimated);
        return second ? 2 : 1;
    }

    /// <summary>Measures the minimum height of a table's header and first row chunk.</summary>
    /// <param name="element">The following table.</param>
    /// <returns>The height in points.</returns>
    private double MeasureTableMinimumHeight(PdfReportTableElement element)
    {
        var columns = element.Table.Columns;
        var options = element.Options;
        var (_, innerWidths) = ColumnGeometry(columns, options.CellPadding);
        var headerLayouts = WrapCells(
            columns.Select(column => column.Header).ToArray(),
            options.HeaderStyle,
            innerWidths,
            columns);
        var headerLineHeight = LineHeight(options.HeaderStyle);
        var headerHeight = (MaxLineCount(headerLayouts) * headerLineHeight) + (2d * options.CellPadding);

        if (element.Table.Rows.Count == 0)
        {
            return headerHeight;
        }

        var cellLineHeight = LineHeight(options.CellStyle);
        var firstRow = BuildRow(element.Table.Rows[0], options, columns, innerWidths, cellLineHeight);
        var chunk = Math.Min(firstRow.Height, cellLineHeight + (2d * options.CellPadding));
        return headerHeight + chunk;
    }

    /// <summary>Lays out a block's text in the active content width.</summary>
    /// <param name="text">The text.</param>
    /// <param name="style">The text style.</param>
    /// <param name="alignment">The horizontal alignment.</param>
    /// <param name="width">The layout width.</param>
    /// <returns>The layout.</returns>
    private static PdfTextLayout LayoutLines(
        string text,
        PdfTextStyle style,
        PdfTextAlignment alignment,
        double width) =>
        PdfTextLayouter.Layout(
            text,
            style,
            new PdfTextLayoutOptions(width, alignment, lineHeight: LineHeight(style), breakWords: true));

    private async ValueTask PlanHeadingAsync(
        PdfReportHeading heading,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        var options = heading.Options;
        var lineHeight = LineHeight(heading.Style);
        var charge = EstimateBlockState(heading.Text.Length);
        await PrepareBlockAsync(options).ConfigureAwait(false);
        budget.Reserve(charge, "heading layout");

        try
        {
            while (true)
            {
                var layout = LayoutLines(heading.Text, heading.Style, PdfTextAlignment.Left, ContentWidth);
                var height = layout.LineCount * lineHeight;

                if (height > ContentHeight + Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The heading '{heading.Text}' is {height:0.###} points tall and does not fit the {ContentHeight:0.###} point report content area.");
                }

                var before = LeadingSpace(options);
                var keepAfter = KeepHeightAfter(heading, sequence, index);

                if (before + height + keepAfter <= Remaining + Tolerance || !pageHasContent)
                {
                    var top = CursorY + before;
                    PlaceHeading(heading, layout, lineHeight, top);
                    CursorY = top + height + options.SpaceAfter;
                    SetBreakAfter(options);
                    return;
                }

                await NewPageAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            budget.Release(charge);
        }
    }

    private void PlaceHeading(PdfReportHeading heading, PdfTextLayout layout, double lineHeight, double top)
    {
        var ascent = Ascent(heading.Style);

        for (var index = 0; index < layout.LineCount; index++)
        {
            AddLine(heading.Style, layout.Lines[index], ContentLeft, top + (index * lineHeight) + ascent);
        }

        if (target!.RequiresLineContent && layoutOptions.OutlineHintHandler is { } handler)
        {
            handler(new PdfReportOutlineHint(
                heading.OutlineTitle ?? heading.Text,
                heading.Level,
                currentPage!.PageNumber,
                ContentLeft,
                top));
        }
    }

    private async ValueTask PlanHorizontalRuleAsync(
        PdfReportHorizontalRule rule,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        var options = rule.Options;
        var height = rule.Line.Width;
        await PrepareBlockAsync(options).ConfigureAwait(false);

        while (true)
        {
            if (height > ContentHeight + Tolerance)
            {
                throw new InvalidOperationException(
                    $"The horizontal rule line is {height:0.###} points wide and does not fit the {ContentHeight:0.###} point report content area.");
            }

            var before = LeadingSpace(options);
            var keepAfter = KeepHeightAfter(rule, sequence, index);

            if (before + height + keepAfter <= Remaining + Tolerance || !pageHasContent)
            {
                var top = CursorY + before;
                var length = ContentWidth * rule.WidthFraction;
                var y = top + (height / 2d);
                AddDrawing(PdfReportPageOperation.FromLine(
                    new PdfPoint(ContentLeft, y),
                    new PdfPoint(ContentLeft + length, y),
                    rule.Line.ToStroke()!));
                CursorY = top + height + options.SpaceAfter;
                SetBreakAfter(options);
                return;
            }

            await NewPageAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask PlanSpacerAsync(
        PdfReportSpacer spacer,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        var options = spacer.Options;
        var height = spacer.Height;
        await PrepareBlockAsync(options).ConfigureAwait(false);

        while (true)
        {
            if (height > ContentHeight + Tolerance)
            {
                throw new InvalidOperationException(
                    $"The spacer is {height:0.###} points tall and does not fit the {ContentHeight:0.###} point report content area.");
            }

            var before = LeadingSpace(options);
            var keepAfter = KeepHeightAfter(spacer, sequence, index);

            if (before + height + keepAfter <= Remaining + Tolerance || !pageHasContent)
            {
                var top = CursorY + before;
                RecordWork();
                CursorY = top + height + options.SpaceAfter;
                SetBreakAfter(options);
                return;
            }

            await NewPageAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask PlanTextBlockAsync(PdfReportTextBlock block)
    {
        var options = block.Options;
        await PrepareBlockAsync(options).ConfigureAwait(false);

        if (options.SpaceBefore > 0d && pageHasContent)
        {
            CursorY += options.SpaceBefore;
        }

        var paragraphOptions = new PdfReportParagraphOptions(
            block.ParagraphOptions.Alignment,
            block.ParagraphOptions.SpaceAfter + options.SpaceAfter,
            block.ParagraphOptions.BreakPolicy);
        await PlanParagraphAsync(new PdfReportParagraphElement(block.Text, block.Style, paragraphOptions))
            .ConfigureAwait(false);
        SetBreakAfter(options);
    }

    /// <summary>Marks the next content as starting on a new page when the block asks for a break after.</summary>
    /// <param name="options">The block options.</param>
    private void SetBreakAfter(PdfReportBlockOptions options)
    {
        if (options.BreakAfter == PdfReportBreakPolicy.Force)
        {
            pendingBreak = true;
        }
    }

    private static long EstimateBlockState(int textLength) => 256L + (textLength * 4L);
}
