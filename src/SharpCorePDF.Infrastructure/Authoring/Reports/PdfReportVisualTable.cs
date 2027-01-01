using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One resolved cell of a visual table, placed in the table grid.</summary>
internal sealed class PdfReportVisualCell
{
    public PdfReportVisualCell(
        int rowIndex,
        int columnIndex,
        PdfReportTableCell cell,
        PdfReportTableColumn column,
        PdfReportTableRow row,
        PdfReportStyle style,
        PdfReportTextStyle textStyle,
        PdfTextStyle resolvedTextStyle,
        PdfTextAlignment horizontalAlignment,
        PdfReportVerticalAlignment verticalAlignment)
    {
        RowIndex = rowIndex;
        ColumnIndex = columnIndex;
        Cell = cell;
        Column = column;
        Row = row;
        Style = style;
        TextStyle = textStyle;
        ResolvedTextStyle = resolvedTextStyle;
        HorizontalAlignment = horizontalAlignment;
        VerticalAlignment = verticalAlignment;
    }

    public int RowIndex { get; }

    public int ColumnIndex { get; }

    public int ColumnSpan => Cell.ColumnSpan;

    public int RowSpan => Cell.RowSpan;

    public PdfReportTableCell Cell { get; }

    public PdfReportTableColumn Column { get; }

    public PdfReportTableRow Row { get; }

    public PdfReportStyle Style { get; }

    public PdfReportTextStyle TextStyle { get; }

    public PdfTextStyle ResolvedTextStyle { get; }

    public PdfTextAlignment HorizontalAlignment { get; }

    public PdfReportVerticalAlignment VerticalAlignment { get; }

    public PdfReportThickness Padding => Style.Padding;

    public bool IsText => Cell.Content is PdfReportTextContent;

    public PdfReportImageStyle ImageStyle =>
        Cell.Content is PdfReportImageContent image
            ? image.Style ?? Style.Image ?? PdfReportImageStyle.Default
            : Style.Image ?? PdfReportImageStyle.Default;
}

/// <summary>The measured content of one visual table cell at a given inner width.</summary>
internal sealed class PdfReportVisualCellMetrics
{
    public PdfReportVisualCellMetrics(
        PdfReportVisualCell cell,
        PdfTextLayout? layout,
        double preferredHeight,
        int lineCount = 0,
        double lineHeight = 0d,
        bool isSingleLineText = false,
        double singleLineStartX = 0d,
        double singleLineWidth = 0d)
    {
        Cell = cell;
        Layout = layout;
        PreferredHeight = preferredHeight;
        LineCount = lineCount;
        LineHeight = lineHeight;
        IsSingleLineText = isSingleLineText;
        SingleLineStartX = singleLineStartX;
        SingleLineWidth = singleLineWidth;
    }

    public PdfReportVisualCell Cell { get; }

    public PdfTextLayout? Layout { get; }

    public double PreferredHeight { get; }

    public int LineCount { get; }

    public double LineHeight { get; }

    public bool IsSingleLineText { get; }

    public double SingleLineStartX { get; }

    public double SingleLineWidth { get; }
}

/// <summary>The normalized grid, styles and resolved column widths of a visual table.</summary>
internal sealed partial class PdfReportVisualTable
{
    private const double Tolerance = 1e-6d;
    private const double MinimumContentWidth = 1d;

    private PdfReportVisualTable(
        PdfReportTable table,
        PdfReportTableOptions options,
        double contentLeft,
        double contentWidth,
        List<PdfReportTableRow> rows,
        List<PdfReportVisualCell>[] rowCells,
        bool[] rowIsAtomic,
        int[] rowBlockEnd,
        int headerCount,
        int bodyCount,
        int footerCount,
        double[] columnWidths,
        double[] columnLefts,
        bool hasRowSpans)
    {
        Table = table;
        Options = options;
        ContentLeft = contentLeft;
        ContentWidth = contentWidth;
        Rows = rows;
        RowCells = rowCells;
        RowIsAtomic = rowIsAtomic;
        RowBlockEnd = rowBlockEnd;
        HeaderRowCount = headerCount;
        BodyRowCount = bodyCount;
        FooterRowCount = footerCount;
        ColumnWidths = columnWidths;
        ColumnLefts = columnLefts;
        HasRowSpans = hasRowSpans;
        TableWidth = columnWidths.Sum();
    }

    public PdfReportTable Table { get; }

    public PdfReportTableOptions Options { get; }

    public double ContentLeft { get; }

    public double ContentWidth { get; }

    public List<PdfReportTableRow> Rows { get; }

    public List<PdfReportVisualCell>[] RowCells { get; }

    public bool[] RowIsAtomic { get; }

    /// <summary>Gets the exclusive end row of the atomic block each row belongs to when rowspans connect rows.</summary>
    public int[] RowBlockEnd { get; }

    public int HeaderRowCount { get; }

    public int BodyRowCount { get; }

