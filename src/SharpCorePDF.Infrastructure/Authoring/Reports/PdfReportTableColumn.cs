using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One column of a flow table: its header, share of the width and text alignment.</summary>
public sealed record PdfReportTableColumn
{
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
}
