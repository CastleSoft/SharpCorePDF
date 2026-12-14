using System.Globalization;
using ClosedXML.Excel;
using ClosedXML.Graphics;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.XlsxFontAdapter;

// The Phase 1 probe of specs/008-xlsx-font-metrics: the adapter over the shipped PdfTypeface API against
// ClosedXML 0.105.1's DefaultGraphicEngine, on the same committed font bytes. No PDF is created and no
// system font is read.

var fontPath = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "Assets", "DejaVuSans-subset.ttf");
var bytes = File.ReadAllBytes(fontPath);
var fonts = new FontSet(bytes);
var adapter = new XlsxGraphicEngine(fonts);
var face = PdfTypeface.FromTrueType(bytes);

using var workbook = new XLWorkbook();
var sheet = workbook.Worksheets.Add("Probe");
var font = sheet.Cell(1, 1).Style.Font;
font.FontName = face.Name;
font.FontSize = 11;
font.Bold = false;
font.Italic = false;

using var fallback = File.OpenRead(fontPath);
using var extra = File.OpenRead(fontPath);
var baseline = DefaultGraphicEngine.CreateOnlyWithFonts(fallback, extra);

var invariant = CultureInfo.InvariantCulture;

Console.WriteLine($"font: {face.Name}, units per em {face.Metrics.UnitsPerEm}, size {font.FontSize.ToString(invariant)} pt");

double[] dpis = [96, 120, 144, 192];
string[] samples = ["Hello world", "0123456789", "Resume", "€ 1.234,56", "Café", "A\u0301"];

Console.WriteLine();
Console.WriteLine("text\tdpi\tadapter px\tclosedxml px\tdelta px");
foreach (var dpi in dpis)
{
    foreach (var text in samples)
    {
        double adapterWidth;

        try
        {
            adapterWidth = adapter.GetTextWidth(text, font, dpi);
        }
        catch (ArgumentException error)
        {
            Console.WriteLine($"{text}\t{dpi}\tREFUSED: {error.Message.Split('(')[0].Trim()}\t-\t-");
            continue;
        }

        var baselineWidth = baseline.GetTextWidth(text, font, dpi);

        Console.WriteLine(
            $"{text}\t{dpi}\t{adapterWidth.ToString("0.####", invariant)}\t"
            + $"{baselineWidth.ToString("0.####", invariant)}\t"
            + $"{(adapterWidth - baselineWidth).ToString("+0.####;-0.####;0", invariant)}");
    }
}

Console.WriteLine();
Console.WriteLine("metric\tadapter\tclosedxml\tdelta");
Print("max digit width", adapter.GetMaxDigitWidth(font, 96), baseline.GetMaxDigitWidth(font, 96));
Print("descent", adapter.GetDescent(font, 96), baseline.GetDescent(font, 96));
Print("text height", adapter.GetTextHeight(font, 96), baseline.GetTextHeight(font, 96));

var glyphCodePoints = new[] { (int)'A' };
var glyphAdapter = adapter.GetGlyphBox(glyphCodePoints, font, new Dpi(96, 96));
var glyphBaseline = baseline.GetGlyphBox(glyphCodePoints, font, new Dpi(96, 96));
Console.WriteLine(
    $"glyph box A\t{glyphAdapter.AdvanceWidth.ToString(invariant)}/{glyphAdapter.EmSize.ToString(invariant)}/{glyphAdapter.Descent.ToString(invariant)}\t"
    + $"{glyphBaseline.AdvanceWidth.ToString(invariant)}/{glyphBaseline.EmSize.ToString(invariant)}/{glyphBaseline.Descent.ToString(invariant)}");

void Print(string label, double adapterValue, double baselineValue) =>
    Console.WriteLine(
        $"{label}\t{adapterValue.ToString("0.##########", invariant)}\t"
        + $"{baselineValue.ToString("0.##########", invariant)}\t"
        + $"{(adapterValue - baselineValue).ToString("+0.##########;-0.##########;0", invariant)}");
