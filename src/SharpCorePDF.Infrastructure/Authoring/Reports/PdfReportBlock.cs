namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A composition block added to a report's flow.</summary>
/// <remarks>
/// The closed set of blocks is <see cref="PdfReportHeading"/>,
/// <see cref="PdfReportHorizontalRule"/>, <see cref="PdfReportSpacer"/>,
/// <see cref="PdfReportTextBlock"/>, <see cref="PdfReportFigure"/> and
/// <see cref="PdfReportCallout"/>. Each block carries <see cref="Options"/> for spacing, breaks and
/// keep-with-neighbour constraints.
/// </remarks>
public abstract class PdfReportBlock
{
    private protected PdfReportBlock(PdfReportBlockOptions? options) =>
        Options = options ?? PdfReportBlockOptions.Default;

    /// <summary>Gets the spacing, break and keep options of the block.</summary>
    public PdfReportBlockOptions Options { get; }
}
