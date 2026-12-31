using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Geometry, keep-with-next, orphan/widow and column balance tests.</summary>
public sealed partial class PdfReportFlowTests
{
    private static (IReadOnlyList<PdfReportPlannedPage> Pages, IReadOnlyList<PdfReportOutlineEntry> Outline) Plan(PdfReportLayout layout)
    {
        var planner = new PdfReportPlanner(layout.Elements.Count == 0 ? new PdfReportLayoutOptions() : GetOptions(layout));
        var collector = new PdfReportCollectingTarget();
        planner.PlanTo(layout.Elements, collector);
        return (collector.Pages, collector.Outline);
    }

    private static PdfReportLayoutOptions GetOptions(PdfReportLayout layout) =>
        (PdfReportLayoutOptions)typeof(PdfReportLayout)
            .GetField("options", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(layout)!;

    [Fact]
    public void Balanced_columns_distribute_lines_across_both_columns_while_sequential_fills_the_first()
    {
        const float Width = 300f;
        const float Height = 300f;
        var options = Page(width: Width, height: Height, margin: 20);
        var words = "alpha beta gamma delta epsilon zeta eta theta iota kappa";

        var sequentialLayout = new PdfReportLayout(options);
        sequentialLayout.AddColumns(
            new PdfReportColumns(2, gap: 20, PdfReportColumnFill.Sequential)
                .AddRichParagraph([PdfReportInline.Text(words, Rich(10, 12))]));
        var balancedLayout = new PdfReportLayout(options);
        balancedLayout.AddColumns(
            new PdfReportColumns(2, gap: 20, PdfReportColumnFill.Balanced)
                .AddRichParagraph([PdfReportInline.Text(words, Rich(10, 12))]));

        var sequential = Plan(sequentialLayout).Pages[0].Operations.OfType<PdfReportStyledTextOperation>().ToArray();
        var balanced = Plan(balancedLayout).Pages[0].Operations.OfType<PdfReportStyledTextOperation>().ToArray();
        var rightColumnLeft = 20 + ((Width - 40 - 20) / 2d) + 20;

        Assert.NotEmpty(sequential);
        Assert.All(sequential, operation => Assert.True(operation.X < rightColumnLeft, $"{operation.Text} at {operation.X} should be in the first column"));
        Assert.Contains(balanced, operation => operation.X >= rightColumnLeft - 0.01d);
        Assert.Contains(balanced, operation => operation.X < rightColumnLeft - 0.01d);

        var leftLines = balanced.Where(operation => operation.X < rightColumnLeft - 0.01d).Select(operation => Math.Round(operation.Y, 3)).Distinct().Count();
        var rightLines = balanced.Where(operation => operation.X >= rightColumnLeft - 0.01d).Select(operation => Math.Round(operation.Y, 3)).Distinct().Count();
        Assert.InRange(Math.Abs(leftLines - rightLines), 0, 1);
    }

    [Fact]
    public void Columns_spill_to_the_next_page_and_following_content_starts_below_the_tallest_column()
    {
        var options = Page(width: 240, height: 140, margin: 12);
        var longText = string.Join(" ", Enumerable.Repeat("spill words across columns and pages", 20));
        var layout = new PdfReportLayout(options);
        layout.AddColumns(
            new PdfReportColumns(2, gap: 10)
                .AddRichParagraph([PdfReportInline.Text(longText, Rich(10, 12))]))
            .AddRichParagraph([PdfReportInline.Text("After columns", Rich(10, 12))]);

        var pages = Plan(layout).Pages;
        Assert.True(pages.Count >= 2);
        var after = pages.SelectMany((page, index) => page.Operations.OfType<PdfReportStyledTextOperation>().Select(operation => (Page: index + 1, operation)))
            .Single(item => item.operation.Text == "After");
        Assert.True(after.Page >= 2);
    }

    [Fact]
    public void Rich_paragraph_orphans_and_widows_leave_at_least_two_lines_on_each_page()
    {
        var options = Page(width: 180, height: 110, margin: 10);
        var words = string.Join(" ", Enumerable.Range(1, 60).Select(index => $"word{index}"));
        var paragraphLayout = new PdfReportLayout(options);
        paragraphLayout.AddRichParagraph(
            [PdfReportInline.Text(words, Rich(10, 12))],
            new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans));

        var pages = Plan(paragraphLayout).Pages;
        Assert.True(pages.Count >= 2);

        foreach (var page in pages)
        {
            var lineBaselines = page.Operations.OfType<PdfReportStyledTextOperation>()
                .Select(operation => Math.Round(operation.Y, 3))
                .Distinct()
                .Count();
            Assert.True(lineBaselines >= 2, $"page has {lineBaselines} line(s)");
        }
    }

    [Fact]
    public void Keep_together_rich_paragraph_moves_whole_to_the_next_page()
    {
        var options = Page(width: 180, height: 120, margin: 10);
        var layout = new PdfReportLayout(options);
        layout.AddParagraph(string.Join("\n", Enumerable.Range(1, 5).Select(index => $"filler {index}")), Style(10, 12));
        layout.AddRichParagraph(
            [PdfReportInline.Text("keep this paragraph together on one page with three lines of words that wrap", Rich(10, 12))],
            new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether));

        var pages = Plan(layout).Pages;
        var paragraphPages = pages
            .Select((page, index) => (Page: index + 1, Lines: page.Operations.OfType<PdfReportStyledTextOperation>().Count(op => op.Text.Contains("keep", StringComparison.Ordinal) || op.Text.Contains("together", StringComparison.Ordinal) || op.Text.Contains("paragraph", StringComparison.Ordinal))))
            .Where(item => item.Lines > 0)
            .ToArray();
        Assert.Single(paragraphPages);
    }

    [Fact]
    public async Task Heading_keeps_with_next_paragraph_and_moves_when_only_heading_fits()
    {
        var options = Page(width: 220, height: 120, margin: 10);
        var layout = new PdfReportLayout(options);
        layout
            .AddParagraph(string.Join("\n", Enumerable.Range(1, 7).Select(index => $"line {index}")), Style(10, 12))
            .AddHeading("Kept heading", Style(11, 14), anchor: "kept")
            .AddParagraph("paragraph that must stay with the heading", Style(10, 12));

        var builderPages = await AllPageTextsAsync(RenderBuilder(layout));
        var headingPage = Array.FindIndex(builderPages, text => text.Contains("Kept heading", StringComparison.Ordinal));
        Assert.True(headingPage >= 0);
        Assert.Contains("paragraph that must stay", builderPages[headingPage]);
    }
}
