using System.Diagnostics;
using ClosedXML.Excel;
using ClosedXML.Graphics;

namespace SharpCorePDF.XlsxFontAdapter;

/// <summary>One written workbook and what its auto-fit pass cost.</summary>
internal sealed record WorkbookResult(
    string FileName,
    string SheetName,
    int CellCount,
    bool AutoFitApplied,
    double Milliseconds,
    long AllocatedBytes);

/// <summary>The three export shapes the consumer uses, written with the adapter as the workbook graphic engine.</summary>
internal static class Workbooks
{
    /// <summary>The demo export's existing auto-fit work cap: above this many cells the pass is skipped.</summary>
    public const int AutoFitCellCap = 5_000;

    /// <summary>Writes all three shapes into a directory.</summary>
    /// <param name="directory">The output directory.</param>
    /// <param name="engine">The graphic engine the workbooks use.</param>
    /// <returns>One result per workbook, with the auto-fit measurement.</returns>
    public static IReadOnlyList<WorkbookResult> WriteAll(string directory, IXLGraphicEngine engine)
    {
        Directory.CreateDirectory(directory);

        return
        [
            WriteTableDownload(directory, engine),
            WriteRegistration(directory, engine),
            WriteDemo(directory, engine),
        ];
    }

    private static WorkbookResult WriteTableDownload(string directory, IXLGraphicEngine engine)
    {
        using var workbook = new XLWorkbook(new LoadOptions { GraphicEngine = engine });
        var sheet = workbook.Worksheets.Add("Overzicht");
        string[] headers = ["Naam", "Aantal", "Bedrag", "Datum"];

        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        sheet.Cell(2, 1).Value = "Café crème";
        sheet.Cell(2, 2).Value = 3;
        sheet.Cell(2, 3).Value = 1234.56;
        sheet.Cell(2, 4).Value = new DateTime(2026, 12, 13);

        var range = sheet.Range(1, 1, 2, 4);
        range.CreateTable("OverzichtTabel");
        StyleHeader(header: sheet.Range(1, 1, 1, 4));
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        sheet.Range(2, 3, 2, 3).Style.NumberFormat.Format = "\"€\" #,##0.00";
        sheet.Range(2, 4, 2, 4).Style.NumberFormat.Format = "yyyy-mm-dd";

        return Save(workbook, directory, "table-download.xlsx", sheet);
    }

    private static WorkbookResult WriteRegistration(string directory, IXLGraphicEngine engine)
    {
        using var workbook = new XLWorkbook(new LoadOptions { GraphicEngine = engine });
        var sheet = workbook.Worksheets.Add("Inschrijvingen");
        string[] headers = ["Naam", "E-mail", "Geboortedatum", "Bedrag", "Opmerkingen"];

        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        (string Name, string Mail, DateTime Born, double Amount, string Note)[] rows =
        [
            ("Café crème", "cafe@example.nl", new DateTime(1990, 5, 17), 1234.56, "€ 1.234,56 - Café crème"),
            ("Jan Jansen", "jan@example.nl", new DateTime(1985, 11, 2), 89.95, "Standaard"),
            ("Zoë Bakker", "zoe@example.nl", new DateTime(1998, 2, 28), 0, "Geen kosten"),
        ];

        for (var row = 0; row < rows.Length; row++)
        {
            sheet.Cell(row + 2, 1).Value = rows[row].Name;
            sheet.Cell(row + 2, 2).Value = rows[row].Mail;
            sheet.Cell(row + 2, 3).Value = rows[row].Born;
            sheet.Cell(row + 2, 4).Value = rows[row].Amount;
            sheet.Cell(row + 2, 5).Value = rows[row].Note;
        }

        var range = sheet.Range(1, 1, rows.Length + 1, 5);
        range.CreateTable("InschrijvingenTabel");
        StyleHeader(header: sheet.Range(1, 1, 1, 5));
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        sheet.Range(2, 3, rows.Length + 1, 3).Style.NumberFormat.Format = "yyyy-mm-dd";
        sheet.Range(2, 4, rows.Length + 1, 4).Style.NumberFormat.Format = "\"€\" #,##0.00";

        return Save(workbook, directory, "registration-export.xlsx", sheet);
    }

    private static WorkbookResult WriteDemo(string directory, IXLGraphicEngine engine)
    {
        const int Rows = 180;
        const int Columns = 30;

        using var workbook = new XLWorkbook(new LoadOptions { GraphicEngine = engine });
        var sheet = workbook.Worksheets.Add("Demo");

        for (var column = 1; column <= Columns; column++)
        {
            sheet.Cell(1, column).Value = $"Kolom {column}";
        }

        for (var row = 2; row <= Rows; row++)
        {
            for (var column = 1; column <= Columns; column++)
            {
                sheet.Cell(row, column).Value = (row * Columns) + column;
            }
        }

        var range = sheet.Range(1, 1, Rows, Columns);
        range.CreateTable("DemoTabel");
        StyleHeader(header: sheet.Range(1, 1, 1, Columns));

        return Save(workbook, directory, "demo-export.xlsx", sheet);
    }

    private static void StyleHeader(IXLRange header)
    {
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#D9E1F2");
        header.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
    }

    private static WorkbookResult Save(XLWorkbook workbook, string directory, string fileName, IXLWorksheet sheet)
    {
        var used = sheet.RangeUsed();
        var cells = used?.Cells().Count() ?? 0;
        var autoFit = cells <= AutoFitCellCap;
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var stopwatch = Stopwatch.StartNew();

        if (autoFit && used is not null)
        {
            sheet.Columns(
                used.RangeAddress.FirstAddress.ColumnNumber,
                used.RangeAddress.LastAddress.ColumnNumber).AdjustToContents();
        }

        stopwatch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        var path = Path.Combine(directory, fileName);
        workbook.SaveAs(path);

        return new WorkbookResult(fileName, sheet.Name, cells, autoFit, stopwatch.Elapsed.TotalMilliseconds, allocated);
    }
}
