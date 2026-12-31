using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// What a page template painter is told about the page it is painting.
/// </summary>
/// <remarks>
/// <para>
/// Coordinates use the authoring top-left system: <see cref="ContentLeft"/> and <see cref="ContentTop"/>
/// are the top-left corner of the content area, and <see cref="ContentWidth"/> and
/// <see cref="ContentHeight"/> are its size after margins and the page's header and footer bands.
/// </para>
/// <para>
/// <see cref="PageNumber"/> and <see cref="PageCount"/> count the report's physical pages, starting at
/// one. <see cref="DisplayPageNumber"/> is the section-local number the page number styles format into
/// <see cref="PageLabel"/>; it can differ from <see cref="PageNumber"/> after a restart.
/// </para>
/// </remarks>
public sealed class PdfReportPageContext
{
    internal PdfReportPageContext(
        PdfPageSize pageSize,
        PdfReportMargins margins,
        double contentLeft,
        double contentTop,
        double contentWidth,
        double contentHeight,
        int pageNumber,
        int pageCount,
        int displayPageNumber,
        string pageLabel,
        string pageCountLabel,
        bool isPageNumberSuppressed,
        PdfReportPageNumberStyle pageNumberStyle,
        PdfReportPageKind pageKind,
        int sectionNumber,
        string sectionTitle,
        string documentTitle)
    {
        PageSize = pageSize;
        Margins = margins;
        ContentLeft = contentLeft;
        ContentTop = contentTop;
        ContentWidth = contentWidth;
        ContentHeight = contentHeight;
        PageNumber = pageNumber;
        PageCount = pageCount;
        DisplayPageNumber = displayPageNumber;
        PageLabel = pageLabel;
        PageCountLabel = pageCountLabel;
        IsPageNumberSuppressed = isPageNumberSuppressed;
        PageNumberStyle = pageNumberStyle;
        PageKind = pageKind;
        SectionNumber = sectionNumber;
        SectionTitle = sectionTitle;
        DocumentTitle = documentTitle;
    }

    /// <summary>Gets the size of the page.</summary>
    public PdfPageSize PageSize { get; }

    /// <summary>Gets the resolved outer margins of this page's template.</summary>
    public PdfReportMargins Margins { get; }

    /// <summary>Gets the x coordinate of the left edge of the content area, in points from the left of the page.</summary>
    public double ContentLeft { get; }

    /// <summary>Gets the y coordinate of the top edge of the content area, in points from the top of the page.</summary>
    public double ContentTop { get; }

    /// <summary>Gets the width of the content area in points.</summary>
    public double ContentWidth { get; }

    /// <summary>Gets the height of the content area in points.</summary>
    public double ContentHeight { get; }

    /// <summary>Gets the one-based physical report page number.</summary>
    public int PageNumber { get; }

    /// <summary>Gets the total number of report pages, or zero while single-pass streaming without a known total.</summary>
    public int PageCount { get; }

    /// <summary>Gets the section-local page number before formatting or suppression.</summary>
    public int DisplayPageNumber { get; }

    /// <summary>Gets the formatted page label, or the empty string when numbering is suppressed.</summary>
    public string PageLabel { get; }

    /// <summary>Gets the formatted page-count label, or the empty string when numbering is suppressed.</summary>
    public string PageCountLabel { get; }

    /// <summary>Gets a value indicating whether page numbering is suppressed for this page.</summary>
    public bool IsPageNumberSuppressed { get; }

    /// <summary>Gets the page-number style applied to this page.</summary>
    public PdfReportPageNumberStyle PageNumberStyle { get; }

    /// <summary>Gets which page template this page uses.</summary>
    public PdfReportPageKind PageKind { get; }

    /// <summary>Gets the one-based section number active when this page started.</summary>
    public int SectionNumber { get; }

    /// <summary>Gets the title of the section active when this page started, or the empty string.</summary>
    public string SectionTitle { get; }

    /// <summary>Gets the report title, or the empty string when none was set.</summary>
    public string DocumentTitle { get; }
}
