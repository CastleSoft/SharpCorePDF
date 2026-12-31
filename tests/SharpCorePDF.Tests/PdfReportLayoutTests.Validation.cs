using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>Tests of the refusals and guard rails of the report flow layout.</summary>
public sealed partial class PdfReportLayoutTests
{
    /// <summary>Report pages honor the builder's ContentCompression option like any other authored page.</summary>
    [Fact]
    public void Compresses_report_layout_pages_when_the_builder_selects_flate()
    {
        var layout = new PdfReportLayout(Page());
        layout.AddParagraph(Lines("Statement line", 40), Style());
        var options = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
            DocumentId = "0123456789ABCDEF0123456789ABCDEF",
            ContentCompression = PdfContentCompression.Flate,
        };

        var compressed = layout.Render(PdfDocumentBuilder.Create(options)).ToArray();
        var uncompressed = layout.Render(
            PdfDocumentBuilder.Create(options with { ContentCompression = PdfContentCompression.None })).ToArray();

        static PdfStream ContentStream(byte[] bytes)
        {
            var reader = new PdfFileReader(bytes, "report.pdf", PdfEngineOptions.Default);
            return Assert.IsType<PdfStream>(reader.Resolve(reader.Pages[0].Dictionary.Get("Contents")));
        }

        var compressedStream = ContentStream(compressed);
        var uncompressedStream = ContentStream(uncompressed);

