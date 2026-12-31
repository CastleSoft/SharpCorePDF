using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Edge-case parity tests of the streaming paragraph walker, bands and ranges.</summary>
public sealed partial class PdfReportStreamingTests
{
    /// <summary>
    /// The lazy paragraph walker matches PdfTextLayouter line for line, including line endings,
    /// collapsed spaces, blank paragraphs, justification and oversized words.
    /// </summary>
    [Fact]
    public void Paragraph_walker_matches_text_layouter_for_edge_cases()
    {
        var style = Style(10, 12);
        var texts = new[]
        {
            string.Empty,
            "single",
            "trailing\n",
            "crlf\r\nand\rcarriage",
            "  leading   middle    trailing  ",
            "first\n\nblank above",
            new string('W', 42) + " tail",
            "supercalifragilisticexpialidocious",
            "one two three four five six seven eight nine ten eleven twelve",
            new string('x', 25) + " next " + new string('y', 18) + " end",
        };
        var alignments = new[]
        {
            PdfTextAlignment.Left,
            PdfTextAlignment.Center,
            PdfTextAlignment.Right,
            PdfTextAlignment.Justify,
        };
        var walker = new PdfReportParagraphWalker();

        foreach (var alignment in alignments)
        {
            foreach (var text in texts)
            {
                var options = new PdfTextLayoutOptions(60d, alignment, breakWords: true);
                var expected = PdfTextLayouter.Layout(text, style, options);
                walker.Reset(text, style, alignment, 60d, expected.LineHeight);

                Assert.Equal(expected.LineCount, walker.CountLines());
                walker.Reset(text, style, alignment, 60d, expected.LineHeight);
                var index = 0;

                while (walker.NextLine())
                {
                    var actual = walker.BuildLine();
                    var wanted = expected.Lines[index++];
                    Assert.Equal(wanted.Text, actual.Text);
                    Assert.Equal(wanted.Start, actual.Start);
                    Assert.Equal(wanted.Width, actual.Width);
                    Assert.Equal(wanted.Baseline, actual.Baseline);
                    Assert.Equal(wanted.Runs.Count, actual.Runs.Count);

                    for (var run = 0; run < wanted.Runs.Count; run++)
                    {
                        Assert.Equal(wanted.Runs[run].Text, actual.Runs[run].Text);
                        Assert.Equal(wanted.Runs[run].Start, actual.Runs[run].Start);
                        Assert.Equal(wanted.Runs[run].Width, actual.Runs[run].Width);
                    }
                }

                Assert.Equal(expected.LineCount, index);
            }
        }
    }

    /// <summary>Edge-case paragraphs and long band templates stream byte-identically to the builder.</summary>
    [Fact]
    public async Task Edge_case_paragraphs_and_band_templates_stream_identically_to_the_builder()
    {
        var text = "alpha\r\n\r\ndeliberately   spaced  words\n" +
            new string('Z', 40) + " tail\n\nfinal justified line with enough words to wrap across the box";
        var layout = new PdfReportLayout(Page(
            width: 400,
            height: 120,
            margin: 10,
            header: PdfReportBand.Text("Header with   spaces", Style(10, 12), PdfReportBandAlignment.Center),
            footer: PdfReportBand.Text(new string('B', 60), Style(6, 10), PdfReportBandAlignment.Right)));
        layout.AddParagraph(text, Style(10, 12), Paragraph(PdfReportParagraphBreakPolicy.Allow, alignment: PdfTextAlignment.Justify));

        var streamed = await RenderStreamAsync(layout);
        var built = RenderBuilder(layout);
        var info = await InspectAsync(streamed);

        Assert.Equal(built, streamed);
        Assert.True(info.PageCount > 0);
        Assert.Contains("final", await PageTextAsync(streamed, info.PageCount));
    }

    /// <summary>A band template over the small stack buffer still streams byte-identically to the builder.</summary>
    [Fact]
    public async Task Long_band_template_uses_the_fallback_and_matches_the_builder()
    {
        var header = PdfReportBand.Text(new string('H', 450) + " {page} of {pages}", Style(6, 8));
        var layout = new PdfReportLayout(Page(width: 2400, height: 120, margin: 10, header: header));
        layout.AddParagraph("Body", Style(10, 12));

        var streamed = await RenderStreamAsync(layout);
        var built = RenderBuilder(layout);

        Assert.Equal(built, streamed);
        Assert.Contains("Body", await PageTextAsync(streamed, 1));
    }

    /// <summary>Wide or broken band text is refused by streaming with the same exception types as the builder.</summary>
    [Fact]
    public async Task Too_wide_band_text_is_refused_by_streaming()
    {
        var tooWide = new PdfReportLayout(Page(
            width: 100,
            height: 100,
            margin: 10,
            header: PdfReportBand.Text("This header is much wider than the page content width allows", Style(12, 14))));
        tooWide.AddParagraph("Body", Style(10, 12));
        using var wideDestination = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentException>(() => tooWide.RenderAsync(wideDestination, StreamingOptions(), Token));
        Assert.Equal(0, wideDestination.Length);

        var wordTooWide = new PdfReportLayout(Page(
            width: 40,
            height: 100,
            margin: 10,
            header: PdfReportBand.Text("Unbreakableword", Style(12, 14))));
        wordTooWide.AddParagraph("Body", Style(10, 12));
        using var wordDestination = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentException>(() => wordTooWide.RenderAsync(wordDestination, StreamingOptions(), Token));
        Assert.Equal(0, wordDestination.Length);

        var longTemplate = new PdfReportLayout(Page(
            width: 100,
            height: 100,
            margin: 10,
            header: PdfReportBand.Text(new string('T', 450) + " {page}", Style(12, 14))));
        longTemplate.AddParagraph("Body", Style(10, 12));
        using var longDestination = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentException>(() => longTemplate.RenderAsync(longDestination, StreamingOptions(), Token));
        Assert.Equal(0, longDestination.Length);
    }

