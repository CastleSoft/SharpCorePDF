using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Lists, boxes, figures, summaries, rules, footnotes and columns flow tests.</summary>
public sealed partial class PdfReportFlowTests
{
    [Fact]
    public async Task Lists_render_ordered_unordered_and_nested_markers_with_hanging_indent()
    {
        var body = Rich(10, 13);
        var nested = new PdfReportListOptions(PdfReportListKind.Bullet, bulletGlyph: "-", indentPerLevel: 14, loose: true, looseItemSpacing: 3);
        var unordered = nested;
        var items = new[]
        {
            new PdfReportListItem(
                [PdfReportInline.Text("first item with enough words to wrap onto more than one line in the narrow content width", body)],
                children:
                [
                    PdfReportListItem.Text("nested one", body, childOptions: unordered),
                    PdfReportListItem.Text("nested two", body, childOptions: unordered),
                ],
                childOptions: nested),
            PdfReportListItem.Text("second item", body),
            PdfReportListItem.Text("third item", body, childOptions: null, paragraphOptions: new PdfReportParagraphOptions(PdfTextAlignment.Left, spaceAfter: 2)),
        };
        var layout = new PdfReportLayout(Page(width: 220, height: 220));
        layout.AddList(items, new PdfReportListOptions(PdfReportListKind.Numeric, loose: false));

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);
        var builderText = string.Join(" ", await AllPageTextsAsync(builder));
        var streamingText = string.Join(" ", await AllPageTextsAsync(streaming));

