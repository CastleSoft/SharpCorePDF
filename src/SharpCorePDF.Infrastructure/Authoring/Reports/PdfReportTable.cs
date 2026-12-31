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
    }

    /// <summary>Gets the columns, from left to right.</summary>
    public IReadOnlyList<PdfReportTableColumn> Columns { get; }

    /// <summary>Gets the body rows, from top to bottom.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }
}
