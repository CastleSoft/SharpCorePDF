using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Tests of the simple table flow profile: repeating headers, long cells and row break policies.</summary>
public sealed partial class PdfReportLayoutTests
{
    private static PdfReportTableOptions TableOptions(
        PdfReportRowBreakPolicy policy = PdfReportRowBreakPolicy.KeepTogether,
        bool repeatHeader = true,
        double padding = 2d,
        double spaceAfter = 0d) =>
        new(Style(8, 10), Style(8, 10), padding, repeatHeader, policy, spaceAfter);

    private static string[] RowRange(int first, int last) =>
        Enumerable.Range(first, last - first + 1).Select(index => $"R{index:D2}").ToArray();

    /// <summary>A table spanning pages repeats its header row and writes the page numbers in its footer.</summary>
    [Fact]
    public async Task Repeats_the_table_header_and_writes_page_numbers_across_pages()
    {
        var rows = Enumerable.Range(1, 20)
            .Select(index => new string?[] { $"R{index:D2}", $"Item {index}", $"{index}.00" })
            .ToList();
        var table = new PdfReportTable(
            [
                new("Code", 1),
                new("Item", 2),
                new("Amount", 1, PdfTextAlignment.Right),
            ],
            rows);
        var footer = PdfReportBand.Text("Page {page} of {pages}", Style(8, 10), PdfReportBandAlignment.Center);
        var layout = new PdfReportLayout(Page(width: 300, height: 200, margin: 10, footer: footer));
        layout.AddTable(table, TableOptions());

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(2, info.PageCount);

        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Equal(1, CountOccurrences(first, "Code"));
        Assert.Equal(1, CountOccurrences(second, "Code"));
        Assert.Contains("Item", first);
        Assert.Contains("Amount", first);
        Assert.Contains("Item", second);
        Assert.Contains("Amount", second);
        Assert.Contains("R01", first);
        Assert.Contains("R11", first);
        Assert.DoesNotContain("R12", first);
        Assert.Contains("R12", second);
        Assert.Contains("R20", second);
        Assert.Contains("Page 1 of 2", first);
        Assert.Contains("Page 2 of 2", second);
    }

    /// <summary>Without repeating, the header row is drawn only where the table begins.</summary>
    [Fact]
    public async Task Can_omit_the_repeated_table_header()
    {
        var rows = Enumerable.Range(1, 20).Select(index => new string?[] { $"R{index:D2}", "Item" }).ToList();
        var table = new PdfReportTable([new("Code", 1), new("Item", 1)], rows);
        var layout = new PdfReportLayout(Page(width: 300, height: 200, margin: 10));
        layout.AddTable(table, TableOptions(repeatHeader: false));

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        Assert.Equal(1, CountOccurrences(await PageTextAsync(bytes, 1), "Code"));
        Assert.Equal(0, CountOccurrences(await PageTextAsync(bytes, 2), "Code"));
        Assert.Contains("R20", await PageTextAsync(bytes, 2));
    }

