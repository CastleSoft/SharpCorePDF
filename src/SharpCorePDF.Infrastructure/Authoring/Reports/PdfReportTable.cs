namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A fixed-column table for the paginated report flow layout.</summary>
/// <remarks>
/// A cell is a string of text wrapped inside its column; <see langword="null"/> or empty is an empty
/// cell. Every row must have one cell per column. The table has no spans, nested tables, images or cell
/// borders in this profile; it is rows of wrapped text with an optional repeating header row.
/// </remarks>
public sealed class PdfReportTable
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTable"/> class.</summary>
    /// <param name="columns">The columns, in left-to-right order; at least one.</param>
    /// <param name="rows">The body rows, in top-to-bottom order; may be empty; each row has one cell per column.</param>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> or <paramref name="rows"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// There is no column, a column or row is <see langword="null"/>, or a row does not have one cell per column.
    /// </exception>
    public PdfReportTable(
        IEnumerable<PdfReportTableColumn> columns,
        IEnumerable<IEnumerable<string?>> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        var columnList = ReadColumns(columns);
        var rowList = new List<IReadOnlyList<string>>();

        foreach (var row in rows)
        {
            if (row is null)
            {
                throw new ArgumentException($"The row at position {rowList.Count} is null.", nameof(rows));
            }

            var cells = row.ToArray();
            if (cells.Length != columnList.Count)
            {
                throw new ArgumentException(
                    $"The row at position {rowList.Count} has {cells.Length} cell(s) but the table has {columnList.Count} column(s).",
                    nameof(rows));
            }

            rowList.Add(Array.AsReadOnly(cells.Select(cell => cell ?? string.Empty).ToArray()));
        }

        Columns = columnList.AsReadOnly();
        Rows = rowList.AsReadOnly();
        RowDefinitions = [];
        IsRichTable = false;
    }

    private PdfReportTable(
        List<PdfReportTableColumn> columnList,
        List<PdfReportTableRow> rowDefinitions)
    {
        Columns = columnList.AsReadOnly();
        RowDefinitions = rowDefinitions.AsReadOnly();
        IsRichTable = true;
        var projected = rowDefinitions
            .Select(row =>
            {
                var values = row.Cells
                    .Select(cell => cell.Content is PdfReportTextContent text ? text.Text : string.Empty)
                    .ToArray();
                return (IReadOnlyList<string>)Array.AsReadOnly(values);
            })
            .ToList();
        Rows = projected.AsReadOnly();
    }

    /// <summary>Gets the columns, from left to right.</summary>
    public IReadOnlyList<PdfReportTableColumn> Columns { get; }

    /// <summary>Gets the body rows, from top to bottom.</summary>
    /// <remarks>
    /// For a table created by the 1.13.0 constructor this is the wrapped text grid. For a visual table
    /// created by <see cref="FromRows"/> it is a text projection of every defined rich row, used for
    /// inspection; the visual content lives in <see cref="RowDefinitions"/>.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    /// <summary>Gets the visual row definitions, or an empty list for a table created by the 1.13.0 constructor.</summary>
    public IReadOnlyList<PdfReportTableRow> RowDefinitions { get; }

    internal bool IsRichTable { get; }

    /// <summary>Creates a visual table from styled, rich rows with optional spans, images and custom cells.</summary>
    /// <param name="columns">The columns, in left-to-right order; at least one.</param>
    /// <param name="rows">The header, body and footer rows, in top-to-bottom order.</param>
    /// <returns>The visual table.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> or <paramref name="rows"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// There is no column, a column or row is <see langword="null"/>, rows are not ordered header, body and
    /// footer, or cells do not form a complete grid of non-overlapping rectangles inside the table and inside
    /// their row group.
    /// </exception>
    public static PdfReportTable FromRows(
        IEnumerable<PdfReportTableColumn> columns,
        IEnumerable<PdfReportTableRow> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        var columnList = ReadColumns(columns);
        var rowList = new List<PdfReportTableRow>();

        foreach (var row in rows)
        {
            if (row is null)
            {
                throw new ArgumentException($"The row at position {rowList.Count} is null.", nameof(rows));
            }

            rowList.Add(row);
        }

        ValidateGrid(columnList.Count, rowList, nameof(rows));
        return new PdfReportTable(columnList, rowList);
    }

    private static List<PdfReportTableColumn> ReadColumns(IEnumerable<PdfReportTableColumn> columns)
    {
        var columnList = new List<PdfReportTableColumn>();

        foreach (var column in columns)
        {
            if (column is null)
            {
                throw new ArgumentException($"The column at position {columnList.Count} is null.", nameof(columns));
            }

            columnList.Add(column);
        }

        if (columnList.Count == 0)
        {
            throw new ArgumentException("A table needs at least one column.", nameof(columns));
        }

        return columnList;
    }

    private static void ValidateGrid(int columnCount, List<PdfReportTableRow> rows, string parameterName)
    {
        ValidateRowOrder(rows, parameterName);
        var owner = CreateOwnerGrid(rows.Count, columnCount);

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            ValidateRow(rows, owner, columnCount, parameterName, rowIndex);
        }
    }

    private static int[,] CreateOwnerGrid(int rowCount, int columnCount)
    {
        var owner = new int[rowCount, columnCount];

        for (var rowIndex = 0; rowIndex < rowCount; rowIndex++)
        {
            for (var columnIndex = 0; columnIndex < columnCount; columnIndex++)
            {
                owner[rowIndex, columnIndex] = -1;
            }
        }

        return owner;
    }

    private static void ValidateRow(
        List<PdfReportTableRow> rows,
        int[,] owner,
        int columnCount,
        string parameterName,
        int rowIndex)
    {
        var row = rows[rowIndex];
        var column = 0;
        var cellIndex = 0;

        while (cellIndex < row.Cells.Count)
        {
            column = SkipCoveredColumns(owner, rowIndex, column, columnCount);

            if (column >= columnCount)
            {
                throw new ArgumentException(
                    $"The row at position {rowIndex} has more cells than the {columnCount} column(s) and row spans leave free.",
                    parameterName);
            }

            var cell = row.Cells[cellIndex++];
            column = PlaceCell(rows, owner, columnCount, parameterName, rowIndex, column, cell);
        }

        ValidateFullCoverage(owner, rowIndex, columnCount, parameterName);
    }

    private static int SkipCoveredColumns(int[,] owner, int rowIndex, int column, int columnCount)
    {
        while (column < columnCount && owner[rowIndex, column] >= 0)
        {
            column++;
        }

        return column;
    }

    private static int PlaceCell(
        List<PdfReportTableRow> rows,
        int[,] owner,
        int columnCount,
        string parameterName,
        int rowIndex,
        int column,
        PdfReportTableCell cell)
    {
        var right = column + cell.ColumnSpan;
        var bottom = rowIndex + cell.RowSpan;

        ValidateCellBounds(rows.Count, columnCount, rowIndex, column, cell, parameterName);
        ValidateRowGroupSpan(rows, rowIndex, column, bottom, rows[rowIndex].Kind, parameterName);
        FillCellOwnership(owner, rowIndex, column, right, bottom, parameterName);
        return right;
    }

    private static void ValidateCellBounds(
        int rowCount,
        int columnCount,
        int rowIndex,
        int column,
        PdfReportTableCell cell,
        string parameterName)
    {
        if (column + cell.ColumnSpan > columnCount)
        {
            throw new ArgumentException(
                $"The cell at row {rowIndex} column {column} spans {cell.ColumnSpan} column(s), past the {columnCount} column(s) of the table.",
                parameterName);
        }

        if (rowIndex + cell.RowSpan > rowCount)
        {
            throw new ArgumentException(
                $"The cell at row {rowIndex} column {column} spans {cell.RowSpan} row(s), past the {rowCount} row(s) of the table.",
                parameterName);
        }
    }

    private static void ValidateRowGroupSpan(
        List<PdfReportTableRow> rows,
        int rowIndex,
        int column,
        int bottom,
        PdfReportTableRowKind kind,
        string parameterName)
    {
        for (var end = rowIndex; end < bottom; end++)
        {
            if (rows[end].Kind != kind)
            {
                throw new ArgumentException(
                    $"The cell at row {rowIndex} column {column} spans across the {kind} row group boundary.",
                    parameterName);
            }
        }
    }

    private static void FillCellOwnership(
        int[,] owner,
        int rowIndex,
        int column,
        int right,
        int bottom,
        string parameterName)
    {
        for (var targetRow = rowIndex; targetRow < bottom; targetRow++)
        {
            for (var targetColumn = column; targetColumn < right; targetColumn++)
            {
                if (owner[targetRow, targetColumn] >= 0)
                {
                    throw new ArgumentException(
                        $"The cell at row {rowIndex} column {column} overlaps another cell at row {targetRow} column {targetColumn}.",
                        parameterName);
                }

                owner[targetRow, targetColumn] = rowIndex;
            }
        }
    }

    private static void ValidateFullCoverage(int[,] owner, int rowIndex, int columnCount, string parameterName)
    {
        for (var covered = 0; covered < columnCount; covered++)
        {
            if (owner[rowIndex, covered] < 0)
            {
                throw new ArgumentException(
                    $"The row at position {rowIndex} leaves column {covered} uncovered; define a cell for the slot or cover it with a row span.",
                    parameterName);
            }
        }
    }

    private static void ValidateRowOrder(List<PdfReportTableRow> rows, string parameterName)
    {
        var phase = 0;

        foreach (var row in rows)
        {
            var kind = row.Kind switch
            {
                PdfReportTableRowKind.Header => 0,
                PdfReportTableRowKind.Body => 1,
                _ => 2,
            };

            if (kind < phase)
            {
                throw new ArgumentException(
                    "Table rows must be ordered as header rows, then body rows, then footer rows.",
                    parameterName);
            }

            phase = kind;
        }
    }
}