    public int FooterRowCount { get; }

    public int BodyStart => HeaderRowCount;

    public int FooterStart => HeaderRowCount + BodyRowCount;

    public double[] ColumnWidths { get; }

    public double[] ColumnLefts { get; }

    public double TableWidth { get; }

    public bool HasRowSpans { get; }

    public double CellWidth(PdfReportVisualCell cell)
    {
        var width = 0d;

        for (var offset = 0; offset < cell.ColumnSpan; offset++)
        {
            width += ColumnWidths[cell.ColumnIndex + offset];
        }

        return width;
    }

    public double InnerWidth(PdfReportVisualCell cell) => CellWidth(cell) - cell.Padding.Horizontal;

    public double CellLeft(PdfReportVisualCell cell) => ColumnLefts[cell.ColumnIndex];


    /// <summary>Normalizes the table rows, resolves styles and solves column widths.</summary>
    /// <param name="table">The table.</param>
    /// <param name="options">The table options.</param>
    /// <param name="contentLeft">The left edge of the report content area.</param>
    /// <param name="contentWidth">The width of the report content area.</param>
    /// <returns>The resolved visual table.</returns>
    public static PdfReportVisualTable Build(
        PdfReportTable table,
        PdfReportTableOptions options,
        double contentLeft,
        double contentWidth)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);

        var rows = NormalizeRows(table);
        ValidateColumnSettings(table.Columns);
        var columns = table.Columns;
        var rowCells = new List<PdfReportVisualCell>[rows.Count];
        var owner = new int[rows.Count, columns.Count];
        var styleCache = new Dictionary<
            (PdfReportTableRowKind Kind, int Column, PdfReportStyleOverride? RowStyle, PdfReportVerticalAlignment? RowVertical, PdfReportStyleOverride? CellStyle, PdfTextAlignment? CellHorizontal, PdfReportVerticalAlignment? CellVertical),
            (PdfReportStyle Style, PdfReportTextStyle TextStyle, PdfTextStyle ResolvedTextStyle, PdfTextAlignment Horizontal, PdfReportVerticalAlignment Vertical)>();
        var hasRowSpans = false;

        for (var row = 0; row < rows.Count; row++)
        {
            rowCells[row] = [];
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            for (var columnIndex = 0; columnIndex < columns.Count; columnIndex++)
            {
                owner[rowIndex, columnIndex] = -1;
            }
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            var column = 0;
            var cellIndex = 0;

            while (cellIndex < row.Cells.Count)
            {
                while (column < columns.Count && owner[rowIndex, column] >= 0)
                {
                    column++;
                }

                var cell = row.Cells[cellIndex++];
                var columnModel = columns[column];
                var (style, textStyle, resolvedTextStyle, horizontal, vertical) = ResolveStyle(
                    options,
                    columnModel,
                    column,
                    row,
                    cell,
                    styleCache);
                var placement = new PdfReportVisualCell(
                    rowIndex,
                    column,
                    cell,
                    columnModel,
                    row,
                    style,
                    textStyle,
                    resolvedTextStyle,
                    horizontal,
                    vertical);
                rowCells[rowIndex].Add(placement);
                hasRowSpans |= cell.RowSpan > 1;

                for (var targetRow = rowIndex; targetRow < rowIndex + cell.RowSpan; targetRow++)
                {
                    for (var targetColumn = column; targetColumn < column + cell.ColumnSpan; targetColumn++)
                    {
                        owner[targetRow, targetColumn] = rowCells[rowIndex].Count - 1;
                    }
                }

                column += cell.ColumnSpan;
            }
        }

        var rowIsAtomic = ComputeRowAtomicity(rows, rowCells, columns.Count);
        var rowBlockEnd = ComputeRowBlockEnd(rows.Count, rowCells);
        var (widths, lefts) = SolveColumns(table, rowCells, contentWidth, contentLeft);
        var headerCount = rows.TakeWhile(row => row.Kind == PdfReportTableRowKind.Header).Count();
        var footerCount = rows.SkipWhile(row => row.Kind != PdfReportTableRowKind.Footer).Count();
        var bodyCount = rows.Count - headerCount - footerCount;

        return new PdfReportVisualTable(
            table,
            options,
            contentLeft,
            contentWidth,
            rows,
            rowCells,
            rowIsAtomic,
            rowBlockEnd,
            headerCount,
            bodyCount,
            footerCount,
            widths,
            lefts,
            hasRowSpans);
    }


    private static List<PdfReportTableRow> NormalizeRows(PdfReportTable table)
    {
        var rows = new List<PdfReportTableRow>();

        if (table.IsRichTable)
        {
            var hasHeader = table.RowDefinitions.Any(row => row.Kind == PdfReportTableRowKind.Header);
            var hasHeaderText = table.Columns.Any(column => !string.IsNullOrEmpty(column.Header));

            if (!hasHeader && hasHeaderText)
            {
                rows.Add(ImplicitHeader(table.Columns));
            }

            rows.AddRange(table.RowDefinitions);
            return rows;
        }

        rows.Add(ImplicitHeader(table.Columns));

        foreach (var row in table.Rows)
        {
            var cells = new PdfReportTableCell[row.Count];

            for (var index = 0; index < row.Count; index++)
            {
                cells[index] = PdfReportTableCell.Text(row[index]);
            }

            rows.Add(PdfReportTableRow.Body(cells));
        }

        return rows;
    }

    private static PdfReportTableRow ImplicitHeader(IReadOnlyList<PdfReportTableColumn> columns)
    {
        var cells = new PdfReportTableCell[columns.Count];

        for (var index = 0; index < columns.Count; index++)
        {
            cells[index] = PdfReportTableCell.Text(columns[index].Header);
        }

        return PdfReportTableRow.Header(cells);
    }

    private static (PdfReportStyle Style, PdfReportTextStyle TextStyle, PdfTextStyle ResolvedTextStyle, PdfTextAlignment Horizontal, PdfReportVerticalAlignment Vertical)
        ResolveStyle(
            PdfReportTableOptions options,
            PdfReportTableColumn column,
            int columnIndex,
            PdfReportTableRow row,
            PdfReportTableCell cell,
            Dictionary<
                (PdfReportTableRowKind Kind, int Column, PdfReportStyleOverride? RowStyle, PdfReportVerticalAlignment? RowVertical, PdfReportStyleOverride? CellStyle, PdfTextAlignment? CellHorizontal, PdfReportVerticalAlignment? CellVertical),
                (PdfReportStyle Style, PdfReportTextStyle TextStyle, PdfTextStyle ResolvedTextStyle, PdfTextAlignment Horizontal, PdfReportVerticalAlignment Vertical)> cache)
    {
        var key = (
            row.Kind,
            columnIndex,
            row.Style,
            row.VerticalAlignment,
            cell.Style,
            cell.HorizontalAlignment,
            cell.VerticalAlignment);

        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var baseTextStyle = row.Kind switch
        {
            PdfReportTableRowKind.Header => options.HeaderStyle,
            PdfReportTableRowKind.Footer => options.FooterStyle ?? options.CellStyle,
            _ => options.CellStyle,
        };
        var baseText = new PdfReportTextStyle(
            baseTextStyle,
            horizontalAlignment: column.Alignment,
            verticalAlignment: column.VerticalAlignment);
        var style = new PdfReportStyle(
            padding: PdfReportThickness.Uniform(options.CellPadding),
            text: baseText);
        style = style
            .Apply(options.TableStyle)
            .Apply(column.Style)
            .Apply(row.Style)
            .Apply(cell.Style);
        var text = style.Text ?? baseText;
        var horizontal = cell.HorizontalAlignment ?? text.HorizontalAlignment;
        var vertical = cell.VerticalAlignment ?? row.VerticalAlignment ?? text.VerticalAlignment;

        if (horizontal != text.HorizontalAlignment || vertical != text.VerticalAlignment)
        {
            text = new PdfReportTextStyle(
                text.TextStyle,
                text.ForegroundColor,
                text.Background,
                text.Underline,
                text.StrikeThrough,
                horizontal,
                vertical);
        }

        style = new PdfReportStyle(
            style.Background,
            style.Border,
            style.Padding,
            style.CornerRadius,
            text,
            style.Image);
        var resolved = (style, text, text.ResolveTextStyle(), horizontal, vertical);
        cache[key] = resolved;
        return resolved;
    }


    private static bool[] ComputeRowAtomicity(
        List<PdfReportTableRow> rows,
        List<PdfReportVisualCell>[] rowCells,
        int columnCount)
    {
        var atomic = new bool[rows.Count];

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            foreach (var cell in rowCells[rowIndex])
            {
                if (!cell.IsText || cell.RowSpan > 1)
                {
                    atomic[rowIndex] = true;

                    for (var covered = rowIndex + 1; covered < rowIndex + cell.RowSpan; covered++)
                    {
                        atomic[covered] = true;
                    }
                }
            }
        }

        _ = columnCount;
        return atomic;
    }

    private static int[] ComputeRowBlockEnd(int rowCount, List<PdfReportVisualCell>[] rowCells)
    {
        var ends = new int[rowCount];

        for (var rowIndex = 0; rowIndex < rowCount; rowIndex++)
        {
            var cells = rowCells[rowIndex];
            var span = cells.Count == 0 ? 1 : cells.Max(cell => cell.RowSpan);
            ends[rowIndex] = rowIndex + Math.Max(1, span);
        }

        for (var rowIndex = rowCount - 1; rowIndex >= 0; rowIndex--)
        {
            var end = ends[rowIndex];

            for (var inner = rowIndex + 1; inner < end; inner++)
            {
                end = Math.Max(end, ends[inner]);
            }

            ends[rowIndex] = end;
        }

        return ends;
    }

}
