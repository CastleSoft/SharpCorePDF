using System.Globalization;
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

/// <summary>Tests of the paginated report flow layout: paragraphs, tables, bands and page numbers.</summary>
public sealed partial class PdfReportLayoutTests
{
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTextStyle Style(double size = 10, double leading = 10) => new(Helvetica, size, leading: leading);

    private static PdfReportParagraphOptions Paragraph(
        PdfReportParagraphBreakPolicy policy = PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans,
        double spaceAfter = 0d,
        PdfTextAlignment alignment = PdfTextAlignment.Left) =>
        new(alignment, spaceAfter, policy);

    private static PdfReportLayoutOptions Page(
        double width = 200,
        double height = 100,
        double margin = 10,
        PdfReportBand? header = null,
        PdfReportBand? footer = null,
        int? maxPages = null) =>
        new()
        {
            PageSize = PdfPageSize.FromPoints(width, height),
            Margins = PdfReportMargins.Uniform(margin),
            Header = header,
            Footer = footer,
            MaxPages = maxPages,
        };

    private static string Lines(string prefix, int count) =>
        string.Join("\n", Enumerable.Range(1, count).Select(index => $"{prefix}{index}"));

    private static async Task<PdfDocumentInfo> InspectAsync(byte[] bytes) =>
        await new PdfInspectorService(new PdfDocumentReader()).InspectAsync(
            new PdfByteArraySource(bytes, "report.pdf"),
            cancellationToken: Token);

    private static async Task<PdfReadResult<PdfTextBlock>> TextAsync(byte[] bytes, PageRange? range = null) =>
        await new PdfContentReaderService(new PdfPageContentReader()).ReadTextAsync(
            new PdfByteArraySource(bytes, "report.pdf"),
            range ?? PageRange.All,
            cancellationToken: Token);