        Assert.Equal(builderText, streamingText);
        Assert.Contains("1.", builderText);
        Assert.Contains("first item", builderText);
        Assert.Contains("2.", builderText);
        Assert.Contains("second item", builderText);
        Assert.Contains("3.", builderText);
        Assert.Contains("-", builderText);
        Assert.Contains("nested one", builderText);
        Assert.Contains("nested two", builderText);
    }

    [Theory]
    [InlineData(PdfReportListKind.LowerAlpha, "a.")]
    [InlineData(PdfReportListKind.UpperAlpha, "A.")]
    [InlineData(PdfReportListKind.LowerRoman, "i.")]
    [InlineData(PdfReportListKind.UpperRoman, "I.")]
    [InlineData(PdfReportListKind.Numeric, "1.")]
    [InlineData(PdfReportListKind.Bullet, "\u2022")]
    public async Task List_marker_styles_are_extracted(PdfReportListKind kind, string expectedMarker)
    {
        var layout = new PdfReportLayout(Page(width: 220, height: 140));
        layout.AddList(
            [PdfReportListItem.Text("alpha", Rich(10, 13)), PdfReportListItem.Text("beta", Rich(10, 13))],
            new PdfReportListOptions(kind));

        var bytes = RenderBuilder(layout);
        var text = string.Join(" ", await AllPageTextsAsync(bytes));
        Assert.Contains(expectedMarker, text);
        Assert.Contains("alpha", text);
        Assert.Contains("beta", text);
    }

    [Fact]
    public async Task Lists_flow_across_pages_and_columns()
    {
        var items = Enumerable.Range(1, 60)
            .Select(index => PdfReportListItem.Text($"list item {index} that is long enough to wrap across a couple of lines in a narrow column", Rich(10, 13)))
            .ToArray();
        var columns = new PdfReportColumns(2, gap: 12, PdfReportColumnFill.Balanced)
            .AddList(items, new PdfReportListOptions(PdfReportListKind.Numeric));
        var layout = new PdfReportLayout(Page(width: 420, height: 220));
        layout.AddColumns(columns);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);
        var builderPages = await AllPageTextsAsync(builder);
        var streamingPages = await AllPageTextsAsync(streaming);

        Assert.Equal(builderPages, streamingPages);
        Assert.True(builderPages.Length >= 2);
        var all = string.Join(" ", builderPages);
        Assert.Contains("list", all);
        Assert.Contains("item", all);
        Assert.Contains("60", all);
    }

    [Fact]
    public async Task Callout_quote_summary_rule_and_captioned_figure_render_in_both_backends()
    {
        var body = Rich(10, 13);
        var bold = Rich(10, 13, face: PdfTypeface.Standard(StandardFont.HelveticaBold));
        var layout = new PdfReportLayout(Page(width: 280, height: 400));
        layout
            .AddCallout("Notice", "Please review the attached terms carefully before signing the agreement.", body)
            .AddBlockQuote("A quoted sentence that should wrap across the content width and remain readable.", Rich(10, 14))
            .AddFigure(SampleImage(30, 16), "Figure 1: sample chart", Rich(9, 12), new PdfReportFigureOptions { Anchor = "fig-1" })
            .AddSummaryPanel(
                "Account summary",
                [new PdfReportSummaryField("Customer", "Ada Lovelace"), new PdfReportSummaryField("Balance due", "1 234,56 EUR")],
                bold,
                body)
            .AddHorizontalRule()
            .AddParagraph("After the rule", Style(10, 13));

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);
        var builderPages = await AllPageTextsAsync(builder);
        var streamingPages = await AllPageTextsAsync(streaming);

        Assert.Equal(builderPages, streamingPages);
        var text = string.Join(" ", builderPages);
        Assert.Contains("Notice", text);
        Assert.Contains("review the attached terms", text);
        Assert.Contains("quoted sentence", text);
        Assert.Contains("Figure 1: sample chart", text);
        Assert.Contains("Account summary", text);
        Assert.Contains("Ada Lovelace", text);
        Assert.Contains("1 234,56 EUR", text);
        Assert.Contains("After the rule", text);
    }

    [Fact]
    public async Task Long_callout_and_summary_split_with_box_frames_across_pages()
    {
        var body = Rich(10, 13);
        var longText = string.Join(" ", Enumerable.Range(1, 80).Select(index => $"callout line {index}"));
        var fields = Enumerable.Range(1, 30)
            .Select(index => new PdfReportSummaryField($"Field {index}", $"Value {index} with some extra text"))
            .ToArray();
        var layout = new PdfReportLayout(Page(width: 240, height: 180));
        layout
            .AddCallout("Long notice", longText, body)
            .AddSummaryPanel(null, fields, body, body);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);
        var builderPages = await AllPageTextsAsync(builder);
        var streamingPages = await AllPageTextsAsync(streaming);

        Assert.Equal(builderPages, streamingPages);
        Assert.True(builderPages.Length >= 3);
        Assert.Contains("callout line 80", string.Join(" ", builderPages));
        Assert.Contains("Value 30", string.Join(" ", builderPages));
    }

    [Fact]
    public async Task Footnotes_number_per_page_and_draw_a_separator_in_both_backends()
    {
        var body = Rich(10, 13);
        var layout = new PdfReportLayout(Page(width: 220, height: 150));
        layout.AddRichParagraph(
        [
            PdfReportInline.Text("First paragraph with a footnote", body),
            PdfReportInline.Footnote("First footnote body text on page one.", body),
        ]);
        layout.AddParagraph(string.Join(" ", Enumerable.Range(1, 40).Select(index => $"filler {index}")), Style(10, 13));
        layout.AddRichParagraph(
        [
            PdfReportInline.Text("Second page paragraph with another footnote", body),
            PdfReportInline.Footnote("Second footnote body text on page two.", body),
        ]);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout, StreamingOptions(mode: PdfReportStreamingMode.SinglePass));
        var builderPages = await AllPageTextsAsync(builder);
        var streamingPages = await AllPageTextsAsync(streaming);

        Assert.Equal(builderPages, streamingPages);
        Assert.True(builderPages.Length >= 2);
        Assert.Contains("First footnote body text on page one.", builderPages[0]);
        Assert.Contains("1. First footnote body text on page one.", builderPages[0]);
        Assert.DoesNotContain("Second footnote body text on page two.", builderPages[0]);
        Assert.Contains("Second footnote body text on page two.", string.Join(" ", builderPages.Skip(1)));
        Assert.Contains("1. Second footnote body text on page two.", string.Join(" ", builderPages.Skip(1)));
    }

    [Fact]
    public async Task Two_column_sections_fill_sequentially_and_balance()
    {
        var paragraphs = string.Join(" ", Enumerable.Repeat("column text words flowing through narrow columns", 10));
        var tableColumns = new PdfReportTableColumn[] { new("Key", 1), new("Value", 1) };
        var tableRows = new string?[][] { new[] { "Table", "inside columns" }, new[] { "Row", "two" } };
        var sequential = new PdfReportColumns(2, gap: 12, PdfReportColumnFill.Sequential)
            .AddParagraph(paragraphs, Style(10, 13))
            .AddTable(
                new PdfReportTable(tableColumns, tableRows),
                new PdfReportTableOptions(Style(10, 13), Style(10, 13), cellPadding: 2));
        var balanced = new PdfReportColumns(2, gap: 12, PdfReportColumnFill.Balanced)
            .AddParagraph("One two three four five six seven eight nine ten eleven twelve", Style(10, 13));
        var layout = new PdfReportLayout(Page(width: 360, height: 220));
        layout.AddColumns(sequential).AddHorizontalRule().AddColumns(balanced);

        var builder = RenderBuilder(layout);
        var streaming = await RenderStreamAsync(layout);
        Assert.Equal(await AllPageTextsAsync(builder), await AllPageTextsAsync(streaming));
        var text = string.Join(" ", await AllPageTextsAsync(builder));
        Assert.Contains("column text words", text);
        Assert.Contains("inside columns", text);
        Assert.Contains("twelve", text);
    }

    [Fact]
    public async Task Footnote_in_column_section_is_refused_before_streaming_touches_destination()
    {
        var columns = new PdfReportColumns(2, gap: 8)
            .AddRichParagraph(
                [PdfReportInline.Text("inside", Rich(10, 13)), PdfReportInline.Footnote("note", Rich(9, 12))]);
        var layout = new PdfReportLayout(Page());
        layout.AddColumns(columns);

        using var destination = new MemoryStream();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(), Token));
        Assert.Contains("column", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, destination.Length);
    }
}
