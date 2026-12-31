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

}
