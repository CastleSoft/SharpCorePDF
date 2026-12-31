using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Anchors, cross-references, links, headings, outlines and table of contents tests.</summary>
public sealed partial class PdfReportFlowTests
{
    [Fact]
    public async Task Headings_declare_bookmarks_anchors_and_toc_entries_in_both_backends()
    {
        var body = Rich(10, 13);
        var heading1 = Style(14, 18);
        var heading2 = Style(12, 16);
        var layout = new PdfReportLayout(Page(width: 260, height: 200));
        layout
            .AddAnchor("cover")
            .AddTableOfContents(body)
            .AddHeading("Chapter 1", heading1, level: 1, anchor: "ch-1")
            .AddParagraph(string.Join(" ", Enumerable.Repeat("body text for chapter one", 12)), Style(10, 13))
            .AddHeading("Section 1.1", heading2, level: 2, anchor: "sec-1-1")
            .AddParagraph("Section body", Style(10, 13))
            .AddHeading("Chapter 2", heading1, level: 1, anchor: "ch-2")
            .AddParagraph("Chapter two body", Style(10, 13));

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.Auto));
        var secondStreaming = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.TwoPass));

        Assert.Equal(await AllPageTextsAsync(builder), await AllPageTextsAsync(streaming));
        Assert.Equal(await AllPageTextsAsync(streaming), await AllPageTextsAsync(secondStreaming));

        var builderOutline = await OutlineAsync(builder);
        var streamingOutline = await OutlineAsync(streaming);
        Assert.Equal(builderOutline.Count, streamingOutline.Count);
        Assert.Equal("Chapter 1", builderOutline[0].Title);
        Assert.Equal("Section 1.1", builderOutline[0].Children[0].Title);
        Assert.Equal("Chapter 2", builderOutline[1].Title);
        Assert.NotNull(streamingOutline[0].Destination?.PageNumber);
        Assert.Equal(builderOutline[0].Destination?.PageNumber, streamingOutline[0].Destination?.PageNumber);
        Assert.Equal(builderOutline[1].Destination?.PageNumber, streamingOutline[1].Destination?.PageNumber);

        var pageTexts = await AllPageTextsAsync(builder);
        var tocPage = pageTexts[0];
        var ch2Page = builderOutline[1].Destination!.PageNumber!.Value;
        Assert.Contains("Chapter 1", tocPage);
        Assert.Contains("Section 1.1", tocPage);
        Assert.Contains("Chapter 2", tocPage);
        Assert.Contains(ch2Page.ToString(System.Globalization.CultureInfo.InvariantCulture), tocPage);
        Assert.True(ch2Page >= 2);
    }

    [Fact]
    public async Task Internal_and_external_links_resolve_in_builder_and_two_pass_streaming()
    {
        var body = Rich(10, 13);
        var layout = new PdfReportLayout(Page(width: 260, height: 160));
        layout
            .AddRichParagraph(
            [
                PdfReportInline.UrlLink("website", body, "https://example.com/docs"),
                PdfReportInline.Text(" and ", body),
                PdfReportInline.AnchorLink("details", body, "details"),
            ])
            .AddParagraph(string.Join(" ", Enumerable.Repeat("filler", 90)), Style(10, 13))
            .AddHeading("Details", Style(12, 16), anchor: "details")
            .AddParagraph("The details.", Style(10, 13));

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout, StreamingOptions());

        var builderAnnotations = await AnnotationsAsync(builder);
        var streamingAnnotations = await AnnotationsAsync(streaming);
        Assert.Equal(builderAnnotations.Count, streamingAnnotations.Count);
        Assert.Contains(builderAnnotations, annotation => annotation.Target?.Uri == "https://example.com/docs");
        Assert.Contains(streamingAnnotations, annotation => annotation.Target?.Uri == "https://example.com/docs");

        var builderInternal = Assert.Single(builderAnnotations, annotation => annotation.Target?.PageNumber is not null);
        var streamingInternal = Assert.Single(streamingAnnotations, annotation => annotation.Target?.PageNumber is not null);
        Assert.True(builderInternal.Target!.PageNumber >= 2);
        Assert.Equal(builderInternal.Target, streamingInternal.Target);
    }

    [Fact]
    public async Task Explicit_toc_entries_and_heading_inside_columns_resolve_page_numbers()
    {
        var body = Rich(10, 13);
        var columns = new PdfReportColumns(2, gap: 10)
            .AddHeading("Column heading", Style(11, 14), level: 1, anchor: "col-head")
            .AddParagraph("Column paragraph", Style(10, 13));
        var layout = new PdfReportLayout(Page(width: 320, height: 240));
        layout
            .AddTableOfContents(
                new PdfReportTableOfContentsOptions(body)
                {
                    Entries =
                    [
                        new PdfReportTocEntry("intro", "Introduction (custom title)"),
                        new PdfReportTocEntry("col-head"),
                    ],
                })
            .AddHeading("Intro", Style(12, 16), anchor: "intro")
            .AddColumns(columns);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);
        Assert.Equal(await AllPageTextsAsync(builder), await AllPageTextsAsync(streaming));
        var text = string.Join(" ", await AllPageTextsAsync(builder));
        Assert.Contains("Introduction (custom title)", text);
        Assert.Contains("Column heading", text);
        var outline = await OutlineAsync(streaming);
        Assert.NotEmpty(outline);
    }

    [Fact]
    public async Task Single_pass_refuses_toc_and_internal_anchor_links_before_destination_is_touched()
    {
        var tocLayout = new PdfReportLayout(Page());
        tocLayout.AddTableOfContents(Rich(10, 13)).AddHeading("One", Style(12, 16), anchor: "one");
        using var tocDestination = new MemoryStream();
        var tocException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            tocLayout.RenderAsync(tocDestination, StreamingOptions(mode: PdfReportStreamingMode.SinglePass), Token));
        Assert.Contains("Single-pass", tocException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("table of contents", tocException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, tocDestination.Length);

        var linkLayout = new PdfReportLayout(Page());
        linkLayout
            .AddRichParagraph([PdfReportInline.AnchorLink("jump", Rich(10, 13), "target")])
            .AddHeading("Target", Style(12, 16), anchor: "target");
        using var linkDestination = new MemoryStream();
        var linkException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            linkLayout.RenderAsync(linkDestination, StreamingOptions(mode: PdfReportStreamingMode.SinglePass), Token));
        Assert.Contains("anchor link", linkException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, linkDestination.Length);

        var externalOnly = new PdfReportLayout(Page());
        externalOnly.AddRichParagraph([PdfReportInline.UrlLink("site", Rich(10, 13), "https://example.com")]);
        var externalBytes = await RenderStreamAsync(externalOnly, StreamingOptions(mode: PdfReportStreamingMode.SinglePass));
        Assert.Single(await AnnotationsAsync(externalBytes));
    }

    [Fact]
    public async Task Unknown_duplicate_and_untitled_anchors_fail_before_rendering()
    {
        var missing = new PdfReportLayout(Page());
        missing.AddRichParagraph([PdfReportInline.AnchorLink("bad", Rich(10, 13), "missing")]);
        Assert.Throws<InvalidOperationException>(() => RenderBuilder(missing));
        using (var stream = new MemoryStream())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => missing.RenderAsync(stream, StreamingOptions(), Token));
            Assert.Equal(0, stream.Length);
        }

        var duplicate = new PdfReportLayout(Page());
        duplicate.AddHeading("One", Style(12, 16), anchor: "same").AddHeading("Two", Style(12, 16), anchor: "same");
        Assert.Throws<ArgumentException>(() => RenderBuilder(duplicate));

        var untitled = new PdfReportLayout(Page());
        untitled
            .AddTableOfContents(new PdfReportTableOfContentsOptions(Rich(10, 13)) { Entries = [new PdfReportTocEntry("anchor-only")] })
            .AddAnchor("anchor-only");
        Assert.Throws<InvalidOperationException>(() => RenderBuilder(untitled));
    }

    [Fact]
    public async Task Builder_outline_is_appended_to_existing_bookmarks_and_streaming_offsets_pages()
    {
        var builder = PdfDocumentBuilder.Create(Authoring());
        builder.WithOutline([new PdfOutlineItem { Title = "Existing", Destination = new PdfDestination { PageNumber = 1 } }]);
        builder.AddPage(PdfPageSize.Letter, page => page.DrawText("Existing page", 40, 40, Helvetica, 10));
        var layout = new PdfReportLayout(Page(width: 260, height: 180));
        layout.AddHeading("Report heading", Style(12, 16), anchor: "h").AddRichParagraph([PdfReportInline.AnchorLink("self", Rich(10, 13), "h")]);

        layout.Render(builder);
        var bytes = builder.ToArray();
        var outline = await OutlineAsync(bytes);
        Assert.Contains(outline, item => item.Title == "Existing");
        Assert.Contains(outline, item => item.Title == "Report heading");
        var annotations = await AnnotationsAsync(bytes);
        var link = Assert.Single(annotations);
        Assert.True(link.Target?.PageNumber >= 2);

        using var destination = new MemoryStream();
        await using (var writer = PdfStreamingDocumentWriter.Create(destination, WriterOptions()))
        {
            var existing = writer.BeginPage(PdfPageSize.Letter);
            existing.DrawText("Existing page", 40, 40, Helvetica, 10);
            await writer.CompletePageAsync(Token);
            await layout.RenderToWriterAsync(writer, StreamingOptions(mode: PdfReportStreamingMode.TwoPass), Token);
            await writer.CompleteAsync(Token);
        }

        var streamedBytes = destination.ToArray();
        var streamedAnnotations = await AnnotationsAsync(streamedBytes);
        var streamedLink = Assert.Single(streamedAnnotations);
        Assert.Equal(link.Target?.PageNumber, streamedLink.Target?.PageNumber);
        var streamedOutline = await OutlineAsync(streamedBytes);
        Assert.Contains(streamedOutline, item => item.Title == "Report heading");
    }
}
