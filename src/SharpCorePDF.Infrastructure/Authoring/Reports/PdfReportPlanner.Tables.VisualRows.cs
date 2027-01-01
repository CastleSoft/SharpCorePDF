namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Row measurement, splitting metrics and work estimates of visual tables.</summary>
internal sealed partial class PdfReportPlanner
{
    private double RemainingVisualBody(double footerReserve) =>
        ContentBottom - footerReserve - CursorY;

    private static string AtomicRowReason(PdfReportVisualTable grid, int rowIndex)
    {
        foreach (var cell in grid.RowCells[rowIndex])
        {
            if (cell.RowSpan > 1)
            {
                return "a row span";
            }
        }

        foreach (var cell in grid.RowCells[rowIndex])
        {
            if (!cell.IsText)
            {
                return "an image or custom cell";
            }
        }

        return "a row span";
    }

    private static double VisualBlockHeight(
        PdfReportVisualTable grid,
        int rowIndex,
        double[]? rowHeights,
        double fallbackHeight)
    {
        var end = grid.RowBlockEnd[rowIndex];

        if (rowHeights is null || end <= rowIndex + 1)
        {
            return fallbackHeight;
        }

        var height = 0d;

        for (var spanned = rowIndex; spanned < end; spanned++)
        {
            height += rowHeights[spanned];
        }

        return height;
    }

    private static double VisualFirstRowMinimum(
        PdfReportVisualRowLayout firstRow,
        double blockHeight,
        int rowIndex,
        PdfReportVisualTable grid,
        PdfReportTableOptions options,
        double fullBodyArea)
    {
        if (blockHeight <= fullBodyArea + Tolerance)
        {
            return blockHeight;
        }

        if (grid.RowIsAtomic[rowIndex])
        {
            throw new InvalidOperationException(
                $"Table row 1 is {PdfReportVisualGeometry.Format(blockHeight)} points tall and cannot be split across pages because it contains {AtomicRowReason(grid, rowIndex)}; keep it within a page or use a smaller row.");
        }

        if (options.RowBreakPolicy == PdfReportRowBreakPolicy.KeepTogether)
        {
            throw new InvalidOperationException(
                $"Table row 1 is {PdfReportVisualGeometry.Format(firstRow.Height)} points tall and does not fit the {PdfReportVisualGeometry.Format(fullBodyArea)} points below the table header; use PdfReportRowBreakPolicy.AllowSplit or a smaller row.");
        }

        var lineHeight = 0d;
        var paddingVertical = 0d;

        foreach (var metric in firstRow.Metrics)
        {
            lineHeight = Math.Max(lineHeight, metric.LineHeight);
            paddingVertical = Math.Max(paddingVertical, metric.Cell.Padding.Vertical);
        }

        var minimum = lineHeight + paddingVertical;

        if (minimum > fullBodyArea + Tolerance)
        {
            throw new InvalidOperationException(
                $"One line of a table row with its padding is {PdfReportVisualGeometry.Format(minimum)} points tall and does not fit the {PdfReportVisualGeometry.Format(fullBodyArea)} points below the table header.");
        }

        return minimum;
    }

    private static List<PdfReportVisualRowLayout> MeasureVisualRowRange(
        PdfReportVisualTable grid,
        int startRow,
        int count,
        double[]? rowHeights,
        bool includeLayouts,
        bool fastSingleLineText)
    {
        var layouts = new List<PdfReportVisualRowLayout>(count);

        for (var rowIndex = startRow; rowIndex < startRow + count; rowIndex++)
        {
            layouts.Add(MeasureVisualRow(grid, rowIndex, rowHeights?[rowIndex], includeLayouts, fastSingleLineText));
        }

        return layouts;
    }

