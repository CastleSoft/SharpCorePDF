using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Paints each completed report page straight onto a forward-only streaming writer page.</summary>
internal sealed class PdfReportStreamingTarget : IPdfReportDirectTextTarget, IPdfReportNavigationTarget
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
