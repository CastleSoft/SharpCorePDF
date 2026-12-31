namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The four corner radii of a rounded report box, in points.</summary>
/// <remarks>
/// <para>
/// A radius is finite and zero or greater; negative or non-finite values are refused. Painting a rounded
/// box clips its fill and border to the rounded outline, so content of a cell is contained inside the
/// box it belongs to. The report model does not silently clamp an impossible radius: call
/// <see cref="Fit"/> to obtain radii that fit a box (each radius limited to half the smaller box
/// dimension), or call <see cref="Quantize"/> when a deterministic step is required.
/// </para>
/// </remarks>
public readonly record struct PdfReportCornerRadius
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportCornerRadius"/> struct.</summary>
    /// <param name="topLeft">The top-left radius in points.</param>
    /// <param name="topRight">The top-right radius in points.</param>
    /// <param name="bottomRight">The bottom-right radius in points.</param>
    /// <param name="bottomLeft">The bottom-left radius in points.</param>
    /// <exception cref="ArgumentOutOfRangeException">A radius is not finite or is negative.</exception>
    public PdfReportCornerRadius(double topLeft, double topRight, double bottomRight, double bottomLeft)
    {
        Validate(topLeft, nameof(topLeft));
        Validate(topRight, nameof(topRight));
        Validate(bottomRight, nameof(bottomRight));
        Validate(bottomLeft, nameof(bottomLeft));

        TopLeft = topLeft;
        TopRight = topRight;
        BottomRight = bottomRight;
        BottomLeft = bottomLeft;
    }

    /// <summary>Gets square corners.</summary>
    public static PdfReportCornerRadius Zero => default;

    /// <summary>Gets the top-left radius in points.</summary>
    public double TopLeft { get; }

    /// <summary>Gets the top-right radius in points.</summary>
    public double TopRight { get; }

    /// <summary>Gets the bottom-right radius in points.</summary>
    public double BottomRight { get; }

    /// <summary>Gets the bottom-left radius in points.</summary>
    public double BottomLeft { get; }

    /// <summary>Gets a value indicating whether every corner is square.</summary>
    public bool IsZero => TopLeft == 0d && TopRight == 0d && BottomRight == 0d && BottomLeft == 0d;

    /// <summary>Creates corners that share the same radius.</summary>
    /// <param name="value">The radius in points; zero or positive and finite.</param>
    /// <returns>The four equal radii.</returns>
    public static PdfReportCornerRadius Uniform(double value) => new(value, value, value, value);

    /// <summary>Limits every radius to fit a box, without changing a radius that already fits.</summary>
    /// <param name="width">The box width in points; finite and greater than zero.</param>
    /// <param name="height">The box height in points; finite and greater than zero.</param>
    /// <returns>The fitted radii.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not finite or not greater than zero.</exception>
    public PdfReportCornerRadius Fit(double width, double height)
    {
        if (!double.IsFinite(width) || width <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A box width must be finite and greater than zero.");
        }

        if (!double.IsFinite(height) || height <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A box height must be finite and greater than zero.");
        }

        var limit = Math.Min(width, height) / 2d;

        return new PdfReportCornerRadius(
            Math.Min(TopLeft, limit),
            Math.Min(TopRight, limit),
            Math.Min(BottomRight, limit),
            Math.Min(BottomLeft, limit));
    }

    /// <summary>Rounds every radius to a deterministic multiple of a step.</summary>
    /// <param name="step">The step in points; finite and greater than zero.</param>
    /// <returns>The rounded radii, using midpoint rounding away from zero.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is not finite or not greater than zero.</exception>
    public PdfReportCornerRadius Quantize(double step)
    {
        if (!double.IsFinite(step) || step <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "A quantisation step must be finite and greater than zero.");
        }

        return new PdfReportCornerRadius(
            Round(TopLeft),
            Round(TopRight),
            Round(BottomRight),
            Round(BottomLeft));

        double Round(double value) => Math.Round(value / step, MidpointRounding.AwayFromZero) * step;
    }

    private static void Validate(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, "A corner radius must be a finite number that is zero or greater.");
        }
    }
}
