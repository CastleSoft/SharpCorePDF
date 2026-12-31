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

/// <summary>Rendering tests of visual table borders, fills, spans, headers, images and custom cells.</summary>
public sealed partial class PdfReportVisualTableRenderingTests
{
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTextStyle Style(double size = 10, double leading = 12, PdfColor? color = null) =>
        new(Helvetica, size, color ?? PdfColor.Black, leading);

    private static PdfReportLayoutOptions Page(
        double width = 300,
        double height = 200,
        double margin = 10,
        PdfReportBand? header = null,
        PdfReportBand? footer = null) =>
        new()
        {
            PageSize = PdfPageSize.FromPoints(width, height),
            Margins = PdfReportMargins.Uniform(margin),
            Header = header,
            Footer = footer,
        };

    private static PdfAuthoringOptions Authoring() =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
        };

    private static byte[] Render(PdfReportLayout layout) =>
        layout.Render(PdfDocumentBuilder.Create(Authoring())).ToArray();

    private static async Task<byte[]> RenderStreamAsync(PdfReportLayout layout)
    {
        using var destination = new MemoryStream();
        var options = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = Authoring(),
                LeaveOpen = true,
            },
        };
        await layout.RenderAsync(destination, options, Token);
        return destination.ToArray();
    }

    private static IReadOnlyList<PdfReportPlannedPage> Plan(
        PdfReportLayoutOptions options,
        params IPdfReportElement[] elements) =>
        new PdfReportPlanner(options).Plan(elements);

    private static async Task<PdfDocumentInfo> InspectAsync(byte[] bytes) =>
        await new PdfInspectorService(new PdfDocumentReader()).InspectAsync(
            new PdfByteArraySource(bytes, "report.pdf"),
            cancellationToken: Token);

    private static async Task<string> PageTextAsync(byte[] bytes, int pageNumber)
    {
        var result = await new PdfContentReaderService(new PdfPageContentReader()).ReadTextAsync(
            new PdfByteArraySource(bytes, "report.pdf"),
            PageRange.Single(pageNumber),
            cancellationToken: Token);
        return Normalize(string.Join(" ", result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text)));
    }

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Lines(string prefix, int count) =>
        string.Join("\n", Enumerable.Range(1, count).Select(index => $"{prefix}{index}"));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static string ContentStream(byte[] bytes, int pageIndex = 0)
    {
        var reader = new PdfFileReader(bytes, "report.pdf", PdfEngineOptions.Default);
        var stream = Assert.IsType<PdfStream>(reader.Resolve(reader.Pages[pageIndex].Dictionary.Get("Contents")));
        return Encoding.Latin1.GetString(PdfFilters.Decode(stream, "report.pdf"));
    }

    /// <summary>Collapsed borders resolve shared edges once by width, style and paint order, after fills and before nothing overlaps text.</summary>
    [Fact]
    public void Collapsed_borders_use_deterministic_winners_and_paint_order()
    {
        var black = PdfColor.Black;
        var red = PdfColor.FromRgb(220, 0, 0);
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty), new PdfReportTableColumn(string.Empty)],
            [
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Text("A", style: new PdfReportStyleOverride(border: PdfReportBorder.Uniform(1, black))),
                        PdfReportTableCell.Text("B", style: new PdfReportStyleOverride(border: PdfReportBorder.Uniform(3, red))),
                    ]),
            ]);
        var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 4)
        {
            TableStyle = new PdfReportStyleOverride(background: PdfReportFill.Solid(PdfColor.White)),
        };
        var pages = Plan(Page(), new PdfReportTableElement(table, options));
        var visual = pages[0].Visual!;
        var fills = visual.Select((operation, index) => (operation, index)).Where(item => item.operation is PdfReportVisualRectangleFillOperation).ToList();
        var text = visual.Select((operation, index) => (operation, index)).Where(item => item.operation is PdfReportVisualTextOperation).ToList();
        var lines = visual.OfType<PdfReportVisualLineOperation>().ToList();

        Assert.Equal(2, fills.Count);
        Assert.Equal(2, text.Count);
        Assert.True(fills.Max(item => item.index) < text.Min(item => item.index));
        Assert.True(text.Max(item => item.index) < visual.ToList().IndexOf(lines[0]));
        Assert.Equal(7, lines.Count);
        Assert.Contains(lines, line => line.From.X == 150d && line.ToPoint.X == 150d && line.Stroke.Width == 3d && line.Stroke.Paint.Color == red);
        Assert.Contains(lines, line => line.From.X == 10d && line.ToPoint.X == 10d && line.Stroke.Width == 1d);
        Assert.Contains(lines, line => line.From.Y == 10d && line.ToPoint.Y == 10d && line.From.X == 10d && line.ToPoint.X == 150d && line.Stroke.Width == 1d);
        Assert.Contains(lines, line => line.From.Y == 10d && line.ToPoint.Y == 10d && line.From.X == 150d && line.ToPoint.X == 290d && line.Stroke.Width == 3d);
    }

    /// <summary>Equal-width collapsed borders keep the earlier cell's edge, and separate borders and spacing paint both cell boxes.</summary>
    [Fact]
    public void Collapsed_ties_keep_earlier_edge_and_separate_borders_paint_each_cell()
    {
        var blue = PdfColor.FromRgb(0, 0, 220);
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty), new PdfReportTableColumn(string.Empty)],
            [
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Text("A", style: new PdfReportStyleOverride(border: PdfReportBorder.Uniform(1, PdfColor.Black))),
                        PdfReportTableCell.Text("B", style: new PdfReportStyleOverride(border: PdfReportBorder.Uniform(1, blue))),
                    ]),
            ]);

        var collapsed = Plan(Page(), new PdfReportTableElement(table, new PdfReportTableOptions(Style(), Style(), cellPadding: 4)));
        var collapsedShared = collapsed[0].Visual!.OfType<PdfReportVisualLineOperation>()
            .Single(line => line.From.X == 150d && line.ToPoint.X == 150d);
        Assert.Equal(PdfColor.Black, collapsedShared.Stroke.Paint.Color);

        var separateOptions = new PdfReportTableOptions(Style(), Style(), cellPadding: 4)
        {
            BorderCollapse = PdfReportBorderCollapse.Separate,
            BorderSpacing = 4d,
            TableStyle = new PdfReportStyleOverride(background: PdfReportFill.Solid(PdfColor.White)),
        };
        var separate = Plan(Page(), new PdfReportTableElement(table, separateOptions));
        var fills = separate[0].Visual!.OfType<PdfReportVisualRectangleFillOperation>().ToList();
        var lines = separate[0].Visual!.OfType<PdfReportVisualLineOperation>().ToList();

        Assert.Equal(2, fills.Count);
        Assert.Equal(136d, fills[0].Rectangle.Width, 6);
        Assert.Equal(12d, fills[0].Rectangle.Left, 6);
        Assert.Equal(8, lines.Count);
        Assert.Contains(lines, line => line.From.X == 148d && line.ToPoint.X == 148d);
        Assert.Contains(lines, line => line.From.X == 152d && line.ToPoint.X == 152d);
    }

    /// <summary>Rounded fills and borders, opacity and text decorations paint through the shared surface.</summary>
    [Fact]
    public async Task Rounded_corners_opacity_and_text_decorations_paint()
    {
        var blue = PdfColor.FromRgb(20, 40, 200);
        var red = PdfColor.FromRgb(200, 20, 20);
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 120 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("Decorated", style: new PdfReportStyleOverride(background: PdfReportFill.Solid(blue, 0.5), border: PdfReportBorder.Uniform(2, blue), cornerRadius: PdfReportCornerRadius.Uniform(6), text: new PdfReportTextStyle(Style(10, 12, red), underline: true, strikeThrough: true)))])]);
        var options = new PdfReportTableOptions(Style(10, 12, red), Style(10, 12, red), cellPadding: 4)
        {
            BorderCollapse = PdfReportBorderCollapse.Separate,
        };
        var pages = Plan(Page(), new PdfReportTableElement(table, options));
        var visual = pages[0].Visual!;
        var fill = Assert.Single(visual.OfType<PdfReportVisualPathFillOperation>());
        var border = Assert.Single(visual.OfType<PdfReportVisualPathStrokeOperation>());
        var text = Assert.Single(visual.OfType<PdfReportVisualTextOperation>());
        var decorations = visual.OfType<PdfReportVisualLineOperation>().ToList();

        Assert.Equal(0.5d, fill.Fill.Alpha);
        Assert.Equal(blue, fill.Fill.Color);
        Assert.Contains(fill.Path.Segments, segment => segment is PdfPathSegment.CubicTo);
        Assert.Equal(2d, border.Stroke.Width);
        Assert.Contains(border.Path.Segments, segment => segment is PdfPathSegment.CubicTo);
        Assert.Equal(red, text.Text.Style.Color);
        Assert.Equal(2, decorations.Count);
        Assert.All(decorations, line => Assert.Equal(red, line.Stroke.Paint.Color));

        var layout = new PdfReportLayout(Page());
        layout.AddTable(table, options);
        var bytes = Render(layout);
        Assert.Equal(bytes, await RenderStreamAsync(layout));
        Assert.Contains("Decorated", await PageTextAsync(bytes, 1));
    }

    /// <summary>Per-side padding, horizontal and vertical alignment position text in the padded content box.</summary>
    [Fact]
    public void Padding_and_alignment_position_text_in_the_content_box()
    {
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 100 }],
            [
                PdfReportTableRow.Body(
                    [PdfReportTableCell.Text("X")],
                    minHeight: 40,
                    verticalAlignment: PdfReportVerticalAlignment.Center),
            ]);
        var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 4)
        {
            TableStyle = new PdfReportStyleOverride(padding: new PdfReportThickness(5, 10, 6, 8)),
        };
        var pages = Plan(Page(), new PdfReportTableElement(table, options));
        var text = Assert.Single(pages[0].Visual!.OfType<PdfReportVisualTextOperation>());
        var lineHeight = 12d;
        var ascent = Helvetica.Metrics.Ascent * 10d / Helvetica.Metrics.UnitsPerEm;
        var expectedBaseline = 10d + 5d + ((40d - 5d - 6d - lineHeight) / 2d) + ascent;

        Assert.Equal(18d, text.Text.Origin.X, 6);
        Assert.Equal(expectedBaseline - text.Text.Line.Baseline, text.Text.Origin.Y, 6);
        Assert.True(text.Text.Line.Start.X > 0d);
    }

    /// <summary>Colspan and rowspan cells occupy merged rectangles and are painted once with their merged size.</summary>
    [Fact]
    public async Task Spans_paint_merged_rectangles_and_text_once()
    {
        var red = PdfColor.FromRgb(220, 0, 0);
        var green = PdfColor.FromRgb(0, 180, 0);
        var blue = PdfColor.FromRgb(0, 0, 220);
        var yellow = PdfColor.FromRgb(220, 220, 0);
        var cyan = PdfColor.FromRgb(0, 180, 180);
        var magenta = PdfColor.FromRgb(180, 0, 180);
        var orange = PdfColor.FromRgb(230, 140, 0);

        PdfReportTableCell Cell(string text, PdfColor color, int columnSpan = 1, int rowSpan = 1) =>
            PdfReportTableCell.Text(
                text,
                columnSpan,
                rowSpan,
                new PdfReportStyleOverride(background: PdfReportFill.Solid(color)));

        var table = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60 },
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60 },
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60 },
            ],
            [
                PdfReportTableRow.Body([Cell("A", red, columnSpan: 2), Cell("B", green)]),
                PdfReportTableRow.Body([Cell("C", blue, rowSpan: 2), Cell("D", yellow), Cell("E", cyan)]),
                PdfReportTableRow.Body([Cell("F", magenta), Cell("G", orange)]),
            ]);
        var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 4);
        var pages = Plan(Page(), new PdfReportTableElement(table, options));
        var fills = pages[0].Visual!.OfType<PdfReportVisualRectangleFillOperation>().ToList();

        Assert.Equal(7, fills.Count);
        var a = fills.Single(fill => fill.Fill.Color == red);
        var c = fills.Single(fill => fill.Fill.Color == blue);
        Assert.Equal(120d, a.Rectangle.Width, 6);
        Assert.Equal(20d, a.Rectangle.Height, 6);
        Assert.Equal(60d, c.Rectangle.Width, 6);
        Assert.Equal(40d, c.Rectangle.Height, 6);

        var layout = new PdfReportLayout(Page());
        layout.AddTable(table, options);
        var bytes = Render(layout);
        var text = await PageTextAsync(bytes, 1);
        Assert.Contains("A", text);
        Assert.Contains("B", text);
        Assert.Contains("C", text);
        Assert.Contains("D", text);
        Assert.Contains("E", text);
        Assert.Contains("F", text);
        Assert.Contains("G", text);
        Assert.Equal(7, pages[0].Visual!.OfType<PdfReportVisualTextOperation>().Count());
    }

    /// <summary>A rowspan block taller than a page is refused rather than sliced through its span.</summary>
    [Fact]
    public void Oversized_rowspan_block_is_refused()
    {
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty), new PdfReportTableColumn(string.Empty)],
            [
                PdfReportTableRow.Body([PdfReportTableCell.Text("span", rowSpan: 2), PdfReportTableCell.Text("b")], minHeight: 80),
                PdfReportTableRow.Body([PdfReportTableCell.Text("c")], minHeight: 80),
            ]);
        var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 2, rowBreakPolicy: PdfReportRowBreakPolicy.AllowSplit);

        var error = Assert.Throws<InvalidOperationException>(() =>
            new PdfReportLayout(Page(width: 300, height: 100, margin: 10)).AddTable(table, options).Render(PdfDocumentBuilder.Create()));

        Assert.Contains("row span", error.Message);
        Assert.Contains("cannot be split", error.Message);
    }

    /// <summary>Multiple header rows and a repeating footer row paint styles on every page and repeat text and page numbers.</summary>
    [Fact]
    public async Task Multiple_header_and_footer_rows_repeat_with_styles_across_pages()
    {
        var headerFill = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 120));
        var footerFill = PdfReportFill.Solid(PdfColor.FromRgb(30, 140, 80));
        var stripe = PdfReportFill.Solid(PdfColor.FromRgb(235, 235, 235));
        var headerStyle = new PdfReportStyleOverride(background: headerFill, border: PdfReportBorder.Uniform(1, PdfColor.Black));
        var footerStyle = new PdfReportStyleOverride(background: footerFill, border: PdfReportBorder.Uniform(1, PdfColor.Black));
        var rows = new List<PdfReportTableRow>
        {
            PdfReportTableRow.Header([PdfReportTableCell.Text("H1"), PdfReportTableCell.Text("H1b")], style: headerStyle),
            PdfReportTableRow.Header([PdfReportTableCell.Text("H2"), PdfReportTableCell.Text("H2b")], style: headerStyle),
        };

        for (var index = 1; index <= 12; index++)
        {
            var style = index % 2 == 0 ? new PdfReportStyleOverride(background: stripe) : null;
            rows.Add(PdfReportTableRow.Body(
                [PdfReportTableCell.Text($"R{index:D2}"), PdfReportTableCell.Text($"V{index:D2}")],
                style: style));
        }

        rows.Add(PdfReportTableRow.Footer([PdfReportTableCell.Text("Footer"), PdfReportTableCell.Text("Total")], style: footerStyle));
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { MinWidth = 90 }, new PdfReportTableColumn(string.Empty, 1) { MinWidth = 90 }],
            rows);
        var options = new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, repeatHeader: true)
        {
            RepeatFooter = true,
            BorderCollapse = PdfReportBorderCollapse.Collapse,
            TableStyle = new PdfReportStyleOverride(border: PdfReportBorder.Uniform(1, PdfColor.Black)),
        };
        var pageOptions = Page(
            width: 220,
            height: 100,
            margin: 10,
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10), PdfReportBandAlignment.Center));
        var layout = new PdfReportLayout(pageOptions);
        layout.AddTable(table, options);

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);
        Assert.True(info.PageCount >= 4);

        for (var page = 1; page <= info.PageCount; page++)
        {
            var text = await PageTextAsync(bytes, page);
            Assert.Contains("H1", text);
            Assert.Contains("H2", text);
            Assert.Contains("Footer", text);
            Assert.Contains($"Page {page} of {info.PageCount}", text);
        }

        var pages = Plan(pageOptions, new PdfReportTableElement(table, options));
        Assert.Equal(info.PageCount, pages.Count);

        for (var index = 0; index < pages.Count; index++)
        {
            var fills = pages[index].Visual!.OfType<PdfReportVisualRectangleFillOperation>().ToList();
            var paths = pages[index].Visual!.OfType<PdfReportVisualPathFillOperation>().ToList();
            Assert.Contains(fills, fill => fill.Fill.Color == headerFill.Color);
            Assert.Contains(fills, fill => fill.Fill.Color == footerFill.Color);
            Assert.NotEmpty(pages[index].Visual!.OfType<PdfReportVisualLineOperation>());
            _ = paths;
        }

        Assert.Equal(bytes, await RenderStreamAsync(layout));
    }

    /// <summary>Without repeat flags the header rows draw once at the start and the footer row draws once at the end.</summary>
    [Fact]
    public async Task Non_repeating_header_and_footer_rows_draw_once()
    {
        var headerFill = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 120));
        var footerFill = PdfReportFill.Solid(PdfColor.FromRgb(30, 140, 80));
        var rows = new List<PdfReportTableRow>
        {
            PdfReportTableRow.Header([PdfReportTableCell.Text("Head")], style: new PdfReportStyleOverride(background: headerFill)),
        };

        for (var index = 1; index <= 10; index++)
        {
            rows.Add(PdfReportTableRow.Body([PdfReportTableCell.Text($"R{index}")]));
        }

        rows.Add(PdfReportTableRow.Footer([PdfReportTableCell.Text("Foot")], style: new PdfReportStyleOverride(background: footerFill)));
        var table = PdfReportTable.FromRows([new PdfReportTableColumn(string.Empty) { MinWidth = 150 }], rows);
        var options = new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, repeatHeader: false);
        var pageOptions = Page(width: 220, height: 100, margin: 10);
        var layout = new PdfReportLayout(pageOptions);
        layout.AddTable(table, options);

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);
        Assert.True(info.PageCount >= 2);
        Assert.Contains("Head", await PageTextAsync(bytes, 1));
        Assert.DoesNotContain("Head", await PageTextAsync(bytes, 2));
        Assert.Contains("Foot", await PageTextAsync(bytes, info.PageCount));
        Assert.DoesNotContain("Foot", await PageTextAsync(bytes, 1));

        var pages = Plan(pageOptions, new PdfReportTableElement(table, options));
        Assert.Contains(pages[0].Visual!.OfType<PdfReportVisualRectangleFillOperation>(), fill => fill.Fill.Color == headerFill.Color);
        Assert.DoesNotContain(pages[1].Visual!.OfType<PdfReportVisualRectangleFillOperation>(), fill => fill.Fill.Color == headerFill.Color);
        Assert.Contains(pages[^1].Visual!.OfType<PdfReportVisualRectangleFillOperation>(), fill => fill.Fill.Color == footerFill.Color);
        Assert.DoesNotContain(pages[0].Visual!.OfType<PdfReportVisualRectangleFillOperation>(), fill => fill.Fill.Color == footerFill.Color);
    }

    /// <summary>A styled row taller than a page is refused under KeepTogether, and an image row is refused as atomic under AllowSplit.</summary>
    [Fact]
    public void Oversized_styled_and_image_rows_are_refused_with_explicit_reasons()
    {
        var styledTable = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 100 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text(Lines("X", 20), style: new PdfReportStyleOverride(background: PdfReportFill.Solid(PdfColor.White)))] )]);
        var keep = new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, rowBreakPolicy: PdfReportRowBreakPolicy.KeepTogether);
        var keepError = Assert.Throws<InvalidOperationException>(() =>
            new PdfReportLayout(Page(width: 180, height: 100, margin: 10)).AddTable(styledTable, keep).Render(PdfDocumentBuilder.Create()));
        Assert.Contains("AllowSplit", keepError.Message);
        Assert.Contains("Table row 1", keepError.Message);

        var png = TestPng.Rgb(8, 8, (_, _) => (10, 20, 30));
        var image = PdfImage.Open(png);
        var imageTable = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 100 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Image(image, "big", new PdfReportImageStyle(fit: PdfReportImageFit.Cover))], minHeight: 200)]);
        var split = new PdfReportTableOptions(Style(8, 10), Style(8, 10), cellPadding: 2, rowBreakPolicy: PdfReportRowBreakPolicy.AllowSplit);
        var splitError = Assert.Throws<InvalidOperationException>(() =>
            new PdfReportLayout(Page(width: 180, height: 100, margin: 10)).AddTable(imageTable, split).Render(PdfDocumentBuilder.Create()));
        Assert.Contains("cannot be split", splitError.Message);
        Assert.Contains("image or custom cell", splitError.Message);
    }

    private sealed record PdfReportCityContext(PdfRectangle Bounds, string? AltText);
}
