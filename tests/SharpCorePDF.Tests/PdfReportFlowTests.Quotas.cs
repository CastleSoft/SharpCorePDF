using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Quotas, diagnostics, validation and failure-behaviour tests for rich flow content.</summary>
public sealed partial class PdfReportFlowTests
{
    private static async Task AssertEarlyFailureAsync(PdfReportLayout layout, string expected, PdfReportStreamingOptions? streaming = null)
    {
        var builder = PdfDocumentBuilder.Create(Authoring());
        var builderException = Assert.ThrowsAny<Exception>(() => layout.Render(builder));
        Assert.Contains(expected, builderException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, builder.PageCount);

        using var destination = new MemoryStream();
        var streamingException = await Assert.ThrowsAnyAsync<Exception>(() => layout.RenderAsync(destination, streaming ?? StreamingOptions(), Token));
        Assert.Contains(expected, streamingException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async Task Nested_list_depth_and_item_quotas_fail_early_with_diagnostics()
    {
        PdfReportListItem nested = PdfReportListItem.Text("deep", Rich(10, 13));
        for (var depth = 0; depth < 5; depth++)
        {
            nested = new PdfReportListItem([PdfReportInline.Text($"level {depth}", Rich(10, 13))], [nested]);
        }

        var depthLayout = new PdfReportLayout(Page(maxNestingDepth: 3));
        depthLayout.AddList([nested]);
        await AssertEarlyFailureAsync(depthLayout, "MaxNestingDepth");

        var itemsLayout = new PdfReportLayout(Page(maxListItems: 2));
        itemsLayout.AddList(
        [
            PdfReportListItem.Text("one", Rich(10, 13)),
            PdfReportListItem.Text("two", Rich(10, 13)),
            PdfReportListItem.Text("three", Rich(10, 13)),
        ]);
        await AssertEarlyFailureAsync(itemsLayout, "MaxListItems");

        var pathological = PdfReportListItem.Text("leaf", Rich(10, 13));
        for (var depth = 0; depth < 300; depth++)
        {
            pathological = new PdfReportListItem([PdfReportInline.Text("n", Rich(10, 13))], [pathological]);
        }

        var pathologicalLayout = new PdfReportLayout(Page());
        pathologicalLayout.AddList([pathological]);
        Assert.Throws<InvalidOperationException>(() => RenderBuilder(pathologicalLayout));
    }

    [Fact]
    public async Task Footnote_total_and_per_page_quotas_fail_with_diagnostics()
    {
        var body = Rich(10, 13);
        var totalLayout = new PdfReportLayout(Page(maxFootnotes: 1));
        totalLayout.AddRichParagraph(
        [
            PdfReportInline.Text("one", body),
            PdfReportInline.Footnote("first note", body),
            PdfReportInline.Text(" two", body),
            PdfReportInline.Footnote("second note", body),
        ]);
        await AssertEarlyFailureAsync(totalLayout, "MaxFootnotes");

        var perPageLayout = new PdfReportLayout(Page(width: 240, height: 200, maxFootnotesPerPage: 1));
        perPageLayout.AddRichParagraph(
        [
            PdfReportInline.Text("one", body),
            PdfReportInline.Footnote("first note", body),
            PdfReportInline.Text(" two", body),
            PdfReportInline.Footnote("second note", body),
        ]);
        Assert.Throws<InvalidOperationException>(() => RenderBuilder(perPageLayout));
    }

    [Fact]
    public async Task Table_of_contents_and_column_quotas_fail_early()
    {
        var tocLayout = new PdfReportLayout(Page(maxTocEntries: 2));
        tocLayout
            .AddTableOfContents(Rich(10, 13))
            .AddHeading("One", Style(12, 16), anchor: "one")
            .AddHeading("Two", Style(12, 16), anchor: "two")
            .AddHeading("Three", Style(12, 16), anchor: "three");
        await AssertEarlyFailureAsync(tocLayout, "MaxTocEntries");

        var columnsLayout = new PdfReportLayout(Page(maxColumns: 2));
        columnsLayout.AddColumns(new PdfReportColumns(3, gap: 8).AddParagraph("three columns", Style(10, 13)));
        await AssertEarlyFailureAsync(columnsLayout, "MaxColumns");
    }

    [Fact]
    public async Task Plan_bytes_work_and_page_quotas_fail_early_for_rich_content()
    {
        var words = string.Join(" ", Enumerable.Range(1, 400).Select(index => $"word{index}"));
        var planLayout = new PdfReportLayout(Page(maxPages: 100));
        planLayout.AddRichParagraph([PdfReportInline.Text(words, Rich(10, 13))]);
        using (var planDestination = new MemoryStream())
        {
            var planException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                planLayout.RenderAsync(planDestination, StreamingOptions(maxPlanBytes: 512), Token));
            Assert.Contains("MaxPlanBytes", planException.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, planDestination.Length);
        }

        var workLayout = new PdfReportLayout(Page(maxPages: 100));
        workLayout.AddRichParagraph([PdfReportInline.Text(words, Rich(10, 13))]);
        using (var workDestination = new MemoryStream())
        {
            var workException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                workLayout.RenderAsync(workDestination, StreamingOptions(maxWork: 2), Token));
            Assert.Contains("MaxWork", workException.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, workDestination.Length);
        }

        var pageLayout = new PdfReportLayout(Page(width: 160, height: 80, margin: 8, maxPages: 1));
        pageLayout.AddParagraph(string.Join("\n", Enumerable.Range(1, 30).Select(index => $"line {index}")), Style(10, 12));
        pageLayout.AddList([PdfReportListItem.Text("after page limit", Rich(10, 12))]);
        await AssertEarlyFailureAsync(pageLayout, "MaxPages");
    }

