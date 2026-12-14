using System.Globalization;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using ClosedXML.Graphics;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.XlsxFontAdapter;

/// <summary>The pinned Phase 3 checks: metrics, text policy, format refusals and shared-font safety.</summary>
internal static class Verify
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly double[] Dpis = [96, 120, 144, 192];
    private static readonly (bool Bold, bool Italic)[] Styles = [(false, false), (true, false), (false, true), (true, true)];
    private static readonly string[] Samples =
    [
        "Hello world", "0123456789", "Resume", "€ 1.234,56", "Café", "Café crème", "Inschrijving", "Registration",
    ];

    public static int Run(string assets, FontSet fonts, XlsxGraphicEngine adapter, IXLGraphicEngine baseline)
    {
        var failures = 0;

        using var workbook = new XLWorkbook();
        var font = workbook.Worksheets.Add("Verify").Cell(1, 1).Style.Font;
        font.FontName = fonts.Name;
        font.FontSize = 11;

        Near("max digit width exact", adapter.GetMaxDigitWidth(font, 96), baseline.GetMaxDigitWidth(font, 96), 1e-9);
        Near("descent exact", adapter.GetDescent(font, 96), baseline.GetDescent(font, 96), 1e-9);
        Near("text height exact", adapter.GetTextHeight(font, 96), baseline.GetTextHeight(font, 96), 1e-9);

        foreach (var style in Styles)
        {
            font.Bold = style.Bold;
            font.Italic = style.Italic;

            foreach (var dpi in Dpis)
            {
                var worst = 0d;
                var largest = string.Empty;

                foreach (var sample in Samples)
                {
                    var delta = Math.Abs(adapter.GetTextWidth(sample, font, dpi) - baseline.GetTextWidth(sample, font, dpi));

                    if (delta > worst)
                    {
                        worst = delta;
                        largest = sample;
                    }
                }

                var tolerance = Tolerance(style.Bold, style.Italic, dpi);
                Check(
                    $"width {StyleName(style.Bold, style.Italic)} {dpi} dpi",
                    worst <= tolerance,
                    $"max |delta| {worst.ToString("0.####", Invariant)} px on '{largest}' (tolerance {tolerance.ToString("0.##", Invariant)} px)");
            }
        }

        font.Bold = false;
        font.Italic = false;
        var multiline = adapter.GetTextWidth("Line one\nLine two", font, 96);
        var widest = Math.Max(
            adapter.GetTextWidth("Line one", font, 96),
            adapter.GetTextWidth("Line two", font, 96));
        Near("multiline is the widest line", multiline, widest, 1e-9);

        font.Bold = true;
        var bold = adapter.GetTextWidth("Hello world", font, 96);
        font.Bold = false;
        var regular = adapter.GetTextWidth("Hello world", font, 96);
        Check("bold selects its own face", Math.Abs(bold - regular) > 0.01, $"bold {bold.ToString("0.####", Invariant)} vs regular {regular.ToString("0.####", Invariant)} px");

        Check("missing glyph is a named error", Throws<ArgumentException>(() => adapter.GetTextWidth("A\u0301", font, 96)), "Carlito lacks U+0301; ArgumentException");
        Check("picture is refused", Throws<NotSupportedException>(() => adapter.GetPictureInfo(new MemoryStream(new byte[] { 1, 2, 3 }), XLPictureFormat.Unknown)), "NotSupportedException");
        Check("empty font is refused", Throws<ArgumentException>(() => PdfTypeface.FromTrueType(ReadOnlyMemory<byte>.Empty)), "ArgumentException");
        Check("malformed font is refused", Throws<ArgumentException>(() => PdfTypeface.FromTrueType(new byte[] { 0, 1, 2, 3 })), "ArgumentException");
        var cffMessage = string.Empty;
        try
        {
            _ = PdfTypeface.FromTrueType(File.ReadAllBytes(Path.Combine(assets, "cff-otto-header.bin")));
        }
        catch (NotSupportedException error)
        {
            cffMessage = error.Message;
        }

        Check("PostScript (CFF) outlines are refused by name", cffMessage.Contains("CFF", StringComparison.Ordinal), cffMessage);

        var expected = adapter.GetTextWidth("Hello world", font, 96);
        var results = new double[8];
        Parallel.For(0, results.Length, index => results[index] = adapter.GetTextWidth("Hello world", font, 96));
        Check("shared font is thread-safe", results.All(value => Math.Abs(value - expected) <= 1e-9), "8 parallel measurements equal");

        var latoBytes = File.ReadAllBytes(Path.Combine(assets, "Lato-Regular.ttf"));
        var latoFace = PdfTypeface.FromTrueType(latoBytes);
        var latoAdapter = new XlsxGraphicEngine(new FontSet(latoBytes));
        var latoBaseline = Baselines.Create(assets, "Lato-Regular.ttf");
        var latoFont = workbook.Worksheets.Add("Lato").Cell(1, 1).Style.Font;
        latoFont.FontName = latoFace.Name;
        latoFont.FontSize = 11;

        Check("Lato hhea metrics pinned", latoFace.Metrics.Ascent == 1974 && latoFace.Metrics.Descent == -426, $"ascent {latoFace.Metrics.Ascent.ToString(Invariant)}, descent {latoFace.Metrics.Descent.ToString(Invariant)}");
        Near("Lato height matches ClosedXML (hhea)", latoAdapter.GetTextHeight(latoFont, 96), latoBaseline.GetTextHeight(latoFont, 96), 1e-9);
        Near("Lato descent matches ClosedXML (hhea)", latoAdapter.GetDescent(latoFont, 96), latoBaseline.GetDescent(latoFont, 96), 1e-9);
        Near("Lato combining mark measures", latoAdapter.GetTextWidth("A\u0301", latoFont, 96), latoBaseline.GetTextWidth("A\u0301", latoFont, 96), 0.5);

        Console.WriteLine(failures == 0 ? "verify: all checks passed" : $"verify: {failures} check(s) failed");
        return failures;

        void Check(string name, bool passed, string detail)
        {
            if (!passed)
            {
                failures++;
            }

            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name} — {detail}");
        }

        void Near(string name, double measured, double reference, double tolerance) =>
            Check(name, Math.Abs(measured - reference) <= tolerance, $"{measured.ToString("0.########", Invariant)} vs {reference.ToString("0.########", Invariant)}");
    }

    private static double Tolerance(bool bold, bool italic, double dpi) =>
        (bold || italic) ? 5.0 : (dpi <= 96 ? 1.0 : 2.0);

    private static string StyleName(bool bold, bool italic) => (bold, italic) switch
    {
        (true, true) => "bold-italic",
        (true, false) => "bold",
        (false, true) => "italic",
        _ => "regular",
    };

    private static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }
}
