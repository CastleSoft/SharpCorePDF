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

            var headerBand = new HeaderBand(lefts, padding, headerLayouts, headerHeight, headerLineHeight);
            var rowPaint = new RowPaintContext(options.CellStyle, lefts, padding, cellLineHeight);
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

            if (CursorY + headerHeight + minimumFirstRow > FlowBottom + Tolerance)
            {
                await NewPageAsync().ConfigureAwait(false);

                if (ContentTop + headerHeight + minimumFirstRow > ContentBottom + Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The table header and the first row do not fit the {ContentHeight:0.###} point report content area.");
                }
            }

            DrawHeader(headerBand, options.HeaderStyle, CursorY);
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
                        headerBand,
                        rowPaint,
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
        HeaderBand header,
        RowPaintContext paint,
        double fullBodyArea)
    {
        if (row.Height <= Remaining + Tolerance)
        {
            DrawRowChunk(row, 0, row.LineCount, CursorY, paint);
            return;
        }

        if (row.Height <= fullBodyArea + Tolerance)
        {
            await BreakTablePageAsync(options, header).ConfigureAwait(false);
            DrawRowChunk(row, 0, row.LineCount, CursorY, paint);
            return;
        }

        if (options.RowBreakPolicy == PdfReportRowBreakPolicy.KeepTogether)
        {
            throw new InvalidOperationException(
                $"Table row {rowIndex + 1} is {row.Height:0.###} points tall and does not fit the {fullBodyArea:0.###} points below the table header; use PdfReportRowBreakPolicy.AllowSplit or a smaller row.");
        }

        await PlaceOversizedRowAsync(row, options, header, paint).ConfigureAwait(false);
    }

    private async ValueTask PlaceOversizedRowAsync(
        PlannedRow row,
        PdfReportTableOptions options,
        HeaderBand header,
        RowPaintContext paint)
    {
        var start = 0;
        var remainingLines = row.LineCount;

        while (remainingLines > 0)
        {
            var capacity = LinesThatFit(Remaining - (2d * paint.Padding), paint.RowLineHeight);

            if (capacity <= 0)
            {
                await BreakTablePageAsync(options, header).ConfigureAwait(false);
                capacity = LinesThatFit(Remaining - (2d * paint.Padding), paint.RowLineHeight);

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

            DrawRowChunk(row, start, take, CursorY, paint);
            start += take;
            remainingLines -= take;

            if (remainingLines > 0)
            {
                await BreakTablePageAsync(options, header).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask BreakTablePageAsync(PdfReportTableOptions options, HeaderBand header)
    {
        await NewPageAsync().ConfigureAwait(false);

        if (options.RepeatHeader)
        {
            DrawHeader(header, options.HeaderStyle, CursorY);
            CursorY += header.Height;
        }
    }

    private void DrawHeader(HeaderBand header, PdfTextStyle style, double top)
    {
        var ascent = Ascent(style);

        for (var columnIndex = 0; columnIndex < header.Layouts.Length; columnIndex++)
        {
            var layout = header.Layouts[columnIndex];
            var x = header.Lefts[columnIndex] + header.Padding;

            for (var lineIndex = 0; lineIndex < layout.LineCount; lineIndex++)
            {
                var baseline = top + header.Padding + (lineIndex * header.RowLineHeight) + ascent;
                AddLine(style, layout.Lines[lineIndex], x, baseline);
            }
        }
    }

    private void DrawRowChunk(
        PlannedRow row,
        int startLine,
        int lineCount,
        double top,
        RowPaintContext paint)
    {
        var ascent = Ascent(paint.Style);

        for (var columnIndex = 0; columnIndex < row.Cells.Length; columnIndex++)
        {
            var layout = row.Cells[columnIndex];
            var x = paint.Lefts[columnIndex] + paint.Padding;

            for (var offset = 0; offset < lineCount; offset++)
            {
                var lineIndex = startLine + offset;
                if (lineIndex >= layout.LineCount)
                {
                    continue;
                }

                var baseline = top + paint.Padding + (offset * paint.RowLineHeight) + ascent;
                AddLine(paint.Style, layout.Lines[lineIndex], x, baseline);
            }
        }

        CursorY = top + (lineCount * paint.RowLineHeight) + (2d * paint.Padding);
    }

    private sealed record PlannedRow(PdfTextLayout[] Cells, int LineCount, double Height);

    private sealed record HeaderBand(
        double[] Lefts,
        double Padding,
        PdfTextLayout[] Layouts,
        double Height,
        double RowLineHeight);

    private sealed record RowPaintContext(
        PdfTextStyle Style,
        double[] Lefts,
        double Padding,
        double RowLineHeight);
}
