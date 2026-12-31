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

    /// <summary>Sections carry titles, format and restart numbering, and suppress labels, identically in both backends.</summary>
    [Fact]
    public async Task Sections_restart_format_and_suppress_page_numbers_with_context_parity()
    {
        var builtContexts = new List<PdfReportBandContext>();
        var streamedContexts = new List<PdfReportBandContext>();
        PdfReportBand Footer(List<PdfReportBandContext> sink) =>
            PdfReportBand.CustomSurface(14, (surface, context) =>
            {
                sink.Add(context);
                surface.DrawText(
                    $"{context.SectionNumber}:{context.SectionTitle}:{context.PageLabel}/{context.PageCountLabel}:{context.PageKind}",
                    context.Left,
                    context.Top + 10,
                    Helvetica,
                    8);
            });

        PdfReportLayout Build(List<PdfReportBandContext> sink) => new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(300, 100),
            Margins = PdfReportMargins.Uniform(10),
            Title = "Annual Report",
            PageNumberStyle = PdfReportPageNumberStyle.LowerRoman,
            Footer = Footer(sink),
        })
            .AddSection(new PdfReportSection("Overview"))
            .AddParagraph(Lines("A", 4), Style(10, 10))
            .AddSection(new PdfReportSection("Details", PdfReportPageNumberStyle.Decimal, startPageNumber: 1))
            .AddParagraph(Lines("B", 4), Style(10, 10))
            .AddSection(new PdfReportSection("Notes", PdfReportPageNumberStyle.UpperAlphabetic, startPageNumber: 2))
            .AddParagraph(Lines("C", 4), Style(10, 10))
            .AddSection(new PdfReportSection("Hidden", suppressPageNumbers: true))
            .AddParagraph(Lines("D", 4), Style(10, 10));

        var builderLayout = Build(builtContexts);
        var streamLayout = Build(streamedContexts);
        var built = Render(builderLayout);
        var streamed = await RenderStreamAsync(streamLayout);

        Assert.Equal(built, streamed);
        Assert.Equal(4, builtContexts.Count);
        Assert.Equal(builtContexts.Count, streamedContexts.Count);

        for (var index = 0; index < builtContexts.Count; index++)
        {
            Assert.Equal(builtContexts[index].PageNumber, streamedContexts[index].PageNumber);
            Assert.Equal(builtContexts[index].PageCount, streamedContexts[index].PageCount);
            Assert.Equal(builtContexts[index].DisplayPageNumber, streamedContexts[index].DisplayPageNumber);
            Assert.Equal(builtContexts[index].PageLabel, streamedContexts[index].PageLabel);
            Assert.Equal(builtContexts[index].PageCountLabel, streamedContexts[index].PageCountLabel);
            Assert.Equal(builtContexts[index].SectionNumber, streamedContexts[index].SectionNumber);
            Assert.Equal(builtContexts[index].SectionTitle, streamedContexts[index].SectionTitle);
            Assert.Equal("Annual Report", builtContexts[index].DocumentTitle);
            Assert.Equal(builtContexts[index].IsPageNumberSuppressed, streamedContexts[index].IsPageNumberSuppressed);
        }

        Assert.Equal(SectionNumbers, builtContexts.Select(context => context.SectionNumber));
        var overview = builtContexts[0];
        Assert.Equal("Overview", overview.SectionTitle);
        Assert.Equal("i", overview.PageLabel);
        Assert.Equal("iv", overview.PageCountLabel);
        Assert.Equal(1, overview.DisplayPageNumber);

        var details = builtContexts[1];
        Assert.Equal("Details", details.SectionTitle);
        Assert.Equal("1", details.PageLabel);
        Assert.Equal("4", details.PageCountLabel);

        var notes = builtContexts[2];
        Assert.Equal("Notes", notes.SectionTitle);
        Assert.Equal("B", notes.PageLabel);
        Assert.Equal("D", notes.PageCountLabel);
        Assert.Equal(2, notes.DisplayPageNumber);

        var hidden = builtContexts[3];
        Assert.Equal("Hidden", hidden.SectionTitle);
        Assert.True(hidden.IsPageNumberSuppressed);
        Assert.Equal(string.Empty, hidden.PageLabel);
        Assert.Equal(string.Empty, hidden.PageCountLabel);
        Assert.Equal(3, hidden.DisplayPageNumber);
        Assert.Equal(4, hidden.PageNumber);

        var page4Text = await PageTextAsync(built, 4);
        Assert.Contains("4:Hidden:/", page4Text);
    }

    /// <summary>A section with StartOnNewPage false changes state for later pages only.</summary>
    [Fact]
    public async Task Section_without_new_page_applies_from_the_next_page()
    {
        var contexts = new List<PdfReportBandContext>();
        var footer = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            contexts.Add(context);
            surface.DrawText($"{context.SectionTitle}:{context.PageLabel}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 80, margin: 10, footer: footer));
        layout.AddParagraph(Lines("A", 6), Style(10, 10));
        layout.AddSection(new PdfReportSection("Mid", startOnNewPage: false));
        layout.AddParagraph(Lines("B", 4), Style(10, 10));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(built, streamed);
        Assert.True(info.PageCount >= 2);
        Assert.Equal(string.Empty, contexts[0].SectionTitle);
        Assert.Equal("Mid", contexts[^1].SectionTitle);
        Assert.Contains("Mid:", await PageTextAsync(built, info.PageCount));
    }

    /// <summary>A closing block renders once after the final content and moves to a new page when it does not fit.</summary>
    [Fact]
    public async Task Closing_block_moves_to_a_new_page_and_keeps_footer_numbering()
    {
        var closing = new PdfReportClosingBlock(
            new PdfReportHeading("Summary totals", 2, Style(11, 14)),
            new PdfReportCallout(
                "Amount due: 42.00",
                new PdfReportTextStyle(Style(10, 12)),
                new PdfReportStyle(
                    PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8)),
                    PdfReportBorder.Uniform(0.5, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
                    PdfReportThickness.Uniform(5))));
        var options = Page(
            width: 240,
            height: 90,
            margin: 10,
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)))
            with
            {
                ClosingBlock = closing,
            };
        var layout = new PdfReportLayout(options);
        layout.AddParagraph(Lines("L", 6), Style(10, 10));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.DoesNotContain("Amount due", await PageTextAsync(built, 1));
        Assert.Contains("L6", await PageTextAsync(built, 1));
        var second = await PageTextAsync(built, 2);
        Assert.Contains("Summary totals", second);
        Assert.Contains("Amount due: 42.00", second);
        Assert.Contains("Page 2 of 2", second);
        Assert.Contains("Page 1 of 2", await PageTextAsync(built, 1));
        Assert.Equal(1, await CountAcrossPagesAsync(built, "Amount due"));
    }

    /// <summary>An empty report still emits one page with its closing block and bands.</summary>
    [Fact]
    public async Task Closing_block_renders_on_an_empty_report()
    {
        var options = Page(
            width: 240,
            height: 100,
            margin: 10,
            header: PdfReportBand.Text("Header", Style(8, 10)),
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)))
            with
            {
                ClosingBlock = new PdfReportClosingBlock(new PdfReportTextBlock("Thank you", Style(10, 12))),
            };
        var layout = new PdfReportLayout(options);

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(1, info.PageCount);
        Assert.Equal(built, streamed);
        var text = await PageTextAsync(built, 1);
        Assert.Contains("Header", text);
        Assert.Contains("Thank you", text);
        Assert.Contains("Page 1 of 1", text);
    }

    /// <summary>A report whose last content ends exactly at the page boundary moves its closing block to page two.</summary>
    [Fact]
    public async Task Closing_block_after_content_ending_exactly_at_the_page_boundary_flows_to_next_page()
    {
        var options = Page(
            width: 240,
            height: 90,
            margin: 10,
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10)))
            with
            {
                ClosingBlock = new PdfReportClosingBlock(new PdfReportCallout(
                    "Closing signature",
                    new PdfReportTextStyle(Style(10, 12)),
                    new PdfReportStyle(
                        PdfReportFill.Solid(PdfColor.FromRgb(0xF0, 0xF0, 0xF0)),
                        PdfReportBorder.Uniform(0.5, PdfColor.Black),
                        PdfReportThickness.Uniform(4)))),
            };
        var layout = new PdfReportLayout(options);
        layout.AddParagraph(Lines("L", 6), Style(10, 10));

        var built = Render(layout);
        var streamed = await RenderStreamAsync(layout);
        var info = await InspectAsync(built);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(built, streamed);
        Assert.Contains("L6", await PageTextAsync(built, 1));
        Assert.DoesNotContain("Closing signature", await PageTextAsync(built, 1));
        Assert.Contains("Closing signature", await PageTextAsync(built, 2));
        Assert.Contains("Page 2 of 2", await PageTextAsync(built, 2));
    }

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
