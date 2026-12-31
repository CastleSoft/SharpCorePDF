namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a paragraph may be split when it reaches the bottom of a page.</summary>
public enum PdfReportParagraphBreakPolicy
{
    /// <summary>Lines flow onto the next page wherever the page ends, so a widow or orphan is allowed.</summary>
    Allow = 0,

    /// <summary>
    /// A paragraph that is split between pages leaves at least two lines at the bottom of one page and
    /// two at the top of the next wherever the page can hold them; otherwise it moves to the next page
    /// as a whole. A paragraph taller than a page is split greedily, because it cannot fit on one page.
    /// </summary>
    AvoidWidowsAndOrphans = 1,

    /// <summary>
    /// A paragraph that fits on one page is kept on one page. A paragraph taller than a page is split
    /// greedily across the pages it needs.
    /// </summary>
    KeepTogether = 2,
}
