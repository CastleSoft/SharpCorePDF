using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A solid report background or fill, or an explicit absence of one.</summary>
/// <remarks>
/// A fill is immutable and value-comparable. Opacity is stated as a finite number from zero to one and
/// is written into the content stream through a PDF <c>/ExtGState</c>; it is not quantised by the style
/// model. <see cref="None"/> paints nothing and is distinct from a transparent solid colour.
/// </remarks>
public sealed record PdfReportFill
{
    private PdfReportFill(bool isNone, PdfColor color, double opacity)
    {
        IsNone = isNone;
        Color = color;
        Opacity = opacity;
    }

    /// <summary>Gets the explicit absence of a fill.</summary>
    public static PdfReportFill None { get; } = new(true, PdfColor.Black, 1d);

    /// <summary>Gets a value indicating whether this value paints nothing.</summary>
    public bool IsNone { get; }

    /// <summary>Gets the fill colour; black for <see cref="None"/>.</summary>
    public PdfColor Color { get; }

    /// <summary>Gets the opacity from zero to one; one for <see cref="None"/>.</summary>
    public double Opacity { get; }

    /// <summary>Creates a solid fill.</summary>
    /// <param name="color">The colour to fill with.</param>
    /// <param name="opacity">The opacity from zero to one.</param>
    /// <returns>The solid fill.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="opacity"/> is not finite or is outside zero to one.</exception>
    public static PdfReportFill Solid(PdfColor color, double opacity = 1d)
    {
        if (!double.IsFinite(opacity) || opacity is < 0d or > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(opacity), opacity, "A fill opacity must be finite and between zero and one.");
        }

        return new PdfReportFill(false, color, opacity);
    }

    /// <summary>Converts the fill into the paint a page surface draws with.</summary>
    /// <returns>The paint, or <see langword="null"/> when this fill is <see cref="None"/>.</returns>
    public PdfPaint? ToPaint() => IsNone ? null : new PdfPaint(Color, Opacity);

    /// <summary>Formats the fill for diagnostics.</summary>
    /// <returns><c>none</c> or the colour and opacity.</returns>
    public override string ToString() =>
        IsNone
            ? "none"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Color} @ {Opacity:0.###}");
}