    private static PdfReportVisualRowLayout MeasureVisualRow(
        PdfReportVisualTable grid,
        int rowIndex,
        double? fixedHeight,
        bool includeLayouts,
        bool fastSingleLineText)
    {
        var row = grid.Rows[rowIndex];
        var cells = grid.RowCells[rowIndex];
        var metrics = new List<PdfReportVisualCellMetrics>(cells.Count);
        var maxLines = 0;
        var maxLineHeight = 0d;
        var maxPaddingVertical = 0d;
        var maximumRequired = 0d;

        foreach (var cell in cells)
        {
            var metric = grid.MeasureCell(cell, includeLayouts, fastSingleLineText);
            metrics.Add(metric);
            maxPaddingVertical = Math.Max(maxPaddingVertical, cell.Padding.Vertical);

            if (cell.IsText)
            {
                maxLines = Math.Max(maxLines, metric.LineCount);
                maxLineHeight = Math.Max(maxLineHeight, metric.LineHeight);
            }
        }

        var minimumHeight = Math.Max(row.MinHeight, grid.Options.MinRowHeight);
        double baseHeight;

        if (!grid.RowIsAtomic[rowIndex] && cells.Count > 0)
        {
            baseHeight = Math.Max(minimumHeight, (maxLines * maxLineHeight) + maxPaddingVertical);
        }
        else
        {
            baseHeight = minimumHeight;

            foreach (var metric in metrics)
            {
                if (metric.Cell.RowSpan != 1)
                {
                    continue;
                }

                var preferred = metric.PreferredHeight;

                if (preferred <= 0d && metric.Cell.RowSpan == 1)
                {
                    preferred = 1d;
                }

                maximumRequired = Math.Max(maximumRequired, metric.Cell.Padding.Vertical + preferred);
            }

            baseHeight = Math.Max(baseHeight, maximumRequired);
        }

        var height = fixedHeight ?? baseHeight;
        return new PdfReportVisualRowLayout(rowIndex, metrics, baseHeight, height);
    }

    private static double[] ComputeAllVisualRowHeights(PdfReportVisualTable grid)
    {
        var heights = new double[grid.Rows.Count];
        var spans = new List<(int EndRow, int Row, int Column, double Required)>();

        for (var rowIndex = 0; rowIndex < grid.Rows.Count; rowIndex++)
        {
            heights[rowIndex] = ComputeVisualRowHeight(grid, rowIndex, spans);
        }

        spans.Sort(CompareSpanHeights);
        ApplyRowSpanMinimums(heights, spans);
        return heights;
    }

    private static double ComputeVisualRowHeight(
        PdfReportVisualTable grid,
        int rowIndex,
        List<(int EndRow, int Row, int Column, double Required)> spans)
    {
        var cells = grid.RowCells[rowIndex];
        var metrics = new List<PdfReportVisualCellMetrics>(cells.Count);
        var maxLines = 0;
        var maxLineHeight = 0d;
        var maxPaddingVertical = 0d;

        foreach (var cell in cells)
        {
            var metric = grid.MeasureCell(cell, includeLayout: false);
            metrics.Add(metric);
            maxPaddingVertical = Math.Max(maxPaddingVertical, cell.Padding.Vertical);

            if (cell.IsText)
            {
                maxLines = Math.Max(maxLines, metric.LineCount);
                maxLineHeight = Math.Max(maxLineHeight, metric.LineHeight);
            }

            if (cell.RowSpan > 1)
            {
                spans.Add((rowIndex + cell.RowSpan, rowIndex, cell.ColumnIndex, cell.Padding.Vertical + PreferredRowSpanHeight(metric)));
            }
        }

        var minimumHeight = Math.Max(grid.Rows[rowIndex].MinHeight, grid.Options.MinRowHeight);

        if (!grid.RowIsAtomic[rowIndex] && cells.Count > 0)
        {
            return Math.Max(minimumHeight, (maxLines * maxLineHeight) + maxPaddingVertical);
        }

        return ComputeAtomicRowHeight(minimumHeight, metrics);
    }

    private static double PreferredRowSpanHeight(PdfReportVisualCellMetrics metric) =>
        metric.PreferredHeight <= 0d ? 1d : metric.PreferredHeight;

