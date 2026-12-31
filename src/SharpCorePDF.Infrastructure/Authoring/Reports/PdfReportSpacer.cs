namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Vertical space in the flow of a report.</summary>
public sealed class PdfReportSpacer : PdfReportBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportSpacer"/> class.</summary>
    /// <param name="height">The vertical space in points; finite and greater than zero.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="height"/> is not finite or is not greater than zero.</exception>
    public PdfReportSpacer(double height, PdfReportBlockOptions? options = null)
        : base(options)
    {
        if (!double.IsFinite(height) || height <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A spacer height must be finite and greater than zero.");
        }

        Height = height;
    }

    /// <summary>Gets the vertical space in points.</summary>
    public double Height { get; }
}
