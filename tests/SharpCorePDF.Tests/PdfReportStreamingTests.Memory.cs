using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Bounded-memory acceptance tests of the streaming report renderer.</summary>
public sealed partial class PdfReportStreamingTests
{
    private const int StatementLinesPerPage = 42;
    private const long BoundedHandlerAllocationTarget = 2L * 1024 * 1024;

    private static PdfReportLayout BuildStatement(int pages, PdfTypeface face)
    {
        var style = new PdfTextStyle(face, 10, leading: 14);
        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(595, 712),
            Margins = PdfReportMargins.Uniform(48),
            Header = PdfReportBand.Text("Monthly statement", style),
            Footer = PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Right),
        };
        var statement = new StringBuilder(pages * 260);
        var lineCount = pages * StatementLinesPerPage;

        for (var line = 1; line <= lineCount; line++)
        {
            if (line > 1)
            {
                statement.Append('\n');
            }

            statement.Append(
                CultureInfo.InvariantCulture,
                $"Statement line {line:D5} | account 0000 | amount 123.45");
        }

        var layout = new PdfReportLayout(options);
        layout.AddParagraph(statement.ToString(), style);
        return layout;
    }

    private static async Task<long> MeasureRenderAsync(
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

    /// <summary>
    /// The 1,000-page statement with {page} and {pages} streams with a bounded handler allocation, and
    /// the 2,000-page control stays bounded as well.
    /// </summary>
    [Fact]
    public async Task Thousand_and_two_thousand_page_statements_stream_with_bounded_allocation()
    {
        var face = PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));
        var options = StreamingOptions();
        var warmup = BuildStatement(100, face);
        _ = await MeasureRenderAsync(warmup, options);

        var thousand = BuildStatement(1_000, face);
        var allocatedThousand = await MeasureRenderAsync(thousand, options);
        var twoThousand = BuildStatement(2_000, face);
        var allocatedTwoThousand = await MeasureRenderAsync(twoThousand, options);

        Assert.True(
            allocatedThousand <= BoundedHandlerAllocationTarget,
            $"the 1,000-page statement allocated {allocatedThousand} bytes in the handler; target is {BoundedHandlerAllocationTarget} bytes.");
        Assert.True(
            allocatedTwoThousand <= BoundedHandlerAllocationTarget,
            $"the 2,000-page control allocated {allocatedTwoThousand} bytes in the handler; target is {BoundedHandlerAllocationTarget} bytes.");
        Assert.True(
            allocatedTwoThousand <= allocatedThousand * 2.5,
            $"the 2,000-page control allocated {allocatedTwoThousand} bytes against {allocatedThousand} bytes for 1,000 pages.");
    }

    /// <summary>The 1,000-page streamed statement reads back with the expected first, middle and last page text.</summary>
    [Fact]
    public async Task Thousand_page_streamed_statement_reads_back_with_page_numbers()
    {
        var face = PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));
        var layout = BuildStatement(1_000, face);
        using var destination = new MemoryStream();

        await layout.RenderAsync(destination, StreamingOptions(), Token);
        var bytes = destination.ToArray();
        var info = await InspectAsync(bytes);

        Assert.Equal(1_000, info.PageCount);
        Assert.Equal(595d, info.Pages[0].Size.WidthPoints, 0.001);
        Assert.Contains("Monthly statement", await PageTextAsync(bytes, 1));
        Assert.Contains("Statement line 00001", await PageTextAsync(bytes, 1));
        Assert.Contains("Page 1 of 1000", await PageTextAsync(bytes, 1));
        Assert.Contains("Statement line 20959", await PageTextAsync(bytes, 500));
        Assert.Contains("Page 500 of 1000", await PageTextAsync(bytes, 500));
        Assert.Contains("Statement line 41959", await PageTextAsync(bytes, 1_000));
        Assert.Contains("Statement line 42000", await PageTextAsync(bytes, 1_000));
        Assert.Contains("Page 1000 of 1000", await PageTextAsync(bytes, 1_000));
    }
}
