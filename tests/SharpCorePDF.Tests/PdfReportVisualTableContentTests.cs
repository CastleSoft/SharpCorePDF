using System.Text;
using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>Image, custom painter and split-row rendering tests of visual report tables.</summary>
public sealed partial class PdfReportVisualTableRenderingTests
{
    /// <summary>Image cells honor fit modes, alignment, max dimensions and alt text metadata.</summary>
    [Fact]
    public void Image_cells_place_natural_contain_cover_and_stretch_images()
    {
        var png = TestPng.Rgb(40, 20, (x, y) => ((byte)(x * 5), (byte)(y * 10), (byte)90));
        var image = PdfImage.Open(png);
        Assert.Equal("Logo alt", PdfReportTableCell.Image(image, altText: "Logo alt", imageStyle: PdfReportImageStyle.Default).AltText);

        var pngImage = PdfImage.Open(png);
        PdfReportVisualImageOperation SingleImageWith(PdfReportImageStyle style, double minHeight = 0)
        {
            var table = PdfReportTable.FromRows(
                [new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 100 }],
                [PdfReportTableRow.Body([PdfReportTableCell.Image(pngImage, "alt", style)], minHeight: minHeight)]);
            var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 5);
            var pages = Plan(Page(), new PdfReportTableElement(table, options));
            return Assert.Single(pages[0].Visual!.OfType<PdfReportVisualImageOperation>());
        }

        var natural = SingleImageWith(PdfReportImageStyle.Default);
        Assert.Equal(15d, natural.X, 6);
        Assert.Equal(15d, natural.Y, 6);
        Assert.Equal(40d, natural.Width, 6);
        Assert.Equal(20d, natural.Height, 6);

        var limited = SingleImageWith(new PdfReportImageStyle(fit: PdfReportImageFit.Natural, maxWidth: 20d));
        Assert.Equal(20d, limited.Width, 6);
        Assert.Equal(10d, limited.Height, 6);

        var contain = SingleImageWith(new PdfReportImageStyle(fit: PdfReportImageFit.Contain, maxHeight: 10d));
        Assert.Equal(20d, contain.Width, 6);
        Assert.Equal(10d, contain.Height, 6);

        var stretch = SingleImageWith(new PdfReportImageStyle(fit: PdfReportImageFit.Stretch), minHeight: 60d);
        Assert.Equal(90d, stretch.Width, 6);
        Assert.Equal(50d, stretch.Height, 6);

        var cover = SingleImageWith(
            new PdfReportImageStyle(
                fit: PdfReportImageFit.Cover,
                horizontalAlignment: PdfReportHorizontalAlignment.Center,
                verticalAlignment: PdfReportVerticalAlignment.Center,
                maxHeight: 30d));
        Assert.Equal(60d, cover.Width, 6);
        Assert.Equal(30d, cover.Height, 6);
        Assert.Equal(30d, cover.X, 6);
        Assert.Equal(15d, cover.Y, 6);
    }

    /// <summary>Repeated image cells embed one image object and work under a one-image resource quota in both backends.</summary>
    [Fact]
    public async Task Repeated_images_are_embedded_once_and_reused_across_pages()
    {
        var png = TestPng.Rgb(8, 8, (x, y) => ((byte)(x * 30), (byte)(y * 30), (byte)120));
        var first = PdfImage.Open(png);
        var second = PdfImage.Open(png);
        var rows = Enumerable.Range(1, 18)
            .Select(index => PdfReportTableRow.Body(
                [
                    PdfReportTableCell.Image(index % 2 == 0 ? first : second, "tiny", new PdfReportImageStyle(fit: PdfReportImageFit.Contain, maxWidth: 12d, maxHeight: 12d)),
                    PdfReportTableCell.Text($"Row {index} with wrapped text that spans several pages of the report"),
                ]))
            .ToList();
        var table = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 30 },
                new PdfReportTableColumn(string.Empty, 1),
            ],
            rows);
        var options = new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2);
        var layout = new PdfReportLayout(Page(width: 220, height: 110, margin: 10));
        layout.AddTable(table, options);

        var built = Render(layout);
        var info = await InspectAsync(built);
        Assert.True(info.PageCount > 1);
        Assert.Equal(1, CountOccurrences(Encoding.Latin1.GetString(built), "/Subtype /Image"));

        using var destination = new MemoryStream();
        var streaming = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions { Authoring = Authoring(), LeaveOpen = true },
            MaxResources = 2,
        };
        await layout.RenderAsync(destination, streaming, Token);
        Assert.Equal(built, destination.ToArray());
    }

    /// <summary>A custom painter receives its bounds and alt text, runs once per page in emission, and matches across backends.</summary>
    [Fact]
    public async Task Custom_cell_painter_runs_on_shared_surface_and_matches_backends()
    {
        var calls = 0;
        PdfReportCityContext? seen = null;
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { MinWidth = 120 }],
            [
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Custom(
                            (context, surface) =>
                            {
                                calls++;
                                seen = new PdfReportCityContext(context.Bounds, context.AltText);
                                surface.DrawRectangle(context.Bounds, new PdfPaint(PdfColor.FromRgb(220, 230, 250)), stroke: null);
                                surface.DrawText("CUSTOM", context.Bounds.Left + 4d, context.Bounds.Bottom + 10d, Helvetica, 8);
                            },
                            new PdfReportSize(80, 20),
                            altText: "Custom alt"),
                    ]),
            ]);
        var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 4)
        {
            TableStyle = new PdfReportStyleOverride(background: PdfReportFill.Solid(PdfColor.White)),
        };
        var layout = new PdfReportLayout(Page());
        layout.AddTable(table, options);

        var built = Render(layout);
        Assert.Equal(1, calls);
        Assert.NotNull(seen);
        Assert.Equal("Custom alt", seen!.AltText);
        Assert.Equal(272d, seen.Bounds.Width, 6);
        Assert.Equal(20d, seen.Bounds.Height, 6);

        using var destination = new MemoryStream();
        calls = 0;
        var streaming = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions { Authoring = Authoring(), LeaveOpen = true },
            Mode = PdfReportStreamingMode.TwoPass,
        };
        await layout.RenderAsync(destination, streaming, Token);
        Assert.Equal(1, calls);
        Assert.Equal(built, destination.ToArray());
        Assert.Contains("CUSTOM", await PageTextAsync(destination.ToArray(), 1));
    }

    /// <summary>A split visual row repeats its fill and borders per chunk and keeps every line in order.</summary>
    [Fact]
    public async Task Allow_split_visual_row_repeats_fill_and_borders_across_chunks()
    {
        var yellow = PdfReportFill.Solid(PdfColor.FromRgb(250, 240, 180));
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 100 }],
            [
                PdfReportTableRow.Header([PdfReportTableCell.Text("Header")]),
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Text(
                            Lines("RowLine", 25),
                            style: new PdfReportStyleOverride(background: yellow, border: PdfReportBorder.Uniform(1, PdfColor.Black))),
                    ]),
            ]);
        var options = new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, rowBreakPolicy: PdfReportRowBreakPolicy.AllowSplit);
        var pageOptions = Page(width: 180, height: 150, margin: 10);
        var layout = new PdfReportLayout(pageOptions);
        layout.AddTable(table, options);

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);
        Assert.Equal(3, info.PageCount);
        var combined = new StringBuilder();

        for (var page = 1; page <= info.PageCount; page++)
        {
            var text = await PageTextAsync(bytes, page);
            Assert.Contains("Header", text);
            combined.Append(' ').Append(text);
        }

        var all = Normalize(combined.ToString());
        Assert.Contains("RowLine1", all);
        Assert.Contains("RowLine25", all);

        var pages = Plan(pageOptions, new PdfReportTableElement(table, options));
        Assert.Equal(3, pages.Count);

        foreach (var page in pages)
        {
            Assert.Contains(page.Visual!.OfType<PdfReportVisualRectangleFillOperation>(), fill => fill.Fill.Color == yellow.Color);
            Assert.NotEmpty(page.Visual!.OfType<PdfReportVisualLineOperation>());
        }

        var splitLayout = new PdfReportLayout(pageOptions);
        splitLayout.AddTable(table, options);
        Assert.Equal(bytes, await RenderStreamAsync(splitLayout));
    }

}