        Assert.Equal("FlateDecode", compressedStream.Dictionary.GetName("Filter"));
        Assert.Null(uncompressedStream.Dictionary.Get("Filter"));
        Assert.Equal(uncompressedStream.Raw.ToArray(), PdfFilters.Decode(compressedStream, "report.pdf"));
        Assert.True(compressed.Length < uncompressed.Length);
    }

    /// <summary>The page limit fails before the builder receives a partial report.</summary>
    [Fact]
    public void Enforces_the_configured_page_limit_before_emitting_pages()
    {
        var layout = new PdfReportLayout(Page(height: 60, margin: 10, maxPages: 2));
        layout.AddParagraph(Lines("L", 15), Style());
        var builder = PdfDocumentBuilder.Create();

        var thrown = Assert.Throws<InvalidOperationException>(() => layout.Render(builder));

        Assert.Contains("MaxPages", thrown.Message);
        Assert.Equal(0, builder.PageCount);
    }

    /// <summary>A non-positive page limit is refused when the report is rendered.</summary>
    [Fact]
    public void Refuses_a_non_positive_page_limit()
    {
        var layout = new PdfReportLayout(Page(maxPages: 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => Render(layout));
    }

    /// <summary>Margins or bands that leave no content area are refused, not laid out off the page.</summary>
    [Fact]
    public void Refuses_geometry_without_a_content_area()
    {
        var tooWide = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(100, 100),
            Margins = PdfReportMargins.Uniform(60),
        });
        Assert.Throws<ArgumentException>(() => Render(tooWide));

        var bandTooTall = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(100, 100),
            Margins = PdfReportMargins.Uniform(10),
            Header = PdfReportBand.Custom(90, (_, _) => { }),
        });
        Assert.Throws<ArgumentException>(() => Render(bandTooTall));

        var noPageSize = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = default,
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => Render(noPageSize));
    }

    /// <summary>A line taller than the content area is refused rather than placed outside it.</summary>
    [Fact]
    public void Refuses_a_paragraph_line_taller_than_the_content_area()
    {
        var layout = new PdfReportLayout(Page(width: 200, height: 30, margin: 10));
        layout.AddParagraph("Tall", Style(10, 20));

        var thrown = Assert.Throws<InvalidOperationException>(() => Render(layout));

        Assert.Contains("does not fit", thrown.Message);
    }

    /// <summary>A column narrower than its padding, or weights that overflow, cannot make a usable table.</summary>
    [Fact]
    public void Refuses_impossible_table_geometry()
    {
        var narrow = new PdfReportTable([new("A", 1), new("B", 1)], [["1", "2"]]);
        var narrowLayout = new PdfReportLayout(Page(width: 100, margin: 10));
        narrowLayout.AddTable(narrow, TableOptions(padding: 50));

        Assert.Contains("padding", Assert.Throws<InvalidOperationException>(() => Render(narrowLayout)).Message);

        var overflow = new PdfReportTable(
            [new("A", double.MaxValue), new("B", double.MaxValue)],
            [["1", "2"]]);
        var overflowLayout = new PdfReportLayout(Page());
        overflowLayout.AddTable(overflow, TableOptions());

        Assert.Contains("finite", Assert.Throws<InvalidOperationException>(() => Render(overflowLayout)).Message);
    }

    /// <summary>A table header taller than the page is refused.</summary>
    [Fact]
    public void Refuses_a_table_header_taller_than_the_page()
    {
        var table = new PdfReportTable([new("Header")], []);
        var layout = new PdfReportLayout(Page(width: 200, height: 60, margin: 10));
        layout.AddTable(table, new PdfReportTableOptions(Style(10, 60), Style()));

        var thrown = Assert.Throws<InvalidOperationException>(() => Render(layout));

        Assert.Contains("table header", thrown.Message);
    }

    /// <summary>Band text wider than the content width is refused rather than clipped.</summary>
    [Fact]
    public void Refuses_band_text_that_does_not_fit_the_content_width()
    {
        var header = PdfReportBand.Text(
            "This header is much wider than the page content width allows",
            Style(12, 14));
        var layout = new PdfReportLayout(Page(width: 100, margin: 10, header: header));

        Assert.Throws<ArgumentException>(() => Render(layout));
    }

    /// <summary>The public layout builders validate their arguments and option values.</summary>
    [Fact]
    public void Validates_layout_arguments_and_options()
    {
        var layout = new PdfReportLayout();

        Assert.Throws<ArgumentNullException>(() => layout.AddParagraph(null!, Style()));
        Assert.Throws<ArgumentNullException>(() => layout.AddParagraph("text", null!));
        Assert.Throws<ArgumentNullException>(() => layout.AddTable(null!, TableOptions()));
        Assert.Throws<ArgumentNullException>(() => layout.AddTable(new PdfReportTable([new("A")], []), null!));
        Assert.Throws<ArgumentNullException>(() => layout.Render(null!));

        Assert.Throws<ArgumentNullException>(() => PdfReportBand.Text(null!, Style()));
        Assert.Throws<ArgumentNullException>(() => PdfReportBand.Text("text", null!));
        Assert.Throws<ArgumentException>(() => PdfReportBand.Text("one\ntwo", Style()));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportBand.Text("x", Style(), (PdfReportBandAlignment)99));
        Assert.Throws<ArgumentNullException>(() => PdfReportBand.Custom(10, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportBand.Custom(0, (_, _) => { }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportBand.Custom(double.NaN, (_, _) => { }));
    }

    /// <summary>Margins, paragraph options and table options validate their values at construction.</summary>
    [Fact]
    public void Validates_margins_and_layout_option_records()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportMargins(-1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportMargins(0, double.NaN, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportMargins.Uniform(-1));
        var margins = new PdfReportMargins(1, 2, 3, 4);
        Assert.Equal((1d, 2d, 3d, 4d), (margins.Top, margins.Right, margins.Bottom, margins.Left));
        Assert.Equal(margins, new PdfReportMargins(1, 2, 3, 4));
        Assert.Equal(new PdfReportMargins(4, 4, 4, 4), PdfReportMargins.Uniform(4));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportParagraphOptions((PdfTextAlignment)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportParagraphOptions(spaceAfter: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportParagraphOptions(spaceAfter: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportParagraphOptions(breakPolicy: (PdfReportParagraphBreakPolicy)99));
        var paragraph = new PdfReportParagraphOptions();
        Assert.Equal(PdfTextAlignment.Left, paragraph.Alignment);
        Assert.Equal(0d, paragraph.SpaceAfter);
        Assert.Equal(PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans, paragraph.BreakPolicy);

        Assert.Throws<ArgumentNullException>(() => new PdfReportTableOptions(null!, Style()));
        Assert.Throws<ArgumentNullException>(() => new PdfReportTableOptions(Style(), null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style(), cellPadding: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style(), cellPadding: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style(), rowBreakPolicy: (PdfReportRowBreakPolicy)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style(), spaceAfter: -1));
        var tableOptions = new PdfReportTableOptions(Style(), Style());
        Assert.True(tableOptions.RepeatHeader);
        Assert.Equal(PdfReportRowBreakPolicy.KeepTogether, tableOptions.RowBreakPolicy);
        Assert.Equal(4d, tableOptions.CellPadding);
        Assert.Equal(0d, tableOptions.SpaceAfter);
    }

    /// <summary>A table and its columns validate their shape and column values.</summary>
    [Fact]
    public void Validates_table_and_column_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new PdfReportTable(null!, []));
        Assert.Throws<ArgumentNullException>(() => new PdfReportTable([new("A")], null!));
        Assert.Throws<ArgumentException>(() => new PdfReportTable([], []));
        Assert.Throws<ArgumentException>(() => new PdfReportTable([null!], []));
        Assert.Throws<ArgumentException>(() => new PdfReportTable([new("A")], [null!]));
        Assert.Throws<ArgumentException>(() => new PdfReportTable([new("A"), new("B")], [["only one"]]));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A", double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A", 1, (PdfTextAlignment)99));
        var column = new PdfReportTableColumn(null, 2, PdfTextAlignment.Right);
        Assert.Equal(string.Empty, column.Header);
        Assert.Equal(2d, column.WidthWeight);
        Assert.Equal(PdfTextAlignment.Right, column.Alignment);

        var table = new PdfReportTable(
            [new("A", 2), new("B")],
            [
                new string?[] { "x", null },
                ["y", "z"],
            ]);
        Assert.Equal(2, table.Columns.Count);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(string.Empty, table.Rows[0][1]);
    }
}
