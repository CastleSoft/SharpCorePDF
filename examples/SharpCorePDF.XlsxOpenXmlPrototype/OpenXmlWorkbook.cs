using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.XlsxOpenXmlPrototype;

/// <summary>One sheet: headers, typed rows, which columns carry the currency and date formats, and the cap flag.</summary>
internal sealed record SheetSpec(
    string SheetName,
    string TableName,
    IReadOnlyList<string> Headers,
    IReadOnlyList<object?[]> Rows,
    int CurrencyColumn,
    int DateColumn,
    bool AutoFit);

/// <summary>The SharpCorePDF faces the prototype measures column widths with.</summary>
internal sealed class MeasureFonts(PdfTypeface regular, PdfTypeface bold)
{
    /// <summary>Measures text in pixels at 96 dpi, as the XLSX adapter does.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="boldFace">Whether the header face is used.</param>
    /// <returns>The width in pixels.</returns>
    public double Width(string text, bool boldFace) =>
        (boldFace ? bold : regular).Measure(text, 11.0) * 96.0 / 72.0;
}

/// <summary>Writes one workbook with DocumentFormat.OpenXml, keeping the example's export contract.</summary>
internal static class OpenXmlWorkbook
{
    private const int AutoFitCellCap = 5_000;
    private const uint HeaderStyle = 1U;
    private const uint CurrencyStyle = 2U;
    private const uint DateStyle = 3U;

