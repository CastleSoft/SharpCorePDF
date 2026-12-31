namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Four per-side lengths in points, used for padding and margins.</summary>
/// <remarks>A length is finite and zero or greater; negative values are refused rather than clamped.</remarks>
public readonly record struct PdfReportThickness
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportThickness"/> struct.</summary>
    /// <param name="top">The top length in points.</param>
    /// <param name="right">The right length in points.</param>
    /// <param name="bottom">The bottom length in points.</param>
    /// <param name="left">The left length in points.</param>
    /// <exception cref="ArgumentOutOfRangeException">A length is not finite or is negative.</exception>
    public PdfReportThickness(double top, double right, double bottom, double left)
    {
        Validate(top, nameof(top));
        Validate(right, nameof(right));
        Validate(bottom, nameof(bottom));
        Validate(left, nameof(left));

        Top = top;
        Right = right;
        Bottom = bottom;
        Left = left;
    }

    /// <summary>Gets zero on every side.</summary>
    public static PdfReportThickness Zero => default;

    /// <summary>Gets the top length in points.</summary>
    public double Top { get; }

    /// <summary>Gets the right length in points.</summary>
    public double Right { get; }

    /// <summary>Gets the bottom length in points.</summary>
    public double Bottom { get; }

    /// <summary>Gets the left length in points.</summary>
    public double Left { get; }

    /// <summary>Gets the total horizontal length, left plus right, in points.</summary>
    public double Horizontal => Left + Right;

    /// <summary>Gets the total vertical length, top plus bottom, in points.</summary>
    public double Vertical => Top + Bottom;

    /// <summary>Gets a value indicating whether every side is zero.</summary>
    public bool IsZero => Top == 0d && Right == 0d && Bottom == 0d && Left == 0d;

    /// <summary>Creates a thickness that is the same on every side.</summary>
    /// <param name="value">The length in points; zero or positive and finite.</param>
    /// <returns>The four equal lengths.</returns>
    public static PdfReportThickness Uniform(double value) => new(value, value, value, value);

    /// <summary>Creates a thickness from horizontal and vertical lengths.</summary>
    /// <param name="horizontal">The left and right length in points.</param>
    /// <param name="vertical">The top and bottom length in points.</param>
    /// <returns>The thickness.</returns>
    public static PdfReportThickness Symmetric(double horizontal, double vertical) =>
        new(vertical, horizontal, vertical, horizontal);

    private static void Validate(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, "A thickness must be a finite number that is zero or greater.");
        }
    }
}
