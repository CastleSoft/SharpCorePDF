using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Inline run wrapping, measurement and decoration tests.</summary>
public sealed partial class PdfReportFlowTests
{
    [Fact]
    public async Task Rich_paragraph_wraps_mixed_fonts_sizes_scripts_and_hard_breaks()
    {
        var red = new PdfColor(200, 20, 20);
        var highlight = PdfReportFill.Solid(new PdfColor(255, 245, 160));
        var layout = new PdfReportLayout(Page(width: 260, height: 220));
        layout.AddRichParagraph(
        [
            PdfReportInline.Text("Plain ", Rich(10, 14)),
            PdfReportInline.Text("bold", Rich(10, 14, face: PdfTypeface.Standard(StandardFont.HelveticaBold))),
            PdfReportInline.Text(" big ", Rich(16, 20)),
            PdfReportInline.Text("x", Rich(10, 14, color: red), PdfReportTextScript.Superscript),
            PdfReportInline.Text("2", Rich(10, 14, color: red), PdfReportTextScript.Subscript),
            PdfReportInline.Text(" shaded underlined struck", Rich(10, 14, background: highlight, underline: true, strike: true)),
            PdfReportInline.LineBreak,
            PdfReportInline.Text("supercalifragilisticexpialidocious-long-word-without-spaces-that-must-break-across-lines", Rich(10, 14)),
            PdfReportInline.Text(string.Empty, Rich(10, 14)),
        ]);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.TwoPass));

        var builderText = string.Join(" ", await AllPageTextsAsync(builder));
        var streamingText = string.Join(" ", await AllPageTextsAsync(streaming));

        Assert.Equal(builderText, streamingText);
        Assert.Contains("Plain bold big", builderText);
        Assert.Contains("shaded underlined struck", builderText);
        Assert.Contains("supercali", builderText);
        Assert.True((await InspectAsync(builder)).PageCount >= 1);
    }

    [Fact]
    public async Task Rich_paragraph_aligns_and_justifies_lines()
    {
        foreach (var alignment in new[] { PdfTextAlignment.Center, PdfTextAlignment.Right, PdfTextAlignment.Justify })
        {
            var layout = new PdfReportLayout(Page(width: 220, height: 200));
            layout.AddRichParagraph(
                [PdfReportInline.Text("one two three four five six seven eight nine ten eleven twelve thirteen", Rich(10, 14))],
                new PdfReportParagraphOptions(alignment, spaceAfter: 4));

            var builder = RenderBuilder(layout);
            var streaming = await RenderStreamAsync(layout);
            Assert.Equal(await PageTextAsync(builder, 1), await PageTextAsync(streaming, 1));
            Assert.Contains("thirteen", await PageTextAsync(builder, 1));
        }
    }

    [Fact]
    public async Task Inline_link_and_decoration_annotations_are_written_by_both_backends()
    {
        var layout = new PdfReportLayout(Page(width: 260, height: 180));
        layout.AddRichParagraph(
        [
            PdfReportInline.UrlLink("external link", Rich(10, 14, underline: true), "https://example.com/flow"),
            PdfReportInline.Text(" ", Rich(10, 14)),
            PdfReportInline.Text("shaded", Rich(12, 16, background: PdfReportFill.Solid(new PdfColor(230, 240, 255)), underline: true, strike: true)),
        ]);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);

        var builderAnnotations = await AnnotationsAsync(builder);
        var streamingAnnotations = await AnnotationsAsync(streaming);
        var builderAnnotation = Assert.Single(builderAnnotations);
        var streamingAnnotation = Assert.Single(streamingAnnotations);
        Assert.Equal("https://example.com/flow", builderAnnotation.Target?.Uri);
        Assert.Equal("https://example.com/flow", streamingAnnotation.Target?.Uri);
        Assert.Equal(builderAnnotation.Rectangle, streamingAnnotation.Rectangle);
    }

    [Fact]
    public async Task Inline_image_occupies_its_box_and_advances_the_line()
    {
        var image = PdfReportInline.Image(SampleImage(20, 10), 40, 20, altText: "badge");
        var layout = new PdfReportLayout(Page(width: 260, height: 160));
        layout.AddRichParagraph(
        [
            PdfReportInline.Text("Before ", Rich(10, 14)),
            image,
            PdfReportInline.Text(" after", Rich(10, 14)),
        ]);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);

        Assert.Equal(await PageTextAsync(builder, 1), await PageTextAsync(streaming, 1));
        Assert.Contains("Before", await PageTextAsync(builder, 1));
        Assert.Contains("after", await PageTextAsync(builder, 1));
        Assert.Equal(await InspectAsync(builder).ContinueWith(task => task.Result.PageCount), (await InspectAsync(streaming)).PageCount);
    }
}
