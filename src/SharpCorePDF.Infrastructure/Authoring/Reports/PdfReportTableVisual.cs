using System.Collections.ObjectModel;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a table column's width is resolved inside the report content width.</summary>
public enum PdfReportColumnWidthMode
{
    /// <summary>The remaining width is shared between weighted columns in proportion to their width weight.</summary>
    Weighted = 0,

    /// <summary>The column takes its explicit fixed width.</summary>
    Fixed = 1,

    /// <summary>The column is measured from its content and clamped to its minimum and maximum width.</summary>
    Auto = 2,
}

/// <summary>How borders shared by adjacent table cells are resolved and painted.</summary>
public enum PdfReportBorderCollapse
{
    /// <summary>Shared edges are collapsed into one edge with deterministic width, style and paint-order precedence.</summary>
    Collapse = 0,

    /// <summary>Every cell paints its own border; cells are inset by half of <c>BorderSpacing</c>.</summary>
    Separate = 1,
}

/// <summary>The role a visual table row plays in pagination.</summary>
public enum PdfReportTableRowKind
{
    /// <summary>A body row, placed once in reading order.</summary>
    Body = 0,

    /// <summary>A header row, drawn at the top of the table and repeated on continuation pages when requested.</summary>
    Header = 1,

    /// <summary>A footer row, drawn at the end of the table and optionally at the bottom of every table page.</summary>
    Footer = 2,
}

/// <summary>The content of one visual table cell, before styling and spans are applied.</summary>
/// <remarks>
/// The hierarchy is a closed discriminated union: <see cref="PdfReportTextContent"/> carries text,
/// <see cref="PdfReportImageContent"/> carries a prepared image and its fit style, and
/// <see cref="PdfReportCustomContent"/> carries a callback that paints through the shared
/// <see cref="PdfReportPageSurface"/> so both report backends support it.
/// </remarks>
public abstract record PdfReportCellContent; // NOSONAR S2094: closed discriminated union base with no shared state

/// <summary>Text content of a visual table cell, wrapped inside the cell's padded content box.</summary>
public sealed record PdfReportTextContent : PdfReportCellContent
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTextContent"/> record.</summary>
    /// <param name="text">The cell text; never <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public PdfReportTextContent(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
    }

    /// <summary>Gets the cell text.</summary>
    public string Text { get; }
}

/// <summary>Image content of a visual table cell.</summary>
/// <remarks>
/// The prepared <see cref="PdfImage"/> is embedded once per document by the page surface even when the
/// same image is used by several cells or pages. Its placement inside the cell is controlled by
/// <see cref="Style"/>, or by the cell style's image layer when <see cref="Style"/> is
/// <see langword="null"/>.
/// </remarks>
public sealed record PdfReportImageContent : PdfReportCellContent
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportImageContent"/> record.</summary>
    /// <param name="image">The prepared image to draw.</param>
    /// <param name="style">The fit style, or <see langword="null"/> to use the cell style's image layer.</param>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    public PdfReportImageContent(PdfImage image, PdfReportImageStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        Image = image;
        Style = style;
    }

    /// <summary>Gets the prepared image to draw.</summary>
    public PdfImage Image { get; }

    /// <summary>Gets the fit style, or <see langword="null"/> to use the cell style's image layer.</summary>
    public PdfReportImageStyle? Style { get; }
}

/// <summary>Custom painted content of a visual table cell.</summary>
/// <remarks>
/// The callback receives the cell's content box and the shared <see cref="PdfReportPageSurface"/>. It is
/// invoked once per painted cell during emission, never during the counting pass, and its drawing is
/// clipped to the cell's content box. <see cref="Size"/> states the preferred size used for column and
/// row sizing when set; when omitted the cell contributes no intrinsic size and fills the box its row
/// gives it.
/// </remarks>
public sealed record PdfReportCustomContent : PdfReportCellContent
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportCustomContent"/> record.</summary>
    /// <param name="paint">The callback that paints the cell on the shared page surface.</param>
    /// <param name="size">The preferred content size used for sizing, or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="paint"/> is <see langword="null"/>.</exception>
    public PdfReportCustomContent(
        Action<PdfReportCellPaintContext, PdfReportPageSurface> paint,
        PdfReportSize? size = null)
    {
        ArgumentNullException.ThrowIfNull(paint);
        Paint = paint;
        Size = size;
    }

    /// <summary>Gets the callback that paints the cell on the shared page surface.</summary>
    public Action<PdfReportCellPaintContext, PdfReportPageSurface> Paint { get; }

    /// <summary>Gets the preferred content size used for sizing, or <see langword="null"/> for none.</summary>
    public PdfReportSize? Size { get; }
}

