using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The values a <see cref="PdfReportPageInfo"/> is created from.</summary>
/// <param name="PageSize">The page size.</param>
/// <param name="Template">The resolved template of the page.</param>
/// <param name="PageNumber">The one-based physical report page number.</param>
/// <param name="DisplayPageNumber">The section-local page number.</param>
/// <param name="PageNumberStyle">The page-number style.</param>
/// <param name="SuppressPageNumbers">Whether page numbering is suppressed.</param>
/// <param name="SectionNumber">The one-based section number.</param>
/// <param name="SectionTitle">The section title.</param>
/// <param name="DocumentTitle">The report title.</param>
internal sealed record PdfReportPageInfoParameters(
    PdfPageSize PageSize,
    PdfReportResolvedTemplate Template,
    int PageNumber,
    int DisplayPageNumber,
    PdfReportPageNumberStyle PageNumberStyle,
    bool SuppressPageNumbers,
    int SectionNumber,
    string SectionTitle,
    string DocumentTitle);

/// <summary>Everything needed to paint one planned report page.</summary>
internal sealed class PdfReportPageInfo
{
    public PdfReportPageInfo(PdfReportPageInfoParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        PageSize = parameters.PageSize;
        Template = parameters.Template;
        PageNumber = parameters.PageNumber;
        DisplayPageNumber = parameters.DisplayPageNumber;
        PageNumberStyle = parameters.PageNumberStyle;
        SuppressPageNumbers = parameters.SuppressPageNumbers;
        SectionNumber = parameters.SectionNumber;
        SectionTitle = parameters.SectionTitle;
        DocumentTitle = parameters.DocumentTitle;
    }

    /// <summary>Gets the page size.</summary>
    public PdfPageSize PageSize { get; }

    /// <summary>Gets the resolved template of the page.</summary>
    public PdfReportResolvedTemplate Template { get; }

    /// <summary>Gets the one-based physical report page number.</summary>
    public int PageNumber { get; }

    /// <summary>Gets the section-local page number.</summary>
    public int DisplayPageNumber { get; }

    /// <summary>Gets the page-number style.</summary>
    public PdfReportPageNumberStyle PageNumberStyle { get; }

    /// <summary>Gets a value indicating whether page numbering is suppressed.</summary>
    public bool SuppressPageNumbers { get; }

    /// <summary>Gets the one-based section number.</summary>
    public int SectionNumber { get; }

    /// <summary>Gets the section title.</summary>
    public string SectionTitle { get; }

    /// <summary>Gets the report title.</summary>
    public string DocumentTitle { get; }

    /// <summary>Gets the x coordinate of the content area's left edge.</summary>
    public double ContentLeft => Template.Margins.Left;

    /// <summary>Gets the y coordinate of the content area's top edge.</summary>
    public double ContentTop => Template.Margins.Top + (Template.Header?.Height ?? 0d);

    /// <summary>Gets the y coordinate of the content area's bottom edge.</summary>
    public double ContentBottom => PageSize.HeightPoints - Template.Margins.Bottom - (Template.Footer?.Height ?? 0d);

    /// <summary>Gets the width of the content area.</summary>
    public double ContentWidth => PageSize.WidthPoints - Template.Margins.Left - Template.Margins.Right;

    /// <summary>Gets the height of the content area.</summary>
    public double ContentHeight => ContentBottom - ContentTop;

    /// <summary>Creates the public page context for painting with a final page count.</summary>
    /// <param name="pageCount">The total report page count, or zero when unknown in single-pass streaming.</param>
    /// <returns>The page context.</returns>
    public PdfReportPageContext CreateContext(int pageCount)
    {
        var pageLabel = SuppressPageNumbers ? string.Empty : PdfReportPageNumberFormatter.Format(DisplayPageNumber, PageNumberStyle);
        var pageCountLabel = SuppressPageNumbers ? string.Empty : PdfReportPageNumberFormatter.Format(pageCount, PageNumberStyle);
        return new PdfReportPageContext(new PdfReportPageContextParameters(
            PageSize,
            Template.Margins,
            ContentLeft,
            ContentTop,
            ContentWidth,
            ContentHeight,
            PageNumber,
            pageCount,
            DisplayPageNumber,
            pageLabel,
            pageCountLabel,
            SuppressPageNumbers,
            PageNumberStyle,
            Template.Kind,
            SectionNumber,
            SectionTitle,
            DocumentTitle));
    }
}
