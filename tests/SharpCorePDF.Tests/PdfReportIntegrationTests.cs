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

/// <summary>Combined visual, template, composition and rich-flow report tests across both backends.</summary>
public sealed class PdfReportIntegrationTests
{
    private const string LogoPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAASElEQVR4nJXCQRFAAAAAwYsggggiiCCCCJ73FEEEEUQQQQQRRJDhdhYwHmwZbZlsmW1ZbFlt2WzZbTlsOW25bLlteWx5bflMfwjC8AFiUcCcAAAAAElFTkSuQmCC";

    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly DateTimeOffset Moment = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTextStyle Style(double size = 9, double leading = 12, PdfColor? color = null) =>
        new(Helvetica, size, color ?? PdfColor.Black, leading);

    private static PdfAuthoringOptions Authoring(PdfContentCompression compression) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static async Task<byte[]> RenderStreamAsync(PdfReportLayout layout, PdfContentCompression compression)
    {
        using var destination = new MemoryStream();
        await layout.RenderAsync(
            destination,
            new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = Authoring(compression),
                    LeaveOpen = true,
                },
            },
            Token);
        return destination.ToArray();
    }

    private static PdfReportTable StyledTable(int bodyRows)
    {
        var image = PdfImage.Open(Convert.FromBase64String(LogoPngBase64));
        var imageStyle = new PdfReportImageStyle(
            fit: PdfReportImageFit.Contain,
            horizontalAlignment: PdfReportHorizontalAlignment.Center,
            verticalAlignment: PdfReportVerticalAlignment.Center,
            maxWidth: 8d,
            maxHeight: 8d);
        var green = PdfReportFill.Solid(PdfColor.FromRgb(225, 245, 225));
        var dark = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 110));
        var stripe = PdfReportFill.Solid(PdfColor.FromRgb(242, 244, 248));
        var columns = new[]
        {
            new PdfReportTableColumn("Code", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 42d },
            new PdfReportTableColumn("Description", 2) { MinWidth = 80d },
            new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 48d },
            new PdfReportTableColumn("Logo", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 28d },
        };
        var rows = new List<PdfReportTableRow>
        {
            PdfReportTableRow.Header(
                [
                    PdfReportTableCell.Text("Code"),
                    PdfReportTableCell.Text("Description"),
                    PdfReportTableCell.Text("Amount"),
                    PdfReportTableCell.Text("Logo"),
                ],
                style: new PdfReportStyleOverride(background: dark, border: PdfReportBorder.Uniform(0.75, PdfColor.Black))),
        };

        for (var row = 1; row <= bodyRows; row++)
        {
            rows.Add(PdfReportTableRow.Body(
                [
                    PdfReportTableCell.Text($"R{row:D2}"),
                    PdfReportTableCell.Text($"Integrated statement item {row:D2}"),
                    PdfReportTableCell.Text($"{row}.00"),
                    PdfReportTableCell.Image(image, "logo", imageStyle),
                ],
                style: row % 2 == 0 ? new PdfReportStyleOverride(background: stripe) : null));
        }

        rows.Add(PdfReportTableRow.Footer(
            [
                PdfReportTableCell.Text("Total"),
                PdfReportTableCell.Text("Grand total", columnSpan: 2),
                PdfReportTableCell.Text("42.00"),
            ],
            style: new PdfReportStyleOverride(background: green, border: PdfReportBorder.Uniform(0.75, PdfColor.Black))));
        return PdfReportTable.FromRows(columns, rows);
    }

    private static PdfReportLayout MixedLayout(bool withNavigation)
    {
        var body = new PdfReportTextStyle(Style(9, 12));
        var bold = new PdfReportTextStyle(new PdfTextStyle(PdfTypeface.Standard(StandardFont.HelveticaBold), 9, leading: 12));
        var heading = Style(14, 18);
        var panel = new PdfReportStyle(
            PdfReportFill.Solid(PdfColor.FromRgb(238, 243, 248)),
            PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(31, 58, 95)),
            PdfReportThickness.Uniform(5),
            PdfReportCornerRadius.Uniform(2));
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(360, 300),
            Margins = PdfReportMargins.Uniform(18),
            Title = "Integrated report",
            Footer = PdfReportBand.Text("Page {page} of {pages}", Style(8, 10), PdfReportBandAlignment.Right),
            FirstPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("INTEGRATED - {section}", Style(8, 10)) },
            OddPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("Integrated - {section}", Style(8, 10)) },
            EvenPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("Integrated - {title}", Style(8, 10), PdfReportBandAlignment.Right) },
            ClosingBlock = new PdfReportClosingBlock(
                new PdfReportHeading("Totals", 2, Style(11, 14), new PdfReportBlockOptions(spaceBefore: 4, keepWithNext: true)),
                new PdfReportCallout("Closing total: 42.00", new PdfReportTextStyle(Style(9, 12)), panel)),
        });

        layout.AddSection(new PdfReportSection("Overview"));
        if (withNavigation)
        {
            layout.AddTableOfContents(new PdfReportTableOfContentsOptions(body));
            layout.AddHeading("Integration heading", heading, level: 1, anchor: "integration");
            layout.AddRichParagraph(
            [
                PdfReportInline.Text("Combined visual and ", body),
                PdfReportInline.Text("rich flow", bold),
                PdfReportInline.Text(" report with an ", body),
                PdfReportInline.UrlLink("external link", new PdfReportTextStyle(Style(9, 12), new PdfColor(40, 90, 150), underline: true), "https://example.com/integration"),
            ]);
        }
        else
        {
            layout.AddBlock(new PdfReportHeading("Integration heading", 1, heading, new PdfReportBlockOptions(spaceAfter: 3, keepWithNext: true)));
            layout.AddRichParagraph([PdfReportInline.Text("Combined visual, template, composition and rich flow content.", body), PdfReportInline.Text(" bold", bold)]);
        }

        layout
            .AddList([PdfReportListItem.Text("First integrated item", body), PdfReportListItem.Text("Second integrated item", body)], new PdfReportListOptions(PdfReportListKind.Bullet, markerStyle: body))
            .AddTable(StyledTable(32), new PdfReportTableOptions(Style(8, 10, PdfColor.White), Style(8, 10), cellPadding: 1)
            {
                FooterStyle = Style(8, 10),
                RepeatFooter = true,
            })
            .AddCallout("A composition callout after the styled table.", new PdfReportTextStyle(Style(9, 12)), panel)
            .AddHorizontalRule(PdfReportBorderSide.Dashed(0.75, PdfColor.FromRgb(64, 64, 64)), 0.8)
            .AddSpacer(4);
        return layout;
    }

    [Fact]
    public async Task Combined_visual_template_composition_and_rich_report_streams_byte_identically()
    {
        var layout = MixedLayout(withNavigation: false);
        var built = layout.Render(PdfDocumentBuilder.Create(Authoring(PdfContentCompression.Flate))).ToArray();
        var streamed = await RenderStreamAsync(layout, PdfContentCompression.Flate);
        var repeated = await RenderStreamAsync(layout, PdfContentCompression.Flate);

        Assert.Equal(built, streamed);
        Assert.Equal(streamed, repeated);
        Assert.True(Convert.ToHexString(SHA256.HashData(streamed)).Length == 64);
        var info = await new PdfInspectorService(new PdfDocumentReader()).InspectAsync(
            new PdfByteArraySource(streamed, "integrated-report.pdf"),
            cancellationToken: Token);
        Assert.True(info.PageCount >= 2);
    }

    [Fact]
    public async Task Combined_report_with_toc_and_link_keeps_text_outline_and_links_in_both_backends()
    {
        var layout = MixedLayout(withNavigation: true);
        var built = layout.Render(PdfDocumentBuilder.Create(Authoring(PdfContentCompression.None))).ToArray();
        var streamed = await RenderStreamAsync(layout, PdfContentCompression.None);
        var builderText = await TextAsync(built);
        var streamingText = await TextAsync(streamed);

        Assert.Equal(builderText, streamingText);
        Assert.Contains("Integration heading", builderText);
        Assert.Contains("INTEGRATED - Overview", builderText);
        Assert.Contains("Closing total: 42.00", builderText);
        Assert.Contains("Grand total", builderText);

        var builderAnnotations = await AnnotationsAsync(built);
        var streamingAnnotations = await AnnotationsAsync(streamed);
        Assert.Contains(builderAnnotations, item => item.Target?.Uri == "https://example.com/integration");
        Assert.Contains(streamingAnnotations, item => item.Target?.Uri == "https://example.com/integration");
        Assert.Equal(
            builderAnnotations.Count(item => item.Target?.PageNumber is not null),
            streamingAnnotations.Count(item => item.Target?.PageNumber is not null));

        var builderOutline = await OutlineAsync(built);
        var streamingOutline = await OutlineAsync(streamed);
        Assert.True(ContainsHeading(builderOutline, "Integration heading"));
        Assert.True(ContainsHeading(streamingOutline, "Integration heading"));
    }

    private static bool ContainsHeading(IReadOnlyList<PdfOutlineItem> items, string title)
    {
        foreach (var item in items)
        {
            if (item.Title == title || ContainsHeading(item.Children, title))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<string> TextAsync(byte[] bytes)
    {
        var result = await Reader().ReadTextAsync(Source(bytes), PageRange.All, cancellationToken: Token);
        return string.Join(
            " ",
            result.Items.OrderBy(item => item.ReadingOrder).Select(item => item.Text).Select(text => text.Trim()));
    }

    private static async Task<IReadOnlyList<PdfAnnotationInfo>> AnnotationsAsync(byte[] bytes) =>
        (await Reader().ReadAnnotationsAsync(Source(bytes), PageRange.All, cancellationToken: Token)).Items;

    private static async Task<IReadOnlyList<PdfOutlineItem>> OutlineAsync(byte[] bytes) =>
        (await Reader().ReadOutlineAsync(Source(bytes), cancellationToken: Token)).Items;

    private static PdfContentReaderService Reader() => new(new PdfPageContentReader());

    private static PdfByteArraySource Source(byte[] bytes) => new(bytes, "integrated-report.pdf");
}