/// <summary>The geometry and merge information a custom cell painter receives.</summary>
/// <remarks>
/// Both rectangles use the authoring top-left coordinate system, where y grows downwards. The rectangle's
/// <c>Bottom</c> is its upper edge and <c>Top</c> is its lower edge, matching <see cref="PdfRectangle"/>.
/// </remarks>
public sealed record PdfReportCellPaintContext
{
    internal PdfReportCellPaintContext(
        PdfRectangle cellBounds,
        PdfRectangle bounds,
        int rowIndex,
        int columnIndex,
        int columnSpan,
        int rowSpan,
        string? altText)
    {
        CellBounds = cellBounds;
        Bounds = bounds;
        RowIndex = rowIndex;
        ColumnIndex = columnIndex;
        ColumnSpan = columnSpan;
        RowSpan = rowSpan;
        AltText = altText;
    }

    /// <summary>Gets the full merged cell rectangle, including padding and borders.</summary>
    public PdfRectangle CellBounds { get; }

    /// <summary>Gets the content box inside the cell's padding.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>Gets the zero-based grid row the cell starts in.</summary>
    public int RowIndex { get; }

    /// <summary>Gets the zero-based grid column the cell starts in.</summary>
    public int ColumnIndex { get; }

    /// <summary>Gets the number of columns the cell spans.</summary>
    public int ColumnSpan { get; }

    /// <summary>Gets the number of rows the cell spans.</summary>
    public int RowSpan { get; }

    /// <summary>Gets the optional alternative text retained as accessibility metadata.</summary>
    public string? AltText { get; }
}