    private static async Task<string> PageTextAsync(byte[] bytes, int pageNumber)
    {
        var result = await TextAsync(bytes, PageRange.Single(pageNumber));
        return Normalize(string.Join(" ", result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text)));
    }

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static byte[] Render(PdfReportLayout layout) =>
        layout.Render(PdfDocumentBuilder.Create()).ToArray();

    /// <summary>A paragraph taller than the page flows onto another page line by line, without caller coordinates.</summary>
    [Fact]
    public async Task Flows_a_paragraph_across_pages_and_reads_the_lines_back()
    {
        var layout = new PdfReportLayout(Page(height: 100, margin: 10));
        layout.AddParagraph(Lines("L", 10), Style(10, 10));

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(2, info.PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);

        Assert.Contains("L1", first);
        Assert.Contains("L8", first);
        Assert.DoesNotContain("L9", first);
        Assert.Contains("L9", second);
        Assert.Contains("L10", second);
    }

    /// <summary>Long text is wrapped by the layout in the content width instead of running off the page.</summary>
    [Fact]
    public async Task Wraps_a_long_paragraph_automatically()
    {
        var text = string.Join(" ", Enumerable.Repeat("alpha beta gamma delta", 10));
        var layout = new PdfReportLayout(Page(width: 120, height: 60, margin: 10));
        layout.AddParagraph(text, Style(10, 10));

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.True(info.PageCount > 1);
        var pages = new List<string>();
        for (var page = 1; page <= info.PageCount; page++)
        {
            pages.Add(await PageTextAsync(bytes, page));
        }

        var combined = Normalize(string.Join(" ", pages));
        Assert.Equal(10, CountOccurrences(combined, "alpha"));
        Assert.Equal(10, CountOccurrences(combined, "delta"));
    }

    /// <summary>A single first line left at the bottom of a page is moved with its paragraph to the next page.</summary>
    [Fact]
    public async Task Avoids_an_orphan_by_moving_the_paragraph()
    {
        var layout = new PdfReportLayout(Page(height: 60, margin: 10));
        layout.AddParagraph(Lines("H", 3), Style());
        layout.AddParagraph(Lines("P", 3), Style());

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("H3", first);
        Assert.DoesNotContain("P1", first);
        Assert.Contains("P1", second);
        Assert.Contains("P3", second);
    }

    /// <summary>A split paragraph leaves at least two lines on each page when the policy can arrange it.</summary>
    [Fact]
    public async Task Avoids_a_widow_by_moving_a_line_to_the_next_page()
    {
        var layout = new PdfReportLayout(Page(height: 60, margin: 10));
        layout.AddParagraph("H1", Style());
        layout.AddParagraph(Lines("P", 4), Style());

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("P1", first);
        Assert.Contains("P2", first);
        Assert.DoesNotContain("P3", first);
        Assert.Contains("P3", second);
        Assert.Contains("P4", second);
    }

    /// <summary>A paragraph taller than a page still avoids a one-line last page where it can.</summary>
    [Fact]
    public async Task Avoids_a_one_line_last_page_for_a_long_paragraph()
    {
        var layout = new PdfReportLayout(Page(height: 60, margin: 10));
        layout.AddParagraph(Lines("L", 9), Style());

        var bytes = Render(layout);

        Assert.Equal(3, (await InspectAsync(bytes)).PageCount);
        Assert.Contains("L4", await PageTextAsync(bytes, 1));
        Assert.DoesNotContain("L5", await PageTextAsync(bytes, 1));
        Assert.Contains("L5", await PageTextAsync(bytes, 2));
        Assert.Contains("L7", await PageTextAsync(bytes, 2));
        Assert.DoesNotContain("L8", await PageTextAsync(bytes, 2));
        Assert.Contains("L8", await PageTextAsync(bytes, 3));
        Assert.Contains("L9", await PageTextAsync(bytes, 3));
    }

    /// <summary>Allow lets a paragraph split with one line alone at the bottom or top.</summary>
    [Fact]
    public async Task Allow_policy_splits_without_moving_a_widow()
    {
        var layout = new PdfReportLayout(Page(height: 50, margin: 10));
        layout.AddParagraph("H1", Style());
        layout.AddParagraph(Lines("P", 3), Style(), Paragraph(PdfReportParagraphBreakPolicy.Allow));

        var bytes = Render(layout);

        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("H1", first);
        Assert.Contains("P1", first);
        Assert.Contains("P2", first);
        Assert.Contains("P3", second);
    }

    /// <summary>KeepTogether keeps a paragraph that fits on a page together and splits one taller than a page.</summary>
    [Fact]
    public async Task KeepTogether_moves_a_paragraph_and_splits_one_taller_than_a_page()
    {
        var layout = new PdfReportLayout(Page(height: 60, margin: 10));
        layout.AddParagraph("H1", Style());
        layout.AddParagraph(Lines("K", 4), Style(), Paragraph(PdfReportParagraphBreakPolicy.KeepTogether));

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        Assert.DoesNotContain("K1", await PageTextAsync(bytes, 1));
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("K1", second);
        Assert.Contains("K4", second);

        var longLayout = new PdfReportLayout(Page(height: 60, margin: 10));
        longLayout.AddParagraph(Lines("T", 9), Style(), Paragraph(PdfReportParagraphBreakPolicy.KeepTogether));
        var longBytes = Render(longLayout);
        Assert.Equal(3, (await InspectAsync(longBytes)).PageCount);
        Assert.Contains("T1", await PageTextAsync(longBytes, 1));
        Assert.Contains("T9", await PageTextAsync(longBytes, 3));
    }

    /// <summary>Spacing after a paragraph is respected when the next one is placed.</summary>
    [Fact]
    public async Task Space_after_pushes_the_next_paragraph_to_a_new_page_when_it_does_not_fit()
    {
        var layout = new PdfReportLayout(Page(height: 60, margin: 10));
        layout.AddParagraph("First", Style(), Paragraph(spaceAfter: 30));
        layout.AddParagraph("Second", Style());

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        Assert.Contains("First", await PageTextAsync(bytes, 1));
        Assert.Contains("Second", await PageTextAsync(bytes, 2));
    }

    /// <summary>Header and footer bands draw on every page and page numbering counts the report pages.</summary>
    [Fact]
    public async Task Repeats_header_footer_bands_and_writes_page_numbers()
    {
        var header = PdfReportBand.Text("Monthly statement", Style(10, 14));
        var footer = PdfReportBand.Text("Page {page} of {pages}", Style(10, 14), PdfReportBandAlignment.Center);
        var layout = new PdfReportLayout(Page(width: 300, height: 300, margin: 20, header, footer));
        layout.AddParagraph(Lines("L", 50), Style());

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(3, info.PageCount);

        for (var page = 1; page <= info.PageCount; page++)
        {
            var text = await PageTextAsync(bytes, page);
            Assert.Contains("Monthly statement", text);
            Assert.Contains($"Page {page} of {info.PageCount}", text);
        }
    }

    /// <summary>All three band alignments draw their text on the page.</summary>
    /// <param name="alignment">The alignment of the band text.</param>
    [Theory]
    [InlineData(PdfReportBandAlignment.Left)]
    [InlineData(PdfReportBandAlignment.Center)]
    [InlineData(PdfReportBandAlignment.Right)]
    public async Task Aligns_a_text_band_inside_the_content_width(PdfReportBandAlignment alignment)
    {
        var header = PdfReportBand.Text("Aligned", Style(12, 20), alignment);
        var layout = new PdfReportLayout(Page(width: 300, height: 200, margin: 20, header: header));

        var bytes = Render(layout);
        var result = await TextAsync(bytes, PageRange.Single(1));
        var block = Assert.Single(result.Items, item => item.Text.Contains("Aligned", StringComparison.Ordinal));

        if (alignment == PdfReportBandAlignment.Left)
        {
            Assert.InRange(block.BoundingBox.Left, 20d, 30d);
        }
        else if (alignment == PdfReportBandAlignment.Center)
        {
            Assert.InRange(block.BoundingBox.Left, 120d, 160d);
        }
        else
        {
            Assert.InRange(block.BoundingBox.Left, 230d, 265d);
        }
    }

    /// <summary>A band's height follows the style leading or the font metrics.</summary>
    [Fact]
    public void Band_height_follows_the_style()
    {
        Assert.Equal(20d, PdfReportBand.Text("x", Style(12, 20)).Height, 6);
        Assert.Equal(11.1d, PdfReportBand.Text("x", Style(12, 0)).Height, 6);
    }

    /// <summary>A custom band is handed the page geometry and numbers and can draw with them.</summary>
    [Fact]
    public async Task Custom_bands_receive_page_context_and_geometry()
    {
        var contexts = new List<PdfReportBandContext>();
        var header = PdfReportBand.Custom(12, (canvas, context) =>
        {
            contexts.Add(context);
            canvas.DrawText($"H {context.PageNumber}/{context.PageCount}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));
        layout.AddParagraph(Lines("L", 10), Style());

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        Assert.Equal(2, contexts.Count);
        Assert.Equal(1, contexts[0].PageNumber);
        Assert.Equal(2, contexts[0].PageCount);
        Assert.Equal(10d, contexts[0].Left, 6);
        Assert.Equal(10d, contexts[0].Top, 6);
        Assert.Equal(280d, contexts[0].Width, 6);
        Assert.Equal(12d, contexts[0].Height, 6);
        Assert.Equal(2, contexts[1].PageNumber);
        Assert.Contains("H 1/2", await PageTextAsync(bytes, 1));
        Assert.Contains("H 2/2", await PageTextAsync(bytes, 2));
    }

    /// <summary>An empty report still emits one page carrying its bands.</summary>
    [Fact]
    public async Task Emits_one_page_with_bands_when_the_report_has_no_content()
    {
        var layout = new PdfReportLayout(Page(
            header: PdfReportBand.Text("Empty header", Style(10, 12)),
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(10, 12))));

        var bytes = Render(layout);

        Assert.Equal(1, (await InspectAsync(bytes)).PageCount);
        var text = await PageTextAsync(bytes, 1);
        Assert.Contains("Empty header", text);
        Assert.Contains("Page 1 of 1", text);
    }

    /// <summary>The report appends its pages to a builder without losing fixed-position pages or metadata.</summary>
    [Fact]
    public async Task Appends_pages_to_the_builder_and_keeps_its_metadata_and_existing_pages()
    {
        var builder = PdfDocumentBuilder.Create()
            .WithMetadata(new PdfMetadata { Title = "Annual report" });
        builder.AddPage(PdfPageSize.A4, page => page.DrawText("Fixed cover", 72, 100, Helvetica, 12));

        var layout = new PdfReportLayout(Page(width: 300, height: 200, margin: 20));
        layout.AddParagraph("Flowed body", Style());
        var result = layout.Render(builder);

        Assert.Same(builder, result);
        var bytes = builder.ToArray();
        var info = await InspectAsync(bytes);
        Assert.Equal(2, info.PageCount);
        Assert.Equal("Annual report", info.Metadata.Title);
        Assert.Contains("Fixed cover", await PageTextAsync(bytes, 1));
        Assert.Contains("Flowed body", await PageTextAsync(bytes, 2));
    }

    /// <summary>
    /// The acceptance statement: a 1,000-page statement is built from one flowing text through the layout API with
    /// header, footer and page numbers, and the saved pages reopen with the expected text at the boundaries.
    /// </summary>
    [Fact]
    public async Task Builds_a_thousand_page_statement_through_the_layout_api()
    {
        var pageSize = PdfPageSize.FromPoints(595, 712);
        var header = PdfReportBand.Text("Monthly statement", Style(10, 14));
        var footer = PdfReportBand.Text("Page {page} of {pages}", Style(10, 14), PdfReportBandAlignment.Right);
        var options = new PdfReportLayoutOptions
        {
            PageSize = pageSize,
            Margins = PdfReportMargins.Uniform(48),
            Header = header,
            Footer = footer,
        };
        var statement = new StringBuilder();
        for (var line = 1; line <= 42_000; line++)
        {
            if (line > 1)
            {
                statement.Append('\n');
            }

            statement.Append(CultureInfo.InvariantCulture, $"Statement line {line:D5} | account 0000 | amount 123.45");
        }

        var layout = new PdfReportLayout(options);
        layout.AddParagraph(statement.ToString(), Style(10, 14));

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(1_000, info.PageCount);
        Assert.Equal(pageSize, info.Pages[0].Size);
        Assert.Contains("Monthly statement", await PageTextAsync(bytes, 1));
        Assert.Contains("Statement line 00001", await PageTextAsync(bytes, 1));
        Assert.Contains("Page 1 of 1000", await PageTextAsync(bytes, 1));
        Assert.DoesNotContain("Statement line 00043", await PageTextAsync(bytes, 1));
        Assert.Contains("Statement line 20959", await PageTextAsync(bytes, 500));
        Assert.Contains("Page 500 of 1000", await PageTextAsync(bytes, 500));
        Assert.Contains("Statement line 41959", await PageTextAsync(bytes, 1000));
        Assert.Contains("Statement line 42000", await PageTextAsync(bytes, 1000));
        Assert.Contains("Page 1000 of 1000", await PageTextAsync(bytes, 1000));
    }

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
}
