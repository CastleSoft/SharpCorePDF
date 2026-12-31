namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// What a header or footer band is told when it draws on a report page.
/// </summary>
/// <remarks>
/// The geometry is in the top-left coordinates of <see cref="PdfPageCanvas"/>: <see cref="Top"/> is the
/// distance from the top edge of the page to the top of the band, and <see cref="Height"/> is the height
/// the band was given. <see cref="PageNumber"/> and <see cref="PageCount"/> describe the report pages
/// only, numbered from one.
/// </remarks>
public sealed class PdfReportBandContext
{
    internal PdfReportBandContext(
        int pageNumber,
        int pageCount,
        double left,
        double top,
        double width,
        double height)
        : this(
            pageNumber,
            pageCount,
            pageNumber,
            pageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            pageCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            isPageNumberSuppressed: false,
            PdfReportPageNumberStyle.Decimal,
            PdfReportPageKind.Default,
            sectionNumber: 1,
            sectionTitle: string.Empty,
            documentTitle: string.Empty,
            left,
            top,
            width,
            height)
    {
    }

    internal PdfReportBandContext(
        PdfReportPageContext page,
        double left,
        double top,
        double width,
        double height)
        : this(
            page.PageNumber,
            page.PageCount,
            page.DisplayPageNumber,
            page.PageLabel,
            page.PageCountLabel,
            page.IsPageNumberSuppressed,
            page.PageNumberStyle,
            page.PageKind,
            page.SectionNumber,
            page.SectionTitle,
            page.DocumentTitle,
            left,
            top,
            width,
            height)
    {
    }

    private PdfReportBandContext(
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
        string documentTitle,
        double left,
        double top,
        double width,
        double height)
    {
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
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    /// <summary>Gets the one-based physical number of the page being drawn.</summary>
    public int PageNumber { get; }

    /// <summary>Gets the total number of pages in the report, or zero while single-pass streaming without a known total.</summary>
    public int PageCount { get; }

    /// <summary>Gets the section-local page number before formatting or suppression.</summary>
    public int DisplayPageNumber { get; }

    /// <summary>Gets the formatted page label substituted for <c>{page}</c>; empty when numbering is suppressed.</summary>
    public string PageLabel { get; }

    /// <summary>Gets the formatted page-count label substituted for <c>{pages}</c>; empty when numbering is suppressed.</summary>
    public string PageCountLabel { get; }

    /// <summary>Gets a value indicating whether page numbering is suppressed for this page.</summary>
    public bool IsPageNumberSuppressed { get; }

    /// <summary>Gets the page-number style applied to this page.</summary>
    public PdfReportPageNumberStyle PageNumberStyle { get; }

    /// <summary>Gets which page template this page uses.</summary>
    public PdfReportPageKind PageKind { get; }

    /// <summary>Gets the one-based section number active when this page started.</summary>
    public int SectionNumber { get; }

    /// <summary>Gets the title of the section active when this page started, substituted for <c>{section}</c>.</summary>
    public string SectionTitle { get; }

    /// <summary>Gets the report title, substituted for <c>{title}</c>.</summary>
    public string DocumentTitle { get; }

    /// <summary>Gets the x coordinate of the left edge of the band, in points from the left of the page.</summary>
    public double Left { get; }

    /// <summary>Gets the y coordinate of the top edge of the band, in points from the top of the page.</summary>
    public double Top { get; }

    /// <summary>Gets the width of the band, which is the width of the content area, in points.</summary>
    public double Width { get; }

    /// <summary>Gets the height of the band, in points.</summary>
    public double Height { get; }
}
