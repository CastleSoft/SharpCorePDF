using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

internal sealed partial class PdfReportVisualTable
{
    private static void ValidateColumnSettings(IReadOnlyList<PdfReportTableColumn> columns)
    {
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];

            if (column.MinWidth is { } min && column.MaxWidth is { } max && min > max + Tolerance)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} has a MinWidth of {PdfReportVisualGeometry.Format(min)} points greater than its MaxWidth of {PdfReportVisualGeometry.Format(max)} points.");
            }

            if (column.WidthMode == PdfReportColumnWidthMode.Fixed && column.FixedWidth is null)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} uses PdfReportColumnWidthMode.Fixed but has no FixedWidth; set FixedWidth to a positive number.");
            }

            if (column.FixedWidth is not null && column.WidthMode != PdfReportColumnWidthMode.Fixed)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} sets FixedWidth but its WidthMode is {column.WidthMode}; set WidthMode to PdfReportColumnWidthMode.Fixed.");
            }
        }
    }

    private static (double[] Widths, double[] Lefts) SolveColumns(
        PdfReportTable table,
        List<PdfReportVisualCell>[] rowCells,
        double contentWidth,
        double contentLeft)
    {
        var columns = table.Columns;
        var count = columns.Count;
        var widths = new double[count];
        var minimumInner = new double[count];

        for (var index = 0; index < count; index++)
        {
            minimumInner[index] = MinimumContentWidth;
        }

        foreach (var row in rowCells)
        {
            foreach (var cell in row)
            {
                if (cell.ColumnSpan == 1)
                {
                    minimumInner[cell.ColumnIndex] = Math.Max(
                        minimumInner[cell.ColumnIndex],
                        cell.Padding.Horizontal + MinimumContentWidth);
                }
            }
        }

        var minimum = new double[count];
        var maximum = new double[count];

        for (var index = 0; index < count; index++)
        {
            var column = columns[index];
            minimum[index] = Math.Max(minimumInner[index], column.MinWidth ?? 0d);
            maximum[index] = column.MaxWidth ?? double.PositiveInfinity;

            if (minimum[index] > maximum[index] + Tolerance)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} needs at least {PdfReportVisualGeometry.Format(minimum[index])} points for its padding and content but its MaxWidth is {PdfReportVisualGeometry.Format(maximum[index])} points.");
            }
        }

        for (var index = 0; index < count; index++)
        {
            var column = columns[index];

            if (column.WidthMode != PdfReportColumnWidthMode.Fixed)
            {
                continue;
            }

            var fixedWidth = column.FixedWidth!.Value;

            if (fixedWidth < minimum[index] - Tolerance)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} is fixed at {PdfReportVisualGeometry.Format(fixedWidth)} points, which leaves no room for its cell content after padding; it needs at least {PdfReportVisualGeometry.Format(minimum[index])} points.");
            }

            if (fixedWidth > maximum[index] + Tolerance)
            {
                throw new InvalidOperationException(
                    $"Column {index + 1} is fixed at {PdfReportVisualGeometry.Format(fixedWidth)} points, which exceeds its MaxWidth of {PdfReportVisualGeometry.Format(maximum[index])} points.");
            }

            widths[index] = fixedWidth;
        }

        for (var index = 0; index < count; index++)
        {
            if (columns[index].WidthMode != PdfReportColumnWidthMode.Auto)
            {
                continue;
            }

            var desired = 0d;

            foreach (var row in rowCells)
            {
                foreach (var cell in row)
                {
                    if (cell.ColumnSpan == 1 && cell.ColumnIndex == index)
                    {
                        desired = Math.Max(desired, IntrinsicWidth(cell) + cell.Padding.Horizontal);
                    }
                }
            }

            widths[index] = Math.Clamp(Math.Max(desired, minimum[index]), minimum[index], maximum[index]);
        }

        var fixedAndAuto = 0d;

        for (var index = 0; index < count; index++)
        {
            if (columns[index].WidthMode != PdfReportColumnWidthMode.Weighted)
            {
                fixedAndAuto += widths[index];
            }
        }

        if (fixedAndAuto > contentWidth + Tolerance)
        {
            fixedAndAuto = ShrinkAutoColumns(columns, widths, minimum, contentWidth);
        }

        var weighted = new List<int>();

        for (var index = 0; index < count; index++)
        {
            if (columns[index].WidthMode == PdfReportColumnWidthMode.Weighted)
            {
                weighted.Add(index);
            }
        }

        if (weighted.Count > 0)
        {
            DistributeWeighted(columns, widths, minimum, maximum, weighted, contentWidth - fixedAndAuto);
        }

        var total = widths.Sum();

        if (total > contentWidth + 1e-4d)
        {
            throw new InvalidOperationException(
                $"The table columns need {PdfReportVisualGeometry.Format(total)} points but the report content width is {PdfReportVisualGeometry.Format(contentWidth)} points; reduce fixed widths, minimum widths or padding.");
        }

        ValidateCellWidths(rowCells, widths);

        var lefts = new double[count];
        var cursor = contentLeft;

        for (var index = 0; index < count; index++)
        {
            lefts[index] = cursor;
            cursor += widths[index];
        }

        return (widths, lefts);
    }

    private static double ShrinkAutoColumns(
        IReadOnlyList<PdfReportTableColumn> columns,
        double[] widths,
        double[] minimum,
        double contentWidth)
    {
        var available = contentWidth;

        for (var index = 0; index < columns.Count; index++)
        {
            if (columns[index].WidthMode == PdfReportColumnWidthMode.Fixed)
            {
                available -= widths[index];
            }
        }

        if (available < -Tolerance)
        {
            throw new InvalidOperationException(
                $"The fixed table columns need more than the {PdfReportVisualGeometry.Format(contentWidth)} point report content width; reduce the fixed widths or padding.");
        }

        var auto = new List<int>();

        for (var index = 0; index < columns.Count; index++)
        {
            if (columns[index].WidthMode == PdfReportColumnWidthMode.Auto)
            {
                auto.Add(index);
            }
        }

        var minimumTotal = auto.Sum(index => minimum[index]);
        var currentTotal = auto.Sum(index => widths[index]);

        if (minimumTotal > available + Tolerance)
        {
            throw new InvalidOperationException(
                $"The table columns need at least {PdfReportVisualGeometry.Format(contentWidth - available + minimumTotal)} points including padding, but the report content width is {PdfReportVisualGeometry.Format(contentWidth)} points; reduce column minimum widths or padding.");
        }

        var excess = currentTotal - available;

        while (excess > Tolerance)
        {
            var flexTotal = auto.Sum(index => Math.Max(0d, widths[index] - minimum[index]));

            if (flexTotal <= Tolerance)
            {
                break;
            }

            var reduced = 0d;

            foreach (var index in auto)
            {
                var flex = Math.Max(0d, widths[index] - minimum[index]);

                if (flex <= Tolerance)
                {
                    continue;
                }

                var reduction = excess * flex / flexTotal;
                var target = Math.Max(minimum[index], widths[index] - reduction);
                reduced += widths[index] - target;
                widths[index] = target;
            }

            if (reduced <= Tolerance)
            {
                break;
            }

            excess -= reduced;
        }

        if (excess > 1e-4d)
        {
            throw new InvalidOperationException(
                $"The auto table columns cannot fit the {PdfReportVisualGeometry.Format(contentWidth)} point report content width; reduce their minimum widths or padding.");
        }

        return (contentWidth - available) + auto.Sum(index => widths[index]);
    }

    private static void DistributeWeighted(
        IReadOnlyList<PdfReportTableColumn> columns,
        double[] widths,
        double[] minimum,
        double[] maximum,
        List<int> weighted,
        double remaining)
    {
        if (!double.IsFinite(remaining) || remaining <= 0d)
        {
            var required = weighted.Sum(index => minimum[index]);
            throw new InvalidOperationException(
                $"The weighted table columns need at least {PdfReportVisualGeometry.Format(required)} points but only {PdfReportVisualGeometry.Format(Math.Max(0d, remaining))} points remain in the report content width; reduce column minimum widths, fixed widths or padding.");
        }

        var totalWeight = weighted.Sum(index => columns[index].WidthWeight);

        if (!double.IsFinite(totalWeight) || totalWeight <= 0d)
        {
            throw new InvalidOperationException("The column width weights must sum to a finite positive number.");
        }

        var minimumTotal = weighted.Sum(index => minimum[index]);

        if (minimumTotal > remaining + Tolerance)
        {
            var fixedAndAuto = widths.Sum() - weighted.Sum(index => widths[index]);
            throw new InvalidOperationException(
                $"The table columns need at least {PdfReportVisualGeometry.Format(fixedAndAuto + minimumTotal)} points including padding, but the report content width only leaves {PdfReportVisualGeometry.Format(remaining)} points for the weighted columns; reduce column minimum widths, fixed widths or padding.");
        }

        var active = new List<int>(weighted);
        var remainingAllocation = remaining;

        while (active.Count > 0)
        {
            var activeWeight = 0d;

            foreach (var index in active)
            {
                activeWeight += columns[index].WidthWeight;
            }

            if (!double.IsFinite(activeWeight) || activeWeight <= 0d)
            {
                throw new InvalidOperationException("The column width weights must sum to a finite positive number.");
            }

            var shares = new double[active.Count];
            var clamped = false;

            for (var position = 0; position < active.Count; position++)
            {
                var index = active[position];
                var share = remainingAllocation * columns[index].WidthWeight / activeWeight;

                if (share < minimum[index] - Tolerance)
                {
                    shares[position] = minimum[index];
                    clamped = true;
                }
                else if (share > maximum[index] + Tolerance)
                {
                    shares[position] = maximum[index];
                    clamped = true;
                }
                else
                {
                    shares[position] = share;
                }
            }

            if (!clamped)
            {
                for (var position = 0; position < active.Count; position++)
                {
                    widths[active[position]] = shares[position];
                }

                break;
            }

            var next = new List<int>();

            for (var position = 0; position < active.Count; position++)
            {
                var index = active[position];
                var share = remainingAllocation * columns[index].WidthWeight / activeWeight;

                if (share < minimum[index] - Tolerance)
                {
                    widths[index] = minimum[index];
                    remainingAllocation -= minimum[index];
                }
                else if (share > maximum[index] + Tolerance)
                {
                    widths[index] = maximum[index];
                    remainingAllocation -= maximum[index];
                }
                else
                {
                    next.Add(index);
                }
            }

            if (remainingAllocation < -1e-4d)
            {
                throw new InvalidOperationException(
                    $"The table columns need at least {PdfReportVisualGeometry.Format(weighted.Sum(index => minimum[index]))} points but the remaining content width is too small; reduce column minimum widths, fixed widths or padding.");
            }

            active = next;
        }
    }

    private static double IntrinsicWidth(PdfReportVisualCell cell)
    {
        switch (cell.Cell.Content)
        {
            case PdfReportTextContent text:
                return PdfReportVisualGeometry.MeasureIntrinsicText(text.Text, cell.ResolvedTextStyle);

            case PdfReportImageContent image:
                return LimitedNaturalWidth(cell.ImageStyle, image.Image);

            case PdfReportCustomContent custom:
                return custom.Size?.Width ?? 0d;

            default:
                return 0d;
        }
    }

    private static double LimitedNaturalWidth(PdfReportImageStyle style, PdfImage image)
    {
        var natural = style.NaturalSize(image.WidthPixels, image.HeightPixels);
        var scale = 1d;

        if (style.MaxWidth is { } maxWidth)
        {
            scale = Math.Min(scale, maxWidth / natural.Width);
        }

        if (style.MaxHeight is { } maxHeight)
        {
            scale = Math.Min(scale, maxHeight / natural.Height);
        }

        return natural.Width * scale;
    }

    private static void ValidateCellWidths(List<PdfReportVisualCell>[] rowCells, double[] widths)
    {
        foreach (var row in rowCells)
        {
            foreach (var cell in row)
            {
                var spanned = 0d;

                for (var offset = 0; offset < cell.ColumnSpan; offset++)
                {
                    spanned += widths[cell.ColumnIndex + offset];
                }

                var inner = spanned - cell.Padding.Horizontal;

                if (!double.IsFinite(inner) || inner <= Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The cell at row {cell.RowIndex + 1} column {cell.ColumnIndex + 1} spans {PdfReportVisualGeometry.Format(spanned)} points, which leaves no room for its content after {PdfReportVisualGeometry.Format(cell.Padding.Horizontal)} points of padding.");
                }
            }
        }
    }
}
