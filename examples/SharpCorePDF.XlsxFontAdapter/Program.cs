using System.Globalization;
using ClosedXML.Excel;
using ClosedXML.Graphics;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.XlsxFontAdapter;

// Phase 2 probe of specs/008-xlsx-font-metrics: four Carlito styles and Lato (hhea vs OS/2 win) measured
// against ClosedXML 0.105.1's DefaultGraphicEngine over the same bytes. No PDF and no system font.

var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
var invariant = CultureInfo.InvariantCulture;
byte[] Load(string name) => File.ReadAllBytes(Path.Combine(assets, name));

var carlito = new FontSet(
    Load("Carlito-Regular.ttf"),
    Load("Carlito-Bold.ttf"),
    Load("Carlito-Italic.ttf"),
    Load("Carlito-BoldItalic.ttf"));
var adapter = new XlsxGraphicEngine(carlito);

using var workbook = new XLWorkbook();
var sheet = workbook.Worksheets.Add("Probe");
var font = sheet.Cell(1, 1).Style.Font;
font.FontName = carlito.Name;
font.FontSize = 11;

var baseline = Baseline(assets, ["Carlito-Regular.ttf", "Carlito-Bold.ttf", "Carlito-Italic.ttf", "Carlito-BoldItalic.ttf"]);
double[] dpis = [96, 120, 144, 192];
string[] samples = ["Hello world", "0123456789", "Resume", "€ 1.234,56", "Café", "Café crème", "A\u0301"];
(bool Bold, bool Italic)[] styles = [(false, false), (true, false), (false, true), (true, true)];

Console.WriteLine($"font: {carlito.Name}, size 11 pt; dpis 96, 120, 144, 192");
Console.WriteLine();
Console.WriteLine("== vertical metrics and max digit width, 96 dpi, regular ==");
PrintMetric("max digit width", adapter.GetMaxDigitWidth(font, 96), baseline.GetMaxDigitWidth(font, 96));
PrintMetric("descent", adapter.GetDescent(font, 96), baseline.GetDescent(font, 96));
PrintMetric("text height", adapter.GetTextHeight(font, 96), baseline.GetTextHeight(font, 96));

Console.WriteLine();
Console.WriteLine("== width deltas by style and dpi (max over measurable strings) ==");
Console.WriteLine("style\tdpi\tmax |delta| px\tlargest sample");
foreach (var style in styles)
{
    font.Bold = style.Bold;
    font.Italic = style.Italic;

    foreach (var dpi in dpis)
    {
        var widestDelta = 0d;
        var largest = string.Empty;

        foreach (var sample in samples)
        {
            double measured;

            try
            {
                measured = adapter.GetTextWidth(sample, font, dpi);
            }
            catch (ArgumentException)
            {
                continue;
            }

            var delta = Math.Abs(measured - baseline.GetTextWidth(sample, font, dpi));

            if (delta >= widestDelta)
            {
                widestDelta = delta;
                largest = sample;
            }
        }

        Console.WriteLine($"{StyleName(style.Bold, style.Italic)}\t{dpi}\t{widestDelta.ToString("0.####", invariant)}\t{largest}");
    }
}

Console.WriteLine();
Console.WriteLine("== width table, regular, 96 dpi ==");
font.Bold = false;
font.Italic = false;
Console.WriteLine("text\tadapter px\tclosedxml px\tdelta px");
foreach (var sample in samples)
{
    double measured;

    try
    {
        measured = adapter.GetTextWidth(sample, font, 96);
    }
    catch (ArgumentException error)
    {
        Console.WriteLine($"{sample}\tREFUSED ({error.Message.Split('(')[0].Trim()})\t-\t-");
        continue;
    }

    var reference = baseline.GetTextWidth(sample, font, 96);
    Console.WriteLine(
        $"{sample}\t{measured.ToString("0.####", invariant)}\t{reference.ToString("0.####", invariant)}\t"
        + $"{(measured - reference).ToString("+0.####;-0.####;0", invariant)}");
}

Console.WriteLine();
Console.WriteLine("== multiline ==");
var multilineWidth = adapter.GetTextWidth("Line one\nLine two", font, 96);
var widestLine = Math.Max(
    baseline.GetTextWidth("Line one", font, 96),
    baseline.GetTextWidth("Line two", font, 96));
Console.WriteLine(
    $"adapter {multilineWidth.ToString("0.####", invariant)} px vs widest baseline line "
    + $"{widestLine.ToString("0.####", invariant)} px");

Console.WriteLine();
Console.WriteLine("== Lato: hhea 1974/-426 vs OS/2 win 2233/599 ==");
var latoBytes = Load("Lato-Regular.ttf");
var latoFace = PdfTypeface.FromTrueType(latoBytes);
var latoAdapter = new XlsxGraphicEngine(new FontSet(latoBytes));
var latoBaseline = Baseline(assets, ["Lato-Regular.ttf"]);
var latoFont = sheet.Cell(2, 1).Style.Font;
latoFont.FontName = latoFace.Name;
latoFont.FontSize = 11;
Console.WriteLine(
    $"SharpCorePDF: ascent {latoFace.Metrics.Ascent.ToString(invariant)}, "
    + $"descent {latoFace.Metrics.Descent.ToString(invariant)}, units {latoFace.Metrics.UnitsPerEm}");
PrintMetric("height", latoAdapter.GetTextHeight(latoFont, 96), latoBaseline.GetTextHeight(latoFont, 96));
PrintMetric("descent", latoAdapter.GetDescent(latoFont, 96), latoBaseline.GetDescent(latoFont, 96));
var latoCombining = latoAdapter.GetTextWidth("A\u0301", latoFont, 96);
var latoCombiningBaseline = latoBaseline.GetTextWidth("A\u0301", latoFont, 96);
Console.WriteLine(
    $"A+U+0301 (Lato has the mark): adapter {latoCombining.ToString("0.####", invariant)} px, "
    + $"closedxml {latoCombiningBaseline.ToString("0.####", invariant)} px, "
    + $"delta {(latoCombining - latoCombiningBaseline).ToString("+0.####;-0.####;0", invariant)}");

void PrintMetric(string label, double measured, double reference) =>
    Console.WriteLine(
        $"{label}\tadapter {measured.ToString("0.##########", invariant)}\t"
        + $"closedxml {reference.ToString("0.##########", invariant)}\t"
        + $"delta {(measured - reference).ToString("+0.##########;-0.##########;0", invariant)}");

static string StyleName(bool bold, bool italic) => (bold, italic) switch
{
    (true, true) => "bold-italic",
    (true, false) => "bold",
    (false, true) => "italic",
    _ => "regular",
};

static IXLGraphicEngine Baseline(string directory, string[] names)
{
    var streams = names.Select(name => File.OpenRead(Path.Combine(directory, name))).ToArray();

    try
    {
        return DefaultGraphicEngine.CreateOnlyWithFonts(streams[0], streams.Skip(1).ToArray());
    }
    finally
    {
        foreach (var stream in streams)
        {
            stream.Dispose();
        }
    }
}
