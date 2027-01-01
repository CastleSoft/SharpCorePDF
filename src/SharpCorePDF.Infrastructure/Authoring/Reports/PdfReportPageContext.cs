using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The values a <see cref="PdfReportPageContext"/> is created from.</summary>
/// <param name="PageSize">The size of the page.</param>
/// <param name="Margins">The resolved outer margins of the page's template.</param>
/// <param name="ContentLeft">The x coordinate of the content area's left edge.</param>
/// <param name="ContentTop">The y coordinate of the content area's top edge.</param>
/// <param name="ContentWidth">The width of the content area.</param>
/// <param name="ContentHeight">The height of the content area.</param>
/// <param name="PageNumber">The one-based physical report page number.</param>
/// <param name="PageCount">The total number of report pages, or zero when unknown.</param>
/// <param name="DisplayPageNumber">The section-local page number before formatting or suppression.</param>
/// <param name="PageLabel">The formatted page label.</param>
/// <param name="PageCountLabel">The formatted page-count label.</param>
/// <param name="IsPageNumberSuppressed">Whether page numbering is suppressed for the page.</param>
/// <param name="PageNumberStyle">The page-number style applied to the page.</param>
/// <param name="PageKind">The page template the page uses.</param>
/// <param name="SectionNumber">The one-based section number active when the page started.</param>
/// <param name="SectionTitle">The title of the section active when the page started.</param>
/// <param name="DocumentTitle">The report title.</param>
internal sealed record PdfReportPageContextParameters(
    PdfPageSize PageSize,
    PdfReportMargins Margins,
    double ContentLeft,
    double ContentTop,
    double ContentWidth,
    double ContentHeight,
    int PageNumber,
    int PageCount,
    int DisplayPageNumber,
    string PageLabel,
    string PageCountLabel,
    bool IsPageNumberSuppressed,
    PdfReportPageNumberStyle PageNumberStyle,
    PdfReportPageKind PageKind,
    int SectionNumber,
    string SectionTitle,
    string DocumentTitle);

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
    internal PdfReportPageContext(PdfReportPageContextParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        PageSize = parameters.PageSize;
        Margins = parameters.Margins;
        ContentLeft = parameters.ContentLeft;
        ContentTop = parameters.ContentTop;
        ContentWidth = parameters.ContentWidth;
        ContentHeight = parameters.ContentHeight;
        PageNumber = parameters.PageNumber;
        PageCount = parameters.PageCount;
        DisplayPageNumber = parameters.DisplayPageNumber;
        PageLabel = parameters.PageLabel;
        PageCountLabel = parameters.PageCountLabel;
        IsPageNumberSuppressed = parameters.IsPageNumberSuppressed;
        PageNumberStyle = parameters.PageNumberStyle;
        PageKind = parameters.PageKind;
        SectionNumber = parameters.SectionNumber;
        SectionTitle = parameters.SectionTitle;
        DocumentTitle = parameters.DocumentTitle;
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