    /// <summary>A long cell wraps inside its column and grows its row, pushing later rows to the next page.</summary>
    [Fact]
    public async Task Wraps_a_long_cell_inside_its_column()
    {
        var notes = string.Join(" ", Enumerable.Repeat("detail", 45));
        var table = new PdfReportTable(
            [new("Name", 1), new("Notes", 3)],
            [
                new string?[] { "A", notes },
                ["B", "short"],
            ]);
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10));
        layout.AddTable(table, TableOptions());

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(2, info.PageCount);
        var first = await PageTextAsync(bytes, 1);
        Assert.Contains("detail", first);
        Assert.Contains("A", first);
        Assert.DoesNotContain("B", first);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("Name", second);
        Assert.Contains("B", second);
        Assert.Contains("short", second);
    }

    /// <summary>Null and empty cells are empty cells, not refused rows, and still take their row's height.</summary>
    [Fact]
    public async Task Render_empty_and_null_cells_without_dropping_the_row()
    {
        var table = new PdfReportTable(
            [new("Code", 1), new("Notes", 2)],
            [
                new string?[] { "R01", null },
                new string?[] { "R02", string.Empty },
                ["", "Only note"],
            ]);
        var layout = new PdfReportLayout(Page(width: 300, height: 300, margin: 10));
        layout.AddTable(table, TableOptions());

        var bytes = Render(layout);
        Assert.Equal(1, (await InspectAsync(bytes)).PageCount);
        var text = await PageTextAsync(bytes, 1);
        Assert.Contains("R01", text);
        Assert.Contains("R02", text);
        Assert.Contains("Only note", text);
    }

    /// <summary>A table with no body rows still draws its header row once.</summary>
    [Fact]
    public async Task Writes_a_header_for_a_table_without_rows()
    {
        var table = new PdfReportTable([new("Only header")], []);
        var layout = new PdfReportLayout(Page(width: 300, height: 200, margin: 20));
        layout.AddTable(table, TableOptions());

        var bytes = Render(layout);

        Assert.Equal(1, (await InspectAsync(bytes)).PageCount);
        Assert.Contains("Only header", await PageTextAsync(bytes, 1));
    }

    /// <summary>A row that fits a page but not the space left moves whole to the next page under KeepTogether.</summary>
    [Fact]
    public async Task Moves_a_row_whole_to_the_next_page_under_keep_together()
    {
        var rows = RowRange(1, 5).Select(code => new string?[] { code, "cell" }).ToList();
        var table = new PdfReportTable([new("Code", 1), new("Cell", 1)], rows);
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.KeepTogether));

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("R01", first);
        Assert.Contains("R04", first);
        Assert.DoesNotContain("R05", first);
        Assert.Contains("Code", second);
        Assert.Contains("R05", second);
    }

    /// <summary>AllowSplit still moves a row that fits a page whole; it only splits a row taller than a page.</summary>
    [Fact]
    public async Task Allow_split_moves_a_fitting_row_whole()
    {
        var rows = RowRange(1, 5).Select(code => new string?[] { code, "cell" }).ToList();
        var table = new PdfReportTable([new("Code", 1), new("Cell", 1)], rows);
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.AllowSplit));

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("R04", first);
        Assert.DoesNotContain("R05", first);
        Assert.Contains("R05", second);
    }

    /// <summary>A row taller than a page is refused under KeepTogether rather than clipped or silently split.</summary>
    [Fact]
    public void Refuses_an_unbreakable_row_taller_than_a_page()
    {
        var table = new PdfReportTable([new("Only")], [new string?[] { Lines("X", 10) }]);
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.KeepTogether));

        var thrown = Assert.Throws<InvalidOperationException>(() => Render(layout));

        Assert.Contains("AllowSplit", thrown.Message);
        Assert.Contains("Table row 1", thrown.Message);
    }

    /// <summary>A later row taller than a page is refused under KeepTogether after a normal first row.</summary>
    [Fact]
    public void Refuses_a_later_unbreakable_row_taller_than_a_page()
    {
        var table = new PdfReportTable(
            [new("Only")],
            [
                ["First"],
                new string?[] { Lines("X", 10) },
            ]);
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.KeepTogether));

        var thrown = Assert.Throws<InvalidOperationException>(() => Render(layout));

        Assert.Contains("AllowSplit", thrown.Message);
        Assert.Contains("Table row 2", thrown.Message);
    }

    /// <summary>AllowSplit splits a tall row across pages by whole lines and repeats the header on each page.</summary>
    [Fact]
    public async Task Splits_a_row_taller_than_a_page_and_repeats_the_header()
    {
        var table = new PdfReportTable([new("SplitHeader")], [new string?[] { Lines("RowLine", 25) }]);
        var layout = new PdfReportLayout(Page(width: 300, height: 150, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.AllowSplit));

        var bytes = Render(layout);
        var info = await InspectAsync(bytes);

        Assert.Equal(3, info.PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        var third = await PageTextAsync(bytes, 3);
        Assert.Contains("SplitHeader", first);
        Assert.Contains("SplitHeader", second);
        Assert.Contains("SplitHeader", third);
        Assert.Contains("RowLine1", first);
        Assert.Contains("RowLine11", first);
        Assert.DoesNotContain("RowLine12", first);
        Assert.Contains("RowLine12", second);
        Assert.Contains("RowLine22", second);
        Assert.DoesNotContain("RowLine23", second);
        Assert.Contains("RowLine23", third);
        Assert.Contains("RowLine25", third);
    }

    /// <summary>A split row avoids leaving a single line alone on the last page when it can.</summary>
    [Fact]
    public async Task Splits_a_row_without_leaving_a_one_line_last_page()
    {
        var table = new PdfReportTable([new("Header")], [new string?[] { Lines("RowLine", 12) }]);
        var layout = new PdfReportLayout(Page(width: 300, height: 150, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.AllowSplit));

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("RowLine10", first);
        Assert.DoesNotContain("RowLine11", first);
        Assert.Contains("RowLine11", second);
        Assert.Contains("RowLine12", second);
    }

    /// <summary>A table that does not fit below earlier content starts on the next page instead of orphaning its header.</summary>
    [Fact]
    public async Task Moves_the_table_to_a_new_page_when_header_and_first_row_do_not_both_fit()
    {
        var table = new PdfReportTable([new("Code")], [["R01"]]);
        var layout = new PdfReportLayout(Page(width: 300, height: 60, margin: 10));
        layout.AddParagraph(Lines("Intro", 2), Style());
        layout.AddTable(table, TableOptions());

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        var first = await PageTextAsync(bytes, 1);
        var second = await PageTextAsync(bytes, 2);
        Assert.Contains("Intro2", first);
        Assert.DoesNotContain("Code", first);
        Assert.Contains("Code", second);
        Assert.Contains("R01", second);
    }

    /// <summary>A wrapped multi-line table header repeats all of its lines on continuation pages.</summary>
    [Fact]
    public async Task Repeats_a_multi_line_table_header()
    {
        var table = new PdfReportTable(
            [new("First header line\nSecond header line")],
            Enumerable.Range(1, 5).Select(index => new string?[] { $"R{index:D2}" }).ToList());
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10));
        layout.AddTable(table, TableOptions());

        var bytes = Render(layout);

        Assert.Equal(2, (await InspectAsync(bytes)).PageCount);
        foreach (var page in new[] { 1, 2 })
        {
            var text = await PageTextAsync(bytes, page);
            Assert.Contains("First header line", text);
            Assert.Contains("Second header line", text);
        }
    }

    /// <summary>A table with a row too tall for the page under AllowSplit still refuses when even one padded line cannot fit.</summary>
    [Fact]
    public void Refuses_an_oversized_row_when_even_one_line_cannot_fit()
    {
        var table = new PdfReportTable([new("Header")], [new string?[] { Lines("L", 4) }]);
        var layout = new PdfReportLayout(Page(width: 300, height: 68, margin: 10));
        layout.AddTable(table, TableOptions(PdfReportRowBreakPolicy.AllowSplit, padding: 8));

        var thrown = Assert.Throws<InvalidOperationException>(() => Render(layout));

        Assert.Contains("One line of a table row", thrown.Message);
    }
}