    private static double ComputeAtomicRowHeight(double minimumHeight, List<PdfReportVisualCellMetrics> metrics)
    {
        var height = minimumHeight;

        foreach (var metric in metrics)
        {
            if (metric.Cell.RowSpan == 1)
            {
                height = Math.Max(height, metric.Cell.Padding.Vertical + PreferredRowSpanHeight(metric));
            }
        }

        return height;
    }

    private static int CompareSpanHeights(
        (int EndRow, int Row, int Column, double Required) left,
        (int EndRow, int Row, int Column, double Required) right)
    {
        var compare = left.EndRow.CompareTo(right.EndRow);

        if (compare != 0)
        {
            return compare;
        }

        compare = left.Row.CompareTo(right.Row);
        return compare != 0 ? compare : left.Column.CompareTo(right.Column);
    }

    private static void ApplyRowSpanMinimums(
        double[] heights,
        List<(int EndRow, int Row, int Column, double Required)> spans)
    {
        foreach (var span in spans)
        {
            var available = 0d;

            for (var rowIndex = span.Row; rowIndex < span.EndRow; rowIndex++)
            {
                available += heights[rowIndex];
            }

            if (available < span.Required - Tolerance)
            {
                heights[span.EndRow - 1] += span.Required - available;
            }
        }
    }

    private void AddVisualRows(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        int startRow,
        int endRowExclusive,
        List<PdfReportVisualRowLayout> layouts,
        double top,
        double[]? rowHeights)
    {
        var cursor = top;
        var offset = 0;
        var includeCells = target!.RequiresLineContent;

        for (var rowIndex = startRow; rowIndex < endRowExclusive; rowIndex++)
        {
            RecordWork();
            var layout = layouts[offset++];
            var rowTop = cursor;

            if (includeCells)
            {
                AddVisualRowCells(chunk, grid, layout, rowIndex, rowTop, rowHeights);
            }

            cursor += layout.Height;
        }
    }

    private void AddVisualRowCells(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        PdfReportVisualRowLayout layout,
        int rowIndex,
        double rowTop,
        double[]? rowHeights)
    {
        foreach (var metric in layout.Metrics)
        {
            var cell = metric.Cell;
            var height = layout.Height;

            if (cell.RowSpan > 1)
            {
                height = SumRowSpanHeight(rowHeights, rowIndex, cell.RowSpan, layout.Height);
            }

            var entry = AcquireVisualPageCell();
            entry.Cell = cell;
            entry.Metrics = metric;
            entry.Left = grid.CellLeft(cell);
            entry.Top = rowTop;
            entry.Width = grid.CellWidth(cell);
            entry.Height = height;
            entry.StartLine = 0;
            entry.LineCount = metric.Layout?.LineCount ?? 0;
            entry.IsSplitChunk = false;
            entry.SuppressTopEdge = false;
            entry.SuppressBottomEdge = false;
            chunk.Cells.Add(entry);
        }
    }

    private static double SumRowSpanHeight(
        double[]? rowHeights,
        int rowIndex,
        int rowSpan,
        double fallbackHeight)
    {
        var height = 0d;

        for (var spanned = rowIndex; spanned < rowIndex + rowSpan; spanned++)
        {
            height += rowHeights is not null ? rowHeights[spanned] : fallbackHeight;
        }

        return height;
    }

    private static long EstimateVisualRows(PdfReportVisualTable grid, int startRow, int count)
    {
        var estimate = 0L;

        for (var rowIndex = startRow; rowIndex < startRow + count; rowIndex++)
        {
            estimate += EstimateVisualRow(grid, rowIndex);
        }

        return estimate;
    }

    private static long EstimateVisualRow(PdfReportVisualTable grid, int rowIndex)
    {
        var bytes = 64L;

        foreach (var cell in grid.RowCells[rowIndex])
        {
            bytes += cell.Cell.Content switch
            {
                PdfReportTextContent text => 256L + (text.Text.Length * 4L),
                _ => 256L,
            };
        }

        return bytes;
    }
}
