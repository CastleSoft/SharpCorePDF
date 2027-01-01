namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The visual table flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    private async ValueTask PlanVisualTableAsync(PdfReportTableElement element)
    {
        var grid = PdfReportVisualTable.Build(element.Table, element.Options, ContentLeft, ContentWidth);
        var options = element.Options;
        var includeLayouts = target!.RequiresLineContent;
        var fastSingleLineText = target is IPdfReportVisualFastTarget;
        long headerCharge = EstimateVisualRows(grid, 0, grid.HeaderRowCount)
            + EstimateVisualRows(grid, grid.FooterStart, grid.FooterRowCount);
        headerCharge = Math.Max(1L, headerCharge);
        budget.Reserve(headerCharge, "table header");
        long rowHeightCharge = 0L;
        long firstRowCharge = 0L;
        double[]? rowHeights = null;

        try
        {
            if (grid.HasRowSpans)
            {
                rowHeightCharge = Math.Max(1L, grid.Rows.Count * 16L);
                budget.Reserve(rowHeightCharge, "table row metrics");
                rowHeights = ComputeAllVisualRowHeights(grid);
            }

            var headerLayouts = MeasureVisualRowRange(grid, 0, grid.HeaderRowCount, rowHeights, includeLayouts, fastSingleLineText);
            var footerLayouts = MeasureVisualRowRange(grid, grid.FooterStart, grid.FooterRowCount, rowHeights, includeLayouts, fastSingleLineText);
            var headerHeight = headerLayouts.Sum(layout => layout.Height);
            var footerHeight = footerLayouts.Sum(layout => layout.Height);

            if (headerHeight > ContentHeight + Tolerance)
            {
                throw new InvalidOperationException(
                    $"The table header is {PdfReportVisualGeometry.Format(headerHeight)} points tall and does not fit the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
            }

            if (headerHeight + footerHeight > ContentHeight + Tolerance)
            {
                throw new InvalidOperationException(
                    $"The table header and footer are {PdfReportVisualGeometry.Format(headerHeight + footerHeight)} points tall and do not fit the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
            }

            var footerReserve = options.RepeatFooter ? footerHeight : 0d;
            var fullBodyArea = ContentHeight - headerHeight - footerReserve;

            if (fullBodyArea <= Tolerance)
            {
                throw new InvalidOperationException(
                    $"The table header and repeating footer leave no positive room for table rows in the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
            }

            PdfReportVisualRowLayout? firstRow = null;

            if (grid.BodyRowCount > 0)
            {
                var firstIndex = grid.BodyStart;
                firstRowCharge = Math.Max(1L, EstimateVisualRow(grid, firstIndex));
                budget.Reserve(firstRowCharge, "table row");
                firstRow = MeasureVisualRow(grid, firstIndex, rowHeights?[firstIndex], includeLayouts, fastSingleLineText);
                var firstBlockHeight = VisualBlockHeight(grid, firstIndex, rowHeights, firstRow.Height);
                var minimumFirst = VisualFirstRowMinimum(
                    firstRow,
                    firstBlockHeight,
                    firstIndex,
                    grid,
                    options,
                    fullBodyArea);
                var requiredAtStart = headerHeight + minimumFirst + footerReserve;

                if (CursorY + requiredAtStart > ContentBottom + Tolerance)
                {
                    await NewPageAsync().ConfigureAwait(false);

                    if (ContentTop + requiredAtStart > ContentBottom + Tolerance)
                    {
                        throw new InvalidOperationException(
                            $"The table header, its first row and its repeating footer do not fit the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
                    }
                }
            }
            else if (CursorY + headerHeight + footerHeight > ContentBottom + Tolerance)
            {
                await NewPageAsync().ConfigureAwait(false);

                if (ContentTop + headerHeight + footerHeight > ContentBottom + Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The table header and footer do not fit the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
                }
            }

            var chunk = new PdfReportVisualPageChunk();
            AddVisualRows(chunk, grid, 0, grid.HeaderRowCount, headerLayouts, 0, CursorY, rowHeights);
            CursorY += headerHeight;

            for (var rowIndex = grid.BodyStart; rowIndex < grid.FooterStart; rowIndex++)
            {
                PdfReportVisualRowLayout rowLayout;
                long rowCharge;

                if (rowIndex == grid.BodyStart && firstRow is not null)
                {
                    rowLayout = firstRow;
                    rowCharge = firstRowCharge;
                    firstRowCharge = 0L;
                }
                else
                {
                    rowCharge = Math.Max(1L, EstimateVisualRow(grid, rowIndex));
                    budget.Reserve(rowCharge, "table row");
                    rowLayout = MeasureVisualRow(grid, rowIndex, rowHeights?[rowIndex], includeLayouts, fastSingleLineText);
                }

                try
                {
                    var blockHeight = VisualBlockHeight(grid, rowIndex, rowHeights, rowLayout.Height);
                    var blockHasRowSpan = grid.RowBlockEnd[rowIndex] > rowIndex + 1;

                    if (blockHeight <= RemainingVisualBody(footerReserve) + Tolerance)
                    {
                        AddVisualRows(chunk, grid, rowIndex, rowIndex + 1, [rowLayout], 0, CursorY, rowHeights);
                        CursorY += rowLayout.Height;
                        continue;
                    }

                    var continuationBodyArea = ContentHeight - footerReserve - (options.RepeatHeader ? headerHeight : 0d);

                    if (blockHeight <= continuationBodyArea + Tolerance)
                    {
                        await BreakVisualTablePageAsync(
                            chunk,
                            grid,
                            headerLayouts,
                            headerHeight,
                            footerLayouts,
                            footerHeight,
                            footerReserve,
                            options,
                            rowHeights).ConfigureAwait(false);
                        AddVisualRows(chunk, grid, rowIndex, rowIndex + 1, [rowLayout], 0, CursorY, rowHeights);
                        CursorY += rowLayout.Height;
                        continue;
                    }

                    if (blockHasRowSpan)
                    {
                        throw new InvalidOperationException(
                            $"Table row {rowIndex - grid.BodyStart + 1} and the rows it spans are {PdfReportVisualGeometry.Format(blockHeight)} points tall and cannot be split across pages because they contain a row span; keep the span within a page or use a smaller row.");
                    }

                    if (options.RowBreakPolicy == PdfReportRowBreakPolicy.KeepTogether)
                    {
                        throw new InvalidOperationException(
                            $"Table row {rowIndex - grid.BodyStart + 1} is {PdfReportVisualGeometry.Format(rowLayout.Height)} points tall and does not fit the {PdfReportVisualGeometry.Format(fullBodyArea)} points below the table header; use PdfReportRowBreakPolicy.AllowSplit or a smaller row.");
                    }

                    if (grid.RowIsAtomic[rowIndex])
                    {
                        throw new InvalidOperationException(
                            $"Table row {rowIndex - grid.BodyStart + 1} is {PdfReportVisualGeometry.Format(rowLayout.Height)} points tall and cannot be split across pages because it contains {AtomicRowReason(grid, rowIndex)}; keep it within a page or use a smaller row.");
                    }

                    await PlaceSplitVisualRowAsync(
                        chunk,
                        grid,
                        rowLayout,
                        rowIndex,
                        headerLayouts,
                        headerHeight,
                        footerLayouts,
                        footerHeight,
                        footerReserve,
                        options,
                        rowHeights).ConfigureAwait(false);
                }
                finally
                {
                    budget.Release(rowCharge);
                }
            }

            if (footerLayouts.Count > 0)
            {
                AddVisualRows(chunk, grid, grid.FooterStart, grid.Rows.Count, footerLayouts, 0, CursorY, rowHeights);
                CursorY += footerHeight;
            }

            EmitVisualChunk(chunk, grid, options);
            RecycleVisualChunk(chunk);
            CursorY += options.SpaceAfter;
        }
        finally
        {
            budget.Release(firstRowCharge);
            budget.Release(rowHeightCharge);
            budget.Release(headerCharge);
        }
    }

    private async ValueTask BreakVisualTablePageAsync(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        List<PdfReportVisualRowLayout> headerLayouts,
        double headerHeight,
        List<PdfReportVisualRowLayout> footerLayouts,
        double footerHeight,
        double footerReserve,
        PdfReportTableOptions options,
        double[]? rowHeights)
    {
        if (footerReserve > 0d && footerLayouts.Count > 0)
        {
            AddVisualRows(chunk, grid, grid.FooterStart, grid.Rows.Count, footerLayouts, 0, ContentBottom - footerHeight, rowHeights);
        }

        EmitVisualChunk(chunk, grid, options);
        RecycleVisualChunk(chunk);
        await NewPageAsync().ConfigureAwait(false);

        if (options.RepeatHeader && headerLayouts.Count > 0)
        {
            AddVisualRows(chunk, grid, 0, grid.HeaderRowCount, headerLayouts, 0, CursorY, rowHeights);
            CursorY += headerHeight;
        }
    }

    private async ValueTask PlaceSplitVisualRowAsync(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        PdfReportVisualRowLayout rowLayout,
        int rowIndex,
        List<PdfReportVisualRowLayout> headerLayouts,
        double headerHeight,
        List<PdfReportVisualRowLayout> footerLayouts,
        double footerHeight,
        double footerReserve,
        PdfReportTableOptions options,
        double[]? rowHeights)
    {
        var maxLines = 0;
        var lineHeight = 0d;
        var paddingVertical = 0d;

        foreach (var metric in rowLayout.Metrics)
        {
            maxLines = Math.Max(maxLines, metric.LineCount);
            lineHeight = Math.Max(lineHeight, metric.LineHeight);
            paddingVertical = Math.Max(paddingVertical, metric.Cell.Padding.Vertical);
        }

        var start = 0;
        var remainingLines = maxLines;
        var firstChunk = true;
        var includeCells = target!.RequiresLineContent;

        while (remainingLines > 0)
        {
            var capacity = LinesThatFit(RemainingVisualBody(footerReserve) - paddingVertical, lineHeight);

            if (capacity <= 0)
            {
                await BreakVisualTablePageAsync(
                    chunk,
                    grid,
                    headerLayouts,
                    headerHeight,
                    footerLayouts,
                    footerHeight,
                    footerReserve,
                    options,
                    rowHeights).ConfigureAwait(false);
                capacity = LinesThatFit(RemainingVisualBody(footerReserve) - paddingVertical, lineHeight);

                if (capacity <= 0)
                {
                    throw new InvalidOperationException(
                        $"One line of a table row with its padding is {PdfReportVisualGeometry.Format(lineHeight + paddingVertical)} points tall and does not fit below the table header in the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
                }
            }

            var take = Math.Min(remainingLines, capacity);

            if (remainingLines - take == 1 && take >= 3)
            {
                take--;
            }

            var chunkHeight = (take * lineHeight) + paddingVertical;
            var lastChunk = remainingLines - take == 0;
            RecordWork();

            if (includeCells)
            {
                foreach (var metric in rowLayout.Metrics)
                {
                    var cell = metric.Cell;
                    var entry = AcquireVisualPageCell();
                    entry.Cell = cell;
                    entry.Metrics = metric;
                    entry.Left = grid.CellLeft(cell);
                    entry.Top = CursorY;
                    entry.Width = grid.CellWidth(cell);
                    entry.Height = chunkHeight;
                    entry.StartLine = start;
                    entry.LineCount = take;
                    entry.IsSplitChunk = true;
                    entry.SuppressTopEdge = !firstChunk;
                    entry.SuppressBottomEdge = !lastChunk;
                    chunk.Cells.Add(entry);
                }
            }

            CursorY += chunkHeight;
            start += take;
            remainingLines -= take;
            firstChunk = false;

            if (remainingLines > 0)
            {
                await BreakVisualTablePageAsync(
                    chunk,
                    grid,
                    headerLayouts,
                    headerHeight,
                    footerLayouts,
                    footerHeight,
                    footerReserve,
                    options,
                    rowHeights).ConfigureAwait(false);
            }
        }

        _ = rowIndex;
    }

}
