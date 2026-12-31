using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;


namespace SharpCorePDF.Tests;

public sealed partial class PdfReportCompositionTests
{
    /// <summary>Block quotas fail deterministically before the streaming destination is touched.</summary>
    [Fact]
    public async Task MaxPages_MaxWork_and_MaxPlanBytes_fail_for_blocks_before_touching_the_destination()
    {
        PdfReportLayout Layout(string closingText = "Total", int? maxPages = null) => new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(240, 90),
            Margins = PdfReportMargins.Uniform(10),
            MaxPages = maxPages,
            Footer = PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)),
            ClosingBlock = new PdfReportClosingBlock(Callout(closingText)),
        })
            .AddHeading("Heading", 1, Style(12, 16))
            .AddHorizontalRule()
            .AddSpacer(4)
            .AddParagraph(Lines("L", 10), Style(10, 10));

        var builder = PdfDocumentBuilder.Create(Authoring());
        var pageError = Assert.Throws<InvalidOperationException>(() =>
            Layout(maxPages: 1).Render(builder));
        Assert.Contains("MaxPages", pageError.Message);
        Assert.Equal(0, builder.PageCount);

        using var pageDestination = new MemoryStream();
        var streamPageError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Layout(maxPages: 1).RenderAsync(pageDestination, StreamingOptions(), Token));
        Assert.Contains("MaxPages", streamPageError.Message);
        Assert.Equal(0, pageDestination.Length);

        using var workDestination = new MemoryStream();
        var workError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Layout().RenderAsync(workDestination, StreamingOptions() with { MaxWork = 2 }, Token));
        Assert.Contains("MaxWork", workError.Message);
        Assert.Equal(0, workDestination.Length);

        using var planDestination = new MemoryStream();
        var planError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Layout(new string('T', 300)).RenderAsync(planDestination, StreamingOptions() with { MaxPlanBytes = 64 }, Token));
        Assert.Contains("MaxPlanBytes", planError.Message);
        Assert.Equal(0, planDestination.Length);
    }

    private static PdfReportLayout BuildTemplatedStatement(int pages, PdfTypeface face)
    {
        var style = new PdfTextStyle(face, 10, leading: 14);
        var bandStyle = new PdfTextStyle(face, 8, leading: 12);
        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(595, 708),
            Margins = PdfReportMargins.Uniform(48),
            Title = "Templated statement",
            DefaultPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("Monthly statement", bandStyle),
            },
            FirstPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("First statement page", bandStyle, PdfReportBandAlignment.Center),
            },
            OddPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("Odd running header {page}", bandStyle),
            },
            EvenPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("Even running header {page}", bandStyle, PdfReportBandAlignment.Right),
            },
            Footer = PdfReportBand.Text("Page {page} of {pages}", bandStyle, PdfReportBandAlignment.Right),
            ClosingBlock = new PdfReportClosingBlock(Callout("Statement closed")),
        };
        var statement = new StringBuilder(pages * 260);
        var lineCount = pages * 42;

        for (var line = 1; line <= lineCount; line++)
        {
            if (line > 1)
            {
                statement.Append('\n');
            }

            statement.Append(CultureInfo.InvariantCulture, $"Statement line {line:D5} | amount 123.45");
        }

        var layout = new PdfReportLayout(options);
        layout.AddParagraph(statement.ToString(), style);
        return layout;
    }

    private static async Task<long> MeasureTemplatedRenderAsync(
        PdfReportLayout layout,
        PdfReportStreamingOptions options)
    {
        using var destination = new CountingStream();
        var before = GC.GetAllocatedBytesForCurrentThread();
        await layout.RenderAsync(destination, options, CancellationToken.None);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(destination.Written > 0);
        return allocated;
    }

    /// <summary>A 1,000-page templated statement streams with bounded allocation and a closing block.</summary>
    [Fact]
    public async Task Thousand_page_templated_statement_streams_with_bounded_allocation()
    {
        const long target = 2L * 1024 * 1024;
        var face = PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));
        var options = StreamingOptions(compression: PdfContentCompression.Flate);
        _ = await MeasureTemplatedRenderAsync(BuildTemplatedStatement(100, face), options);
        var thousand = BuildTemplatedStatement(1_000, face);
        var allocated = await MeasureTemplatedRenderAsync(thousand, options);

        Assert.True(
            allocated <= target,
            $"the 1,000-page templated statement allocated {allocated} bytes in the handler; target is {target} bytes.");

        using var destination = new MemoryStream();
        await thousand.RenderAsync(destination, StreamingOptions(), Token);
        var bytes = destination.ToArray();
        var info = await InspectAsync(bytes);
        Assert.Equal(1_001, info.PageCount);
        Assert.Contains("First statement page", await PageTextAsync(bytes, 1));
        Assert.Contains("Even running header 2", await PageTextAsync(bytes, 2));
        Assert.Contains("Odd running header 3", await PageTextAsync(bytes, 3));
        Assert.Contains("Page 1000 of 1001", await PageTextAsync(bytes, 1_000));
        Assert.Contains("Statement closed", await PageTextAsync(bytes, 1_001));
        Assert.Contains("Page 1001 of 1001", await PageTextAsync(bytes, 1_001));
    }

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
