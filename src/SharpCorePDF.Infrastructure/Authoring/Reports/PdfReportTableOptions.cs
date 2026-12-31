namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The styles, column padding and breaking policy of a flow table.</summary>
public sealed record PdfReportTableOptions
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTableOptions"/> record.</summary>
    /// <param name="headerStyle">The style of the header row.</param>
    /// <param name="cellStyle">The style of the body cells.</param>
    /// <param name="cellPadding">The padding on every side of every cell, in points; zero or positive.</param>
    /// <param name="repeatHeader">Whether the header row is drawn again at the top of each continuation page.</param>
    /// <param name="rowBreakPolicy">How a row that does not fit the page is treated.</param>
    /// <param name="spaceAfter">The extra vertical space after the table, in points; zero or positive.</param>
    /// <exception cref="ArgumentNullException"><paramref name="headerStyle"/> or <paramref name="cellStyle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A spacing is negative or not finite, or <paramref name="rowBreakPolicy"/> is not defined.
    /// </exception>
    public PdfReportTableOptions(
        PdfTextStyle headerStyle,
        PdfTextStyle cellStyle,
        double cellPadding = 4d,
        bool repeatHeader = true,
        PdfReportRowBreakPolicy rowBreakPolicy = PdfReportRowBreakPolicy.KeepTogether,
        double spaceAfter = 0d)
    {
        ArgumentNullException.ThrowIfNull(headerStyle);
        ArgumentNullException.ThrowIfNull(cellStyle);

        if (!double.IsFinite(cellPadding) || cellPadding < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(cellPadding), cellPadding, "Cell padding must be finite and non-negative.");
        }

        if (!Enum.IsDefined(rowBreakPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(rowBreakPolicy), rowBreakPolicy, "The row break policy is not one the layout defines.");
        }

        if (!double.IsFinite(spaceAfter) || spaceAfter < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(spaceAfter), spaceAfter, "A table spacing must be finite and non-negative.");
        }

        HeaderStyle = headerStyle;
        CellStyle = cellStyle;
        CellPadding = cellPadding;
        RepeatHeader = repeatHeader;
        RowBreakPolicy = rowBreakPolicy;
        SpaceAfter = spaceAfter;
    }

    /// <summary>Gets the style of the header row.</summary>
    public PdfTextStyle HeaderStyle { get; }

    /// <summary>Gets the style of the body cells.</summary>
    public PdfTextStyle CellStyle { get; }

    /// <summary>Gets the padding on every side of every cell, in points.</summary>
    public double CellPadding { get; }

    /// <summary>Gets a value indicating whether the header row repeats on continuation pages.</summary>
    public bool RepeatHeader { get; }

    /// <summary>Gets how a row that does not fit the page is treated.</summary>
    public PdfReportRowBreakPolicy RowBreakPolicy { get; }

    /// <summary>Gets the extra vertical space after the table, in points.</summary>
    public double SpaceAfter { get; }
}
