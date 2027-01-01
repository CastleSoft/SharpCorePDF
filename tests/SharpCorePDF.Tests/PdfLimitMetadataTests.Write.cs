using System.Diagnostics;
using System.Text;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Write, streaming and report quota metadata, boundary and cancellation tests.</summary>
public sealed partial class PdfLimitMetadataTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly PdfTypeface Courier = PdfTypeface.Standard(StandardFont.Courier);

    private static PdfAuthoringOptions Authoring() => PdfAuthoringOptions.Default with
    {
        CreationDate = Moment,
        DocumentId = DocumentId,
    };

    private static PdfTextStyle Style(double size = 10, double leading = 12, PdfTypeface? face = null) =>
        new(face ?? Helvetica, size, leading: leading);

    private static PdfReportTextStyle Rich(double size = 10, double leading = 13) => new(Style(size, leading));

    private static PdfReportLayoutOptions Page(
        double width = 320,
        double height = 240,
        double margin = 12,
        PdfReportBand? header = null,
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
            MaxPages = maxPages,
            MaxNestingDepth = maxNestingDepth,
            MaxListItems = maxListItems,
            MaxFootnotes = maxFootnotes,
            MaxFootnotesPerPage = maxFootnotesPerPage,
            MaxTocEntries = maxTocEntries,
            MaxColumns = maxColumns,
        };

    private static PdfReportStreamingOptions ReportOptions(
        int? maxPlanBytes = 16 * 1024 * 1024,
        long? maxWork = 10_000_000,
        int? maxResources = 1_024,
        TimeSpan? deadline = null,
        int writerMaxPages = 100_000,
        int writerMaxPageContentBytes = 16 * 1024 * 1024) =>
        new()
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = Authoring(),
                LeaveOpen = true,
                MaxPages = writerMaxPages,
                MaxPageContentBytes = writerMaxPageContentBytes,
            },
            MaxPlanBytes = maxPlanBytes,
            MaxWork = maxWork,
            MaxResources = maxResources,
            Deadline = deadline,
        };

    private static PdfStreamingWriterOptions WriterOptions(
        int maxPages = 100_000,
        int maxPageContentBytes = 16 * 1024 * 1024,
        int maxLinks = 100_000,
        int maxOutlines = 10_000,
        int maxOutlineDepth = 8,
        int maxXmpBytes = 16 * 1024 * 1024) =>
        new()
        {
            Authoring = Authoring(),
            LeaveOpen = true,
            MaxPages = maxPages,
            MaxPageContentBytes = maxPageContentBytes,
            MaxLinks = maxLinks,
            MaxOutlines = maxOutlines,
            MaxOutlineDepth = maxOutlineDepth,
            MaxXmpBytes = maxXmpBytes,
        };

    private static void AssertLimit(
        Exception exception,
        string name,
        string stage,
        string operation,
        long? actual,
        long? limit,
        string unit)
    {
        var metadata = Assert.IsType<PdfLimitInfo>(PdfLimitInfo.Get(exception));
        Assert.Equal(name, metadata.LimitName);
        Assert.Equal(stage, metadata.Stage);
        Assert.Equal(operation, metadata.Operation);
        Assert.Equal(actual, metadata.ActualValue);
        Assert.Equal(limit, metadata.ConfiguredLimit);
        Assert.Equal(unit, metadata.Unit);
        Assert.False(string.IsNullOrWhiteSpace(metadata.Remedy));
        Assert.Equal(metadata, PdfLimitInfo.Get(exception));
    }

    /// <summary>The streaming writer limits keep InvalidOperationException and exact messages with metadata.</summary>
    [Fact]
    public async Task Streaming_writer_limits_report_metadata_and_keep_messages()
    {
        using var pagesDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(pagesDestination, WriterOptions(maxPages: 1)))
        {
            var page = writer.BeginPage(PdfPageSize.A5);
            page.DrawText("one", 10, 10, Helvetica, 10);
            await writer.CompletePageAsync(Token);

            var pages = Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A5));
            Assert.Equal(
                "The document has reached the limit of 1 pages set by PdfStreamingWriterOptions.MaxPages.",
                pages.Message);
            AssertLimit(pages, PdfLimitNames.MaxPages, PdfLimitStages.StreamingWrite, "begin page", 2, 1, "pages");
        }

        using var linkDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(linkDestination, WriterOptions(maxLinks: 1)))
        {
            var page = writer.BeginPage(PdfPageSize.A5);
            var rectangle = new PdfRectangle(10, 10, 50, 20);
            page.AddLink(rectangle, "https://example.com/one");

            var links = Assert.Throws<InvalidOperationException>(() => page.AddLink(rectangle, "https://example.com/two"));
            Assert.Equal(
                "The document has reached the limit of 1 link annotations set by PdfStreamingWriterOptions.MaxLinks.",
                links.Message);
            AssertLimit(links, PdfLimitNames.MaxLinks, PdfLimitStages.StreamingWrite, "add link annotation", 2, 1, "links");
        }

        using var outlineDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(outlineDestination, WriterOptions(maxOutlines: 1, maxOutlineDepth: 2)))
        {
            writer.AddBookmark("one");
            var outlines = Assert.Throws<InvalidOperationException>(() => writer.AddBookmark("two"));
            Assert.Equal(
                "The document has reached the limit of 1 bookmark(s) set by PdfStreamingWriterOptions.MaxOutlines.",
                outlines.Message);
            AssertLimit(outlines, PdfLimitNames.MaxOutlines, PdfLimitStages.StreamingWrite, "add bookmark", 2, 1, "bookmarks");
        }

        using var flatOutlineDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(flatOutlineDestination, WriterOptions(maxOutlines: 1)))
        {
            var flattened = Assert.Throws<InvalidOperationException>(() => writer.WithOutline(
            [
                new PdfOutlineItem { Title = "one" },
                new PdfOutlineItem { Title = "two" },
            ]));
            AssertLimit(flattened, PdfLimitNames.MaxOutlines, PdfLimitStages.StreamingWrite, "set outline", 2, 1, "bookmarks");
        }

        using var depthDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(depthDestination, WriterOptions(maxOutlineDepth: 2)))
        {
            writer.AddBookmark("one", level: 0);
            writer.AddBookmark("two", level: 1);
            var depth = Assert.Throws<InvalidOperationException>(() => writer.AddBookmark("three", level: 2));
            Assert.Equal(
                "The outline is nested deeper than the limit of 2 level(s) set by PdfStreamingWriterOptions.MaxOutlineDepth.",
                depth.Message);
            AssertLimit(depth, PdfLimitNames.MaxOutlineDepth, PdfLimitStages.StreamingWrite, "set outline", 3, 2, "levels");
        }

        using var xmpDestination = new MemoryStream();
        var packet = Encoding.UTF8.GetBytes("<x:xmpmeta/>");
        await using (var writer = PdfStreamingDocumentWriter.Create(xmpDestination, WriterOptions(maxXmpBytes: packet.Length)))
        {
            Assert.Same(writer, writer.WithXmp(packet));
        }

        using var xmpLimitDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(xmpLimitDestination, WriterOptions(maxXmpBytes: packet.Length - 1)))
        {
            var xmp = Assert.Throws<InvalidOperationException>(() => writer.WithXmp(packet));
            Assert.Equal(
                $"The XMP packet is {packet.Length} bytes, which exceeds the limit of {packet.Length - 1} bytes set by PdfStreamingWriterOptions.MaxXmpBytes.",
                xmp.Message);
            AssertLimit(xmp, PdfLimitNames.MaxXmpBytes, PdfLimitStages.StreamingWrite, "set XMP packet", packet.Length, packet.Length - 1, "bytes");
        }

        using var contentDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(contentDestination, WriterOptions(maxPageContentBytes: 1_024)))
        {
            var page = writer.BeginPage(PdfPageSize.A5);
            var content = Assert.Throws<InvalidOperationException>(() =>
                page.DrawText(new string('A', 2_000), 10, 10, Helvetica, 10));
            Assert.Equal(
                "The page content stream exceeds the limit of 1024 bytes set by PdfStreamingWriterOptions.MaxPageContentBytes.",
                content.Message);
            AssertLimit(content, PdfLimitNames.MaxPageContentBytes, PdfLimitStages.StreamingWrite, "write page content", 1_025, 1_024, "bytes");
        }
    }

    /// <summary>The report flow and planner limits carry metadata and fail before writing output.</summary>
    [Fact]
    public async Task Report_limits_report_metadata()
    {
        var columns = new PdfReportLayout(Page(maxColumns: 2))
            .AddColumns(new PdfReportColumns(3, gap: 8).AddParagraph("three columns", Style(10, 13)));
        var columnsError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            columns.RenderAsync(new MemoryStream(), ReportOptions(), Token));
        AssertLimit(columnsError, PdfLimitNames.MaxColumns, PdfLimitStages.ReportScan, "scan column section", 3, 2, "columns");

        PdfReportListItem nested = PdfReportListItem.Text("deep", Rich());
        for (var depth = 0; depth < 5; depth++)
        {
            nested = new PdfReportListItem([PdfReportInline.Text($"level {depth}", Rich())], [nested]);
        }

        var depthLayout = new PdfReportLayout(Page(maxNestingDepth: 3));
        depthLayout.AddList([nested]);
        var depthError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            depthLayout.RenderAsync(new MemoryStream(), ReportOptions(), Token));
        AssertLimit(depthError, PdfLimitNames.MaxNestingDepth, PdfLimitStages.ReportScan, "scan list", 4, 3, "levels");

        var itemsLayout = new PdfReportLayout(Page(maxListItems: 2));
        itemsLayout.AddList(
        [
            PdfReportListItem.Text("one", Rich()),
            PdfReportListItem.Text("two", Rich()),
            PdfReportListItem.Text("three", Rich()),
        ]);
        var itemsError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            itemsLayout.RenderAsync(new MemoryStream(), ReportOptions(), Token));
        AssertLimit(itemsError, PdfLimitNames.MaxListItems, PdfLimitStages.ReportScan, "scan list", 3, 2, "items");

        var tocLayout = new PdfReportLayout(Page(maxTocEntries: 2));
        tocLayout
            .AddTableOfContents(Rich())
            .AddHeading("One", Style(12, 16), anchor: "one")
            .AddHeading("Two", Style(12, 16), anchor: "two")
            .AddHeading("Three", Style(12, 16), anchor: "three");
        var tocError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            tocLayout.RenderAsync(new MemoryStream(), ReportOptions(), Token));
        AssertLimit(tocError, PdfLimitNames.MaxTocEntries, PdfLimitStages.ReportScan, "scan table of contents", 3, 2, "entries");

        var footnoteLayout = new PdfReportLayout(Page(maxFootnotes: 1));
        footnoteLayout.AddRichParagraph(
        [
            PdfReportInline.Text("one", Rich()),
            PdfReportInline.Footnote("first note", Rich()),
            PdfReportInline.Text(" two", Rich()),
            PdfReportInline.Footnote("second note", Rich()),
        ]);
        var footnoteError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            footnoteLayout.RenderAsync(new MemoryStream(), ReportOptions(), Token));
        AssertLimit(footnoteError, PdfLimitNames.MaxFootnotes, PdfLimitStages.ReportScan, "scan footnotes", 2, 1, "footnotes");

        var perPageLayout = new PdfReportLayout(Page(width: 240, height: 200, maxFootnotesPerPage: 1));
        perPageLayout.AddRichParagraph(
        [
            PdfReportInline.Text("one", Rich()),
            PdfReportInline.Footnote("first note", Rich()),
            PdfReportInline.Text(" two", Rich()),
            PdfReportInline.Footnote("second note", Rich()),
        ]);
        var perPageError = Assert.Throws<InvalidOperationException>(() => perPageLayout.Render(PdfDocumentBuilder.Create(Authoring())));
        AssertLimit(perPageError, PdfLimitNames.MaxFootnotesPerPage, PdfLimitStages.ReportPlan, "plan page footnotes", 2, 1, "footnotes");
    }

    /// <summary>Report page, work, plan-byte, resource and streaming limits carry metadata with boundaries.</summary>
    [Fact]
    public async Task Report_plan_and_stream_limits_report_metadata()
    {
        var pageLayout = new PdfReportLayout(Page(maxPages: 1));
        pageLayout.AddParagraph("one", Style()).AddPageBreak().AddParagraph("two", Style());
        var pageError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pageLayout.RenderAsync(new MemoryStream(), ReportOptions(), Token));
        AssertLimit(pageError, PdfLimitNames.MaxPages, PdfLimitStages.ReportPlan, "plan report page", 2, 1, "pages");

        using var pageBoundary = new MemoryStream();
        await new PdfReportLayout(Page(maxPages: 2))
            .AddParagraph("one", Style())
            .AddPageBreak()
            .AddParagraph("two", Style())
            .RenderAsync(pageBoundary, ReportOptions(), Token);
        Assert.NotEmpty(pageBoundary.ToArray());

        var lines = string.Join("\n", Enumerable.Range(1, 10).Select(index => $"line {index}"));
        var workLayout = new PdfReportLayout(Page());
        workLayout.AddParagraph(lines, Style());
        var workError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            workLayout.RenderAsync(new MemoryStream(), ReportOptions(maxWork: 2), Token));
        var workLimit = PdfLimitInfo.Get(workError)!;
        Assert.Equal(PdfLimitNames.MaxWork, workLimit.LimitName);
        Assert.Equal(PdfLimitStages.ReportPlan, workLimit.Stage);
        Assert.Equal("plan report lines", workLimit.Operation);
        Assert.True(workLimit.ActualValue > 2);
        Assert.Equal(2, workLimit.ConfiguredLimit);
        Assert.Equal("lines", workLimit.Unit);

        using var workBoundary = new MemoryStream();
        await workLayout.RenderAsync(workBoundary, ReportOptions(maxWork: 1_000), Token);
        Assert.NotEmpty(workBoundary.ToArray());

        var tableLayout = new PdfReportLayout(Page(width: 400, height: 200, margin: 10));
        tableLayout.AddTable(
            new PdfReportTable([new PdfReportTableColumn(new string('H', 400), 1)], [new string?[] { new string('C', 400) }]),
            new PdfReportTableOptions(Style(8, 9), Style(8, 9), cellPadding: 2));
        var planError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            tableLayout.RenderAsync(new MemoryStream(), ReportOptions(maxPlanBytes: 1_024), Token));
        var planLimit = PdfLimitInfo.Get(planError)!;
        Assert.Equal(PdfLimitNames.MaxPlanBytes, planLimit.LimitName);
        Assert.Equal(PdfLimitStages.ReportPlan, planLimit.Stage);
        Assert.StartsWith("plan ", planLimit.Operation, StringComparison.Ordinal);
        Assert.True(planLimit.ActualValue > 1_024);
        Assert.Equal(1_024, planLimit.ConfiguredLimit);
        Assert.Equal("bytes", planLimit.Unit);

        var resourceLayout = new PdfReportLayout(Page(
            width: 300,
            height: 160,
            margin: 10,
            header: PdfReportBand.Text("Header", Style(10, 12))));
        resourceLayout.AddParagraph("Body in another face", Style(10, 12, Courier));
        var resourceError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resourceLayout.RenderAsync(new MemoryStream(), ReportOptions(maxResources: 1), Token));
        AssertLimit(resourceError, PdfLimitNames.MaxResources, PdfLimitStages.ReportStream, "register font or image resource", 2, 1, "resources");

        using var writerDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(writerDestination, WriterOptions(maxPages: 1)))
        {
            var page = writer.BeginPage(PdfPageSize.A5);
            page.DrawText("one", 10, 10, Helvetica, 10);
            await writer.CompletePageAsync(Token);
            var renderError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PdfReportLayout(Page()).AddParagraph("extra", Style()).RenderToWriterAsync(writer, ReportOptions(), Token));
            AssertLimit(renderError, PdfLimitNames.MaxPages, PdfLimitStages.ReportStream, "render report", 2, 1, "pages");
        }

        using var resourceWriterDestination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(resourceWriterDestination, WriterOptions()))
        {
            var page = writer.BeginPage(PdfPageSize.A5);
            page.DrawText("one", 10, 10, Helvetica, 10).DrawText("two", 10, 20, Courier, 10);
            await writer.CompletePageAsync(Token);
            var existing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PdfReportLayout(Page()).AddParagraph("extra", Style()).RenderToWriterAsync(writer, ReportOptions(maxResources: 1), Token));
            AssertLimit(existing, PdfLimitNames.MaxResources, PdfLimitStages.ReportStream, "render report", 2, 1, "resources");
        }
    }

    /// <summary>Deadline is a timeout with limit metadata; caller cancellation has none.</summary>
    [Fact]
    public async Task Report_deadline_and_cancellation_are_distinct()
    {
        var started = Stopwatch.GetTimestamp();
        var header = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            SpinWait.SpinUntil(() => Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(80));
            surface.DrawText($"H {context.PageNumber}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));
        layout.AddParagraph(string.Join("\n", Enumerable.Range(1, 10).Select(index => $"line {index}")), Style(10, 10));

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() =>
            layout.RenderAsync(new MemoryStream(), ReportOptions(deadline: TimeSpan.FromMilliseconds(20)), Token));
        var metadata = Assert.IsType<PdfLimitInfo>(PdfLimitInfo.Get(timeout));
        Assert.Equal(PdfLimitNames.Deadline, metadata.LimitName);
        Assert.Equal(PdfLimitStages.ReportStream, metadata.Stage);
        Assert.Equal("render report", metadata.Operation);
        Assert.True(metadata.ActualValue >= 20);
        Assert.Equal(20, metadata.ConfiguredLimit);
        Assert.Equal("milliseconds", metadata.Unit);
        Assert.Contains("Deadline", timeout.Message, StringComparison.Ordinal);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            layout.RenderAsync(new MemoryStream(), ReportOptions(), cancelled.Token));
        Assert.Null(PdfLimitInfo.Get(cancellation));
    }
}