    [Fact]
    public async Task Rich_rendering_observes_cancellation_and_deadline()
    {
        var layout = new PdfReportLayout(Page(width: 200, height: 160, margin: 10));
        layout.AddRichParagraph([PdfReportInline.Text(string.Join(" ", Enumerable.Range(1, 3000).Select(index => $"word{index}")), Rich(10, 13))]);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var destination = new MemoryStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => layout.RenderAsync(destination, StreamingOptions(), cancellation.Token));
        Assert.Equal(0, destination.Length);

        using var timeoutDestination = new MemoryStream();
        await Assert.ThrowsAsync<TimeoutException>(() =>
            layout.RenderAsync(timeoutDestination, StreamingOptions(deadline: TimeSpan.FromTicks(1)), Token));
    }

    [Fact]
    public void Public_factories_validate_their_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => PdfReportInline.Text(null!, Rich(10, 13)));
        Assert.Throws<ArgumentException>(() => PdfReportInline.Text("x", Rich(10, 13), uri: "https://example.com", anchor: "a"));
        Assert.Throws<ArgumentException>(() => PdfReportInline.Image(ReadOnlyMemory<byte>.Empty, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportInline.Image(SampleImage(), 0, 10));
        Assert.Throws<ArgumentException>(() => PdfReportInline.Image(new byte[] { 1, 2, 3 }, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportListOptions((PdfReportListKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportColumns(1, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportColumns(2, -1));
        var figureLayout = new PdfReportLayout(Page());
        Assert.Throws<ArgumentOutOfRangeException>(() => figureLayout.AddFigure(SampleImage(), null, null, new PdfReportFigureOptions { CaptionGap = -1 }));
        Assert.Throws<ArgumentException>(() => new PdfReportTocEntry(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTocEntry("a", "b", 0));

        var layout = new PdfReportLayout(Page());
        Assert.Throws<ArgumentNullException>(() => layout.AddRichParagraph(null!));
        Assert.Throws<ArgumentException>(() => layout.AddRichParagraph([]));
        Assert.Throws<ArgumentNullException>(() => layout.AddFigure(SampleImage(), "caption"));
        Assert.Throws<ArgumentException>(() => layout.AddAnchor(" "));
        Assert.Throws<ArgumentNullException>(() => layout.AddTableOfContents((PdfReportTableOfContentsOptions)null!));
    }
}
