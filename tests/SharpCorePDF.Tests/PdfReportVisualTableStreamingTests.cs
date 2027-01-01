using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>Streaming parity, determinism, quota and bounded-memory tests of visual report tables.</summary>
public sealed class PdfReportVisualTableStreamingTests
{
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTextStyle Style(double size = 8, double leading = 10, PdfColor? color = null) =>
        new(Helvetica, size, color ?? PdfColor.Black, leading);

    private static PdfAuthoringOptions Authoring(PdfContentCompression compression = PdfContentCompression.None) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static PdfReportLayoutOptions Page(
        double width,
        double height,
        double margin = 16,
        PdfReportBand? header = null,
        PdfReportBand? footer = null,
        int? maxPages = null) =>
        new()
        {
            PageSize = PdfPageSize.FromPoints(width, height),
            Margins = PdfReportMargins.Uniform(margin),
            Header = header,
            Footer = footer,
            MaxPages = maxPages,
        };

    private static PdfReportStreamingOptions StreamingOptions(
        PdfContentCompression compression = PdfContentCompression.None,
        PdfReportStreamingMode mode = PdfReportStreamingMode.Auto,
        int? maxPages = null,
        long? maxWork = 10_000_000,
        int? maxResources = 1_024,
        int? maxPlanBytes = 16 * 1024 * 1024) =>
        new()
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = Authoring(compression),
                LeaveOpen = true,
                MaxPages = maxPages ?? 100_000,
            },
            Mode = mode,
            MaxWork = maxWork,
            MaxResources = maxResources,
            MaxPlanBytes = maxPlanBytes,
        };

    private static async Task<byte[]> RenderStreamAsync(
        PdfReportLayout layout,
        PdfReportStreamingOptions? options = null)
    {
        using var destination = new MemoryStream();
        await layout.RenderAsync(destination, options ?? StreamingOptions(), Token);
        return destination.ToArray();
    }

    private static byte[] RenderBuilder(PdfReportLayout layout, PdfContentCompression compression = PdfContentCompression.None) =>
        layout.Render(PdfDocumentBuilder.Create(Authoring(compression))).ToArray();

    private static async Task<PdfDocumentInfo> InspectAsync(byte[] bytes) =>
        await new PdfInspectorService(new PdfDocumentReader()).InspectAsync(
            new PdfByteArraySource(bytes, "streamed-report.pdf"),
            cancellationToken: Token);

    private static async Task<string> PageTextAsync(byte[] bytes, int pageNumber)
    {
        var result = await new PdfContentReaderService(new PdfPageContentReader()).ReadTextAsync(
            new PdfByteArraySource(bytes, "streamed-report.pdf"),
            PageRange.Single(pageNumber),
            cancellationToken: Token);
        return string.Join(
            " ",
            result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text).Select(Normalize));
    }

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static (PdfReportLayout Layout, PdfImage Image) StyledFiveColumnLayout(bool totalPagesFooter)
    {
        var png = TestPng.Rgb(24, 12, (x, y) => ((byte)(x * 10), (byte)(y * 20), (byte)150));
        var image = PdfImage.Open(png);
        var imageStyle = new PdfReportImageStyle(
            fit: PdfReportImageFit.Contain,
            horizontalAlignment: PdfReportHorizontalAlignment.Center,
            verticalAlignment: PdfReportVerticalAlignment.Center,
            maxWidth: 16d,
            maxHeight: 16d);
        var columns = new[]
        {
            new PdfReportTableColumn("Code", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 50d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Description", 2) { MinWidth = 80d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Qty", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 50d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Logo", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 50d, VerticalAlignment = PdfReportVerticalAlignment.Center },
        };
        var light = PdfReportFill.Solid(PdfColor.FromRgb(240, 242, 246));
        var dark = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 110));
        var rows = new List<PdfReportTableRow>
        {
            PdfReportTableRow.Header(
                [
                    PdfReportTableCell.Text("Code"),
                    PdfReportTableCell.Text("Description"),
                    PdfReportTableCell.Text("Qty"),
                    PdfReportTableCell.Text("Amount"),
                    PdfReportTableCell.Text("Logo"),
                ],
                style: new PdfReportStyleOverride(background: dark, border: PdfReportBorder.Uniform(1, PdfColor.Black))),
        };

        for (var index = 1; index <= 12; index++)
        {
            var style = index % 2 == 0
                ? new PdfReportStyleOverride(background: light)
                : null;
            rows.Add(PdfReportTableRow.Body(
                [
                    PdfReportTableCell.Text($"C{index:D2}"),
                    PdfReportTableCell.Text($"Item {index} with a description that wraps across the column when it is long enough"),
                    PdfReportTableCell.Text(index.ToString(CultureInfo.InvariantCulture)),
                    PdfReportTableCell.Text($"{index * 10}.00"),
                    PdfReportTableCell.Image(image, "Company logo", imageStyle),
                ],
                style: style));
        }

        rows.Add(PdfReportTableRow.Body(
            [
                PdfReportTableCell.Text("SPAN", rowSpan: 2),
                PdfReportTableCell.Text("Merged note across three columns", columnSpan: 3),
                PdfReportTableCell.Image(image, "Second logo", imageStyle),
            ]));
        rows.Add(PdfReportTableRow.Body(
            [
                PdfReportTableCell.Text("a"),
                PdfReportTableCell.Text("b"),
                PdfReportTableCell.Text("c"),
                PdfReportTableCell.Image(image, "Third logo", imageStyle),
            ]));

        var table = PdfReportTable.FromRows(columns, rows);
        var options = new PdfReportTableOptions(
            Style(8, 10, PdfColor.White),
            Style(8, 10),
            cellPadding: 2)
        {
            TableStyle = new PdfReportStyleOverride(
                background: PdfReportFill.Solid(PdfColor.White),
                border: PdfReportBorder.Uniform(1, PdfColor.Black),
                padding: new PdfReportThickness(2, 4, 2, 4),
                cornerRadius: PdfReportCornerRadius.Uniform(2)),
        };
        var footer = PdfReportBand.Text(
            totalPagesFooter ? "Page {page} of {pages}" : "Page {page}",
            Style(8, 10),
            PdfReportBandAlignment.Center);
        var pageOptions = Page(
            width: 420,
            height: 180,
            margin: 16,
            header: PdfReportBand.Text("Visual statement", Style(8, 10)),
            footer: footer);
        var layout = new PdfReportLayout(pageOptions);
        layout.AddTable(table, options);
        return (layout, image);
    }

    /// <summary>The acceptance styled five-column table with borders, fills, padding, alignment, spans and images matches across backends.</summary>
    /// <param name="compression">The content compression mode.</param>
    [Theory]
    [InlineData(PdfContentCompression.None)]
    [InlineData(PdfContentCompression.Flate)]
    public async Task Styled_five_column_table_streams_byte_identically_to_the_builder(PdfContentCompression compression)
    {
        var (layout, _) = StyledFiveColumnLayout(totalPagesFooter: true);
        var built = RenderBuilder(layout, compression);
        var streamed = await RenderStreamAsync(layout, StreamingOptions(compression));
        var streamedAgain = await RenderStreamAsync(layout, StreamingOptions(compression));

        Assert.Equal(built, streamed);
        Assert.Equal(streamed, streamedAgain);
        Assert.Equal(Sha256(streamed), Sha256(streamedAgain));

        var info = await InspectAsync(streamed);
        Assert.True(info.PageCount > 1);
        Assert.Equal(1, CountOccurrences(Encoding.Latin1.GetString(streamed), "/Subtype /Image"));

        var builtInfo = await InspectAsync(built);
        Assert.Equal(builtInfo.PageCount, info.PageCount);

        for (var page = 1; page <= info.PageCount; page++)
        {
            var text = await PageTextAsync(streamed, page);
            Assert.Equal(Normalize(await PageTextAsync(built, page)), text);
            Assert.Contains("Code", text);
            Assert.Contains("Description", text);
            Assert.Contains("Logo", text);
            Assert.Contains($"Page {page} of {info.PageCount}", text);
        }

        var all = Normalize(string.Join(" ", await Task.WhenAll(Enumerable.Range(1, info.PageCount).Select(page => PageTextAsync(streamed, page)))));
        Assert.Contains("SPAN", all);
        Assert.Contains("Merged note across three columns", all);
    }

    /// <summary>Single-pass streaming matches two-pass and builder output for a styled table without total-dependent bands.</summary>
    [Fact]
    public async Task Styled_table_streams_single_pass_and_two_pass_identically()
    {
        var (layout, _) = StyledFiveColumnLayout(totalPagesFooter: false);
        var single = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.SinglePass));
        var twoPass = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.TwoPass));

        Assert.Equal(RenderBuilder(layout), single);
        Assert.Equal(single, twoPass);
        Assert.Equal(
            (await InspectAsync(single)).PageCount,
            (await InspectAsync(twoPass)).PageCount);
    }

    /// <summary>The counting pass leaves the destination untouched when a styled table exceeds a page or work quota.</summary>
    [Fact]
    public async Task Styled_table_quota_failures_in_counting_leave_the_destination_untouched()
    {
        var (layout, _) = StyledFiveColumnLayout(totalPagesFooter: true);
        using var pageDestination = new MemoryStream();

        var pageError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(pageDestination, StreamingOptions(maxPages: 1), Token));
        Assert.Contains("MaxPages", pageError.Message);
        Assert.Equal(0, pageDestination.Length);

        using var workDestination = new MemoryStream();
        var workError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(workDestination, StreamingOptions(maxWork: 10), Token));
        Assert.Contains("MaxWork", workError.Message);
        Assert.Equal(0, workDestination.Length);
    }

    private static PdfReportLayout BuildLargeStyledTable(int pages, out PdfImage image)
    {
        var png = TestPng.Rgb(8, 8, (x, y) => ((byte)(x * 30), (byte)(y * 30), (byte)120));
        image = PdfImage.Open(png);
        var imageStyle = new PdfReportImageStyle(fit: PdfReportImageFit.Contain, maxWidth: 8d, maxHeight: 8d);
        var columns = new[]
        {
            new PdfReportTableColumn("Code", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 48d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Description", 2) { MinWidth = 110d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Qty", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 42d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Logo", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 40d, VerticalAlignment = PdfReportVerticalAlignment.Center },
        };
        var light = PdfReportFill.Solid(PdfColor.FromRgb(242, 244, 248));
        var dark = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 110));
        var rowsPerPage = 21;
        var bodyRows = pages * rowsPerPage;
        var rows = new List<PdfReportTableRow>(bodyRows + 1)
        {
            PdfReportTableRow.Header(
                [
                    PdfReportTableCell.Text("Code"),
                    PdfReportTableCell.Text("Description"),
                    PdfReportTableCell.Text("Qty"),
                    PdfReportTableCell.Text("Amount"),
                    PdfReportTableCell.Text("Logo"),
                ],
                style: new PdfReportStyleOverride(background: dark, border: PdfReportBorder.Uniform(0.75, PdfColor.Black))),
        };

        for (var index = 1; index <= bodyRows; index++)
        {
            var style = index % 2 == 0 ? new PdfReportStyleOverride(background: light) : null;
            rows.Add(PdfReportTableRow.Body(
                [
                    PdfReportTableCell.Text($"R{index:D4}"),
                    PdfReportTableCell.Text($"Statement line {index:D4} with styled description"),
                    PdfReportTableCell.Text(index.ToString(CultureInfo.InvariantCulture)),
                    PdfReportTableCell.Text($"{index}.00"),
                    PdfReportTableCell.Image(image, "logo", imageStyle),
                ],
                style: style));
        }

        var table = PdfReportTable.FromRows(columns, rows);
        var options = new PdfReportTableOptions(Style(8, 10, PdfColor.White), Style(8, 10), cellPadding: 1)
        {
            TableStyle = new PdfReportStyleOverride(
                background: PdfReportFill.Solid(PdfColor.White),
                border: PdfReportBorder.Uniform(0.5, PdfColor.Black),
                padding: new PdfReportThickness(1, 3, 1, 3)),
        };
        var layout = new PdfReportLayout(Page(
            width: 420,
            height: 320,
            margin: 16,
            header: PdfReportBand.Text("Styled statement", Style(8, 10)),
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10), PdfReportBandAlignment.Right)));
        layout.AddTable(table, options);
        return layout;
    }

    /// <summary>A 100-page styled table streams with bounded retained memory and deterministic output.</summary>
    [Fact]
    public async Task Hundred_page_styled_table_streams_with_bounded_memory_and_deterministic_output()
    {
        var warmup = BuildLargeStyledTable(8, out _);
        _ = await RenderStreamAsync(warmup);

        var layout = BuildLargeStyledTable(100, out var image);
        var options = StreamingOptions();
        long allocated;

        using (var destination = new CountingStream())
        {
            var startAllocated = GC.GetAllocatedBytesForCurrentThread();
            await layout.RenderAsync(destination, options, Token);
            allocated = GC.GetAllocatedBytesForCurrentThread() - startAllocated;
            Assert.True(destination.Written > 100_000);
        }

        var first = await RenderStreamAsync(layout, options);
        var second = await RenderStreamAsync(layout, options);
        var built = RenderBuilder(layout);
        var info = await InspectAsync(first);

        Assert.True(info.PageCount >= 95, $"expected roughly 100 pages, got {info.PageCount}.");
        Assert.True(info.PageCount <= 105, $"expected roughly 100 pages, got {info.PageCount}.");
        Assert.Equal(first, second);
        Assert.Equal(built, first);
        Assert.Equal(Sha256(first), Sha256(second));
        Assert.Equal(1, CountOccurrences(Encoding.Latin1.GetString(first), "/Subtype /Image"));
        Assert.Contains("Page 1 of " + info.PageCount, await PageTextAsync(first, 1));
        Assert.Contains("R0001", await PageTextAsync(first, 1));
        Assert.Contains("Styled statement", await PageTextAsync(first, info.PageCount));
        Assert.Contains("R" + (100 * 21).ToString("D4", CultureInfo.InvariantCulture), await PageTextAsync(first, info.PageCount));
        Assert.True(
            allocated <= StyledTableBudget(100),
            $"the 100-page styled table allocated {allocated} bytes in the handler; target is {StyledTableBudget(100)} bytes (100 KiB/page).");
        _ = image;
    }

    private const long StyledTableBudgetPerPage = 100L * 1024;

    private static long StyledTableBudget(int pages) => pages * StyledTableBudgetPerPage;

    /// <summary>Styled table streaming scales linearly to 1,000 and 2,000 pages within the 100 KiB/page budget.</summary>
    /// <param name="pages">The page count of the large control.</param>
    [Theory]
    [InlineData(1_000)]
    [InlineData(2_000)]
    public async Task Styled_table_scales_within_the_per_page_budget_and_stays_byte_identical(int pages)
    {
        var warmup = BuildLargeStyledTable(8, out _);
        _ = await RenderStreamAsync(warmup);

        var layout = BuildLargeStyledTable(pages, out _);
        var options = StreamingOptions();
        long allocated;

        using (var destination = new CountingStream())
        {
            var startAllocated = GC.GetAllocatedBytesForCurrentThread();
            await layout.RenderAsync(destination, options, Token);
            allocated = GC.GetAllocatedBytesForCurrentThread() - startAllocated;
            Assert.True(destination.Written > pages * 1_000L);
        }

        var first = await RenderStreamAsync(layout, options);
        var second = await RenderStreamAsync(layout, options);
        var info = await InspectAsync(first);

        Assert.InRange(info.PageCount, pages - (pages / 20), pages + (pages / 20));
        Assert.Equal(first, second);
        Assert.Equal(Sha256(first), Sha256(second));
        Assert.Equal(1, CountOccurrences(Encoding.Latin1.GetString(first), "/Subtype /Image"));
        Assert.Contains("Page 1 of " + info.PageCount, await PageTextAsync(first, 1));
        Assert.Contains("R0001", await PageTextAsync(first, 1));
        Assert.Contains(
            "R" + (pages * 21).ToString("D4", CultureInfo.InvariantCulture),
            await PageTextAsync(first, info.PageCount));
        Assert.True(
            allocated <= StyledTableBudget(pages),
            $"the {pages}-page styled table allocated {allocated} bytes in the handler; target is {StyledTableBudget(pages)} bytes (100 KiB/page).");
    }

    /// <summary>A destination that counts bytes and retains none.</summary>
    private sealed class CountingStream : Stream
    {
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => Written;

        public override long Position
        {
            get => Written;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Written += count;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Written += buffer.Length;
            return ValueTask.CompletedTask;
        }
    }
}
