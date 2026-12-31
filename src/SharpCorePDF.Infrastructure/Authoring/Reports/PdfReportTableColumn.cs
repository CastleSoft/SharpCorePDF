using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One column of a flow table: its header, share of the width and text alignment.</summary>
public sealed record PdfReportTableColumn
{
    private PdfReportColumnWidthMode widthMode = PdfReportColumnWidthMode.Weighted;
    private double? fixedWidth;
    private double? minWidth;
    private double? maxWidth;
    private PdfReportVerticalAlignment verticalAlignment = PdfReportVerticalAlignment.Top;

    /// <summary>Initializes a new instance of the <see cref="PdfReportTableColumn"/> record.</summary>
    /// <param name="header">The header text; <see langword="null"/> or empty is an empty header cell.</param>
    /// <param name="widthWeight">The column's share of the content width relative to the other columns; positive and finite.</param>
    /// <param name="alignment">How the header and cell text are aligned within the column.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="widthWeight"/> is not finite or not greater than zero, or <paramref name="alignment"/> is not defined.
    /// </exception>
    public PdfReportTableColumn(
        string? header = "",
        double widthWeight = 1d,
        PdfTextAlignment alignment = PdfTextAlignment.Left)
    {
        if (!double.IsFinite(widthWeight) || widthWeight <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(widthWeight), widthWeight, "A column width weight must be finite and greater than zero.");
        }

        if (!Enum.IsDefined(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "The text alignment is not one the engine defines.");
        }

        Header = header ?? string.Empty;
        WidthWeight = widthWeight;
        Alignment = alignment;
    }

    /// <summary>Gets the header text, never <see langword="null"/>.</summary>
    public string Header { get; }

    /// <summary>Gets the column's share of the content width relative to the other columns.</summary>
    public double WidthWeight { get; }

    /// <summary>Gets how the header and cell text are aligned within the column.</summary>
    public PdfTextAlignment Alignment { get; }

    /// <summary>Gets how the column width is resolved: weighted, fixed or content-based auto.</summary>
    public PdfReportColumnWidthMode WidthMode
    {
        get => widthMode;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The column width mode is not one the report layout defines.");
            }

            widthMode = value;
        }
    }

    /// <summary>Gets the explicit width in points when <see cref="WidthMode"/> is <see cref="PdfReportColumnWidthMode.Fixed"/>.</summary>
    public double? FixedWidth
    {
        get => fixedWidth;
        init
        {
            if (value is { } width && (!double.IsFinite(width) || width <= 0d))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A fixed column width must be finite and greater than zero when it is set.");
            }

            fixedWidth = value;
        }
    }

    /// <summary>Gets the column's minimum width in points, or <see langword="null"/> for no explicit minimum.</summary>
    public double? MinWidth
    {
        get => minWidth;
        init
        {
            if (value is { } width && (!double.IsFinite(width) || width < 0d))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A column minimum width must be finite and non-negative when it is set.");
            }

            minWidth = value;
        }
    }

    /// <summary>Gets the column's maximum width in points, or <see langword="null"/> for no explicit maximum.</summary>
    public double? MaxWidth
    {
        get => maxWidth;
        init
        {
            if (value is { } width && (!double.IsFinite(width) || width <= 0d))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A column maximum width must be finite and greater than zero when it is set.");
            }

            maxWidth = value;
        }
    }

    /// <summary>Gets how header and cell content is aligned vertically within the column.</summary>
    public PdfReportVerticalAlignment VerticalAlignment
    {
        get => verticalAlignment;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The vertical alignment is not one the report layout defines.");
            }

            verticalAlignment = value;
        }
    }

    /// <summary>Gets the column's style override applied to every cell in the column, or <see langword="null"/> to inherit.</summary>
    public PdfReportStyleOverride? Style { get; init; }
}
