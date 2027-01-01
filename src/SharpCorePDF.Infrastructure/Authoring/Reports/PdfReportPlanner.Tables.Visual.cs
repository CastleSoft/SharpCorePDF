namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The visual table flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    private async ValueTask PlanVisualTableAsync(PdfReportTableElement element)
    {
        var grid = PdfReportVisualTable.Build(element.Table, element.Options, ContentLeft, ContentWidth);
        var options = element.Options;
        var state = new VisualTableState
        {
            Grid = grid,
            Options = options,
            IncludeLayouts = target!.RequiresLineContent,
            FastSingleLineText = target is IPdfReportVisualFastTarget,
        };
        long headerCharge = EstimateVisualRows(grid, 0, grid.HeaderRowCount)
            + EstimateVisualRows(grid, grid.FooterStart, grid.FooterRowCount);
        headerCharge = Math.Max(1L, headerCharge);
        budget.Reserve(headerCharge, "table header");

        try
        {
            await PrepareVisualTableAsync(state).ConfigureAwait(false);
            var chrome = state.Chrome!;
            var rowHeights = state.RowHeights;
            var fullBodyArea = state.FullBodyArea;
            var chunk = new PdfReportVisualPageChunk();
            AddVisualRows(chunk, grid, 0, grid.HeaderRowCount, chrome.HeaderLayouts, 0, CursorY, rowHeights);
            CursorY += chrome.HeaderHeight;

            for (var rowIndex = grid.BodyStart; rowIndex < grid.FooterStart; rowIndex++)
            {
                var rowLayout = ResolveVisualBodyRow(state, rowIndex, out var rowCharge);

                try
                {
                    var blockHeight = VisualBlockHeight(grid, rowIndex, rowHeights, rowLayout.Height);
                    var blockHasRowSpan = grid.RowBlockEnd[rowIndex] > rowIndex + 1;

                    if (blockHeight <= RemainingVisualBody(chrome.FooterReserve) + Tolerance)
                    {
                        AddVisualRows(chunk, grid, rowIndex, rowIndex + 1, [rowLayout], 0, CursorY, rowHeights);
                        CursorY += rowLayout.Height;
                        continue;
                    }

                    var continuationBodyArea = ContentHeight - chrome.FooterReserve - (options.RepeatHeader ? chrome.HeaderHeight : 0d);

                    if (blockHeight <= continuationBodyArea + Tolerance)
                    {
                        await BreakVisualTablePageAsync(chunk, grid, chrome).ConfigureAwait(false);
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

                    await PlaceSplitVisualRowAsync(chunk, grid, rowLayout, rowIndex, chrome).ConfigureAwait(false);
                }
                finally
                {
                    budget.Release(rowCharge);
                }
            }

            if (chrome.FooterLayouts.Count > 0)
            {
                AddVisualRows(chunk, grid, grid.FooterStart, grid.Rows.Count, chrome.FooterLayouts, 0, CursorY, rowHeights);
                CursorY += chrome.FooterHeight;
            }

            EmitVisualChunk(chunk, grid, options);
            RecycleVisualChunk(chunk);
            CursorY += options.SpaceAfter;
        }
        finally
        {
            budget.Release(state.FirstRowCharge);
            budget.Release(state.RowHeightCharge);
            budget.Release(headerCharge);
        }
    }

    private async ValueTask PrepareVisualTableAsync(VisualTableState state)
    {
        var grid = state.Grid;
        var options = state.Options;

        if (grid.HasRowSpans)
        {
            state.RowHeightCharge = Math.Max(1L, grid.Rows.Count * 16L);
            budget.Reserve(state.RowHeightCharge, "table row metrics");
            state.RowHeights = ComputeAllVisualRowHeights(grid);
        }

        var headerLayouts = MeasureVisualRowRange(grid, 0, grid.HeaderRowCount, state.RowHeights, state.IncludeLayouts, state.FastSingleLineText);
        var footerLayouts = MeasureVisualRowRange(grid, grid.FooterStart, grid.FooterRowCount, state.RowHeights, state.IncludeLayouts, state.FastSingleLineText);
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
        var chrome = new VisualChromeContext(
            headerLayouts,
            headerHeight,
            footerLayouts,
            footerHeight,
            footerReserve,
            options,
            state.RowHeights);
        var fullBodyArea = ContentHeight - headerHeight - footerReserve;

        if (fullBodyArea <= Tolerance)
        {
            throw new InvalidOperationException(
                $"The table header and repeating footer leave no positive room for table rows in the {PdfReportVisualGeometry.Format(ContentHeight)} point report content area.");
        }

        if (grid.BodyRowCount > 0)
        {
            var firstIndex = grid.BodyStart;
            state.FirstRowCharge = Math.Max(1L, EstimateVisualRow(grid, firstIndex));
            budget.Reserve(state.FirstRowCharge, "table row");
            state.FirstRow = MeasureVisualRow(grid, firstIndex, state.RowHeights?[firstIndex], state.IncludeLayouts, state.FastSingleLineText);
            var firstBlockHeight = VisualBlockHeight(grid, firstIndex, state.RowHeights, state.FirstRow.Height);
            var minimumFirst = VisualFirstRowMinimum(
                state.FirstRow,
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

        state.Chrome = chrome;
        state.FullBodyArea = fullBodyArea;
    }

    private PdfReportVisualRowLayout ResolveVisualBodyRow(
        VisualTableState state,
        int rowIndex,
        out long rowCharge)
    {
        if (rowIndex == state.Grid.BodyStart && state.FirstRow is not null)
        {
            rowCharge = state.FirstRowCharge;
            state.FirstRowCharge = 0L;
            return state.FirstRow;
        }

        rowCharge = Math.Max(1L, EstimateVisualRow(state.Grid, rowIndex));
        budget.Reserve(rowCharge, "table row");
        return MeasureVisualRow(state.Grid, rowIndex, state.RowHeights?[rowIndex], state.IncludeLayouts, state.FastSingleLineText);
    }

    private async ValueTask BreakVisualTablePageAsync(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        VisualChromeContext chrome)
    {
        if (chrome.FooterReserve > 0d && chrome.FooterLayouts.Count > 0)
        {
            AddVisualRows(chunk, grid, grid.FooterStart, grid.Rows.Count, chrome.FooterLayouts, 0, ContentBottom - chrome.FooterHeight, chrome.RowHeights);
        }

        EmitVisualChunk(chunk, grid, chrome.Options);
        RecycleVisualChunk(chunk);
        await NewPageAsync().ConfigureAwait(false);

        if (chrome.Options.RepeatHeader && chrome.HeaderLayouts.Count > 0)
        {
            AddVisualRows(chunk, grid, 0, grid.HeaderRowCount, chrome.HeaderLayouts, 0, CursorY, chrome.RowHeights);
            CursorY += chrome.HeaderHeight;
        }
    }

    private async ValueTask PlaceSplitVisualRowAsync(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        PdfReportVisualRowLayout rowLayout,
        int rowIndex,
        VisualChromeContext chrome)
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
            var capacity = LinesThatFit(RemainingVisualBody(chrome.FooterReserve) - paddingVertical, lineHeight);

            if (capacity <= 0)
            {
                await BreakVisualTablePageAsync(chunk, grid, chrome).ConfigureAwait(false);
                capacity = LinesThatFit(RemainingVisualBody(chrome.FooterReserve) - paddingVertical, lineHeight);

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
                AddSplitRowCells(
                    chunk,
                    grid,
                    rowLayout,
                    new SplitChunkPlacement(start, take, chunkHeight, !firstChunk, !lastChunk));
            }

            CursorY += chunkHeight;
            start += take;
            remainingLines -= take;
            firstChunk = false;

            if (remainingLines > 0)
            {
                await BreakVisualTablePageAsync(chunk, grid, chrome).ConfigureAwait(false);
            }
        }

        _ = rowIndex;
    }

    private void AddSplitRowCells(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        PdfReportVisualRowLayout rowLayout,
        SplitChunkPlacement placement)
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
            entry.Height = placement.Height;
            entry.StartLine = placement.StartLine;
            entry.LineCount = placement.LineCount;
            entry.IsSplitChunk = true;
            entry.SuppressTopEdge = placement.SuppressTopEdge;
            entry.SuppressBottomEdge = placement.SuppressBottomEdge;
            chunk.Cells.Add(entry);
        }
    }

    private sealed record SplitChunkPlacement(
        int StartLine,
        int LineCount,
        double Height,
        bool SuppressTopEdge,
        bool SuppressBottomEdge);

    private sealed record VisualChromeContext(
        List<PdfReportVisualRowLayout> HeaderLayouts,
        double HeaderHeight,
        List<PdfReportVisualRowLayout> FooterLayouts,
        double FooterHeight,
        double FooterReserve,
        PdfReportTableOptions Options,
        double[]? RowHeights);

    private sealed class VisualTableState
    {
        public required PdfReportVisualTable Grid { get; init; }

        public required PdfReportTableOptions Options { get; init; }

        public required bool IncludeLayouts { get; init; }

        public required bool FastSingleLineText { get; init; }

        public double[]? RowHeights { get; set; }

        public long RowHeightCharge { get; set; }

        public VisualChromeContext? Chrome { get; set; }

        public double FullBodyArea { get; set; }

        public PdfReportVisualRowLayout? FirstRow { get; set; }

        public long FirstRowCharge { get; set; }
    }
}
