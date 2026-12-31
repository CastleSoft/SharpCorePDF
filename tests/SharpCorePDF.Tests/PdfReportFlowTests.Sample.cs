using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>The rich sample document combining every #66 flow construct, with builder/streaming parity.</summary>
public sealed partial class PdfReportFlowTests
{
    private static PdfReportLayout RichSampleLayout()
    {
        var body = Rich(10, 13);
        var bold = Rich(10, 13, face: PdfTypeface.Standard(StandardFont.HelveticaBold));
        var heading = Style(15, 20);
        var subheading = Style(12, 16);
        var accent = new PdfColor(40, 90, 150);
        var tableColumns = new PdfReportTableColumn[] { new("Key", 1), new("Value", 1) };
        var tableRows = new string?[][] { new[] { "A", "1" }, new[] { "B", "2" } };
        var layout = new PdfReportLayout(Page(
            width: 420,
            height: 520,
            margin: 28,
            header: PdfReportBand.Text("Rich flow report", Style(9, 12)),
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(9, 12), PdfReportBandAlignment.Right)));

        layout
            .AddTableOfContents(body)
            .AddHeading("Rich flow report", heading, level: 1, anchor: "intro")
            .AddHeading("Inline runs and links", subheading, level: 2, anchor: "inline")
            .AddRichParagraph(
            [
                PdfReportInline.Text("Normal ", body),
                PdfReportInline.Text("bold", bold),
                PdfReportInline.Text(", ", body),
                PdfReportInline.Text("accent", Rich(10, 13, color: accent), PdfReportTextScript.Normal),
                PdfReportInline.Text(" sup", Rich(9, 13, color: accent), PdfReportTextScript.Superscript),
                PdfReportInline.Text(" sub", Rich(9, 13, color: accent), PdfReportTextScript.Subscript),
                PdfReportInline.Text(" highlighted", Rich(10, 13, background: PdfReportFill.Solid(new PdfColor(255, 244, 180)), underline: true, strike: true)),
                PdfReportInline.LineBreak,
                PdfReportInline.Image(SampleImage(22, 11), 33, 16, altText: "sample badge"),
                PdfReportInline.Text(" external ", body),
                PdfReportInline.UrlLink("website", Rich(10, 13, color: accent, underline: true), "https://example.com/rich"),
                PdfReportInline.Text(" internal ", body),
                PdfReportInline.AnchorLink("columns", Rich(10, 13, color: accent, underline: true), "columns"),
                PdfReportInline.Text(" with a footnote", body),
                PdfReportInline.Footnote("Footnote on the inline sample page.", Rich(9, 12)),
            ])
            .AddList(
            [
                new PdfReportListItem(
                    [PdfReportInline.Text("First ordered item", body)],
                    children:
                    [
                        PdfReportListItem.Text("Nested alpha", body),
                        PdfReportListItem.Text("Nested beta", body),
                    ],
                    childOptions: new PdfReportListOptions(PdfReportListKind.Bullet, bulletGlyph: "\u2013", indentPerLevel: 16)),
                PdfReportListItem.Text("Second ordered item with wrapping words that demonstrate the hanging indent across lines", body),
                PdfReportListItem.Text("Third ordered item", body),
            ],
            new PdfReportListOptions(PdfReportListKind.Numeric))
            .AddRichCallout(
                "Tip",
                [
                    PdfReportInline.Text("Callouts combine ", body),
                    PdfReportInline.Text("rich text", bold),
                    PdfReportInline.Text(" and a tinted box with an accent bar.", body),
                ])
            .AddFigure(SampleImage(40, 20), "Figure 1: inline figure caption", Rich(9, 12), new PdfReportFigureOptions { Anchor = "figure" })
            .AddHeading("Two column section", subheading, level: 2, anchor: "columns")
            .AddColumns(
                new PdfReportColumns(2, gap: 14, PdfReportColumnFill.Balanced)
                    .AddRichParagraph([PdfReportInline.Text("Left and right columns flow balanced content with rich paragraphs, callouts and a table.", body)])
                    .AddCallout("Column note", "A callout inside a column.", body)
                    .AddTable(
                        new PdfReportTable(
                            tableColumns,
                            tableRows),
                        new PdfReportTableOptions(body.ResolveTextStyle(), body.ResolveTextStyle(), cellPadding: 2)))
            .AddRichBlockQuote([PdfReportInline.Text("A block quote closes the sample report.", body)])
            .AddSummaryPanel(
                "Summary",
                [new PdfReportSummaryField("Author", "Ada Lovelace"), new PdfReportSummaryField("Status", "Validated")],
                bold,
                body)
            .AddHorizontalRule()
            .AddHeading("Closing notes", subheading, level: 2, anchor: "closing")
            .AddRichParagraph([PdfReportInline.Text("Closing paragraph with a second footnote", body), PdfReportInline.Footnote("Footnote on the closing page.", Rich(9, 12))]);

