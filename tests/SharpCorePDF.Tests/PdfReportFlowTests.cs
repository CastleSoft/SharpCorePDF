using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>Tests of rich flowable report content: inline runs, lists, columns, blocks, links, TOC and footnotes.</summary>
public sealed partial class PdfReportFlowTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly PdfTypeface Courier = PdfTypeface.Standard(StandardFont.Courier);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfAuthoringOptions Authoring(PdfContentCompression compression = PdfContentCompression.None) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static PdfStreamingWriterOptions WriterOptions(
        PdfContentCompression compression = PdfContentCompression.None,
        bool leaveOpen = true,
        int maxPages = 100_000,
        int maxPageContentBytes = 16 * 1024 * 1024) =>
        new()
        {
            Authoring = Authoring(compression),
            LeaveOpen = leaveOpen,
            MaxPages = maxPages,
            MaxPageContentBytes = maxPageContentBytes,
        };

    private static PdfReportStreamingOptions StreamingOptions(
        PdfReportStreamingMode mode = PdfReportStreamingMode.Auto,
        PdfContentCompression compression = PdfContentCompression.None,
        int? maxPlanBytes = 16 * 1024 * 1024,
        long? maxWork = 10_000_000,
        int? maxResources = 1_024,
        TimeSpan? deadline = null) =>
        new()
        {
            WriterOptions = WriterOptions(compression),
            Mode = mode,
            MaxPlanBytes = maxPlanBytes,
            MaxWork = maxWork,
            MaxResources = maxResources,
            Deadline = deadline,
        };

    private static PdfTextStyle Style(
        double size = 10,
        double leading = 13,
        PdfTypeface? face = null,
        PdfColor? color = null,
        double rise = 0) =>
        new(face ?? Helvetica, size, color, leading, rise: rise);

    private static PdfReportTextStyle Rich(
        double size = 10,
        double leading = 13,
        PdfTypeface? face = null,
        PdfColor? color = null,
        PdfReportFill? background = null,
        bool underline = false,
        bool strike = false) =>
        new(Style(size, leading, face, color), color, background, underline, strike);

    private static PdfReportLayoutOptions Page(
        double width = 320,
        double height = 240,
        double margin = 12,
        PdfReportBand? header = null,
        PdfReportBand? footer = null,
        int? maxPages = null,
        int maxNestingDepth = 16,
        int maxListItems = 100_000,
        int maxFootnotes = 1_000,
        int maxFootnotesPerPage = 50,
        int maxTocEntries = 10_000,
        int maxColumns = 16) =>
        new()
        {
            PageSize = PdfPageSize.FromPoints(width, height),
            Margins = PdfReportMargins.Uniform(margin),
            Header = header,
            Footer = footer,
            MaxPages = maxPages,
            MaxNestingDepth = maxNestingDepth,
            MaxListItems = maxListItems,
            MaxFootnotes = maxFootnotes,
            MaxFootnotesPerPage = maxFootnotesPerPage,
            MaxTocEntries = maxTocEntries,
            MaxColumns = maxColumns,
        };

    private static byte[] RenderBuilder(PdfReportLayout layout, PdfContentCompression compression = PdfContentCompression.None) =>
        layout.Render(PdfDocumentBuilder.Create(Authoring(compression))).ToArray();

    private static async Task<byte[]> RenderStreamAsync(
        PdfReportLayout layout,
        PdfReportStreamingOptions? options = null)
    {
        using var destination = new MemoryStream();
        await layout.RenderAsync(destination, options ?? StreamingOptions(), Token);
        return destination.ToArray();
    }

    private static PdfContentReaderService Reader() => new(new PdfPageContentReader());

    private static PdfByteArraySource Source(byte[] bytes) => new(bytes, "flow-report.pdf");

    private static async Task<string> PageTextAsync(byte[] bytes, int pageNumber)
    {
        var result = await Reader().ReadTextAsync(Source(bytes), PageRange.Single(pageNumber), cancellationToken: Token);
        return Normalize(string.Join(
            " ",
            result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text).Select(Normalize)));
    }

    private static async Task<string[]> AllPageTextsAsync(byte[] bytes)
    {
        var info = await InspectAsync(bytes);
        var pages = new string[info.PageCount];

        for (var page = 1; page <= info.PageCount; page++)
        {
            pages[page - 1] = await PageTextAsync(bytes, page);
        }

        return pages;
    }

    private static async Task<PdfDocumentInfo> InspectAsync(byte[] bytes) =>
        await new PdfInspectorService(new PdfDocumentReader()).InspectAsync(Source(bytes), cancellationToken: Token);

    private static async Task<IReadOnlyList<PdfAnnotationInfo>> AnnotationsAsync(byte[] bytes) =>
        (await Reader().ReadAnnotationsAsync(Source(bytes), PageRange.All, cancellationToken: Token)).Items;

    private static async Task<IReadOnlyList<PdfOutlineItem>> OutlineAsync(byte[] bytes) =>
        (await Reader().ReadOutlineAsync(Source(bytes), cancellationToken: Token)).Items;

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static byte[] SampleImage(int width = 24, int height = 12) =>
        TestPng.Rgba(width, height, (x, y) => ((byte)(x * 8), (byte)(y * 15), 160, 255));
}
