using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Paints a planned report page through a backend-neutral page surface.</summary>
internal static class PdfReportPainter
{
    /// <summary>Paints one planned page with its template background, bands, content and watermark.</summary>
    /// <param name="page">The planned page with its metadata and operations.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="pageCount">The total number of report pages.</param>
    public static void PaintPage(
        PdfReportPlannedPage page,
        PdfReportPageSurface surface,
        int pageCount)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(surface);

        var context = page.Info.CreateContext(pageCount);
        var template = page.Info.Template;
        PaintBackground(template, surface, context);
        PaintHeader(template, surface, context);

        if (page.Operations is { } operations)
        {
            foreach (var operation in operations)
            {
                operation.Paint(surface);
            }
        }
        else
        {
            foreach (var operation in page.Text)
            {
                surface.DrawTextLine(operation.Style, operation.Line, operation.Origin);
            }
        }

        PaintWatermark(template, surface, context);
        PaintFooter(template, surface, context);
    }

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

    /// <summary>Paints a page template's background painter, when it has one.</summary>
    /// <param name="template">The resolved page template.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="context">The page context handed to the painter.</param>
    public static void PaintBackground(
        PdfReportResolvedTemplate template,
        PdfReportPageSurface surface,
        PdfReportPageContext context)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);
        template.BackgroundPainter?.Invoke(surface, context);
    }

    /// <summary>Paints a page template's watermark painter, when it has one.</summary>
    /// <param name="template">The resolved page template.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="context">The page context handed to the painter.</param>
    public static void PaintWatermark(
        PdfReportResolvedTemplate template,
        PdfReportPageSurface surface,
        PdfReportPageContext context)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);
        template.WatermarkPainter?.Invoke(surface, context);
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

    /// <summary>Paints a page template's header band, when it has one.</summary>
    /// <param name="template">The resolved page template.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="context">The page context that carries page numbers and section details.</param>
    public static void PaintHeader(
        PdfReportResolvedTemplate template,
        PdfReportPageSurface surface,
        PdfReportPageContext context)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        if (template.Header is not { } header)
        {
            return;
        }

        var margins = template.Margins;
        var contentWidth = context.PageSize.WidthPoints - margins.Left - margins.Right;
        header.Draw(
            surface,
            new PdfReportBandContext(context, margins.Left, margins.Top, contentWidth, header.Height));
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

    /// <summary>Paints a page template's footer band, when it has one.</summary>
    /// <param name="template">The resolved page template.</param>
    /// <param name="surface">The page surface to paint on.</param>
    /// <param name="context">The page context that carries page numbers and section details.</param>
    public static void PaintFooter(
        PdfReportResolvedTemplate template,
        PdfReportPageSurface surface,
        PdfReportPageContext context)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        if (template.Footer is not { } footer)
        {
            return;
        }

        var margins = template.Margins;
        var contentWidth = context.PageSize.WidthPoints - margins.Left - margins.Right;
        var footerTop = context.PageSize.HeightPoints - margins.Bottom - footer.Height;
        footer.Draw(
            surface,
            new PdfReportBandContext(context, margins.Left, footerTop, contentWidth, footer.Height));
    }
}
