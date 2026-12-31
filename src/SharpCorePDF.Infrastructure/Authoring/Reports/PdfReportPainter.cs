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

        PaintHeader(options, surface, pageNumber, pageCount);

        foreach (var operation in operations)
        {
            surface.DrawTextLine(operation.Style, operation.Line, operation.Origin);
        }

        PaintFooter(options, surface, pageNumber, pageCount);
    }

    /// <summary>Paints a collected planned page, including text, rich, visual, shape, image and annotation operations in order.</summary>
    /// <param name="options">The page geometry and bands.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="page">The planned page.</param>
    /// <param name="pageNumber">The one-based page number.</param>
    /// <param name="pageCount">The total number of report pages.</param>
    public static void PaintPage(
        PdfReportLayoutOptions options,
        PdfReportPageSurface surface,
        PdfReportPlannedPage page,
        int pageNumber,
        int pageCount)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (!page.HasItems)
        {
            PaintPage(options, surface, page.Text, pageNumber, pageCount);
            return;
        }

        PaintHeader(options, surface, pageNumber, pageCount);

        foreach (var item in page.Items!)
        {
            switch (item)
            {
                case PdfReportTextOperation text:
                    surface.DrawTextLine(text.Style, text.Line, text.Origin);
                    break;

                case IPdfReportPageOperation operation:
                    PdfReportOperationPainter.Paint(operation, surface);
                    break;

                case IPdfReportVisualOperation visual:
                    PdfReportVisualOperationPainter.Paint(surface, visual);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"The planned page item type '{item.GetType().Name}' is not one the report painter knows.");
            }
        }

        PaintFooter(options, surface, pageNumber, pageCount);
    }

    /// <summary>Paints only the header band of a page, before its flow content.</summary>
    /// <param name="options">The page geometry and bands.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="pageNumber">The one-based page number.</param>
    /// <param name="pageCount">The total number of report pages, or zero while single-pass streaming.</param>
    public static void PaintHeader(
        PdfReportLayoutOptions options,
        PdfReportPageSurface surface,
        int pageNumber,
        int pageCount)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(surface);

        if (options.Header is not { } header)
        {
            return;
        }

        var margins = options.Margins;
        var contentWidth = options.PageSize.WidthPoints - margins.Left - margins.Right;
        header.Draw(
            surface,
            new PdfReportBandContext(pageNumber, pageCount, margins.Left, margins.Top, contentWidth, header.Height));
    }

    /// <summary>Paints only the footer band of a page, after its flow content.</summary>
    /// <param name="options">The page geometry and bands.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="pageNumber">The one-based page number.</param>
    /// <param name="pageCount">The total number of report pages, or zero while single-pass streaming.</param>
    public static void PaintFooter(
        PdfReportLayoutOptions options,
        PdfReportPageSurface surface,
        int pageNumber,
        int pageCount)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(surface);

        if (options.Footer is not { } footer)
        {
            return;
        }

        var margins = options.Margins;
        var contentWidth = options.PageSize.WidthPoints - margins.Left - margins.Right;
        var footerTop = options.PageSize.HeightPoints - margins.Bottom - footer.Height;
        footer.Draw(
            surface,
            new PdfReportBandContext(pageNumber, pageCount, margins.Left, footerTop, contentWidth, footer.Height));
    }
}