/// <summary>One cell of a visual table row, with its content, spans, style override and alignment.</summary>
/// <remarks>
/// Cells are placed sequentially into the free grid slots of their row, left to right, skipping slots
/// already occupied by a <see cref="RowSpan"/> from an earlier row. Spans must form non-overlapping
/// rectangles inside the table and inside the cell's header, body or footer row group.
/// </remarks>
public sealed record PdfReportTableCell
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTableCell"/> record.</summary>
    /// <param name="content">The cell content.</param>
    /// <param name="columnSpan">The number of columns the cell spans; at least one.</param>
    /// <param name="rowSpan">The number of rows the cell spans; at least one.</param>
    /// <param name="style">The cell's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="horizontalAlignment">The horizontal alignment override, or <see langword="null"/> to inherit.</param>
    /// <param name="verticalAlignment">The vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <param name="altText">Optional alternative text retained as accessibility metadata.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A span is not greater than zero, or an alignment is set but not defined.
    /// </exception>
    public PdfReportTableCell(
        PdfReportCellContent content,
        int columnSpan = 1,
        int rowSpan = 1,
        PdfReportStyleOverride? style = null,
        PdfTextAlignment? horizontalAlignment = null,
        PdfReportVerticalAlignment? verticalAlignment = null,
        string? altText = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (columnSpan <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(columnSpan), columnSpan, "A column span must be greater than zero.");
        }

        if (rowSpan <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rowSpan), rowSpan, "A row span must be greater than zero.");
        }

        if (horizontalAlignment is { } horizontal && !Enum.IsDefined(horizontal))
        {
            throw new ArgumentOutOfRangeException(nameof(horizontalAlignment), horizontal, "The text alignment is not one the engine defines.");
        }

        if (verticalAlignment is { } vertical && !Enum.IsDefined(vertical))
        {
            throw new ArgumentOutOfRangeException(nameof(verticalAlignment), vertical, "The vertical alignment is not one the report layout defines.");
        }

        Content = content;
        ColumnSpan = columnSpan;
        RowSpan = rowSpan;
        Style = style;
        HorizontalAlignment = horizontalAlignment;
        VerticalAlignment = verticalAlignment;
        AltText = altText;
    }

    /// <summary>Gets the cell content.</summary>
    public PdfReportCellContent Content { get; }

    /// <summary>Gets the number of columns the cell spans.</summary>
    public int ColumnSpan { get; }

    /// <summary>Gets the number of rows the cell spans.</summary>
    public int RowSpan { get; }

    /// <summary>Gets the cell's style override, or <see langword="null"/> to inherit.</summary>
    public PdfReportStyleOverride? Style { get; }

    /// <summary>Gets the horizontal alignment override, or <see langword="null"/> to inherit.</summary>
    public PdfTextAlignment? HorizontalAlignment { get; }

    /// <summary>Gets the vertical alignment override, or <see langword="null"/> to inherit.</summary>
    public PdfReportVerticalAlignment? VerticalAlignment { get; }

    /// <summary>Gets the optional alternative text retained as accessibility metadata.</summary>
    public string? AltText { get; }

    /// <summary>Creates a text cell.</summary>
    /// <param name="text">The cell text; <see langword="null"/> is an empty cell.</param>
    /// <param name="columnSpan">The number of columns the cell spans; at least one.</param>
    /// <param name="rowSpan">The number of rows the cell spans; at least one.</param>
    /// <param name="style">The cell's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="horizontalAlignment">The horizontal alignment override, or <see langword="null"/> to inherit.</param>
    /// <param name="verticalAlignment">The vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <param name="altText">Optional alternative text retained as accessibility metadata.</param>
    /// <returns>The cell.</returns>
    public static PdfReportTableCell Text(
        string? text,
        int columnSpan = 1,
        int rowSpan = 1,
        PdfReportStyleOverride? style = null,
        PdfTextAlignment? horizontalAlignment = null,
        PdfReportVerticalAlignment? verticalAlignment = null,
        string? altText = null) =>
        new(
            new PdfReportTextContent(text ?? string.Empty),
            columnSpan,
            rowSpan,
            style,
            horizontalAlignment,
            verticalAlignment,
            altText);

    /// <summary>Creates an image cell.</summary>
    /// <param name="image">The prepared image to draw.</param>
    /// <param name="altText">Optional alternative text retained as accessibility metadata.</param>
    /// <param name="imageStyle">The image fit style, or <see langword="null"/> to use the cell style's image layer.</param>
    /// <param name="columnSpan">The number of columns the cell spans; at least one.</param>
    /// <param name="rowSpan">The number of rows the cell spans; at least one.</param>
    /// <param name="style">The cell's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="horizontalAlignment">The horizontal alignment override, or <see langword="null"/> to inherit.</param>
    /// <param name="verticalAlignment">The vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <returns>The cell.</returns>
    public static PdfReportTableCell Image( // NOSONAR S107: published static cell factory with optional cell geometry, style and accessibility overrides; changing it would break PublicAPI.
        PdfImage image,
        string? altText = null,
        PdfReportImageStyle? imageStyle = null,
        int columnSpan = 1,
        int rowSpan = 1,
        PdfReportStyleOverride? style = null,
        PdfTextAlignment? horizontalAlignment = null,
        PdfReportVerticalAlignment? verticalAlignment = null) =>
        new(
            new PdfReportImageContent(image, imageStyle),
            columnSpan,
            rowSpan,
            style,
            horizontalAlignment,
            verticalAlignment,
            altText);

    /// <summary>Creates a custom painted cell.</summary>
    /// <param name="paint">The callback that paints the cell on the shared page surface.</param>
    /// <param name="size">The preferred content size used for sizing, or <see langword="null"/> for none.</param>
    /// <param name="altText">Optional alternative text retained as accessibility metadata.</param>
    /// <param name="columnSpan">The number of columns the cell spans; at least one.</param>
    /// <param name="rowSpan">The number of rows the cell spans; at least one.</param>
    /// <param name="style">The cell's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="horizontalAlignment">The horizontal alignment override, or <see langword="null"/> to inherit.</param>
    /// <param name="verticalAlignment">The vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <returns>The cell.</returns>
    public static PdfReportTableCell Custom( // NOSONAR S107: published static cell factory with optional cell geometry, style and accessibility overrides; changing it would break PublicAPI.
        Action<PdfReportCellPaintContext, PdfReportPageSurface> paint,
        PdfReportSize? size = null,
        string? altText = null,
        int columnSpan = 1,
        int rowSpan = 1,
        PdfReportStyleOverride? style = null,
        PdfTextAlignment? horizontalAlignment = null,
        PdfReportVerticalAlignment? verticalAlignment = null) =>
        new(
            new PdfReportCustomContent(paint, size),
            columnSpan,
            rowSpan,
            style,
            horizontalAlignment,
            verticalAlignment,
            altText);
}

