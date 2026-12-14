using System.Globalization;
using SharpCorePDF.XlsxFontAdapter;

// Phase 3/4 entry of specs/008-xlsx-font-metrics: pinned checks, then the three XLSX export shapes written
// with the SharpCorePDF-backed engine. Exit code 0 only when every check passes.

var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
var output = args.Length > 0 ? args[0] : Path.Combine(Environment.CurrentDirectory, "artifacts", "xlsx");
byte[] Load(string name) => File.ReadAllBytes(Path.Combine(assets, name));

var fonts = new FontSet(
    Load("Carlito-Regular.ttf"),
    Load("Carlito-Bold.ttf"),
    Load("Carlito-Italic.ttf"),
    Load("Carlito-BoldItalic.ttf"));
var adapter = new XlsxGraphicEngine(fonts);
var baseline = Baselines.Create(assets, "Carlito-Regular.ttf", "Carlito-Bold.ttf", "Carlito-Italic.ttf", "Carlito-BoldItalic.ttf");

Console.WriteLine($"font: {fonts.Name}, 11 pt; output: {output}");
var failures = Verify.Run(assets, fonts, adapter, baseline);

Console.WriteLine();
Console.WriteLine("workbooks:");
Console.WriteLine("file\tsheet\tcells\tauto-fit\tms\tallocated bytes");
var results = Workbooks.WriteAll(output, adapter);
foreach (var result in results)
{
    Console.WriteLine(
        $"{result.FileName}\t{result.SheetName}\t{result.CellCount}\t{(result.AutoFitApplied ? "yes" : "no")}\t"
        + $"{result.Milliseconds.ToString("0.##", CultureInfo.InvariantCulture)}\t{result.AllocatedBytes.ToString(CultureInfo.InvariantCulture)}");
}

var capped = results.Single(result => result.FileName == "demo-export.xlsx");
var belowCap = results.Where(result => result.FileName != "demo-export.xlsx").ToArray();
var capHeld = !capped.AutoFitApplied && belowCap.All(result => result.AutoFitApplied);
Console.WriteLine(
    $"{(capHeld ? "PASS" : "FAIL")} auto-fit cap — demo {capped.CellCount} cells skipped; "
    + $"{belowCap.Length} below-cap workbook(s) applied, cap {Workbooks.AutoFitCellCap}");
if (!capHeld)
{
    failures++;
}

return failures == 0 ? 0 : 1;
