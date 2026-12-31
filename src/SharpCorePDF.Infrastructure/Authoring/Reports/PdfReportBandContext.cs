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
    {
        PageNumber = pageNumber;
        PageCount = pageCount;
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    /// <summary>Gets the one-based number of the page being drawn.</summary>
    public int PageNumber { get; }

    /// <summary>Gets the number of pages in the report.</summary>
    public int PageCount { get; }

    /// <summary>Gets the x coordinate of the left edge of the band, in points from the left of the page.</summary>
    public double Left { get; }

    /// <summary>Gets the y coordinate of the top edge of the band, in points from the top of the page.</summary>
    public double Top { get; }

    /// <summary>Gets the width of the band, which is the width of the content area, in points.</summary>
    public double Width { get; }

    /// <summary>Gets the height of the band, in points.</summary>
    public double Height { get; }
}
