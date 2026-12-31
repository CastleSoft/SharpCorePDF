namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The outer margins of a report page, in points.</summary>
/// <remarks>
/// The header and footer bands occupy their stated heights inside these margins, so the content area is
/// the page less the margins and the bands. A margin is zero or a positive finite number of points.
/// </remarks>
public readonly record struct PdfReportMargins
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportMargins"/> struct.</summary>
    /// <param name="top">The distance from the top edge of the page to the top band or content, in points.</param>
    /// <param name="right">The distance from the right edge of the page to the content, in points.</param>
    /// <param name="bottom">The distance from the bottom edge of the page to the bottom band or content, in points.</param>
    /// <param name="left">The distance from the left edge of the page to the content, in points.</param>
    /// <exception cref="ArgumentOutOfRangeException">A margin is not finite or is negative.</exception>
    public PdfReportMargins(double top, double right, double bottom, double left)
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

    /// <summary>Gets the top margin in points.</summary>
    public double Top { get; }

    /// <summary>Gets the right margin in points.</summary>
    public double Right { get; }

    /// <summary>Gets the bottom margin in points.</summary>
    public double Bottom { get; }

    /// <summary>Gets the left margin in points.</summary>
    public double Left { get; }

    /// <summary>Creates margins that are the same on every edge.</summary>
    /// <param name="value">The margin in points; zero or positive and finite.</param>
    /// <returns>The four equal margins.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is not finite or is negative.</exception>
    public static PdfReportMargins Uniform(double value) => new(value, value, value, value);

    private static void Validate(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, "A margin must be a finite number that is zero or greater.");
        }
    }
}
