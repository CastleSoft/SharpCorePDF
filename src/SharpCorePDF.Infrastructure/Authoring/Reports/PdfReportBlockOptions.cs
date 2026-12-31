namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Spacing, page-break and keep-with-neighbour constraints of a composition block.</summary>
public sealed record PdfReportBlockOptions
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportBlockOptions"/> record.</summary>
    /// <param name="spaceBefore">The vertical space before the block, in points; ignored at the top of a fresh page.</param>
    /// <param name="spaceAfter">The vertical space after the block, in points.</param>
    /// <param name="keepWithNext">Whether to keep this block on the same page as the following content when it fits.</param>
    /// <param name="keepWithPrevious">Whether to keep this block on the same page as the preceding block when it fits.</param>
    /// <param name="breakBefore">Whether a page break before the block is automatic, avoided or forced.</param>
    /// <param name="breakAfter">Whether a page break after the block is automatic, avoided or forced.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A spacing is negative or not finite, or a break policy is not defined.
    /// </exception>
    public PdfReportBlockOptions(
        double spaceBefore = 0d,
        double spaceAfter = 0d,
        bool keepWithNext = false,
        bool keepWithPrevious = false,
        PdfReportBreakPolicy breakBefore = PdfReportBreakPolicy.Auto,
        PdfReportBreakPolicy breakAfter = PdfReportBreakPolicy.Auto)
    {
        Validate(spaceBefore, nameof(spaceBefore));
        Validate(spaceAfter, nameof(spaceAfter));

        if (!Enum.IsDefined(breakBefore))
        {
            throw new ArgumentOutOfRangeException(nameof(breakBefore), breakBefore, "The break policy is not one the report layout defines.");
        }

        if (!Enum.IsDefined(breakAfter))
        {
            throw new ArgumentOutOfRangeException(nameof(breakAfter), breakAfter, "The break policy is not one the report layout defines.");
        }

        SpaceBefore = spaceBefore;
        SpaceAfter = spaceAfter;
        KeepWithNext = keepWithNext;
        KeepWithPrevious = keepWithPrevious;
        BreakBefore = breakBefore;
        BreakAfter = breakAfter;
    }

    /// <summary>Gets the default block options: no spacing, no keeps and automatic breaks.</summary>
    public static PdfReportBlockOptions Default { get; } = new();

    /// <summary>Gets the vertical space before the block, in points.</summary>
    public double SpaceBefore { get; }

    /// <summary>Gets the vertical space after the block, in points.</summary>
    public double SpaceAfter { get; }

    /// <summary>Gets a value indicating whether the block is kept with the following content.</summary>
    public bool KeepWithNext { get; }

    /// <summary>Gets a value indicating whether the block is kept with the preceding block.</summary>
    public bool KeepWithPrevious { get; }

    /// <summary>Gets the page-break policy before the block.</summary>
    public PdfReportBreakPolicy BreakBefore { get; }

    /// <summary>Gets the page-break policy after the block.</summary>
    public PdfReportBreakPolicy BreakAfter { get; }

    /// <summary>Gets a value indicating whether the block asks to stay with the following content.</summary>
    internal bool WantsKeepWithNext => KeepWithNext || BreakAfter == PdfReportBreakPolicy.Avoid;

    /// <summary>Gets a value indicating whether the block asks to stay with the preceding content.</summary>
    internal bool WantsKeepWithPrevious => KeepWithPrevious || BreakBefore == PdfReportBreakPolicy.Avoid;

    private static void Validate(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, "A block spacing must be finite and zero or greater.");
        }
    }
}
