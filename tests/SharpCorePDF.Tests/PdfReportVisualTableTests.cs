using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Model, validation and sizing tests of visual report tables.</summary>
public sealed class PdfReportVisualTableTests
{
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);

    private static PdfTextStyle Style(double size = 10, double leading = 12) =>
        new(Helvetica, size, leading: leading);

    private static PdfReportTableOptions Options(
        PdfReportTableOptions? template = null,
        double padding = 4d) =>
        template ?? new PdfReportTableOptions(Style(10, 12), Style(10, 12), cellPadding: padding);

    /// <summary>Table, column, row and cell style overrides resolve in that order and explicit None clears an inherited fill.</summary>
    [Fact]
    public void Style_inheritance_applies_table_column_row_cell_overrides_in_order()
    {
        var red = PdfColor.FromRgb(200, 0, 0);
        var green = PdfColor.FromRgb(0, 180, 0);
        var blue = PdfColor.FromRgb(0, 0, 200);
        var blueFill = PdfReportFill.Solid(blue, 0.5);
        var table = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1)
                {
                    Style = new PdfReportStyleOverride(background: PdfReportFill.Solid(green)),
                },
                new PdfReportTableColumn("B", 1),
            ],
            [
                PdfReportTableRow.Header(
                    [
                        PdfReportTableCell.Text("H1"),
                        PdfReportTableCell.Text("H2", style: new PdfReportStyleOverride(background: PdfReportFill.None)),
                    ]),
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Text("C1", style: new PdfReportStyleOverride(background: blueFill)),
                        PdfReportTableCell.Text("C2"),
                    ],
                    style: new PdfReportStyleOverride(border: PdfReportBorder.Uniform(2, blue))),
            ]);
        var options = new PdfReportTableOptions(Style(10, 12), Style(9, 11), cellPadding: 4)
        {
            TableStyle = new PdfReportStyleOverride(
                background: PdfReportFill.Solid(red),
                border: PdfReportBorder.Uniform(1, PdfColor.Black),
                padding: new PdfReportThickness(1, 2, 3, 4)),
            FooterStyle = Style(8, 10),
        };

        var grid = PdfReportVisualTable.Build(table, options, 10, 200);
        var headerFirst = grid.RowCells[0][0];
        var headerSecond = grid.RowCells[0][1];
        var bodyFirst = grid.RowCells[1][0];
        var bodySecond = grid.RowCells[1][1];

        Assert.Equal(green, headerFirst.Style.Background.Color);
        Assert.Equal(1d, headerFirst.Style.Border.Top.Width);
        Assert.Equal(new PdfReportThickness(1, 2, 3, 4), headerFirst.Style.Padding);
        Assert.Equal(10d, headerFirst.TextStyle.TextStyle.FontSize);
        Assert.Equal(blue, bodyFirst.Style.Background.Color);
        Assert.Equal(0.5d, bodyFirst.Style.Background.Opacity);
        Assert.Equal(red, bodySecond.Style.Background.Color);
        Assert.Equal(2d, bodySecond.Style.Border.Top.Width);
        Assert.True(headerSecond.Style.Background.IsNone);
        Assert.True(bodyFirst.Cell.Content is PdfReportTextContent { Text: "C1" });
        Assert.Equal(9d, bodyFirst.TextStyle.TextStyle.FontSize);

        var cleared = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1) { Style = new PdfReportStyleOverride(background: PdfReportFill.Solid(green)) }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("clear", style: new PdfReportStyleOverride(background: PdfReportFill.None))])]);
        var clearedGrid = PdfReportVisualTable.Build(cleared, Options(), 0, 100);
        Assert.True(clearedGrid.RowCells[0][0].Style.Background.IsNone);
    }

    /// <summary>Alignment resolves cell then row then column then style, and row kind selects the base text style.</summary>
    [Fact]
    public void Alignment_and_row_kind_text_styles_resolve_with_documented_precedence()
    {
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1, PdfTextAlignment.Right) { VerticalAlignment = PdfReportVerticalAlignment.Center }],
            [
                PdfReportTableRow.Body([PdfReportTableCell.Text("body")], verticalAlignment: PdfReportVerticalAlignment.Bottom),
                PdfReportTableRow.Footer(
                    [
                        PdfReportTableCell.Text("cell", horizontalAlignment: PdfTextAlignment.Center, verticalAlignment: PdfReportVerticalAlignment.Bottom),
                    ]),
            ]);
        var options = new PdfReportTableOptions(Style(12, 14), Style(9, 11), cellPadding: 2)
        {
            FooterStyle = Style(7, 9),
        };

        var grid = PdfReportVisualTable.Build(table, options, 0, 100);
        Assert.Equal(PdfTextAlignment.Right, grid.RowCells[0][0].HorizontalAlignment);
        Assert.Equal(PdfReportVerticalAlignment.Bottom, grid.RowCells[0][0].VerticalAlignment);
        Assert.Equal(9d, grid.RowCells[0][0].TextStyle.TextStyle.FontSize);
        Assert.Equal(PdfTextAlignment.Center, grid.RowCells[1][0].HorizontalAlignment);
        Assert.Equal(PdfReportVerticalAlignment.Bottom, grid.RowCells[1][0].VerticalAlignment);
        Assert.Equal(7d, grid.RowCells[1][0].TextStyle.TextStyle.FontSize);
    }

    /// <summary>Fixed, auto and weighted widths resolve together with minimum and maximum constraints.</summary>
    [Fact]
    public void Column_width_modes_resolve_fixed_auto_and_weighted_widths_with_constraints()
    {
        var columns = new[]
        {
            new PdfReportTableColumn("Fixed", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 40 },
            new PdfReportTableColumn("Auto", 1) { WidthMode = PdfReportColumnWidthMode.Auto, MinWidth = 20, MaxWidth = 60 },
            new PdfReportTableColumn("Weighted", 1) { MinWidth = 50 },
            new PdfReportTableColumn("Weighted2", 3) { MaxWidth = 120 },
        };
        var table = PdfReportTable.FromRows(
            columns,
            [
                PdfReportTableRow.Header([PdfReportTableCell.Text("F"), PdfReportTableCell.Text("A"), PdfReportTableCell.Text("W"), PdfReportTableCell.Text("W2")]),
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Text("fixed"),
                        PdfReportTableCell.Text(new string('a', 40)),
                        PdfReportTableCell.Text("weighted"),
                        PdfReportTableCell.Text("weighted two"),
                    ]),
            ]);
        var options = new PdfReportTableOptions(Style(), Style(), cellPadding: 4);

        var grid = PdfReportVisualTable.Build(table, options, 10, 280);

        Assert.Equal(40d, grid.ColumnWidths[0], 6);
        Assert.Equal(60d, grid.ColumnWidths[1], 6);
        Assert.Equal(50d, grid.ColumnWidths[2], 6);
        Assert.Equal(120d, grid.ColumnWidths[3], 6);
        Assert.Equal(270d, grid.TableWidth, 6);
        Assert.Equal(10d, grid.ColumnLefts[0], 6);
        Assert.Equal(50d, grid.ColumnLefts[1], 6);
        Assert.Equal(110d, grid.ColumnLefts[2], 6);
        Assert.Equal(160d, grid.ColumnLefts[3], 6);
    }

    /// <summary>Weighted columns share remaining width, clamp to min and max, and redistribute deterministically.</summary>
    [Fact]
    public void Weighted_columns_water_fill_after_min_and_max_clamps()
    {
        var table = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { MinWidth = 70 },
                new PdfReportTableColumn("B", 1),
                new PdfReportTableColumn("C", 1),
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a"), PdfReportTableCell.Text("b"), PdfReportTableCell.Text("c")])]);
        var grid = PdfReportVisualTable.Build(table, Options(), 0, 120);

        Assert.Equal(70d, grid.ColumnWidths[0], 6);
        Assert.Equal(25d, grid.ColumnWidths[1], 6);
        Assert.Equal(25d, grid.ColumnWidths[2], 6);

        var cappedTable = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { MaxWidth = 20 },
                new PdfReportTableColumn("B", 1),
                new PdfReportTableColumn("C", 1),
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a"), PdfReportTableCell.Text("b"), PdfReportTableCell.Text("c")])]);
        var capped = PdfReportVisualTable.Build(cappedTable, Options(), 0, 120);

        Assert.Equal(20d, capped.ColumnWidths[0], 6);
        Assert.Equal(50d, capped.ColumnWidths[1], 6);
        Assert.Equal(50d, capped.ColumnWidths[2], 6);

        var allCappedTable = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { MaxWidth = 20 },
                new PdfReportTableColumn("B", 1) { MaxWidth = 20 },
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a"), PdfReportTableCell.Text("b")])]);
        var allCapped = PdfReportVisualTable.Build(allCappedTable, Options(), 0, 120);
        Assert.Equal(40d, allCapped.TableWidth, 6);
    }

    /// <summary>Auto columns measure content, clamp constraints, shrink to fit, and give empty columns a positive content width.</summary>
    [Fact]
    public void Auto_columns_measure_content_and_clamp_to_min_and_max()
    {
        var emptyTable = PdfReportTable.FromRows(
            [new PdfReportTableColumn("Empty", 1) { WidthMode = PdfReportColumnWidthMode.Auto }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text(string.Empty)])]);
        var empty = PdfReportVisualTable.Build(emptyTable, Options(padding: 4), 0, 100);
        Assert.True(empty.ColumnWidths[0] > 8d);

        var clampedTable = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { WidthMode = PdfReportColumnWidthMode.Auto, MaxWidth = 40 },
                new PdfReportTableColumn("B", 1) { WidthMode = PdfReportColumnWidthMode.Auto, MinWidth = 15 },
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text(new string('x', 80)), PdfReportTableCell.Text("b")])]);
        var clamped = PdfReportVisualTable.Build(clampedTable, Options(padding: 4), 0, 200);
        Assert.Equal(40d, clamped.ColumnWidths[0], 6);
        Assert.Equal(15d, clamped.ColumnWidths[1], 6);

        var shrinkTable = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { WidthMode = PdfReportColumnWidthMode.Auto },
                new PdfReportTableColumn("B", 1) { WidthMode = PdfReportColumnWidthMode.Auto },
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text(new string('a', 60)), PdfReportTableCell.Text(new string('b', 60))])]);
        var shrink = PdfReportVisualTable.Build(shrinkTable, Options(padding: 4), 0, 120);
        Assert.Equal(120d, shrink.TableWidth, 4);
        Assert.True(shrink.ColumnWidths[0] > 8d);
        Assert.True(shrink.ColumnWidths[1] > 8d);
    }

    /// <summary>Auto columns measure image and custom cell preferred widths as well as text.</summary>
    [Fact]
    public void Auto_columns_measure_image_and_custom_cells()
    {
        var image = PdfImage.Open(TestPng.Rgb(20, 10, (_, _) => (20, 40, 60)));
        var table = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Auto },
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Auto },
                new PdfReportTableColumn(string.Empty, 1) { WidthMode = PdfReportColumnWidthMode.Auto },
            ],
            [
                PdfReportTableRow.Body(
                    [
                        PdfReportTableCell.Image(image, "alt", new PdfReportImageStyle(fit: PdfReportImageFit.Natural, maxWidth: 16d)),
                        PdfReportTableCell.Custom((_, _) => { }, new PdfReportSize(35d, 12d)),
                        PdfReportTableCell.Text("x"),
                    ]),
            ]);

        var grid = PdfReportVisualTable.Build(table, Options(padding: 4), 0, 300);

        Assert.Equal(24d, grid.ColumnWidths[0], 4);
        Assert.Equal(43d, grid.ColumnWidths[1], 4);
        Assert.InRange(grid.ColumnWidths[2], 9d, 20d);
    }

    /// <summary>Impossible widths and constraint conflicts fail with diagnostics naming columns, padding and content width.</summary>
    [Fact]
    public void Impossible_widths_and_constraint_conflicts_throw_diagnostics()
    {
        var missingFixed = PdfReportTable.FromRows(
            [new PdfReportTableColumn("A", 1) { WidthMode = PdfReportColumnWidthMode.Fixed }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a")])]);
        Assert.Contains("FixedWidth", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(missingFixed, Options(), 0, 100)).Message);

        var strayFixed = PdfReportTable.FromRows(
            [new PdfReportTableColumn("A", 1) { FixedWidth = 20 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a")])]);
        Assert.Contains("WidthMode", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(strayFixed, Options(), 0, 100)).Message);

        var minOverMax = PdfReportTable.FromRows(
            [new PdfReportTableColumn("A", 1) { MinWidth = 50, MaxWidth = 20 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a")])]);
        Assert.Contains("MinWidth", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(minOverMax, Options(), 0, 100)).Message);

        var fixedTooWide = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 80 },
                new PdfReportTableColumn("B", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 80 },
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a"), PdfReportTableCell.Text("b")])]);
        Assert.Contains("content width", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(fixedTooWide, Options(), 0, 100)).Message);

        var paddedFixed = PdfReportTable.FromRows(
            [new PdfReportTableColumn("A", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 5 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a")])]);
        Assert.Contains("padding", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(paddedFixed, Options(padding: 4), 0, 100)).Message);

        var minOverflow = PdfReportTable.FromRows(
            [
                new PdfReportTableColumn("A", 1) { MinWidth = 60 },
                new PdfReportTableColumn("B", 1) { MinWidth = 60 },
            ],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a"), PdfReportTableCell.Text("b")])]);
        Assert.Contains("padding", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(minOverflow, Options(), 0, 100)).Message);

        var tooNarrow = PdfReportTable.FromRows(
            [new PdfReportTableColumn("A", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 10 }],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("a", style: new PdfReportStyleOverride(padding: new PdfReportThickness(0, 6, 0, 6)))])]);
        Assert.Contains("padding", Assert.Throws<InvalidOperationException>(() => PdfReportVisualTable.Build(tooNarrow, Options(), 0, 100)).Message);
    }

    /// <summary>The visual model validates grid rectangles, spans, row order and public value arguments.</summary>
    [Fact]
    public void Visual_model_validates_spans_row_order_and_value_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new PdfReportTextContent(null!));
        Assert.Throws<ArgumentNullException>(() => new PdfReportImageContent(null!));
        Assert.Throws<ArgumentNullException>(() => new PdfReportCustomContent(null!));
        Assert.Throws<ArgumentNullException>(() => new PdfReportTableCell(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportTableCell.Text("a", columnSpan: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportTableCell.Text("a", rowSpan: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportTableCell.Text("a", horizontalAlignment: (PdfTextAlignment)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportTableCell.Text("a", verticalAlignment: (PdfReportVerticalAlignment)99));
        Assert.Throws<ArgumentNullException>(() => new PdfReportTableRow(null!));
        Assert.Throws<ArgumentException>(() => new PdfReportTableRow([null!]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableRow([PdfReportTableCell.Text("a")], minHeight: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableRow([PdfReportTableCell.Text("a")], kind: (PdfReportTableRowKind)99));
        Assert.Throws<ArgumentNullException>(() => PdfReportTable.FromRows(null!, []));
        Assert.Throws<ArgumentNullException>(() => PdfReportTable.FromRows([new PdfReportTableColumn("A")], null!));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows([new PdfReportTableColumn("A")], [null!]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows([], []));

        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A"), new PdfReportTableColumn("B")],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("only one")])]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A")],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("wide", columnSpan: 2)])]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A")],
            [PdfReportTableRow.Body([PdfReportTableCell.Text("tall", rowSpan: 2)])]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A")],
            [
                PdfReportTableRow.Body([PdfReportTableCell.Text("body", rowSpan: 2)]),
                PdfReportTableRow.Footer([PdfReportTableCell.Text("footer")]),
            ]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A"), new PdfReportTableColumn("B"), new PdfReportTableColumn("C")],
            [
                PdfReportTableRow.Body([PdfReportTableCell.Text("a"), PdfReportTableCell.Text("b", rowSpan: 2), PdfReportTableCell.Text("c")]),
                PdfReportTableRow.Body([PdfReportTableCell.Text("overlap", columnSpan: 2), PdfReportTableCell.Text("y")]),
            ]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A")],
            [
                PdfReportTableRow.Body([PdfReportTableCell.Text("body")]),
                PdfReportTableRow.Header([PdfReportTableCell.Text("header")]),
            ]));
        Assert.Throws<ArgumentException>(() => PdfReportTable.FromRows(
            [new PdfReportTableColumn("A")],
            [
                PdfReportTableRow.Body([PdfReportTableCell.Text("body")]),
                PdfReportTableRow.Body([]),
            ]));

        var rich = PdfReportTable.FromRows(
            [new PdfReportTableColumn("A"), new PdfReportTableColumn("B")],
            [
                PdfReportTableRow.Header([PdfReportTableCell.Text("h1"), PdfReportTableCell.Text("h2")]),
                PdfReportTableRow.Body([PdfReportTableCell.Text("v1"), PdfReportTableCell.Text("v2")]),
            ]);
        Assert.Equal(2, rich.RowDefinitions.Count);
        Assert.Equal(2, rich.Rows.Count);
        Assert.Equal("v1", rich.Rows[1][0]);
        Assert.Single(PdfReportTable.FromRows([new PdfReportTableColumn("A")], [PdfReportTableRow.Body([PdfReportTableCell.Text("v")])]).RowDefinitions);
    }

    /// <summary>New option and column properties validate their values at assignment.</summary>
    [Fact]
    public void Option_and_column_init_properties_validate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A") { WidthMode = (PdfReportColumnWidthMode)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A") { FixedWidth = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A") { FixedWidth = double.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A") { MinWidth = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A") { MaxWidth = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableColumn("A") { VerticalAlignment = (PdfReportVerticalAlignment)99 });

        var options = Options();
        Assert.Null(options.TableStyle);
        Assert.Null(options.FooterStyle);
        Assert.Equal(PdfReportBorderCollapse.Collapse, options.BorderCollapse);
        Assert.Equal(0d, options.BorderSpacing);
        Assert.False(options.RepeatFooter);
        Assert.Equal(0d, options.MinRowHeight);
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style()) { BorderCollapse = (PdfReportBorderCollapse)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style()) { BorderSpacing = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style()) { BorderSpacing = double.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTableOptions(Style(), Style()) { MinRowHeight = -1 });
    }

    /// <summary>Row heights honor explicit row and table minimums and per-side padding.</summary>
    [Fact]
    public void Row_heights_honor_minimums_and_per_side_padding()
    {
        var table = PdfReportTable.FromRows(
            [new PdfReportTableColumn(string.Empty, 1)],
            [
                PdfReportTableRow.Body(
                    [PdfReportTableCell.Text("one line", style: new PdfReportStyleOverride(padding: new PdfReportThickness(2, 3, 4, 5)))],
                    minHeight: 40),
                PdfReportTableRow.Body([PdfReportTableCell.Text("one line")]),
            ]);
        var options = new PdfReportTableOptions(Style(10, 12), Style(10, 12), cellPadding: 4)
        {
            MinRowHeight = 30,
            TableStyle = new PdfReportStyleOverride(background: PdfReportFill.Solid(PdfColor.White)),
        };
        var pages = new PdfReportPlanner(ReportPage(height: 300)).Plan([new PdfReportTableElement(table, options)]);
        var fills = pages[0].Visual!.OfType<PdfReportVisualRectangleFillOperation>().ToList();

        Assert.Equal(2, fills.Count);
        Assert.Equal(40d, fills[0].Rectangle.Height, 6);
        Assert.Equal(30d, fills[1].Rectangle.Height, 6);
    }

    private static PdfReportLayoutOptions ReportPage(double width = 300, double height = 200, double margin = 10) =>
        new()
        {
            PageSize = PdfPageSize.FromPoints(width, height),
            Margins = PdfReportMargins.Uniform(margin),
        };
}
