using System.Globalization;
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

public sealed partial class PdfReportCompositionTests
{
    /// <summary>Custom template painters receive the page context through both shared-surface adapters.</summary>
    [Fact]
    public async Task Custom_template_painters_paint_both_backends_with_final_page_context()
    {
        var builtBackground = new List<PdfReportPageContext>();
        var builtWatermark = new List<PdfReportPageContext>();
        var streamedBackground = new List<PdfReportPageContext>();
        var streamedWatermark = new List<PdfReportPageContext>();

        PdfReportLayout Build(List<PdfReportPageContext> bg, List<PdfReportPageContext> wm) => new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(260, 120),
            Margins = PdfReportMargins.Uniform(12),
            Title = "Painter report",
            DefaultPageTemplate = new PdfReportPageTemplate
            {
                BackgroundPainter = (surface, context) =>
                {
                    bg.Add(context);
                    surface.DrawRectangle(
                        new PdfRectangle(0, 0, 260, 120),
                        new PdfPaint(PdfColor.FromRgb(0xFA, 0xFA, 0xFA)),
                        stroke: null);
                },
                WatermarkPainter = (surface, context) =>
                {
                    wm.Add(context);
                    surface.DrawEllipse(
                        new PdfRectangle(context.ContentLeft, context.ContentTop, context.ContentLeft + 20, context.ContentTop + 10),
                        new PdfPaint(PdfColor.FromRgb(0xDD, 0xEE, 0xFF), 0.5),
                        stroke: null);
                    surface.DrawText($"W {context.PageNumber}/{context.PageCount}", context.ContentLeft, context.ContentTop + 8, Helvetica, 8);
                },
            },
            Footer = PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)),
        })
            .AddParagraph(Lines("L", 12), Style(10, 10));

        var builderLayout = Build(builtBackground, builtWatermark);
        var streamLayout = Build(streamedBackground, streamedWatermark);
        var built = Render(builderLayout);
        var streamed = await RenderStreamAsync(streamLayout);
        var info = await InspectAsync(built);

        Assert.Equal(built, streamed);
        Assert.True(info.PageCount > 1);
        Assert.Equal(info.PageCount, builtBackground.Count);
        Assert.Equal(info.PageCount, builtWatermark.Count);
        Assert.Equal(info.PageCount, streamedBackground.Count);
        Assert.Equal(info.PageCount, streamedWatermark.Count);

        for (var index = 0; index < info.PageCount; index++)
        {
            Assert.Equal(builtBackground[index].PageNumber, streamedBackground[index].PageNumber);
            Assert.Equal(info.PageCount, builtBackground[index].PageCount);
            Assert.Equal(builtBackground[index].PageLabel, streamedBackground[index].PageLabel);
            Assert.Equal(builtBackground[index].ContentWidth, streamedBackground[index].ContentWidth);
            Assert.Equal(builtBackground[index].ContentHeight, streamedBackground[index].ContentHeight);
            Assert.Equal("Painter report", builtBackground[index].DocumentTitle);
            Assert.Equal(builtBackground[index].PageKind, streamedBackground[index].PageKind);
        }
    }

    /// <summary>Single-pass streaming refuses template painters before touching the destination.</summary>
    [Fact]
    public async Task Single_pass_refuses_template_painters_before_touching_the_destination()
    {
        var calls = 0;
        var layout = new PdfReportLayout(Page(width: 240, height: 100, margin: 10) with
        {
            DefaultPageTemplate = new PdfReportPageTemplate
            {
                BackgroundPainter = (_, _) => calls++,
            },
        });
        layout.AddParagraph("Body", Style());
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(PdfReportStreamingMode.SinglePass), Token));

        Assert.Contains("Single-pass", error.Message);
        Assert.Equal(0, destination.Length);
        Assert.Equal(0, calls);
    }

    /// <summary>Planning a templated report never invokes a painter; the counting pass counts pages only.</summary>
    [Fact]
    public async Task Planning_and_counting_never_invoke_template_painters()
    {
        var calls = 0;
        var options = Page(width: 240, height: 100, margin: 10) with
        {
            DefaultPageTemplate = new PdfReportPageTemplate
            {
                BackgroundPainter = (_, _) => calls++,
                WatermarkPainter = (_, _) => calls++,
            },
            Footer = PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)),
        };
        IPdfReportElement[] elements =
        [
            new PdfReportParagraphElement(Lines("L", 12), Style(10, 10), new PdfReportParagraphOptions()),
        ];

        var pages = new PdfReportPlanner(options).Plan(elements);
        Assert.True(pages.Count > 1);
        Assert.Equal(0, calls);

        var layout = new PdfReportLayout(options);
        layout.AddParagraph(Lines("L", 12), Style(10, 10));
        using var destination = new MemoryStream();
        await layout.RenderAsync(destination, StreamingOptions(), Token);

        Assert.Equal(pages.Count * 2, calls);
    }

    /// <summary>A section restart changes the displayed number but not the physical odd/even template parity.</summary>
    [Fact]
    public async Task Section_restart_does_not_change_odd_even_template_parity()
    {
        var style = Style(8, 12);
        var layout = new PdfReportLayout(Page(width: 240, height: 100, margin: 10) with
        {
            PageNumberStart = 5,
            Footer = PdfReportBand.Text("{page}", style),
            FirstPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("FIRST {page}", style) },
            OddPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("ODD {page}", style) },
            EvenPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("EVEN {page}", style) },
        });
        layout
            .AddParagraph("P1", Style())
            .AddSection(new PdfReportSection("Restarted", PdfReportPageNumberStyle.LowerRoman, startPageNumber: 1))
            .AddParagraph("P2", Style());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("FIRST 5", await PageTextAsync(built, 1));
        var second = await PageTextAsync(built, 2);
        Assert.Contains("EVEN i", second);
        Assert.Contains("i", second);
        Assert.DoesNotContain("ODD", second);
    }

    /// <summary>Single-pass streaming renders closing blocks, sections and templates when no total is needed.</summary>
    [Fact]
    public async Task Single_pass_streams_closing_block_and_templates_without_total_dependencies()
    {
        var style = Style(8, 12);
        var layout = new PdfReportLayout(Page(width: 240, height: 100, margin: 10) with
        {
            Title = "Single pass",
            FirstPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("FIRST", style) },
            EvenPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("EVEN {title}", style) },
            OddPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("ODD", style) },
            Footer = PdfReportBand.Text("{page}", style),
            ClosingBlock = new PdfReportClosingBlock(Callout("Closed in single pass")),
        });
        layout
            .AddHeading("Heading", 1, Style(12, 16))
            .AddParagraph(Lines("L", 8), Style(10, 10))
            .AddPageBreak();

        var built = Render(layout);
        var single = await RenderStreamAsync(layout, StreamingOptions(PdfReportStreamingMode.SinglePass));
        var twoPass = await RenderStreamAsync(layout, StreamingOptions(PdfReportStreamingMode.TwoPass));

        Assert.Equal(built, single);
        Assert.Equal(single, twoPass);
        Assert.Contains("Closed in single pass", await PageTextAsync(single, (await InspectAsync(single)).PageCount));
    }

    /// <summary>Leading breaks do not add a blank page, and Roman values above 3999 are refused.</summary>
    [Fact]
    public async Task Leading_page_break_and_roman_number_limit_are_deterministic()
    {
        var leading = new PdfReportLayout(Page(width: 240, height: 100, margin: 10))
            .AddPageBreak()
            .AddParagraph("Only", Style());
        var built = Render(leading);
        var streamed = await RenderStreamAsync(leading);

        Assert.Equal(1, (await InspectAsync(built)).PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("Only", await PageTextAsync(built, 1));

        var roman = new PdfReportLayout(Page(
            width: 240,
            height: 100,
            margin: 10,
            footer: PdfReportBand.Text("{page}", Style(8, 10))) with
        {
            PageNumberStyle = PdfReportPageNumberStyle.LowerRoman,
            PageNumberStart = 4_000,
        });
        roman.AddParagraph("Body", Style());
        var error = Assert.Throws<InvalidOperationException>(() => Render(roman));
        Assert.Contains("Roman", error.Message);
    }

    /// <summary>Text bands resolve section, title, page and count placeholders through both surfaces.</summary>
    [Fact]
    public async Task Text_band_placeholders_resolve_identically_for_builder_and_streaming()
    {
        var layout = new PdfReportLayout(Page(
            width: 320,
            height: 100,
            margin: 10,
            footer: PdfReportBand.Text("S={section} T={title} P={page}/{pages}", Style(8, 11), PdfReportBandAlignment.Center))
            with
            {
                Title = "Doc Title",
            });
        layout
            .AddSection(new PdfReportSection("Intro"))
            .AddParagraph("First", Style())
            .AddSection(new PdfReportSection("Hidden", suppressPageNumbers: true))
            .AddParagraph("Second", Style());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("S=Intro T=Doc Title P=1/2", await PageTextAsync(built, 1));
        Assert.Contains("S=Hidden T=Doc Title P=/", await PageTextAsync(built, 2));
    }

    /// <summary>The 1.13.0 builder report bytes stay unchanged and an empty default template is additive.</summary>
    [Fact]
    public async Task Existing_report_bytes_stay_identical_when_new_features_are_unused()
    {
        var style = Style(10, 10);
        PdfReportLayout Build() => new PdfReportLayout(Page(
            width: 300,
            height: 200,
            margin: 20,
            header: PdfReportBand.Text("Monthly statement", style),
            footer: PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Center)))
            .AddParagraph(Lines("L", 120), style);

        var baseline = Render(Build());
        var withEmptyTemplate = Render(new PdfReportLayout(Page(
            width: 300,
            height: 200,
            margin: 20,
            header: PdfReportBand.Text("Monthly statement", style),
            footer: PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Center))
            with
            {
                DefaultPageTemplate = new PdfReportPageTemplate(),
            })
            .AddParagraph(Lines("L", 120), style));
        var streamed = await RenderStreamAsync(Build());

        Assert.Equal(baseline, withEmptyTemplate);
        Assert.Equal(baseline, streamed);
    }
}