    /// <summary>A character wider than the content area is refused while laying out a streamed paragraph.</summary>
    [Fact]
    public async Task Character_wider_than_the_content_area_fails_predictably()
    {
        var layout = new PdfReportLayout(Page(width: 12, height: 80, margin: 5));
        layout.AddParagraph(new string('W', 4), Style(10, 10));
        using var destination = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentException>(() => layout.RenderAsync(destination, StreamingOptions(), Token));
        Assert.Equal(0, destination.Length);
    }

    /// <summary>The 1.13.0 builder reports keep their exact bytes after the streaming work.</summary>
    [Fact]
    public void Existing_builder_reports_keep_their_byte_hashes()
    {
        var authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            Producer = "SharpCorePDF 1.13.0",
        };
        var style = Style(10, 10);
        var paragraphBands = new PdfReportLayout(Page(
            width: 300,
            height: 200,
            margin: 20,
            header: PdfReportBand.Text("Monthly statement", style),
            footer: PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Center)));
        paragraphBands.AddParagraph(Lines("L", 120), style);

        var table = new PdfReportTable(
            [new PdfReportTableColumn("Item", 2), new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right)],
            Enumerable.Range(1, 60).Select(index => new string?[] { $"Item {index}", $"{index}.00" }));
        var tableLayout = new PdfReportLayout(Page(
            width: 300,
            height: 180,
            margin: 20,
            footer: PdfReportBand.Text("Page {page} of {pages}", style)));
        tableLayout
            .AddParagraph("Heading\nsecond line", style)
            .AddTable(table, new PdfReportTableOptions(style, style, cellPadding: 3));

        var embedded = PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));
        var embeddedStyle = new PdfTextStyle(embedded, 9, leading: 11);
        var bigRow = new PdfReportTable(
            [new PdfReportTableColumn("A", 1), new PdfReportTableColumn("B", 1)],
            [new string?[] { Lines("A", 80), Lines("B", 40) }]);
        var splitRow = new PdfReportLayout(Page(width: 220, height: 120, margin: 10));
        splitRow.AddTable(
            bigRow,
            new PdfReportTableOptions(embeddedStyle, embeddedStyle, cellPadding: 2, rowBreakPolicy: PdfReportRowBreakPolicy.AllowSplit));

        var customBand = new PdfReportLayout(Page(
            width: 200,
            height: 100,
            header: PdfReportBand.CustomSurface(12, (surface, context) =>
                surface.DrawText($"H {context.PageNumber}/{context.PageCount}", context.Left, context.Top + 8, Helvetica, 8))));

        Assert.Equal(
            "A52B2D4D086CD30AD2FAFE1F70E47B154B12034FDB17ABF680FF8F8AA90C2E1A",
            Sha256(paragraphBands.Render(PdfDocumentBuilder.Create(authoring)).ToArray()));
        Assert.Equal(
            "F7F602E119E49FA96D33E5F8B15A040A3FDB5F082F6FB766BE0D3E35C27CA116",
            Sha256(tableLayout.Render(PdfDocumentBuilder.Create(authoring)).ToArray()));
        Assert.Equal(
            "28E266EB977E0CF6B419D909D00269FA6A9334AE9652252DE86B458BB0C3D101",
            Sha256(splitRow.Render(PdfDocumentBuilder.Create(authoring)).ToArray()));
        Assert.Equal(
            "96C8383422D7E1BB05D81A7BF657D9BB2C5DAC7D058A5E10EA0E85CD4FF3499A",
            Sha256(customBand.Render(PdfDocumentBuilder.Create(authoring)).ToArray()));
    }

    /// <summary>An existing writer already at its page limit refuses a report before any page is started.</summary>
    [Fact]
    public async Task Writer_already_at_its_page_limit_refuses_the_report_before_emission()
    {
        var layout = StatementLayout("{page}");
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, WriterOptions(maxPages: 1));
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Existing page", 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderToWriterAsync(writer, StreamingOptions(), Token));

        Assert.Contains("MaxPages", error.Message);
        await writer.CompleteAsync(Token);
        Assert.Equal(1, (await InspectAsync(destination.ToArray())).PageCount);
    }

    /// <summary>An existing writer whose resources already pass the report limit is refused before emission.</summary>
    [Fact]
    public async Task Writer_with_existing_resources_past_the_limit_refuses_the_report()
    {
        var layout = StatementLayout("{page}");
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, WriterOptions());
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Existing page", 72, 72, Helvetica, 12);
        page.DrawText("Second resource", 72, 90, Courier, 12);
        await writer.CompletePageAsync(Token);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderToWriterAsync(writer, StreamingOptions(maxResources: 1), Token));

        Assert.Contains("more than the MaxResources limit", error.Message);
        await writer.CompleteAsync(Token);
        Assert.Equal(1, (await InspectAsync(destination.ToArray())).PageCount);
    }
}
