using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Parity tests of existing paragraph, table, band and break-policy reports under streaming.</summary>
public sealed partial class PdfReportStreamingTests
{
    private static PdfReportParagraphOptions Paragraph(
        PdfReportParagraphBreakPolicy policy = PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans,
        double spaceAfter = 0d,
        PdfTextAlignment alignment = PdfTextAlignment.Left) =>
        new(alignment, spaceAfter, policy);

    /// <summary>Every paragraph break policy streams byte-identically to the in-memory builder.</summary>
    /// <param name="policy">The paragraph break policy.</param>
    [Theory]
    [InlineData(PdfReportParagraphBreakPolicy.Allow)]
    [InlineData(PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans)]
    [InlineData(PdfReportParagraphBreakPolicy.KeepTogether)]
    public async Task Paragraph_break_policies_stream_identically_to_the_builder(PdfReportParagraphBreakPolicy policy)
    {
        var layout = new PdfReportLayout(Page(width: 220, height: 70, margin: 10));
        layout.AddParagraph("H1", Style(10, 10));
        layout.AddParagraph(Lines("P", 4), Style(10, 10), Paragraph(policy, spaceAfter: 2));
        layout.AddParagraph(Lines("Long", 12), Style(10, 10), Paragraph(policy));

        var streamed = await RenderStreamAsync(layout);
        var built = RenderBuilder(layout);

        Assert.Equal(built, streamed);
        Assert.Equal((await InspectAsync(built)).PageCount, (await InspectAsync(streamed)).PageCount);
        Assert.Contains("H1", await PageTextAsync(streamed, 1));
    }

    /// <summary>Widow and orphan avoidance streams with the same page split and geometry as the builder.</summary>
    [Fact]
    public async Task Widow_orphan_and_justified_paragraphs_stream_identically_to_the_builder()
    {
        var layout = new PdfReportLayout(Page(width: 220, height: 70, margin: 10));
        layout.AddParagraph(Lines("H", 3), Style(10, 10));
        layout.AddParagraph(Lines("P", 4), Style(10, 10));
        layout.AddParagraph(
            "Justified line one two three four five six seven eight nine ten eleven twelve",
            Style(10, 10),
            Paragraph(PdfReportParagraphBreakPolicy.Allow, alignment: PdfTextAlignment.Justify));

        var streamed = await RenderStreamAsync(layout);
        var built = RenderBuilder(layout);

        Assert.Equal(built, streamed);
        Assert.Contains("P4", await PageTextAsync(streamed, 2));
    }

    /// <summary>Repeated table headers and split table rows stream byte-identically to the builder.</summary>
    [Theory]
    [InlineData(PdfReportRowBreakPolicy.KeepTogether, true)]
    [InlineData(PdfReportRowBreakPolicy.AllowSplit, true)]
    [InlineData(PdfReportRowBreakPolicy.AllowSplit, false)]
    public async Task Table_row_break_policies_stream_identically_to_the_builder(
        PdfReportRowBreakPolicy policy,
        bool repeatHeader)
    {
        var table = new PdfReportTable(
            [new PdfReportTableColumn("Code", 1), new PdfReportTableColumn("Description", 2)],
            Enumerable.Range(1, 8).Select(index => new string?[] { $"R{index:D2}", $"Row number {index} with wrapped description text" }));
        var layout = new PdfReportLayout(Page(width: 240, height: 120, margin: 10));
        layout.AddTable(
            table,
            new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, repeatHeader, policy, spaceAfter: 4));

        if (policy == PdfReportRowBreakPolicy.AllowSplit)
        {
            var giantRow = new PdfReportTable(
                [new PdfReportTableColumn("Left", 1), new PdfReportTableColumn("Right", 1)],
                [new string?[] { Lines("A", 24), Lines("B", 12) }]);
            layout.AddTable(
                giantRow,
                new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, repeatHeader, policy));
        }

        var streamed = await RenderStreamAsync(layout);
        var built = RenderBuilder(layout);

        Assert.Equal(built, streamed);
        Assert.True((await InspectAsync(streamed)).PageCount > 1);
        Assert.Contains("R01", await PageTextAsync(streamed, 1));
    }

    /// <summary>Tables and empty reports stream in single-pass mode too when no band needs the total.</summary>
    [Fact]
    public async Task Empty_report_and_table_stream_identically_in_single_and_two_pass_modes()
    {
        var empty = new PdfReportLayout(Page(
            width: 220,
            height: 100,
            margin: 10,
            header: PdfReportBand.Text("Empty header", Style(10, 12))));
        var tableLayout = new PdfReportLayout(Page(width: 240, height: 150, margin: 10));
        string?[] singleRow = ["Only row"];
        List<string?[]> rows = [singleRow];
        tableLayout.AddTable(
            new PdfReportTable([new PdfReportTableColumn("Item", 1)], rows),
            new PdfReportTableOptions(Style(10, 12), Style(10, 12), cellPadding: 2));

        PdfReportLayout[] layouts = [empty, tableLayout];

        foreach (var layout in layouts)
        {
            var single = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.SinglePass));
            var twoPass = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.TwoPass));
            Assert.Equal(RenderBuilder(layout), single);
            Assert.Equal(single, twoPass);
        }
    }

    /// <summary>Two-pass emission holds one page at a time: the next page starts only after the previous completes.</summary>
    [Fact]
    public async Task Two_pass_emission_completes_each_page_before_starting_the_next()
    {
        var pageOneStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pageTwoStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var header = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            if (context.PageNumber == 1)
            {
                pageOneStarted.TrySetResult();
            }
            else if (context.PageNumber == 2)
            {
                pageTwoStarted.TrySetResult();
            }

            surface.DrawText($"H {context.PageNumber}/{context.PageCount}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));
        layout.AddParagraph(Lines("L", 30), Style(10, 10));
        var destination = new GatedReportStream { WritesBeforeBlocking = 0 };
        var pending = layout.RenderAsync(destination, StreamingOptions(bufferSize: 1_024), Token);

        try
        {
            await pageOneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            Assert.False(pageTwoStarted.Task.IsCompleted);

            destination.Release.TrySetResult();
            await pending;
            Assert.True(pageTwoStarted.Task.IsCompleted);
            var info = await InspectAsync(destination.Bytes);
            Assert.True(info.PageCount > 1);
            Assert.Contains($"H 2/{info.PageCount}", await PageTextAsync(destination.Bytes, 2));
        }
        finally
        {
            destination.Release.TrySetResult();
        }
    }
}
