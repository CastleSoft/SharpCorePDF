using SharpCorePDF.Infrastructure;
using SharpCorePDF.XlsxOpenXmlPrototype;

// The M2b prototype of specs/008-xlsx-font-metrics: the same three XLSX export shapes written with
// DocumentFormat.OpenXml instead of ClosedXML. SharpCorePDF supplies only the column-width measurements;
// no ClosedXML or SixLabors package is referenced anywhere in this project.

var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
var output = args.Length > 0 ? args[0] : Path.Combine(Environment.CurrentDirectory, "artifacts", "xlsx-openxml");
Directory.CreateDirectory(output);

byte[] Load(string name) => File.ReadAllBytes(Path.Combine(assets, name));
var fonts = new MeasureFonts(
    PdfTypeface.FromTrueType(Load("Carlito-Regular.ttf")),
    PdfTypeface.FromTrueType(Load("Carlito-Bold.ttf")));

var table = new SheetSpec(
    "Overzicht",
    "OverzichtTabel",
    ["Naam", "Aantal", "Bedrag", "Datum"],
    [
        ["Café crème", 3, 1234.56, new DateTime(2026, 12, 13)],
    ],
    CurrencyColumn: 2,
    DateColumn: 3,
    AutoFit: true);

var registration = new SheetSpec(
    "Inschrijvingen",
    "InschrijvingenTabel",
    ["Naam", "E-mail", "Geboortedatum", "Bedrag", "Opmerkingen"],
    [
        ["Café crème", "cafe@example.nl", new DateTime(1990, 5, 17), 1234.56, "€ 1.234,56 - Café crème"],
        ["Jan Jansen", "jan@example.nl", new DateTime(1985, 11, 2), 89.95, "Standaard"],
        ["Zoë Bakker", "zoe@example.nl", new DateTime(1998, 2, 28), 0d, "Geen kosten"],
    ],
    CurrencyColumn: 3,
    DateColumn: 2,
    AutoFit: true);

const int DemoRows = 180;
const int DemoColumns = 30;
var demoRows = new List<object?[]>(DemoRows - 1);

for (var row = 2; row <= DemoRows; row++)
{
    var values = new object?[DemoColumns];

    for (var column = 1; column <= DemoColumns; column++)
    {
        values[column - 1] = (row * DemoColumns) + column;
    }

    demoRows.Add(values);
}

var demoHeaders = Enumerable.Range(1, DemoColumns).Select(index => $"Kolom {index}").ToArray();
var demo = new SheetSpec("Demo", "DemoTabel", demoHeaders, demoRows, CurrencyColumn: -1, DateColumn: -1, AutoFit: true);

(string FileName, SheetSpec Spec)[] sheets =
[
    ("table-download.xlsx", table),
    ("registration-export.xlsx", registration),
    ("demo-export.xlsx", demo),
];

Console.WriteLine($"font: Carlito, 11 pt; output: {output}");
Console.WriteLine("file\tsheet\tcells\tauto-fit");
foreach (var (fileName, spec) in sheets)
{
    var result = OpenXmlWorkbook.Write(Path.Combine(output, fileName), spec, fonts);
    Console.WriteLine($"{fileName}\t{spec.SheetName}\t{result.Cells}\t{(result.AutoFitApplied ? "yes" : "no")}");
}

return 0;
