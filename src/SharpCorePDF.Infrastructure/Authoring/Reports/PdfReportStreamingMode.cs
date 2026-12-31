namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a streamed report decides its total page count before emitting pages.</summary>
public enum PdfReportStreamingMode
{
    /// <summary>
    /// Uses two-pass counting and emission when the report depends on its total page count, and
    /// single-pass emission otherwise.
    /// </summary>
    Auto,

    /// <summary>
    /// Always counts and validates the whole report without touching the destination, then replans
    /// and paints each page immediately.
    /// </summary>
    TwoPass,

    /// <summary>
    /// Emits each page as soon as the planner completes it; reports whose bands or callbacks depend
    /// on the total page count are refused before the destination is touched.
    /// </summary>
    SinglePass,
}
