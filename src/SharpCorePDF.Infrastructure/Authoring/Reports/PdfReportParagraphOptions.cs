using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The alignment, spacing and page-break policy of one flowing paragraph.</summary>
public sealed record PdfReportParagraphOptions
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportParagraphOptions"/> record.</summary>
    /// <param name="alignment">How each line is aligned within the content width.</param>
    /// <param name="spaceAfter">The extra vertical space after the last line, in points; zero or positive.</param>
    /// <param name="breakPolicy">How the paragraph may be split between pages.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="alignment"/> or <paramref name="breakPolicy"/> is not defined, or <paramref name="spaceAfter"/> is negative or not finite.
    /// </exception>
    public PdfReportParagraphOptions(
        PdfTextAlignment alignment = PdfTextAlignment.Left,
        double spaceAfter = 0d,
        PdfReportParagraphBreakPolicy breakPolicy = PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans)
    {
        if (!Enum.IsDefined(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "The text alignment is not one the engine defines.");
        }

        if (!double.IsFinite(spaceAfter) || spaceAfter < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(spaceAfter), spaceAfter, "A paragraph spacing must be finite and non-negative.");
        }

        if (!Enum.IsDefined(breakPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(breakPolicy), breakPolicy, "The paragraph break policy is not one the layout defines.");
        }

        Alignment = alignment;
        SpaceAfter = spaceAfter;
        BreakPolicy = breakPolicy;
    }

    /// <summary>Gets how each line is aligned within the content width.</summary>
    public PdfTextAlignment Alignment { get; }

    /// <summary>Gets the extra vertical space after the last line, in points.</summary>
    public double SpaceAfter { get; }

    /// <summary>Gets how the paragraph may be split between pages.</summary>
    public PdfReportParagraphBreakPolicy BreakPolicy { get; }
}
