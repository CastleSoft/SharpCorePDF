using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Keep-with-next measurement coverage across every block kind and a table.</summary>
public sealed partial class PdfReportCompositionTests
{
    private static readonly string?[][] KeepTableRows =
    [
        new string?[] { "R01", "First row" },
        new string?[] { "R02", "Second row" },
    ];

    /// <summary>A keep-with-next chain measures every following block kind deterministically.</summary>
    [Fact]
    public async Task Keep_chain_measures_every_block_kind_and_renders_identically()
    {
        var image = PdfImage.Open(TestPng.Rgb(8, 4, (_, _) => (20, 40, 60)));
        var options = Page(width: 300, height: 420, margin: 10);
        var layout = new PdfReportLayout(options)
            .AddHeading("Chain heading", 1, Style(10, 12), new PdfReportBlockOptions(keepWithNext: true))
            .AddHorizontalRule(options: new PdfReportBlockOptions(keepWithNext: true))
            .AddSpacer(4, new PdfReportBlockOptions(keepWithNext: true))
            .AddBlock(new PdfReportTextBlock(
                "Chain text",
                Style(10, 12),
                options: new PdfReportBlockOptions(keepWithNext: true)))
            .AddFigure(
                image,
                width: 20,
                caption: "Chain caption",
                captionStyle: Style(8, 10),
                options: new PdfReportBlockOptions(keepWithNext: true))
            .AddCallout("Chain callout", new PdfReportTextStyle(Style(10, 12)), PanelStyle());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var text = await PageTextAsync(built, 1);

        Assert.Equal(built, streamed);
        Assert.Contains("Chain heading", text);
        Assert.Contains("Chain text", text);
        Assert.Contains("Chain caption", text);
        Assert.Contains("Chain callout", text);
    }

    /// <summary>A heading kept with a following table moves with the table header and first row.</summary>
    [Fact]
    public async Task Heading_keep_with_next_keeps_a_following_table()
    {
        var table = new PdfReportTable(
            [new PdfReportTableColumn("Code", 1), new PdfReportTableColumn("Item", 1)],
            KeepTableRows);
        var layout = new PdfReportLayout(Page(width: 240, height: 80, margin: 10));
        layout.AddParagraph(Lines("P", 4), Style(10, 10));
        layout.AddHeading(
            "Table heading",
            2,
            Style(10, 10),
            new PdfReportBlockOptions(spaceAfter: 2, keepWithNext: true));
        layout.AddTable(table, new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.DoesNotContain("Table heading", await PageTextAsync(built, 1));
        var second = await PageTextAsync(built, 2);
        Assert.Contains("Table heading", second);
        Assert.Contains("R01", second);
    }
}
