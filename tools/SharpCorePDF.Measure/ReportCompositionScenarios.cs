using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Measure;

/// <summary>
/// Measures the bounded-memory streaming report renderer on a 1,000-page statement with page templates,
/// running headers, a closing block and the same fixed identity as the streaming report row.
/// </summary>
internal static class ReportCompositionScenarios
{
    private const int Rounds = 3;
    private const int LinesPerPage = 42;

    /// <summary>Runs the composition streaming rows and prints them.</summary>
    /// <returns>A task that completes when the rows were printed.</returns>
    public static async Task RunAsync()
    {
        var face = PdfTypeface.FromTrueType(
            File.ReadAllBytes(Path.Combine("examples", "SharpCorePDF.Examples", "Assets", "DejaVuSans-subset.ttf")));
        var style = new PdfTextStyle(face, 10, leading: 14);
        var authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = PdfContentCompression.Flate,
        };
        var options = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions { Authoring = authoring, LeaveOpen = true },
        };

        Console.WriteLine(
            $"environment: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}, "
            + $"{Environment.ProcessorCount} logical cores, server GC {GCSettings.IsServerGC}");
        Console.WriteLine("report composition: two-pass templates, running headers, {page}/{pages}, closing block; font and statement prepared before the window");
        Console.WriteLine();

        var warmup = Statement(100, face, style);
        await RenderAsync(warmup, options).ConfigureAwait(false);
        var layout = Statement(1_000, face, style);
        var results = new List<(long Allocated, double ElapsedMs, long Output, long Live)>();
        var outputHash = string.Empty;

        for (var round = 0; round < Rounds; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var destination = new CountingStream();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            await layout.RenderAsync(destination, options).ConfigureAwait(false);
            watch.Stop();
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var live = GC.GetTotalMemory(forceFullCollection: false);
            results.Add((allocated, watch.Elapsed.TotalMilliseconds, destination.Written, live));

            if (round == 0)
            {
                using var buffered = new MemoryStream();
                await layout.RenderAsync(buffered, options).ConfigureAwait(false);
                outputHash = Convert.ToHexString(SHA256.HashData(buffered.ToArray()));
            }
        }

        var allocatedMedian = Median(results.Select(row => (double)row.Allocated));
        var elapsedMedian = Median(results.Select(row => row.ElapsedMs));
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"1,000 pages + closing, {1_000 * LinesPerPage:N0} lines | allocated {allocatedMedian / 1024:N0} KB | wall {elapsedMedian:F2} ms | output {results[0].Output:N0} B | live after GC {results[0].Live / (1024d * 1024d):F2} MB"));
        Console.WriteLine($"      deterministic SHA-256 (Flate, fixed identity): {outputHash}");
    }

    private static async Task<long> RenderAsync(PdfReportLayout layout, PdfReportStreamingOptions options)
    {
        using var destination = new CountingStream();
        await layout.RenderAsync(destination, options).ConfigureAwait(false);
        return destination.Written;
    }

    internal static PdfReportLayout Statement(int pages, PdfTypeface face, PdfTextStyle style)
    {
        var bandStyle = new PdfTextStyle(face, 8, leading: 12);
        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(595, 708),
            Margins = PdfReportMargins.Uniform(48),
            Title = "Templated statement",
            DefaultPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("Monthly statement", bandStyle),
            },
            FirstPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("First statement page", bandStyle, PdfReportBandAlignment.Center),
            },
            OddPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("Odd running header {page}", bandStyle),
            },
            EvenPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("Even running header {page}", bandStyle, PdfReportBandAlignment.Right),
            },
            Footer = PdfReportBand.Text("Page {page} of {pages}", bandStyle, PdfReportBandAlignment.Right),
            ClosingBlock = new PdfReportClosingBlock(new PdfReportCallout(
                "Statement closed",
                new PdfReportTextStyle(style),
                new PdfReportStyle(
                    PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8)),
                    PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
                    PdfReportThickness.Uniform(5)))),
        };
        var statement = new StringBuilder(pages * 260);
        var lines = pages * LinesPerPage;

        for (var line = 1; line <= lines; line++)
        {
            if (line > 1)
            {
                statement.Append('\n');
            }

            statement.Append(CultureInfo.InvariantCulture, $"Statement line {line:D5} | amount 123.45");
        }

        var layout = new PdfReportLayout(options);
        layout.AddParagraph(statement.ToString(), style);
        return layout;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return sorted[sorted.Length / 2];
    }
}
