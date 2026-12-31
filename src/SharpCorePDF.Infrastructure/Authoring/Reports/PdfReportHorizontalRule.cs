using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A horizontal rule drawn across a fraction of the report content width.</summary>
public sealed class PdfReportHorizontalRule : PdfReportBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportHorizontalRule"/> class.</summary>
    /// <param name="line">The stroke style of the rule; a thin dark solid line when omitted.</param>
    /// <param name="widthFraction">The fraction of the content width the rule spans, greater than zero and at most one.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="line"/> is not painted, or <paramref name="widthFraction"/> is not finite or is outside zero to one.
    /// </exception>
    public PdfReportHorizontalRule(
        PdfReportBorderSide? line = null,
        double widthFraction = 1d,
        PdfReportBlockOptions? options = null)
        : base(options)
    {
        if (!double.IsFinite(widthFraction) || widthFraction <= 0d || widthFraction > 1d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(widthFraction),
                widthFraction,
                "A rule width fraction must be finite, greater than zero and at most one.");
        }

        var effective = line ?? PdfReportBorderSide.Solid(0.75d, PdfColor.FromRgb(0x55, 0x55, 0x55));

        if (effective.IsNone)
        {
            throw new ArgumentException("A horizontal rule needs a painted line style.", nameof(line));
        }

        Line = effective;
        WidthFraction = widthFraction;
    }

    /// <summary>Gets the stroke style of the rule.</summary>
    public PdfReportBorderSide Line { get; }

    /// <summary>Gets the fraction of the content width the rule spans, greater than zero and at most one.</summary>
    public double WidthFraction { get; }
}
