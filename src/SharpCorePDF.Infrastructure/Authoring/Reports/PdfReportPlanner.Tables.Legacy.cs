using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The table flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    /// <summary>Plans one table, repeating its header on continuation pages when asked.</summary>
    /// <param name="element">The table element.</param>
    private async ValueTask PlanLegacyTableAsync(PdfReportTableElement element)
    {
        var table = element.Table;
        var options = element.Options;
        var columns = table.Columns;
        var padding = options.CellPadding;
        var (lefts, innerWidths) = ColumnGeometry(columns, padding);
        var headerCharge = 0L;

        for (var index = 0; index < columns.Count; index++)
        {
            headerCharge += EstimateCell(columns[index].Header);
        }

        budget.Reserve(headerCharge, "table header");
        var firstRowCharge = 0L;

        try
        {
            var headerLayouts = WrapCells(
                columns.Select(column => column.Header).ToArray(),
                options.HeaderStyle,
                innerWidths,
                columns);
            var headerLineHeight = LineHeight(options.HeaderStyle);
            var headerLineCount = MaxLineCount(headerLayouts);
            var headerHeight = (headerLineCount * headerLineHeight) + (2d * padding);
            var cellLineHeight = LineHeight(options.CellStyle);

            if (headerHeight > ContentHeight + Tolerance)
            {
                throw new InvalidOperationException(
                    $"The table header is {headerHeight:0.###} points tall and does not fit the {ContentHeight:0.###} point report content area.");
            }

            var fullBodyArea = ContentHeight - headerHeight;
            PlannedRow? firstRow = null;

            if (table.Rows.Count > 0)
            {
                firstRowCharge = EstimateRow(table.Rows[0], columns.Count);
                budget.Reserve(firstRowCharge, "table row");
                firstRow = BuildRow(table.Rows[0], options, columns, innerWidths, cellLineHeight);
            }

            var minimumFirstRow = firstRow is null
                ? 0d
                : FirstRowMinimum(firstRow, fullBodyArea, cellLineHeight, padding, options.RowBreakPolicy);

            if (CursorY + headerHeight + minimumFirstRow > ContentBottom + Tolerance)
            {
                await NewPageAsync().ConfigureAwait(false);

                if (ContentTop + headerHeight + minimumFirstRow > ContentBottom + Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The table header and the first row do not fit the {ContentHeight:0.###} point report content area.");
                }
            }

            DrawHeader(headerLayouts, options.HeaderStyle, lefts, padding, headerLineHeight, CursorY);
            CursorY += headerHeight;

            for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
            {
                PlannedRow row;
                var rowCharge = 0L;

                if (rowIndex == 0 && firstRow is not null)
                {
                    row = firstRow;
                    rowCharge = firstRowCharge;
                    firstRowCharge = 0;
                }
                else
                {
                    rowCharge = EstimateRow(table.Rows[rowIndex], columns.Count);
                    budget.Reserve(rowCharge, "table row");
                    row = BuildRow(table.Rows[rowIndex], options, columns, innerWidths, cellLineHeight);
                }

                try
                {
                    await PlaceRowAsync(
                        row,
                        rowIndex,
                        options,
                        lefts,
                        padding,
                        headerLayouts,
                        headerHeight,
                        headerLineHeight,
                        cellLineHeight,
                        fullBodyArea).ConfigureAwait(false);
                }
                finally
                {
                    budget.Release(rowCharge);
                }
            }

            CursorY += options.SpaceAfter;
        }
        finally
        {
            budget.Release(firstRowCharge);
            budget.Release(headerCharge);
        }
    }

    private static long EstimateCell(string text) => 256L + (text.Length * 4L);

    private static long EstimateRow(IReadOnlyList<string> cells, int count)
    {
        var bytes = 64L;

        for (var index = 0; index < count; index++)
        {
            bytes += EstimateCell(cells[index]);
        }

        return bytes;
    }

    private (double[] Lefts, double[] InnerWidths) ColumnGeometry(
        IReadOnlyList<PdfReportTableColumn> columns,
        double padding)
    {
        var totalWeight = 0d;
        foreach (var column in columns)
        {
            totalWeight += column.WidthWeight;
        }

        if (!double.IsFinite(totalWeight) || totalWeight <= 0d)
        {
            throw new InvalidOperationException("The column width weights must sum to a finite positive number.");
        }

        var lefts = new double[columns.Count];
        var innerWidths = new double[columns.Count];
        var cumulativeWeight = 0d;
        var left = ContentLeft;

        for (var index = 0; index < columns.Count; index++)
        {
            cumulativeWeight += columns[index].WidthWeight;
            var right = index == columns.Count - 1
                ? ContentLeft + ContentWidth
                : ContentLeft + (ContentWidth * cumulativeWeight / totalWeight);
            var width = right - left;
            var inner = width - (2d * padding);

            if (!double.IsFinite(inner) || inner <= 0d)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} is {width:0.###} points wide, which leaves no room for its text after {2d * padding:0.###} points of padding.");
            }

            lefts[index] = left;
            innerWidths[index] = inner;
            left = right;
        }

        return (lefts, innerWidths);
    }

    private static PdfTextLayout[] WrapCells(
        IReadOnlyList<string> texts,
        PdfTextStyle style,
        double[] innerWidths,
        IReadOnlyList<PdfReportTableColumn> columns)
    {
        var layouts = new PdfTextLayout[texts.Count];

        for (var index = 0; index < texts.Count; index++)
        {
            var options = new PdfTextLayoutOptions(innerWidths[index], columns[index].Alignment, breakWords: true);
            layouts[index] = PdfTextLayouter.Layout(texts[index], style, options);
        }

        return layouts;
    }

    private static PlannedRow BuildRow(
        IReadOnlyList<string> cells,
        PdfReportTableOptions options,
        IReadOnlyList<PdfReportTableColumn> columns,
        double[] innerWidths,
        double cellLineHeight)
    {
        var layouts = WrapCells(cells, options.CellStyle, innerWidths, columns);
        var lineCount = MaxLineCount(layouts);
        var height = (lineCount * cellLineHeight) + (2d * options.CellPadding);
        return new PlannedRow(layouts, lineCount, height);
    }

    private static int MaxLineCount(PdfTextLayout[] layouts) =>
        layouts.Length == 0 ? 1 : layouts.Max(layout => layout.LineCount);

    private static double FirstRowMinimum(
        PlannedRow firstRow,
        double fullBodyArea,
        double cellLineHeight,
        double padding,
        PdfReportRowBreakPolicy policy)
    {
        if (firstRow.Height <= fullBodyArea + Tolerance)
        {
            return firstRow.Height;
        }

        if (policy == PdfReportRowBreakPolicy.KeepTogether)
        {
            throw new InvalidOperationException(
                $"Table row 1 is {firstRow.Height:0.###} points tall and does not fit the {fullBodyArea:0.###} points below the table header; use PdfReportRowBreakPolicy.AllowSplit or a smaller row.");
        }

        var minimumLineChunk = cellLineHeight + (2d * padding);
        if (minimumLineChunk > fullBodyArea + Tolerance)
        {
            throw new InvalidOperationException(
                $"One line of a table row with its padding is {minimumLineChunk:0.###} points tall and does not fit the {fullBodyArea:0.###} points below the table header.");
        }

        return minimumLineChunk;
    }

    private async ValueTask PlaceRowAsync(
        PlannedRow row,
        int rowIndex,
        PdfReportTableOptions options,
        double[] lefts,
        double padding,
        PdfTextLayout[] headerLayouts,
        double headerHeight,
        double headerLineHeight,
        double cellLineHeight,
        double fullBodyArea)
    {
        if (row.Height <= Remaining + Tolerance)
        {
            DrawRowChunk(row, 0, row.LineCount, CursorY, options.CellStyle, lefts, padding, cellLineHeight);
            return;
        }

        if (row.Height <= fullBodyArea + Tolerance)
        {
            await BreakTablePageAsync(
                options,
                lefts,
                padding,
                headerLayouts,
                headerHeight,
                headerLineHeight).ConfigureAwait(false);
            DrawRowChunk(row, 0, row.LineCount, CursorY, options.CellStyle, lefts, padding, cellLineHeight);
            return;
        }

        if (options.RowBreakPolicy == PdfReportRowBreakPolicy.KeepTogether)
        {
            throw new InvalidOperationException(
                $"Table row {rowIndex + 1} is {row.Height:0.###} points tall and does not fit the {fullBodyArea:0.###} points below the table header; use PdfReportRowBreakPolicy.AllowSplit or a smaller row.");
        }

        await PlaceOversizedRowAsync(
            row,
            options,
            lefts,
            padding,
            headerLayouts,
            headerHeight,
            headerLineHeight,
            cellLineHeight).ConfigureAwait(false);
    }

    private async ValueTask PlaceOversizedRowAsync(
        PlannedRow row,
        PdfReportTableOptions options,
        double[] lefts,
        double padding,
        PdfTextLayout[] headerLayouts,
        double headerHeight,
        double headerLineHeight,
        double cellLineHeight)
    {
        var start = 0;
        var remainingLines = row.LineCount;

        while (remainingLines > 0)
        {
            var capacity = LinesThatFit(Remaining - (2d * padding), cellLineHeight);

            if (capacity <= 0)
            {
                await BreakTablePageAsync(options, lefts, padding, headerLayouts, headerHeight, headerLineHeight)
                    .ConfigureAwait(false);
                capacity = LinesThatFit(Remaining - (2d * padding), cellLineHeight);

                if (capacity <= 0)
                {
                    throw new InvalidOperationException(
                        $"One line of a table row with its padding does not fit below the table header in the {ContentHeight:0.###} point report content area.");
                }
            }

            var take = Math.Min(remainingLines, capacity);
            if (remainingLines - take == 1 && take >= 3)
            {
                take--;
            }

            DrawRowChunk(row, start, take, CursorY, options.CellStyle, lefts, padding, cellLineHeight);
            start += take;
            remainingLines -= take;

            if (remainingLines > 0)
            {
                await BreakTablePageAsync(options, lefts, padding, headerLayouts, headerHeight, headerLineHeight)
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask BreakTablePageAsync(
        PdfReportTableOptions options,
        double[] lefts,
        double padding,
        PdfTextLayout[] headerLayouts,
        double headerHeight,
        double headerLineHeight)
    {
        await NewPageAsync().ConfigureAwait(false);

        if (options.RepeatHeader)
        {
            DrawHeader(
                headerLayouts,
                options.HeaderStyle,
                lefts,
                padding,
                headerLineHeight,
                CursorY);
            CursorY += headerHeight;
        }
    }

    private void DrawHeader(
        PdfTextLayout[] headerLayouts,
        PdfTextStyle style,
        double[] lefts,
        double padding,
        double lineHeight,
        double top)
    {
        var ascent = Ascent(style);

        for (var columnIndex = 0; columnIndex < headerLayouts.Length; columnIndex++)
        {
            var layout = headerLayouts[columnIndex];
            var x = lefts[columnIndex] + padding;

            for (var lineIndex = 0; lineIndex < layout.LineCount; lineIndex++)
            {
                var baseline = top + padding + (lineIndex * lineHeight) + ascent;
                AddLine(style, layout.Lines[lineIndex], x, baseline);
            }
        }
    }

    private void DrawRowChunk(
        PlannedRow row,
        int startLine,
        int lineCount,
        double top,
        PdfTextStyle style,
        double[] lefts,
        double padding,
        double lineHeight)
    {
        var ascent = Ascent(style);

        for (var columnIndex = 0; columnIndex < row.Cells.Length; columnIndex++)
        {
            var layout = row.Cells[columnIndex];
            var x = lefts[columnIndex] + padding;

            for (var offset = 0; offset < lineCount; offset++)
            {
                var lineIndex = startLine + offset;
                if (lineIndex >= layout.LineCount)
                {
                    continue;
                }

                var baseline = top + padding + (offset * lineHeight) + ascent;
                AddLine(style, layout.Lines[lineIndex], x, baseline);
            }
        }

        CursorY = top + (lineCount * lineHeight) + (2d * padding);
    }

    private sealed record PlannedRow(PdfTextLayout[] Cells, int LineCount, double Height);
}
