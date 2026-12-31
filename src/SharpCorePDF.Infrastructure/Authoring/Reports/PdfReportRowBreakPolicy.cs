namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a table row is placed when it does not fit the space left on a page.</summary>
public enum PdfReportRowBreakPolicy
{
    /// <summary>
    /// A row moves to the next page as one unit. A row taller than a page's table body area is refused
    /// rather than split.
    /// </summary>
    KeepTogether = 0,

    /// <summary>
    /// A row that fits on a page still moves to the next page as one unit; a row taller than a page's
    /// table body area is split between its wrapped lines across pages.
    /// </summary>
    AllowSplit = 1,
}
