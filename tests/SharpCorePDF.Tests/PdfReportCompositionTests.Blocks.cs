using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Tests of report composition blocks, keep constraints, breaks, quotas and memory.</summary>
public sealed partial class PdfReportCompositionTests
{
    private static readonly PdfReportFill PanelFill = PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8));

    private static PdfReportStyle PanelStyle(
        double padding = 4d,
        PdfReportBorder? border = null,
        PdfReportCornerRadius? radius = null) =>
        new(
            PanelFill,
            border ?? PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
            PdfReportThickness.Uniform(padding),
            radius);

    private static PdfReportCallout Callout(
        string text,
        double padding = 4d,
        PdfReportBlockOptions? options = null,
        PdfReportBorder? border = null,
        PdfReportCornerRadius? radius = null) =>
        new(
            text,
            new PdfReportTextStyle(Style(10, 12)),
            PanelStyle(padding, border, radius),
            options);

    private static List<PdfReportPageOperation> Ops(PdfReportPlannedPage page) =>
        page.Operations ?? throw new InvalidOperationException("The page has no non-text operations.");

    private static List<PdfReportPageOperation> ResourcesOfKind(PdfReportPlannedPage page, PdfReportPageOperationKind kind) =>
        Ops(page).Where(operation => operation.Kind == kind).ToList();

    /// <summary>Every block type renders through both backends with matching bytes and extracted text.</summary>
    [Fact]
    public async Task All_block_types_render_identically_in_memory_and_streaming()
    {
        var image = PdfImage.Open(TestPng.Rgb(40, 20, (x, y) => ((byte)(x * 5), (byte)(y * 8), (byte)150)));
        var hints = new List<PdfReportOutlineHint>();
        var options = Page(width: 300, height: 260, margin: 14) with
        {
            Title = "Composition",
            OutlineHintHandler = hint => hints.Add(hint),
        };
        var layout = new PdfReportLayout(options)
            .AddHeading("Report heading", 1, Style(14, 18), new PdfReportBlockOptions(spaceAfter: 4), outlineTitle: "Report outline")
            .AddParagraph("Intro paragraph", Style(10, 12))
            .AddHorizontalRule(PdfReportBorderSide.Dashed(1, PdfColor.FromRgb(0x40, 0x40, 0x40)), 0.8)
            .AddSpacer(6)
            .AddBlock(new PdfReportTextBlock("Flowing block", Style(10, 12), new PdfReportParagraphOptions(spaceAfter: 2)))
            .AddFigure(
                image,
                new PdfReportImageStyle(PdfReportImageFit.Contain, PdfReportHorizontalAlignment.Center),
                width: 40,
                caption: "Caption text",
                captionStyle: Style(8, 10))
            .AddCallout("Callout text", new PdfReportTextStyle(Style(10, 12)), PanelStyle());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(1, info.PageCount);
        Assert.Equal(built, streamed);
        var text = await PageTextAsync(built, 1);
        Assert.Contains("Report heading", text);
        Assert.Contains("Intro paragraph", text);
        Assert.Contains("Flowing block", text);
        Assert.Contains("Caption text", text);
        Assert.Contains("Callout text", text);
        Assert.Equal(2, hints.Count);
        Assert.All(hints, hint =>
        {
            Assert.Equal("Report outline", hint.Title);
            Assert.Equal(1, hint.Level);
            Assert.Equal(1, hint.PageNumber);
            Assert.Equal(14d, hint.X, 3);
            Assert.Equal(14d, hint.Y, 3);
        });
    }

    /// <summary>Figures honor aspect ratio, fit modes, alignment, clipping and caption spacing.</summary>
    [Fact]
    public void Figure_fit_aspect_ratio_alignment_clipping_and_caption_geometry()
    {
        var image = PdfImage.Open(TestPng.Rgb(100, 50, (_, _) => (10, 20, 30)));
        var options = Page(width: 200, height: 200, margin: 10);
        var captionStyle = Style(8, 10);
        var natural = new PdfReportFigure(image);
        var naturalPage = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(natural)]).Single();
        var naturalImage = ResourcesOfKind(naturalPage, PdfReportPageOperationKind.Image).Single();
        Assert.Equal(100d, naturalImage.ImageWidth, 3);
        Assert.Equal(50d, naturalImage.ImageHeight, 3);
        Assert.Equal(10d, naturalImage.ImageX, 3);
        Assert.Equal(10d, naturalImage.ImageY, 3);
        Assert.Null(naturalImage.ClipBounds);

        var contain = new PdfReportFigure(
            image,
            new PdfReportImageStyle(PdfReportImageFit.Contain, PdfReportHorizontalAlignment.Center, PdfReportVerticalAlignment.Center),
            width: 50,
            height: 50,
            caption: "Caption",
            captionStyle: captionStyle,
            captionSpacing: 4);
        var containPage = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(contain)]).Single();
        var containImage = ResourcesOfKind(containPage, PdfReportPageOperationKind.Image).Single();
        Assert.Equal(50d, containImage.ImageWidth, 3);
        Assert.Equal(25d, containImage.ImageHeight, 3);
        Assert.Equal(75d, containImage.ImageX, 3);
        Assert.Equal(22.5d, containImage.ImageY, 3);
        Assert.Null(containImage.ClipBounds);
        var caption = ResourcesOfKind(containPage, PdfReportPageOperationKind.Text).Single();
        Assert.Equal("Caption", caption.TextOperation.Line.Text);
        Assert.Equal(10d + 50d + 4d, caption.TextOperation.Origin.Y, 3);

        var cover = new PdfReportFigure(
            image,
            new PdfReportImageStyle(PdfReportImageFit.Cover, PdfReportHorizontalAlignment.Center, PdfReportVerticalAlignment.Center),
            width: 50,
            height: 50);
        var coverPage = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(cover)]).Single();
        var coverImage = ResourcesOfKind(coverPage, PdfReportPageOperationKind.Image).Single();
        Assert.Equal(100d, coverImage.ImageWidth, 3);
        Assert.Equal(50d, coverImage.ImageHeight, 3);
        Assert.Equal(50d, coverImage.ImageX, 3);
        Assert.Equal(10d, coverImage.ImageY, 3);
        Assert.Equal(new PdfRectangle(75, 10, 125, 60), coverImage.ClipBounds);

        var stretch = new PdfReportFigure(
            image,
            new PdfReportImageStyle(PdfReportImageFit.Stretch),
            width: 50,
            height: 50);
        var stretchPage = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(stretch)]).Single();
        var stretchImage = ResourcesOfKind(stretchPage, PdfReportPageOperationKind.Image).Single();
        Assert.Equal(50d, stretchImage.ImageWidth, 3);
        Assert.Equal(50d, stretchImage.ImageHeight, 3);

        var scaled = new PdfReportFigure(
            image,
            new PdfReportImageStyle(PdfReportImageFit.Contain, maxWidth: 40, maxHeight: 15));
        var scaledPage = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(scaled)]).Single();
        var scaledImage = ResourcesOfKind(scaledPage, PdfReportPageOperationKind.Image).Single();
        Assert.Equal(30d, scaledImage.ImageWidth, 3);
        Assert.Equal(15d, scaledImage.ImageHeight, 3);
    }

    /// <summary>Figure fit modes render through both backends and cover clips through the shared surface.</summary>
    [Theory]
    [InlineData(PdfReportImageFit.Natural)]
    [InlineData(PdfReportImageFit.Contain)]
    [InlineData(PdfReportImageFit.Cover)]
    [InlineData(PdfReportImageFit.Stretch)]
    public async Task Figure_fit_modes_render_identically_in_both_backends(PdfReportImageFit fit)
    {
        var image = PdfImage.Open(TestPng.Rgb(30, 20, (x, y) => ((byte)(x * 8), (byte)(y * 10), (byte)80)));
        var layout = new PdfReportLayout(Page(width: 200, height: 160, margin: 10));
        layout.AddFigure(
            image,
            new PdfReportImageStyle(fit, PdfReportHorizontalAlignment.Center),
            width: 60,
            height: 40,
            caption: "Fit figure",
            captionStyle: Style(8, 10));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);

        Assert.Equal(built, streamed);
        Assert.Contains("Fit figure", await PageTextAsync(built, 1));
    }

    /// <summary>Callout panels paint fill, border edges, padding and text in deterministic order.</summary>
    [Fact]
    public void Callout_panel_paints_background_border_padding_and_text()
    {
        var options = Page(width: 200, height: 100, margin: 10);
        var callout = new PdfReportCallout(
            "Callout",
            new PdfReportTextStyle(Style(10, 12)),
            new PdfReportStyle(
                PanelFill,
                PdfReportBorder.Uniform(1, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
                new PdfReportThickness(4, 6, 4, 6)));
        var page = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(callout)]).Single();
        var ops = Ops(page);

        Assert.Equal(6, ops.Count);
        Assert.Equal(PdfReportPageOperationKind.Rectangle, ops[0].Kind);
        Assert.Equal(new PdfRectangle(10, 10, 190, 30), ops[0].RectangleBounds);
        Assert.NotNull(ops[0].FillPaint);
        Assert.Null(ops[0].StrokeData);

        for (var index = 1; index <= 4; index++)
        {
            Assert.Equal(PdfReportPageOperationKind.Line, ops[index].Kind);
            Assert.Equal(1d, ops[index].StrokeData!.Width, 3);
        }

        Assert.Equal(PdfReportPageOperationKind.Text, ops[5].Kind);
        Assert.Equal("Callout", ops[5].TextOperation.Line.Text);
        Assert.Equal(16d, ops[5].TextOperation.Origin.X, 3);
        Assert.Equal(14d, ops[5].TextOperation.Origin.Y, 3);
    }

    /// <summary>Rounded callout panels paint a path fill and a uniform path stroke.</summary>
    [Fact]
    public void Rounded_callout_paints_path_fill_and_stroke()
    {
        var options = Page(width: 200, height: 100, margin: 10);
        var callout = Callout(
            "Rounded",
            padding: 4,
            radius: PdfReportCornerRadius.Uniform(4));
        var page = new PdfReportPlanner(options).Plan([new PdfReportBlockElement(callout)]).Single();
        var ops = Ops(page);

        Assert.Equal(3, ops.Count);
        Assert.Equal(PdfReportPageOperationKind.Path, ops[0].Kind);
        Assert.NotNull(ops[0].FillPaint);
        Assert.Null(ops[0].StrokeData);
        Assert.Equal(PdfReportPageOperationKind.Path, ops[1].Kind);
        Assert.Null(ops[1].FillPaint);
        Assert.NotNull(ops[1].StrokeData);
        Assert.Equal(PdfReportPageOperationKind.Text, ops[2].Kind);
    }

    /// <summary>Heading, rule, spacer, figure and callout blocks refuse geometry that cannot fit a page.</summary>
    [Fact]
    public void Blocks_refuse_geometry_that_cannot_fit_a_page()
    {
        var small = Page(width: 120, height: 60, margin: 10);
        var image = PdfImage.Open(TestPng.Rgb(10, 10, (_, _) => (0, 0, 0)));

        var calloutTooWidePadding = new PdfReportCallout(
            "Text",
            new PdfReportTextStyle(Style(10, 12)),
            new PdfReportStyle(
                PanelFill,
                PdfReportBorder.None,
                PdfReportThickness.Uniform(60)));
        var paddingError = Assert.Throws<InvalidOperationException>(() =>
            Render(new PdfReportLayout(small).AddBlock(calloutTooWidePadding)));
        Assert.Contains("padding", paddingError.Message);

        var tallFigure = new PdfReportFigure(image, width: 20, height: 100);
        var figureError = Assert.Throws<InvalidOperationException>(() =>
            Render(new PdfReportLayout(small).AddBlock(tallFigure)));
        Assert.Contains("figure", figureError.Message);

        var longHeading = new PdfReportHeading(new string('W', 120), 1, Style(10, 10));
        var headingError = Assert.Throws<InvalidOperationException>(() =>
            Render(new PdfReportLayout(small).AddBlock(longHeading)));
        Assert.Contains("heading", headingError.Message);

        var tallSpacer = new PdfReportSpacer(100);
        var spacerError = Assert.Throws<InvalidOperationException>(() =>
            Render(new PdfReportLayout(small).AddBlock(tallSpacer)));
        Assert.Contains("spacer", spacerError.Message);

        var tallCallout = Callout(Lines("C", 20), padding: 1);
        var calloutError = Assert.Throws<InvalidOperationException>(() =>
            Render(new PdfReportLayout(small).AddBlock(tallCallout)));
        Assert.Contains("callout", calloutError.Message);
    }

    /// <summary>KeepWithNext moves a heading together with the following content to the next page.</summary>
    [Fact]
    public async Task Heading_keep_with_next_moves_with_following_content()
    {
        var layout = new PdfReportLayout(Page(width: 240, height: 80, margin: 10));
        layout.AddParagraph(Lines("P", 5), Style(10, 10));
        layout.AddHeading(
            "Kept heading",
            1,
            Style(10, 10),
            new PdfReportBlockOptions(spaceAfter: 2, keepWithNext: true));
        layout.AddBlock(Callout("Kept callout", padding: 4));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.DoesNotContain("Kept heading", await PageTextAsync(built, 1));
        var second = await PageTextAsync(built, 2);
        Assert.Contains("Kept heading", second);
        Assert.Contains("Kept callout", second);
    }

    /// <summary>A heading kept with a following paragraph moves to the next page with its first line.</summary>
    [Fact]
    public async Task Heading_keep_with_next_keeps_a_following_paragraph()
    {
        var layout = new PdfReportLayout(Page(width: 240, height: 80, margin: 10));
        layout.AddParagraph(Lines("P", 4), Style(10, 10));
        layout.AddHeading(
            "Heading before text",
            2,
            Style(10, 10),
            new PdfReportBlockOptions(spaceAfter: 2, keepWithNext: true));
        layout.AddParagraph("Following paragraph", Style(10, 10));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.DoesNotContain("Heading before text", await PageTextAsync(built, 1));
        var second = await PageTextAsync(built, 2);
        Assert.Contains("Heading before text", second);
        Assert.Contains("Following paragraph", second);
    }

    /// <summary>KeepWithPrevious moves the preceding block together with this block to the next page.</summary>
    [Fact]
    public async Task Block_keep_with_previous_moves_the_preceding_block_with_it()
    {
        var layout = new PdfReportLayout(Page(width: 240, height: 80, margin: 10));
        layout.AddParagraph(Lines("P", 4), Style(10, 10));
        layout.AddHeading("Previous heading", 2, Style(10, 12));
        layout.AddBlock(Callout("Kept callout", padding: 4, options: new PdfReportBlockOptions(keepWithPrevious: true)));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.DoesNotContain("Previous heading", await PageTextAsync(built, 1));
        var second = await PageTextAsync(built, 2);
        Assert.Contains("Previous heading", second);
        Assert.Contains("Kept callout", second);
    }

    /// <summary>Forced break before/after and explicit page breaks start pages without trailing blank pages.</summary>
    [Fact]
    public async Task Break_before_after_and_page_break_markers_control_pages()
    {
        var layout = new PdfReportLayout(Page(width: 240, height: 100, margin: 10));
        layout.AddParagraph("A", Style());
        layout.AddBlock(new PdfReportSpacer(4, new PdfReportBlockOptions(breakAfter: PdfReportBreakPolicy.Force)));
        layout.AddParagraph("B", Style());
        layout.AddBlock(Callout("C", options: new PdfReportBlockOptions(breakBefore: PdfReportBreakPolicy.Force)));
        layout.AddParagraph("D", Style());
        layout.AddPageBreak();
        layout.AddParagraph("E", Style());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(4, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("A", await PageTextAsync(built, 1));
        Assert.DoesNotContain("B", await PageTextAsync(built, 1));
        Assert.Contains("B", await PageTextAsync(built, 2));
        Assert.DoesNotContain("C", await PageTextAsync(built, 2));
        Assert.Contains("C", await PageTextAsync(built, 3));
        Assert.Contains("D", await PageTextAsync(built, 3));
        Assert.Contains("E", await PageTextAsync(built, 4));

        var trailingBreak = new PdfReportLayout(Page(width: 240, height: 100, margin: 10))
            .AddParagraph("Only", Style())
            .AddPageBreak();
        Assert.Equal(1, (await InspectAsync(Render(trailingBreak))).PageCount);
        var trailingBlockBreak = new PdfReportLayout(Page(width: 240, height: 100, margin: 10))
            .AddParagraph("Only", Style())
            .AddBlock(new PdfReportSpacer(4, new PdfReportBlockOptions(breakAfter: PdfReportBreakPolicy.Force)));
        Assert.Equal(1, (await InspectAsync(Render(trailingBlockBreak))).PageCount);
    }

    /// <summary>Text blocks flow across pages and honor block spacing.</summary>
    [Fact]
    public async Task Text_block_flows_across_pages()
    {
        var layout = new PdfReportLayout(Page(width: 240, height: 80, margin: 10));
        layout.AddBlock(new PdfReportTextBlock(
            Lines("T", 12),
            Style(10, 10),
            new PdfReportParagraphOptions(spaceAfter: 2),
            new PdfReportBlockOptions(spaceBefore: 4, spaceAfter: 3)));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("T1", await PageTextAsync(built, 1));
        Assert.Contains("T12", await PageTextAsync(built, 2));
    }

    /// <summary>Heading outline hints are emitted once per emission pass, not during counting.</summary>
    [Fact]
    public async Task Heading_outline_hints_are_deterministic_and_not_emitted_while_counting()
    {
        var builtHints = new List<PdfReportOutlineHint>();
        var streamedHints = new List<PdfReportOutlineHint>();
        PdfReportLayout Build(List<PdfReportOutlineHint> sink) => new PdfReportLayout(Page(
            width: 240,
            height: 100,
            margin: 10,
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)))
            with
            {
                OutlineHintHandler = hint => sink.Add(hint),
            })
            .AddHeading("First heading", 1, Style(12, 16))
            .AddHeading("Second heading", 2, Style(10, 13), outlineTitle: "Second outline")
            .AddPageBreak()
            .AddHeading("Third heading", 3, Style(10, 12));

        var built = Render(Build(builtHints));
        var streamed = await RenderStreamAsync(Build(streamedHints));

        Assert.Equal(built, streamed);
        Assert.Equal(3, builtHints.Count);
        Assert.Equal(builtHints.Select(hint => (hint.Title, hint.Level, hint.PageNumber, hint.X, hint.Y)),
            streamedHints.Select(hint => (hint.Title, hint.Level, hint.PageNumber, hint.X, hint.Y)));
        Assert.Equal(["First heading", "Second outline", "Third heading"], builtHints.Select(hint => hint.Title));
        Assert.Equal([1, 2, 3], builtHints.Select(hint => hint.Level));
        Assert.Equal([1, 1, 2], builtHints.Select(hint => hint.PageNumber));
    }

    /// <summary>Outline handler failures propagate out of the render.</summary>
    [Fact]
    public void Outline_handler_exception_propagates()
    {
        var layout = new PdfReportLayout(Page(width: 240, height: 100, margin: 10) with
        {
            OutlineHintHandler = _ => throw new InvalidOperationException("hint failed"),
        });
        layout.AddHeading("Heading", 1, Style());

        var error = Assert.Throws<InvalidOperationException>(() => Render(layout));
        Assert.Contains("hint failed", error.Message);
    }

    /// <summary>The new public model validates its arguments and option values.</summary>
    [Fact]
    public void Composition_model_validates_arguments_and_options()
    {
        var style = Style();
        var image = PdfImage.Open(TestPng.Rgb(4, 4, (_, _) => (0, 0, 0)));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportHeading("H", 0, style));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportHeading("H", 7, style));
        Assert.Throws<ArgumentNullException>(() => new PdfReportHeading(null!, 1, style));
        Assert.Throws<ArgumentNullException>(() => new PdfReportHeading("H", 1, null!));
        Assert.Throws<ArgumentException>(() => new PdfReportHeading("H", 1, style, outlineTitle: " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportHorizontalRule(widthFraction: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportHorizontalRule(widthFraction: 1.1));
        Assert.Throws<ArgumentException>(() => new PdfReportHorizontalRule(PdfReportBorderSide.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportSpacer(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportSpacer(double.NaN));
        Assert.Throws<ArgumentNullException>(() => new PdfReportTextBlock(null!, style));
        Assert.Throws<ArgumentNullException>(() => new PdfReportFigure(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportFigure(image, width: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportFigure(image, height: double.NaN));
        Assert.Throws<ArgumentNullException>(() => new PdfReportFigure(image, caption: "No style"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportFigure(image, captionSpacing: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportFigure(image, captionAlignment: (PdfTextAlignment)99));
        Assert.Throws<ArgumentNullException>(() => new PdfReportCallout(null!, new PdfReportTextStyle(style), PanelStyle()));
        Assert.Throws<ArgumentNullException>(() => new PdfReportCallout("x", null!, PanelStyle()));
        Assert.Throws<ArgumentNullException>(() => new PdfReportCallout("x", new PdfReportTextStyle(style), null!));
        Assert.Throws<ArgumentException>(() => new PdfReportClosingBlock());
        Assert.Throws<ArgumentNullException>(() => new PdfReportClosingBlock((PdfReportBlock[])null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBlockOptions(spaceBefore: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBlockOptions(spaceAfter: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBlockOptions(breakBefore: (PdfReportBreakPolicy)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBlockOptions(breakAfter: (PdfReportBreakPolicy)99));
        Assert.Throws<ArgumentNullException>(() => new PdfReportSection(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportSection("S", (PdfReportPageNumberStyle)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportSection("S", startPageNumber: 0));

        var layout = new PdfReportLayout();
        Assert.Throws<ArgumentNullException>(() => layout.AddBlock(null!));
        Assert.Throws<ArgumentNullException>(() => layout.AddSection(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Render(new PdfReportLayout(new PdfReportLayoutOptions { PageNumberStart = 0 })));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Render(new PdfReportLayout(new PdfReportLayoutOptions
            {
                PageNumberStyle = (PdfReportPageNumberStyle)99,
            })));
        Assert.Throws<ArgumentException>(() => Render(new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(100, 100),
            Margins = PdfReportMargins.Uniform(10),
            FirstPageTemplate = new PdfReportPageTemplate { Margins = PdfReportMargins.Uniform(80) },
        })));
    }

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
        const long target = 4L * 1024 * 1024;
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
