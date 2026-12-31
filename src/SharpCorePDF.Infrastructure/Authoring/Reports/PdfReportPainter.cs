using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Paints a planned report page through a backend-neutral page surface.</summary>
internal static class PdfReportPainter
{
    /// <summary>Paints a page's header band, placed text lines and footer band in order.</summary>
    /// <param name="options">The page geometry and bands.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="operations">The placed text lines of the page.</param>
    /// <param name="pageNumber">The one-based page number.</param>
    /// <param name="pageCount">The total number of report pages.</param>
    public static void PaintPage(
        PdfReportLayoutOptions options,
        PdfReportPageSurface surface,
        IReadOnlyList<PdfReportTextOperation> operations,
        int pageNumber,
        int pageCount)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(operations);

        var margins = options.Margins;
        var pageSize = options.PageSize;
        var contentWidth = pageSize.WidthPoints - margins.Left - margins.Right;
        var headerHeight = options.Header?.Height ?? 0d;
        var footerHeight = options.Footer?.Height ?? 0d;

        if (options.Header is { } header)
        {
            header.Draw(
                surface,
                new PdfReportBandContext(pageNumber, pageCount, margins.Left, margins.Top, contentWidth, headerHeight));
        }

        foreach (var operation in operations)
        {
            surface.DrawTextLine(operation.Style, operation.Line, operation.Origin);
        }

        if (options.Footer is { } footer)
        {
            var footerTop = pageSize.HeightPoints - margins.Bottom - footerHeight;
            footer.Draw(
                surface,
                new PdfReportBandContext(pageNumber, pageCount, margins.Left, footerTop, contentWidth, footerHeight));
        }
    }
}