/// <summary>One row of a visual table: its cells, kind, style override and minimum height.</summary>
public sealed record PdfReportTableRow
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTableRow"/> record.</summary>
    /// <param name="cells">The cells that start in this row, in left-to-right placement order.</param>
    /// <param name="kind">Whether the row is a header, body or footer row.</param>
    /// <param name="style">The row's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="minHeight">The row's minimum height in points; zero or positive and finite.</param>
    /// <param name="verticalAlignment">The row's vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <exception cref="ArgumentNullException"><paramref name="cells"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A cell in <paramref name="cells"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="minHeight"/> is negative or not finite, or an enum value is not defined.
    /// </exception>
    public PdfReportTableRow(
        IEnumerable<PdfReportTableCell> cells,
        PdfReportTableRowKind kind = PdfReportTableRowKind.Body,
        PdfReportStyleOverride? style = null,
        double minHeight = 0d,
        PdfReportVerticalAlignment? verticalAlignment = null)
    {
        ArgumentNullException.ThrowIfNull(cells);

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "The table row kind is not one the report layout defines.");
        }

        if (!double.IsFinite(minHeight) || minHeight < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(minHeight), minHeight, "A row minimum height must be finite and non-negative.");
        }

        if (verticalAlignment is { } vertical && !Enum.IsDefined(vertical))
        {
            throw new ArgumentOutOfRangeException(nameof(verticalAlignment), vertical, "The vertical alignment is not one the report layout defines.");
        }

        var list = new List<PdfReportTableCell>();

        foreach (var cell in cells)
        {
            if (cell is null)
            {
                throw new ArgumentException($"The cell at position {list.Count} is null.", nameof(cells));
            }

            list.Add(cell);
        }

        Cells = new ReadOnlyCollection<PdfReportTableCell>(list);
        Kind = kind;
        Style = style;
        MinHeight = minHeight;
        VerticalAlignment = verticalAlignment;
    }

    /// <summary>Gets the cells that start in this row.</summary>
    public IReadOnlyList<PdfReportTableCell> Cells { get; }

    /// <summary>Gets whether the row is a header, body or footer row.</summary>
    public PdfReportTableRowKind Kind { get; }

    /// <summary>Gets the row's style override, or <see langword="null"/> to inherit.</summary>
    public PdfReportStyleOverride? Style { get; }

    /// <summary>Gets the row's minimum height in points.</summary>
    public double MinHeight { get; }

    /// <summary>Gets the row's vertical alignment override, or <see langword="null"/> to inherit.</summary>
    public PdfReportVerticalAlignment? VerticalAlignment { get; }

    /// <summary>Creates a header row.</summary>
    /// <param name="cells">The cells that start in the row.</param>
    /// <param name="style">The row's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="minHeight">The row's minimum height in points.</param>
    /// <param name="verticalAlignment">The row's vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <returns>The header row.</returns>
    public static PdfReportTableRow Header(
        IEnumerable<PdfReportTableCell> cells,
        PdfReportStyleOverride? style = null,
        double minHeight = 0d,
        PdfReportVerticalAlignment? verticalAlignment = null) =>
        new(cells, PdfReportTableRowKind.Header, style, minHeight, verticalAlignment);

    /// <summary>Creates a body row.</summary>
    /// <param name="cells">The cells that start in the row.</param>
    /// <param name="style">The row's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="minHeight">The row's minimum height in points.</param>
    /// <param name="verticalAlignment">The row's vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <returns>The body row.</returns>
    public static PdfReportTableRow Body(
        IEnumerable<PdfReportTableCell> cells,
        PdfReportStyleOverride? style = null,
        double minHeight = 0d,
        PdfReportVerticalAlignment? verticalAlignment = null) =>
        new(cells, PdfReportTableRowKind.Body, style, minHeight, verticalAlignment);

    /// <summary>Creates a footer row.</summary>
    /// <param name="cells">The cells that start in the row.</param>
    /// <param name="style">The row's style override, or <see langword="null"/> to inherit.</param>
    /// <param name="minHeight">The row's minimum height in points.</param>
    /// <param name="verticalAlignment">The row's vertical alignment override, or <see langword="null"/> to inherit.</param>
    /// <returns>The footer row.</returns>
    public static PdfReportTableRow Footer(
        IEnumerable<PdfReportTableCell> cells,
        PdfReportStyleOverride? style = null,
        double minHeight = 0d,
        PdfReportVerticalAlignment? verticalAlignment = null) =>
        new(cells, PdfReportTableRowKind.Footer, style, minHeight, verticalAlignment);
}
