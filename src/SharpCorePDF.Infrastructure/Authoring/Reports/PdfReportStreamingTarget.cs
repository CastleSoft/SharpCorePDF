using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Paints each completed report page straight onto a forward-only streaming writer page.</summary>
internal sealed class PdfReportStreamingTarget : IPdfReportDirectTextTarget, IPdfReportNavigationTarget, IPdfReportVisualFastTarget
{
    private readonly PdfStreamingDocumentWriter writer;
    private readonly int? expectedPageCount;
    private readonly PdfReportRenderGuard guard;
    private PdfReportStreamingPageSurface? surface;
    private PdfReportPageInfo? currentPage;
    private PdfReportPageContext? currentContext;
    private int emittedPages;

    /// <summary>Initializes a new instance of the <see cref="PdfReportStreamingTarget"/> class.</summary>
    /// <param name="writer">The writer that receives each completed page.</param>
    /// <param name="expectedPageCount">The counted page count in two-pass mode, or <see langword="null"/> in single-pass mode.</param>
    /// <param name="guard">Cancellation and deadline observer.</param>
    public PdfReportStreamingTarget(
        PdfStreamingDocumentWriter writer,
        int? expectedPageCount,
        PdfReportRenderGuard guard)
    {
        this.writer = writer;
        this.expectedPageCount = expectedPageCount;
        this.guard = guard;
    }

    /// <summary>Gets the number of pages fully written to the writer.</summary>
    public int EmittedPages => emittedPages;

    /// <inheritdoc />
    public bool RequiresLineContent => true;

    /// <inheritdoc />
    public void BeginPage(PdfReportPageInfo page)
    {
        ArgumentNullException.ThrowIfNull(page);
        guard.ThrowIfStopped();

        if (expectedPageCount is { } expected && page.PageNumber > expected)
        {
            throw new InvalidOperationException(
                $"The report emission started page {page.PageNumber} but the counting pass counted only {expected} page(s); the report model must be deterministic and replayable.");
        }

        var streamingPage = writer.BeginPage(page.PageSize);
        surface = new PdfReportStreamingPageSurface(streamingPage);
        currentPage = page;
        currentContext = page.CreateContext(expectedPageCount ?? 0);
        PdfReportPainter.PaintBackground(page.Template, surface, currentContext);
        PdfReportPainter.PaintHeader(page.Template, surface, currentContext);
        guard.ThrowIfStopped();
    }

    /// <inheritdoc />
    public void AddLine(PdfReportTextOperation operation)
    {
        guard.ThrowIfStopped();
        surface!.DrawTextLine(operation.Style, operation.Line, operation.Origin);
    }

    /// <inheritdoc />
    public void AddOperation(IPdfReportPageOperation operation)
    {
        guard.ThrowIfStopped();

        if (operation is PdfReportStyledTextOperation text)
        {
            ((IPdfReportDirectTextSurface)surface!).DrawSpanText(text.Style, text.Text.AsSpan(), text.X, text.Y);
            return;
        }

        PdfReportOperationPainter.Paint(operation, surface!);
    }

    /// <inheritdoc />
    public void AddVisual(IPdfReportVisualOperation operation)
    {
        guard.ThrowIfStopped();
        PdfReportVisualOperationPainter.Paint(surface!, operation);
    }

    /// <inheritdoc />
    public void AddVisualRectangle(double left, double upper, double right, double lower, PdfPaint fill)
    {
        guard.ThrowIfStopped();
        surface!.DrawRectangleCoordinates(left, upper, right, lower, fill);
    }

    /// <inheritdoc />
    public void AddVisualPathFill(PdfPath path, PdfPaint fill)
    {
        guard.ThrowIfStopped();
        surface!.DrawPath(path, fill, stroke: null);
    }

    /// <inheritdoc />
    public void AddVisualPathStroke(PdfPath path, PdfStroke stroke)
    {
        guard.ThrowIfStopped();
        surface!.DrawPath(path, fill: null, stroke);
    }

    /// <inheritdoc />
    public void AddVisualLine(double x1, double y1, double x2, double y2, PdfStroke stroke)
    {
        guard.ThrowIfStopped();
        surface!.DrawLine(new PdfPoint(x1, y1), new PdfPoint(x2, y2), stroke);
    }

    /// <inheritdoc />
    public void AddVisualText(PdfTextStyle style, PdfTextLine line, double x, double y)
    {
        guard.ThrowIfStopped();
        surface!.DrawTextLine(style, line, new PdfPoint(x, y));
    }

    /// <inheritdoc />
    public void AddVisualTextSpan(PdfTextStyle style, string text, double x, double baseline)
    {
        guard.ThrowIfStopped();

        if (text.Length > 0)
        {
            ((IPdfReportDirectTextSurface)surface!).DrawSpanText(style, text.AsSpan(), x, baseline);
        }
    }

    /// <inheritdoc />
    public void AddVisualImage(PdfImage image, double x, double y, double width, double height)
    {
        guard.ThrowIfStopped();
        surface!.DrawImage(image, x, y, width, height);
    }

    /// <inheritdoc />
    public void AddVisualSave()
    {
        guard.ThrowIfStopped();
        surface!.SaveState();
    }

    /// <inheritdoc />
    public void AddVisualRestore()
    {
        guard.ThrowIfStopped();
        surface!.RestoreState();
    }

    /// <inheritdoc />
    public void AddVisualClip(PdfPath path, PdfFillRule fillRule)
    {
        guard.ThrowIfStopped();
        surface!.SetClip(path, fillRule);
    }

    /// <inheritdoc />
    public void AddVisualClipRectangle(double left, double upper, double right, double lower, PdfFillRule fillRule)
    {
        guard.ThrowIfStopped();
        surface!.SetClipCoordinates(left, upper, right, lower, fillRule);
    }

    /// <inheritdoc />
    public void AddDrawing(PdfReportPageOperation operation)
    {
        ArgumentNullException.ThrowIfNull(surface);
        guard.ThrowIfStopped();
        operation.Paint(surface);
    }

    /// <inheritdoc />
    public void AddSpanLine(PdfTextStyle style, ReadOnlySpan<char> text, double x, double baseline)
    {
        guard.ThrowIfStopped();
        ((IPdfReportDirectTextSurface)surface!).DrawSpanText(style, text, x, baseline);
    }

    /// <inheritdoc />
    public void AddOutline(PdfReportOutlineEntry entry)
    {
        guard.ThrowIfStopped();
        writer.AddBookmark(entry.Title, entry.Destination, entry.Level, entry.IsOpen);
    }

    /// <inheritdoc />
    public async ValueTask EndPageAsync()
    {
        guard.ThrowIfStopped();
        var page = currentPage!;
        PdfReportPainter.PaintWatermark(page.Template, surface!, currentContext!);
        PdfReportPainter.PaintFooter(page.Template, surface!, currentContext!);
        guard.ThrowIfStopped();
        await writer.CompletePageAsync(guard.Token).ConfigureAwait(false);
        emittedPages++;
        surface = null;
        currentPage = null;
        currentContext = null;
    }
}
