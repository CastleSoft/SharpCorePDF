using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Measure;

/// <summary>
/// Measures the bounded-memory streaming path for a 100-page styled visual table (5 columns, borders,
/// alternating fills, a repeated header and repeated image cells) and a 200-page control of the same shape.
/// </summary>
internal static class ReportTableScenarios
{
    private const int Rounds = 3;
    private const int RowsPerPage = 21;
    private const string LogoPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAASElEQVR4nJXCQRFAAAAAwYsggggiiCCCCJ73FEEEEUQQQQQRRJDhdhYwHmwZbZlsmW1ZbFlt2WzZbTlsOW25bLlteWx5bflMfwjC8AFiUcCcAAAAAElFTkSuQmCC";

    /// <summary>Runs the styled-table rows and prints them.</summary>
    /// <returns>A task that completes when the rows were printed.</returns>
    public static async Task RunAsync()
    {
        var face = PdfTypeface.FromTrueType(
            File.ReadAllBytes(Path.Combine("examples", "SharpCorePDF.Examples", "Assets", "DejaVuSans-subset.ttf")));
        var style = new PdfTextStyle(face, 8, leading: 10);
        var image = PdfImage.Open(Convert.FromBase64String(LogoPngBase64));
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
        Console.WriteLine("report tables: two-pass styled 5-column table (borders, fills, repeated header, images); font, image and rows prepared before the window; destination counting only");
        Console.WriteLine();

        var warmup = StyledTable(10, face, style, image);
        await RenderAsync(warmup, options).ConfigureAwait(false);

        foreach (var pages in new[] { 100, 200 })
        {
            var layout = StyledTable(pages, face, style, image);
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

                if (pages == 100 && round == 0)
                {
                    using var buffered = new MemoryStream();
                    await layout.RenderAsync(buffered, options).ConfigureAwait(false);
                    outputHash = Convert.ToHexString(SHA256.HashData(buffered.ToArray()));
                }
            }

            var allocatedMedian = Median(results.Select(row => (double)row.Allocated));
            var elapsedMedian = Median(results.Select(row => row.ElapsedMs));
            var output = results[0].Output;
            var liveAfter = results[0].Live;

            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{pages,5:N0} pages, {pages * RowsPerPage:N0} styled rows | allocated {allocatedMedian / 1024:N0} KB | wall {elapsedMedian:F2} ms | output {output:N0} B | live after GC {liveAfter / (1024d * 1024d):F2} MB"));

            if (pages == 100)
            {
                Console.WriteLine($"      deterministic SHA-256 (Flate, fixed identity): {outputHash}");
            }
        }
    }

    private static async Task<long> RenderAsync(PdfReportLayout layout, PdfReportStreamingOptions options)
    {
        using var destination = new CountingStream();
        await layout.RenderAsync(destination, options).ConfigureAwait(false);
        return destination.Written;
    }

    private static PdfReportLayout StyledTable(int pages, PdfTypeface face, PdfTextStyle style, PdfImage image)
    {
        var imageStyle = new PdfReportImageStyle(fit: PdfReportImageFit.Contain, maxWidth: 8d, maxHeight: 8d);
        var columns = new[]
        {
            new PdfReportTableColumn("Code", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 48d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Description", 2) { MinWidth = 110d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Qty", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 42d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 60d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Logo", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 40d, VerticalAlignment = PdfReportVerticalAlignment.Center },
        };
        var light = PdfReportFill.Solid(PdfColor.FromRgb(242, 244, 248));
        var dark = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 110));
        var bodyRows = pages * RowsPerPage;
        var rows = new List<PdfReportTableRow>(bodyRows + 1)
        {
            PdfReportTableRow.Header(
                [
                    PdfReportTableCell.Text("Code"),
                    PdfReportTableCell.Text("Description"),
                    PdfReportTableCell.Text("Qty"),
                    PdfReportTableCell.Text("Amount"),
                    PdfReportTableCell.Text("Logo"),
                ],
                style: new PdfReportStyleOverride(background: dark, border: PdfReportBorder.Uniform(0.75, PdfColor.Black))),
        };

        for (var index = 1; index <= bodyRows; index++)
        {
            rows.Add(PdfReportTableRow.Body(
                [
                    PdfReportTableCell.Text($"R{index:D4}"),
                    PdfReportTableCell.Text($"Statement line {index:D4} with styled description"),
                    PdfReportTableCell.Text(index.ToString(CultureInfo.InvariantCulture)),
                    PdfReportTableCell.Text($"{index}.00"),
                    PdfReportTableCell.Image(image, "logo", imageStyle),
                ],
                style: index % 2 == 0 ? new PdfReportStyleOverride(background: light) : null));
        }

        var table = PdfReportTable.FromRows(columns, rows);
        var options = new PdfReportTableOptions(new PdfTextStyle(face, 8, PdfColor.White, 10), style, cellPadding: 1)
        {
            TableStyle = new PdfReportStyleOverride(
                background: PdfReportFill.Solid(PdfColor.White),
                border: PdfReportBorder.Uniform(0.5, PdfColor.Black),
                padding: new PdfReportThickness(1, 3, 1, 3)),
        };
        var layoutOptions = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(420, 320),
            Margins = PdfReportMargins.Uniform(16),
            Header = PdfReportBand.Text("Styled statement", style),
            Footer = PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Right),
        };
        var layout = new PdfReportLayout(layoutOptions);
        layout.AddTable(table, options);
        return layout;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return sorted[sorted.Length / 2];
    }
}
