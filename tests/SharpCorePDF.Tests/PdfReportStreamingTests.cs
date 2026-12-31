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

/// <summary>Tests of bounded-memory streaming report rendering, pass modes, parity, quotas and ownership.</summary>
public sealed partial class PdfReportStreamingTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly PdfTypeface Courier = PdfTypeface.Standard(StandardFont.Courier);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTextStyle Style(double size = 10, double leading = 10, PdfTypeface? face = null) =>
        new(face ?? Helvetica, size, leading: leading);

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
        int bufferSize = 64 * 1024,
        int maxPages = 100_000,
        int maxPageContentBytes = 16 * 1024 * 1024) =>
        new()
        {
            Authoring = Authoring(compression),
            LeaveOpen = leaveOpen,
            BufferSize = bufferSize,
            MaxPages = maxPages,
            MaxPageContentBytes = maxPageContentBytes,
        };

    private static PdfReportStreamingOptions StreamingOptions(
        PdfReportStreamingMode mode = PdfReportStreamingMode.Auto,
        PdfContentCompression compression = PdfContentCompression.None,
        PdfMetadata? metadata = null,
        int? maxPlanBytes = 16 * 1024 * 1024,
        long? maxWork = 10_000_000,
        int? maxResources = 1_024,
        TimeSpan? deadline = null,
        bool leaveOpen = true,
        int bufferSize = 64 * 1024,
        int maxPages = 100_000,
        int maxPageContentBytes = 16 * 1024 * 1024) =>
        new()
        {
            WriterOptions = WriterOptions(compression, leaveOpen, bufferSize, maxPages, maxPageContentBytes),
            Metadata = metadata,
            Mode = mode,
            MaxPlanBytes = maxPlanBytes,
            MaxWork = maxWork,
            MaxResources = maxResources,
            Deadline = deadline,
        };

    private static PdfReportLayoutOptions Page(
        double width = 300,
        double height = 200,
        double margin = 10,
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

    private static string Lines(string prefix, int count) =>
        string.Join("\n", Enumerable.Range(1, count).Select(index => $"{prefix}{index}"));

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

    private static PdfReportLayout StatementLayout(string? footer = "Page {page} of {pages}", int? maxPages = null)
    {
        var header = PdfReportBand.Text("Monthly statement", Style(10, 14));
        var footerBand = footer is null ? null : PdfReportBand.Text(footer, Style(10, 14), PdfReportBandAlignment.Right);
        var layout = new PdfReportLayout(Page(width: 300, height: 180, margin: 20, header: header, footer: footerBand, maxPages: maxPages));
        layout.AddParagraph(Lines("Statement line ", 70), Style(10, 12));
        return layout;
    }

    /// <summary>A destination that counts bytes and buffers none, like the measurement harness.</summary>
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

    /// <summary>A full text report with bands, table and page numbers streams with matching text and bytes.</summary>
    [Fact]
    public async Task Streams_text_report_and_matches_the_in_memory_builder()
    {
        var layout = new PdfReportLayout(Page(
            width: 320,
            height: 220,
            margin: 18,
            header: PdfReportBand.Text("Monthly statement", Style(10, 13)),
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(10, 13), PdfReportBandAlignment.Center)));

        var table = new PdfReportTable(
            [new PdfReportTableColumn("Item", 2), new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right)],
            Enumerable.Range(1, 40).Select(index => new string?[] { $"Item {index}", $"{index}.00" }));
        layout
            .AddParagraph("Statement of account", Style(13, 16))
            .AddTable(table, new PdfReportTableOptions(Style(10, 12), Style(10, 12), cellPadding: 3))
            .AddParagraph(Lines("Note ", 15), Style(10, 12));

        var streamed = await RenderStreamAsync(layout);
        var built = RenderBuilder(layout);

        var streamedInfo = await InspectAsync(streamed);
        var builtInfo = await InspectAsync(built);
        Assert.Equal(builtInfo.PageCount, streamedInfo.PageCount);
        Assert.True(streamedInfo.PageCount > 1);
        Assert.Equal(builtInfo.Pages[0].Size, streamedInfo.Pages[0].Size);

        for (var page = 1; page <= builtInfo.PageCount; page++)
        {
            var streamedText = Normalize(await PageTextAsync(streamed, page));
            Assert.Equal(Normalize(await PageTextAsync(built, page)), streamedText);
            Assert.Contains($"Page {page} of {builtInfo.PageCount}", streamedText);
        }

        Assert.Equal(built, streamed);
    }

    /// <summary>Repeated streams with fixed metadata are byte-identical, uncompressed and compressed.</summary>
    /// <param name="compression">The content compression used by both streams.</param>
    [Theory]
    [InlineData(PdfContentCompression.None)]
    [InlineData(PdfContentCompression.Flate)]
    public async Task Repeated_streams_with_fixed_identity_are_byte_identical(PdfContentCompression compression)
    {
        var layout = StatementLayout();
        var options = StreamingOptions(compression: compression, metadata: new PdfMetadata { Title = "Statement", Author = "SharpCorePDF" });

        var first = await RenderStreamAsync(layout, options);
        var second = await RenderStreamAsync(layout, options);

        Assert.Equal(first, second);
        Assert.Equal(Sha256(first), Sha256(second));
        var info = await InspectAsync(first);
        Assert.True(info.PageCount > 1);
        Assert.Equal("Statement", info.Metadata.Title);
        Assert.Equal("SharpCorePDF", info.Metadata.Author);
    }

    /// <summary>The default compressed stream equals the in-memory builder's compressed bytes too.</summary>
    [Fact]
    public async Task Compressed_stream_matches_the_in_memory_builder()
    {
        var layout = StatementLayout();
        var streamed = await RenderStreamAsync(layout, StreamingOptions(compression: PdfContentCompression.Flate));
        var built = RenderBuilder(layout, PdfContentCompression.Flate);

        Assert.Equal(built, streamed);
    }

    /// <summary>Single-pass output equals two-pass output when no band depends on the page total.</summary>
    [Fact]
    public async Task Single_pass_matches_two_pass_without_total_dependent_features()
    {
        var layout = new PdfReportLayout(Page(
            width: 300,
            height: 180,
            margin: 20,
            header: PdfReportBand.Text("Statement", Style(10, 12)),
            footer: PdfReportBand.Text("Page {page}", Style(10, 12))));
        layout.AddParagraph(Lines("Line ", 40), Style(10, 12));

        var single = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.SinglePass));
        var twoPass = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.TwoPass));

        Assert.Equal(twoPass, single);
        Assert.Equal((await InspectAsync(single)).PageCount, (await InspectAsync(twoPass)).PageCount);
        Assert.Contains("Page 1", await PageTextAsync(single, 1));
    }

    /// <summary>Single-pass refuses a {pages} placeholder before touching the destination.</summary>
    [Fact]
    public async Task Single_pass_refuses_total_dependent_bands_before_touching_the_destination()
    {
        var layout = StatementLayout();
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(mode: PdfReportStreamingMode.SinglePass), Token));

        Assert.Contains("Single-pass", error.Message);
        Assert.Contains("{pages}", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>Single-pass refuses a custom band because its context carries the final page count.</summary>
    [Fact]
    public async Task Single_pass_refuses_custom_bands_before_touching_the_destination()
    {
        var calls = 0;
        var band = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            calls++;
            surface.DrawText($"H {context.PageNumber}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 180, margin: 20, header: band));
        layout.AddParagraph(Lines("L", 30), Style(10, 12));
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(mode: PdfReportStreamingMode.SinglePass), Token));

        Assert.Contains("custom band", error.Message);
        Assert.Equal(0, destination.Length);
        Assert.Equal(0, calls);
    }

    /// <summary>Auto two-pass custom bands paint once per page with the final page count.</summary>
    [Fact]
    public async Task Two_pass_custom_bands_receive_the_final_page_count_once_per_page()
    {
        var contexts = new List<PdfReportBandContext>();
        var band = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            contexts.Add(context);
            surface.DrawText($"H {context.PageNumber}/{context.PageCount}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: band));
        layout.AddParagraph(Lines("L", 20), Style(10, 10));

        var bytes = await RenderStreamAsync(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(info.PageCount, contexts.Count);
        Assert.Equal(Enumerable.Range(1, info.PageCount), contexts.Select(context => context.PageNumber));
        Assert.All(contexts, context => Assert.Equal(info.PageCount, context.PageCount));
        Assert.Contains($"H 1/{info.PageCount}", await PageTextAsync(bytes, 1));
    }

    /// <summary>Rendering into a caller-owned writer appends pages and leaves completion to the caller.</summary>
    [Fact]
    public async Task Writer_overload_appends_pages_without_completing_the_writer()
    {
        var layout = StatementLayout("{page}");
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, WriterOptions());
        writer.WithMetadata(new PdfMetadata { Title = "Caller metadata" });

        await layout.RenderToWriterAsync(writer, StreamingOptions(), Token);

        var partial = destination.ToArray();
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
        await writer.CompleteAsync(Token);

        var bytes = destination.ToArray();
        var info = await InspectAsync(bytes);
        Assert.Equal("Caller metadata", info.Metadata.Title);
        Assert.Equal((await InspectAsync(await RenderStreamAsync(layout))).PageCount, info.PageCount);
    }

    /// <summary>The stream overload completes and flushes a valid document and respects LeaveOpen.</summary>
    [Fact]
    public async Task Stream_overload_completes_the_document_and_respects_leave_open()
    {
        var layout = StatementLayout("{page}");
        var leftOpen = new TrackingStream();
        await layout.RenderAsync(leftOpen, StreamingOptions(leaveOpen: true), Token);
        Assert.True(leftOpen.CanWrite);
        Assert.True((await InspectAsync(leftOpen.Bytes)).IsReadable);

        var closed = new TrackingStream();
        await layout.RenderAsync(closed, StreamingOptions(leaveOpen: false), Token);
        Assert.False(closed.CanWrite);
        Assert.True((await InspectAsync(closed.Bytes)).IsReadable);
    }

    /// <summary>Writer overload applies metadata from the report options when supplied.</summary>
    [Fact]
    public async Task Writer_overload_applies_report_metadata_when_supplied()
    {
        var layout = StatementLayout("{page}");
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, WriterOptions());

        await layout.RenderToWriterAsync(writer, StreamingOptions(metadata: new PdfMetadata { Title = "Report metadata" }), Token);
        await writer.CompleteAsync(Token);

        var info = await InspectAsync(destination.ToArray());
        Assert.Equal("Report metadata", info.Metadata.Title);
    }

    /// <summary>A destination that records writes and disposal state.</summary>
    private sealed class TrackingStream : Stream
    {
        private readonly MemoryStream inner = new();

        public byte[] Bytes => inner.ToArray();

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