    /// <summary>Writes one workbook and reports whether the auto-fit cap allowed column widths.</summary>
    /// <param name="path">The file to write.</param>
    /// <param name="sheet">The sheet to write.</param>
    /// <param name="fonts">The measurement faces.</param>
    /// <returns>The cell count and whether widths were applied.</returns>
    public static (bool AutoFitApplied, int Cells) Write(string path, SheetSpec sheet, MeasureFonts fonts)
    {
        var cells = (sheet.Rows.Count + 1) * sheet.Headers.Count;
        var autoFit = sheet.AutoFit && cells <= AutoFitCellCap;
        var widths = autoFit ? ColumnWidths(sheet, fonts) : null;

        using var document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();

        var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = BuildStylesheet();
        stylesPart.Stylesheet.Save();

        var sheets = workbookPart.Workbook.AppendChild(new Sheets());
        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var worksheet = new Worksheet();

        if (widths is not null)
        {
            var columns = new Columns();

            for (var index = 0; index < widths.Length; index++)
            {
                columns.Append(new Column
                {
                    Min = (uint)(index + 1),
                    Max = (uint)(index + 1),
                    Width = widths[index],
                    CustomWidth = true,
                });
            }

            worksheet.Append(columns);
        }

        var sheetData = new SheetData();
        sheetData.Append(BuildHeaderRow(sheet.Headers));

        for (var rowIndex = 0; rowIndex < sheet.Rows.Count; rowIndex++)
        {
            sheetData.Append(BuildRow(rowIndex + 2, sheet.Rows[rowIndex], sheet.CurrencyColumn, sheet.DateColumn));
        }

        worksheet.Append(sheetData);
        worksheetPart.Worksheet = worksheet;

        var tablePart = worksheetPart.AddNewPart<TableDefinitionPart>("rId1");
        tablePart.Table = BuildTable(sheet);
        worksheet.Append(new TableParts(new TablePart { Id = worksheetPart.GetIdOfPart(tablePart) }) { Count = 1U });
        worksheet.Save();

        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1U,
            Name = sheet.SheetName,
        });
        workbookPart.Workbook.Save();

        return (autoFit, cells);
    }

    private static Row BuildHeaderRow(IReadOnlyList<string> headers)
    {
        var row = new Row { RowIndex = 1U };

        for (var column = 0; column < headers.Count; column++)
        {
            row.Append(new Cell
            {
                CellReference = Reference(column + 1, 1),
                StyleIndex = HeaderStyle,
                DataType = CellValues.InlineString,
                InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(headers[column])),
            });
        }

        return row;
    }

    private static Row BuildRow(int rowIndex, object?[] values, int currencyColumn, int dateColumn)
    {
        var row = new Row { RowIndex = (uint)rowIndex };

        for (var column = 0; column < values.Length; column++)
        {
            var cell = new Cell { CellReference = Reference(column + 1, rowIndex) };

            switch (values[column])
            {
                case string text:
                    cell.DataType = CellValues.InlineString;
                    cell.InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(text));
                    break;

                case DateTime date:
                    cell.DataType = CellValues.Number;
                    cell.CellValue = new CellValue(date.ToOADate().ToString(CultureInfo.InvariantCulture));
                    cell.StyleIndex = DateStyle;
                    break;

                case IFormattable number:
                    cell.DataType = CellValues.Number;
                    cell.CellValue = new CellValue(number.ToString(null, CultureInfo.InvariantCulture));
                    break;
            }

            if (column == currencyColumn)
            {
                cell.StyleIndex = CurrencyStyle;
            }

            if (column == dateColumn)
            {
                cell.StyleIndex = DateStyle;
            }

            row.Append(cell);
        }

        return row;
    }

    private static Table BuildTable(SheetSpec sheet)
    {
        var columns = new TableColumns { Count = (uint)sheet.Headers.Count };

        for (var index = 0; index < sheet.Headers.Count; index++)
        {
            columns.Append(new TableColumn { Id = (uint)(index + 1), Name = sheet.Headers[index] });
        }

        return new Table
        {
            Id = 1U,
            Name = sheet.TableName,
            DisplayName = sheet.TableName,
            Reference = $"A1:{ColumnName(sheet.Headers.Count)}{sheet.Rows.Count + 1}",
            TableColumns = columns,
            TableStyleInfo = new TableStyleInfo
            {
                Name = "TableStyleMedium2",
                ShowFirstColumn = false,
                ShowLastColumn = false,
                ShowRowStripes = true,
                ShowColumnStripes = false,
            },
        };
    }

    private static double[] ColumnWidths(SheetSpec sheet, MeasureFonts fonts)
    {
        var widths = new double[sheet.Headers.Count];

        for (var column = 0; column < sheet.Headers.Count; column++)
        {
            var pixels = fonts.Width(sheet.Headers[column], boldFace: true);

            foreach (var row in sheet.Rows)
            {
                var text = row[column] switch
                {
                    string value => value,
                    DateTime value => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    IFormattable value => value.ToString(null, CultureInfo.InvariantCulture),
                    _ => string.Empty,
                };
                pixels = Math.Max(pixels, fonts.Width(text, boldFace: false));
            }

            widths[column] = Math.Max(9.0, Math.Round((pixels / 7.0) + 2.0, 2));
        }

        return widths;
    }

    private static Stylesheet BuildStylesheet() =>
        new(
            new NumberingFormats(
                new NumberingFormat { NumberFormatId = 164U, FormatCode = "\"€\" #,##0.00" },
                new NumberingFormat { NumberFormatId = 165U, FormatCode = "yyyy-mm-dd" }) { Count = 2U },
            new Fonts(new Font(), new Font(new Bold())) { Count = 2U },
            new Fills(
                new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                new Fill(new PatternFill(new ForegroundColor { Rgb = "FFD9E1F2" }) { PatternType = PatternValues.Solid }))
            { Count = 3U },
            new Borders(
                new Border(),
                new Border(
                    new LeftBorder { Style = BorderStyleValues.Thin },
                    new RightBorder { Style = BorderStyleValues.Thin },
                    new TopBorder { Style = BorderStyleValues.Thin },
                    new BottomBorder { Style = BorderStyleValues.Thin },
                    new DiagonalBorder())) { Count = 2U },
            new CellStyleFormats(new CellFormat()) { Count = 1U },
            new CellFormats(
                new CellFormat(),
                new CellFormat
                {
                    FontId = 1U,
                    FillId = 2U,
                    BorderId = 1U,
                    ApplyFont = true,
                    ApplyFill = true,
                    ApplyBorder = true,
                },
                new CellFormat { NumberFormatId = 164U, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = 165U, ApplyNumberFormat = true }) { Count = 4U },
            new CellStyles(new CellStyle { Name = "Normal", FormatId = 0U, BuiltinId = 0U }) { Count = 1U });

    private static string Reference(int column, int row) =>
        string.Concat(ColumnName(column), row.ToString(CultureInfo.InvariantCulture));

    private static string ColumnName(int index)
    {
        var name = string.Empty;

        while (index > 0)
        {
            var remainder = (index - 1) % 26;
            name = ((char)('A' + remainder)) + name;
            index = (index - 1) / 26;
        }

        return name;
    }
}
