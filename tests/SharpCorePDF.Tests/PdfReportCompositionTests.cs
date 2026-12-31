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

/// <summary>Tests of report page templates, numbering, sections, closing blocks and streaming parity.</summary>
public sealed partial class PdfReportCompositionTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly int[] SectionNumbers = [1, 2, 3, 4];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTextStyle Style(double size = 10, double leading = 10) => new(Helvetica, size, leading: leading);

    private static PdfAuthoringOptions Authoring(PdfContentCompression compression = PdfContentCompression.None) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static PdfReportStreamingOptions StreamingOptions(
        PdfReportStreamingMode mode = PdfReportStreamingMode.Auto,
        PdfContentCompression compression = PdfContentCompression.None) =>
        new()
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = Authoring(compression),
                LeaveOpen = true,
            },
            Mode = mode,
        };

    private static string Lines(string prefix, int count) =>
        string.Join("\n", Enumerable.Range(1, count).Select(index => $"{prefix}{index}"));

    private static byte[] Render(PdfReportLayout layout, PdfContentCompression compression = PdfContentCompression.None) =>
        layout.Render(PdfDocumentBuilder.Create(Authoring(compression))).ToArray();

    private static async Task<byte[]> RenderStreamAsync(
        PdfReportLayout layout,
        PdfReportStreamingOptions? options = null)
    {
        using var destination = new MemoryStream();
        await layout.RenderAsync(destination, options ?? StreamingOptions(), Token);
        return destination.ToArray();
    }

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
        return Normalize(string.Join(
            " ",
            result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text)));
    }

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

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

    private static async Task<int> CountAcrossPagesAsync(byte[] bytes, string value)
    {
        var info = await InspectAsync(bytes);
        var count = 0;

        for (var page = 1; page <= info.PageCount; page++)
        {
            count += CountOccurrences(await PageTextAsync(bytes, page), value);
        }

        return count;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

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

    /// <summary>An invoice-like sample uses all templates, painters, sections, blocks and closing parity.</summary>
    [Fact]
    public async Task Invoice_sample_renders_identically_in_memory_and_streaming()
    {
        var firstHeader = PdfReportBand.Text("ACME INVOICE — {section}", Style(12, 16), PdfReportBandAlignment.Center);
        var oddHeader = PdfReportBand.Text("ACME running — {section}", Style(8, 12));
        var evenHeader = PdfReportBand.Text("ACME running — {title}", Style(8, 12), PdfReportBandAlignment.Right);
        var footer = PdfReportBand.Text("Page {page} of {pages}", Style(8, 11), PdfReportBandAlignment.Center);
        var logo = TestPng.Rgb(24, 12, (x, _) => ((byte)(x * 10), (byte)80, (byte)160));
        var image = PdfImage.Open(logo);
        var backgrounds = new List<PdfReportPageContext>();
        var watermarks = new List<PdfReportPageContext>();
        var template = new PdfReportPageTemplate
        {
            BackgroundPainter = (surface, context) =>
            {
                backgrounds.Add(context);
                surface.DrawRectangle(
                    new PdfRectangle(0, 0, context.PageSize.WidthPoints, context.PageSize.HeightPoints),
                    new PdfPaint(PdfColor.FromRgb(0xF5, 0xF8, 0xFC)),
                    stroke: null);
            },
            WatermarkPainter = (surface, context) =>
            {
                watermarks.Add(context);
                surface.SaveState()
                    .SetAlpha(0.2)
                    .DrawText("CONFIDENTIAL", context.ContentLeft + 16, context.ContentTop + 36, Helvetica, 20)
                    .RestoreState();
            },
        };

        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(320, 260),
            Margins = PdfReportMargins.Uniform(20),
            Title = "Invoice INV-100",
            Footer = footer,
            DefaultPageTemplate = template,
            FirstPageTemplate = new PdfReportPageTemplate { Header = firstHeader },
            OddPageTemplate = new PdfReportPageTemplate { Header = oddHeader },
            EvenPageTemplate = new PdfReportPageTemplate { Header = evenHeader },
            ClosingBlock = new PdfReportClosingBlock(
                new PdfReportHeading("Totals", 2, Style(12, 15), new PdfReportBlockOptions(spaceBefore: 8, keepWithNext: true)),
                new PdfReportHorizontalRule(),
                new PdfReportCallout(
                    "Total due: 100.00",
                    new PdfReportTextStyle(Style(10, 13), foregroundColor: PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
                    new PdfReportStyle(
                        PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8)),
                        PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
                        PdfReportThickness.Uniform(6)))),
        };

        var layout = new PdfReportLayout(options)
            .AddSection(new PdfReportSection("Summary"))
            .AddHeading("Invoice INV-100", 1, Style(16, 20), new PdfReportBlockOptions(spaceAfter: 6, keepWithNext: true))
            .AddParagraph(Lines("Line item ", 6), Style(10, 13))
            .AddPageBreak()
            .AddSection(new PdfReportSection("Details"))
            .AddHeading("Details", 2, Style(13, 16), new PdfReportBlockOptions(spaceAfter: 4))
            .AddFigure(
                image,
                new PdfReportImageStyle(PdfReportImageFit.Contain, PdfReportHorizontalAlignment.Center),
                width: 48,
                caption: "Figure 1 — logo",
                captionStyle: Style(8, 10))
            .AddCallout(
                "Thank you for your business.",
                new PdfReportTextStyle(Style(9, 12)),
                new PdfReportStyle(
                    PdfReportFill.Solid(PdfColor.FromRgb(0xFF, 0xF4, 0xE0)),
                    PdfReportBorder.Uniform(0.5, PdfColor.FromRgb(0xAA, 0x66, 0x00)),
                    PdfReportThickness.Uniform(4)))
            .AddPageBreak()
            .AddSection(new PdfReportSection("Notes"))
            .AddHeading("Notes", 2, Style(13, 16), new PdfReportBlockOptions(spaceAfter: 4))
            .AddParagraph(Lines("Note ", 4), Style(10, 13));

        var built = Render(layout);
        var builtBackgrounds = backgrounds.ToList();
        var builtWatermarks = watermarks.ToList();
        backgrounds.Clear();
        watermarks.Clear();
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.True(info.PageCount >= 3);
        Assert.Equal(built, streamed);
        Assert.Equal(Sha256(built), Sha256(streamed));
        Assert.Equal(info.PageCount, builtBackgrounds.Count);
        Assert.Equal(info.PageCount, builtWatermarks.Count);
        Assert.Equal(info.PageCount, backgrounds.Count);
        Assert.Equal(info.PageCount, watermarks.Count);
        Assert.All(builtBackgrounds.Select(context => context.PageNumber), number => Assert.InRange(number, 1, info.PageCount));
        Assert.Equal(Enumerable.Range(1, info.PageCount), builtWatermarks.Select(context => context.PageNumber));
        Assert.Equal(Enumerable.Range(1, info.PageCount), watermarks.Select(context => context.PageNumber));
        Assert.Equal(
            Enumerable.Range(2, info.PageCount - 1).Select(page => page % 2 == 0 ? PdfReportPageKind.Even : PdfReportPageKind.Odd),
            builtWatermarks.Skip(1).Select(context => context.PageKind));
        Assert.Equal(PdfReportPageKind.First, builtWatermarks[0].PageKind);

        var firstText = await PageTextAsync(built, 1);
        Assert.Contains("ACME INVOICE", firstText);
        Assert.Contains("Invoice INV-100", firstText);
        Assert.Contains("Summary", firstText);
        Assert.Contains("Line item 6", firstText);
        Assert.DoesNotContain("ACME running", firstText);
        Assert.Contains("Page 1 of " + info.PageCount.ToString(CultureInfo.InvariantCulture), firstText);

        var evenText = await PageTextAsync(built, 2);
        Assert.Contains("ACME running — Invoice INV-100", evenText);
        Assert.Contains("Details", evenText);
        Assert.Contains("Figure 1 — logo", evenText);
        Assert.Contains("Thank you for your business.", evenText);
        Assert.Contains("Page 2 of " + info.PageCount.ToString(CultureInfo.InvariantCulture), evenText);

        var oddText = await PageTextAsync(built, 3);
        Assert.Contains("ACME running — Notes", oddText);
        Assert.Contains("Notes", oddText);
        Assert.Contains("Note 4", oddText);
        Assert.Contains("Page 3 of " + info.PageCount.ToString(CultureInfo.InvariantCulture), oddText);

        Assert.Equal(info.PageCount, await CountAcrossPagesAsync(built, "CONFIDENTIAL"));
        Assert.Equal(1, await CountAcrossPagesAsync(built, "Total due: 100.00"));
        Assert.Equal(1, await CountAcrossPagesAsync(built, "Totals"));
        Assert.Contains("Total due: 100.00", await PageTextAsync(built, info.PageCount));
    }

    /// <summary>First, odd, even and default templates are selected from the report-local physical page number.</summary>
    [Fact]
    public async Task Templates_select_first_odd_even_and_default_by_physical_page()
    {
        var style = Style(8, 12);
        var options = Page(width: 240, height: 140, margin: 10)
            with
            {
                Header = PdfReportBand.Text("BASE", style),
                DefaultPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("DEFAULT", style) },
                FirstPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("FIRST", style) },
                OddPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("ODD", style) },
                EvenPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("EVEN", style) },
                Footer = PdfReportBand.Text("Page {page}", style),
            };
        var layout = new PdfReportLayout(options);
        layout.AddParagraph("One", Style());
        layout.AddPageBreak();
        layout.AddParagraph("Two", Style());
        layout.AddPageBreak();
        layout.AddParagraph("Three", Style());
        layout.AddPageBreak();
        layout.AddParagraph("Four", Style());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(4, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("FIRST", await PageTextAsync(built, 1));
        Assert.Contains("EVEN", await PageTextAsync(built, 2));
        Assert.Contains("ODD", await PageTextAsync(built, 3));
        Assert.Contains("EVEN", await PageTextAsync(built, 4));
        Assert.DoesNotContain("BASE", await PageTextAsync(built, 1));

        for (var page = 1; page <= 4; page++)
        {
            Assert.Contains($"Page {page}", await PageTextAsync(built, page));
        }

        var defaultOnly = new PdfReportLayout(Page(
            width: 240,
            height: 140,
            margin: 10,
            header: PdfReportBand.Text("BASE", style))
            with
            {
                DefaultPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("DEFAULT", style) },
                FirstPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.None },
            });
        defaultOnly.AddParagraph("One", Style());
        defaultOnly.AddPageBreak();
        defaultOnly.AddParagraph("Two", Style());
        var suppressed = Render(defaultOnly);
        Assert.DoesNotContain("BASE", await PageTextAsync(suppressed, 1));
        Assert.DoesNotContain("DEFAULT", await PageTextAsync(suppressed, 1));
        Assert.Contains("DEFAULT", await PageTextAsync(suppressed, 2));
    }

    /// <summary>Per-template margins change the content geometry of the pages that use them.</summary>
    [Fact]
    public void Template_margins_apply_to_their_pages()
    {
        var options = Page(width: 300, height: 120, margin: 10)
            with
            {
                FirstPageTemplate = new PdfReportPageTemplate { Margins = PdfReportMargins.Uniform(30) },
            };
        IPdfReportElement[] elements =
        [
            new PdfReportParagraphElement("First", Style(), new PdfReportParagraphOptions()),
            new PdfReportPageBreakElement(),
            new PdfReportParagraphElement("Second", Style(), new PdfReportParagraphOptions()),
        ];

        var pages = new PdfReportPlanner(options).Plan(elements);

        Assert.Equal(2, pages.Count);
        Assert.Equal(30d, pages[0].Text[0].Origin.X, 3);
        Assert.True(pages[0].Text[0].Origin.Y >= 30d);
        Assert.Equal(10d, pages[1].Text[0].Origin.X, 3);
    }

    /// <summary>Page-number styles format decimal, Roman and alphabetic labels deterministically.</summary>
    /// <param name="style">The numbering style.</param>
    /// <param name="start">The first displayed number.</param>
    /// <param name="expected">The expected formatted label.</param>
    [Theory]
    [InlineData(PdfReportPageNumberStyle.Decimal, 5, "5")]
    [InlineData(PdfReportPageNumberStyle.LowerRoman, 5, "v")]
    [InlineData(PdfReportPageNumberStyle.UpperRoman, 14, "XIV")]
    [InlineData(PdfReportPageNumberStyle.LowerAlphabetic, 27, "aa")]
    [InlineData(PdfReportPageNumberStyle.UpperAlphabetic, 26, "Z")]
    public async Task Page_number_styles_format_labels(
        PdfReportPageNumberStyle style,
        int start,
        string expected)
    {
        var layout = new PdfReportLayout(Page(
            width: 200,
            height: 100,
            margin: 10,
            footer: PdfReportBand.Text("{page}", Style(10, 12)))
            with
            {
                PageNumberStyle = style,
                PageNumberStart = start,
            });
        layout.AddParagraph("Body", Style());

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);

        Assert.Equal(built, streamed);
        Assert.Contains(expected, await PageTextAsync(built, 1));
    }
}