        return layout;
    }

    [Fact]
    public async Task Rich_sample_renders_with_builder_and_streaming_parity()
    {
        var layout = RichSampleLayout();
        var builder = RenderBuilder(layout, PdfContentCompression.Flate);
        var streaming = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.Auto, compression: PdfContentCompression.Flate));

        var builderInfo = await InspectAsync(builder);
        var streamingInfo = await InspectAsync(streaming);
        Assert.True(builderInfo.PageCount >= 2);
        Assert.Equal(builderInfo.PageCount, streamingInfo.PageCount);

        var builderPages = await AllPageTextsAsync(builder);
        var streamingPages = await AllPageTextsAsync(streaming);
        Assert.Equal(builderPages, streamingPages);

        var allText = string.Join(" ", builderPages);
        Assert.Contains("Rich flow report", allText);
        Assert.Contains("Inline runs and links", allText);
        Assert.Contains("Two column section", allText);
        Assert.Contains("Figure 1: inline figure caption", allText);
        Assert.Contains("Tip", allText);
        Assert.Contains("Footnote on the inline sample page.", allText);
        Assert.Contains("Closing notes", allText);
        Assert.Contains("Footnote on the closing page.", allText);
        Assert.Contains("Validated", allText);

        var builderAnnotations = await AnnotationsAsync(builder);
        var streamingAnnotations = await AnnotationsAsync(streaming);
        Assert.Equal(builderAnnotations.Count, streamingAnnotations.Count);
        Assert.Contains(builderAnnotations, annotation => annotation.Target?.Uri == "https://example.com/rich");
        Assert.Contains(streamingAnnotations, annotation => annotation.Target?.Uri == "https://example.com/rich");
        Assert.Equal(
            builderAnnotations.Count(annotation => annotation.Target?.PageNumber is not null),
            streamingAnnotations.Count(annotation => annotation.Target?.PageNumber is not null));

        var builderOutline = Flatten(await OutlineAsync(builder));
        var streamingOutline = Flatten(await OutlineAsync(streaming));
        Assert.Equal(builderOutline, streamingOutline);
        Assert.Contains(builderOutline, item => item.Title == "Inline runs and links");
        Assert.Contains(builderOutline, item => item.Title == "Two column section");
        Assert.Contains(builderOutline, item => item.Title == "Closing notes");
    }

    private static List<(int Level, string Title, int? Page)> Flatten(IReadOnlyList<SharpCorePDF.Domain.ReadModels.PdfOutlineItem> items)
    {
        var result = new List<(int Level, string Title, int? Page)>();

        void Walk(IReadOnlyList<SharpCorePDF.Domain.ReadModels.PdfOutlineItem> nodes, int level)
        {
            foreach (var node in nodes)
            {
                result.Add((level, node.Title, node.Destination?.PageNumber));
                Walk(node.Children, level + 1);
            }
        }

        Walk(items, 0);
        return result;
    }
}
