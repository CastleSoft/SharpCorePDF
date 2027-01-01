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
/// Measures the visual report paths requested by issue #67: a styled 5-page invoice table, a mixed visual
/// report combining templates, a styled table, rich flow, callouts and a closing block, and a 1,000-page
/// styled statement, comparing in-memory and streaming rendering where practical.
/// </summary>
internal static class ReportVisualScenarios
{
    private const int Rounds = 3;
    private const int RowsPerPage = 21;
    private const string LogoPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAASElEQVR4nJXCQRFAAAAAwYsggggiiCCCCJ73FEEEEUQQQQQRRJDhdhYwHmwZbZlsmW1ZbFlt2WzZbTlsOW25bLlteWx5bflMfwjC8AFiUcCcAAAAAElFTkSuQmCC";

    /// <summary>Runs the visual report rows and prints them.</summary>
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
        var streaming = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions { Authoring = authoring, LeaveOpen = true },
        };

        Console.WriteLine(
            $"environment: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}, "
            + $"{Environment.ProcessorCount} logical cores, server GC {GCSettings.IsServerGC}");
        Console.WriteLine("report visual scenarios: fixed identity, Flate, font/image/model prepared before the measured window; streaming destination counts only");
        Console.WriteLine();

        var warmup = await StreamAsync(StyledTable(10, face, style, image), streaming).ConfigureAwait(false);
        _ = await BuilderAsync(StyledTable(5, face, style, image), authoring).ConfigureAwait(false);
        _ = warmup;

        await MeasurePairAsync("5-page styled invoice table", StyledTable(5, face, style, image), authoring, streaming).ConfigureAwait(false);
        await MeasurePairAsync("5-page mixed visual report (templates + styled table + rich flow + callout + closing block)", MixedVisual(face, style, image), authoring, streaming).ConfigureAwait(false);
        await MeasureBuilderOnlyAsync("100-page styled statement (in-memory builder)", StyledTable(100, face, style, image), authoring).ConfigureAwait(false);
        await MeasureStreamOnlyAsync("100-page styled statement (streaming)", StyledTable(100, face, style, image), streaming).ConfigureAwait(false);
        await MeasureStreamOnlyAsync("1,000-page styled statement (streaming)", StyledTable(1_000, face, style, image), streaming).ConfigureAwait(false);
        await MeasureStreamOnlyAsync("2,000-page styled statement (streaming)", StyledTable(2_000, face, style, image), streaming).ConfigureAwait(false);
    }

    private static async Task MeasurePairAsync(
        string label,
        PdfReportLayout layout,
        PdfAuthoringOptions authoring,
        PdfReportStreamingOptions streaming)
    {
        var builder = await MeasureBuilderAsync(label + " (in-memory builder)", layout, authoring).ConfigureAwait(false);
        var stream = await MeasureStreamAsync(label + " (streaming, two-pass)", layout, streaming).ConfigureAwait(false);
        Console.WriteLine($"      builder/streaming byte parity: {(builder.Bytes.AsSpan().SequenceEqual(stream.Bytes) ? "identical" : "DIFFERENT")}; builder SHA-256 {builder.Hash}; streaming SHA-256 {stream.Hash}");
    }

    private static async Task<(byte[] Bytes, string Hash)> MeasureBuilderAsync(
        string label,
        PdfReportLayout layout,
        PdfAuthoringOptions authoring)
    {
        var results = new List<(long Allocated, double ElapsedMs, long Output, long Live)>();
        byte[] bytes = [];
        for (var round = 0; round < Rounds; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            bytes = layout.Render(PdfDocumentBuilder.Create(authoring)).ToArray();
            watch.Stop();
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            results.Add((allocated, watch.Elapsed.TotalMilliseconds, bytes.LongLength, GC.GetTotalMemory(forceFullCollection: false)));
        }

        PrintRow(label, results, bytes);
        return (bytes, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static async Task MeasureBuilderOnlyAsync(
        string label,
        PdfReportLayout layout,
        PdfAuthoringOptions authoring) =>
        _ = await MeasureBuilderAsync(label, layout, authoring).ConfigureAwait(false);

    private static async Task<(byte[] Bytes, string Hash)> MeasureStreamAsync(
        string label,
        PdfReportLayout layout,
        PdfReportStreamingOptions streaming)
    {
        var results = new List<(long Allocated, double ElapsedMs, long Output, long Live)>();
        byte[] bytes = [];
        for (var round = 0; round < Rounds; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var destination = new CountingStream();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            await layout.RenderAsync(destination, streaming).ConfigureAwait(false);
            watch.Stop();
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            results.Add((allocated, watch.Elapsed.TotalMilliseconds, destination.Written, GC.GetTotalMemory(forceFullCollection: false)));
            if (round == 0)
            {
                using var buffered = new MemoryStream();
                await layout.RenderAsync(buffered, streaming).ConfigureAwait(false);
                bytes = buffered.ToArray();
            }
        }

        PrintRow(label, results, bytes);
        return (bytes, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static async Task MeasureStreamOnlyAsync(
        string label,
        PdfReportLayout layout,
        PdfReportStreamingOptions streaming) =>
        _ = await MeasureStreamAsync(label, layout, streaming).ConfigureAwait(false);

    private static void PrintRow(string label, List<(long Allocated, double ElapsedMs, long Output, long Live)> results, byte[] bytes)
    {
        var allocated = Median(results.Select(row => (double)row.Allocated));
        var elapsed = Median(results.Select(row => row.ElapsedMs));
        var output = results[0].Output;
        var live = results[0].Live;
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{label} | allocated {allocated / 1024:N0} KB | wall {elapsed:F2} ms | output {output:N0} B | live after GC {live / (1024d * 1024d):F2} MB"));
        Console.WriteLine($"      deterministic SHA-256: {Convert.ToHexString(SHA256.HashData(bytes))}");
    }

    private static PdfReportTable StyledTableModel(int pages, PdfTypeface face, PdfTextStyle style, PdfImage image)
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

        return PdfReportTable.FromRows(columns, rows);
    }

    internal static PdfImage Logo() => PdfImage.Open(Convert.FromBase64String(LogoPngBase64));

    internal static PdfReportLayout StyledTable(int pages, PdfTypeface face, PdfTextStyle style, PdfImage image)
    {
        var table = StyledTableModel(pages, face, style, image);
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

    private static PdfReportLayout MixedVisual(PdfTypeface face, PdfTextStyle style, PdfImage image)
    {
        var panel = new PdfReportStyle(
            PdfReportFill.Solid(PdfColor.FromRgb(238, 243, 248)),
            PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(31, 58, 95)),
            PdfReportThickness.Uniform(5),
            PdfReportCornerRadius.Uniform(2));
        var table = StyledTableModel(5, face, style, image);
        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(420, 320),
            Margins = PdfReportMargins.Uniform(16),
            Title = "Mixed visual report",
            Footer = PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Right),
            DefaultPageTemplate = new PdfReportPageTemplate
            {
                BackgroundPainter = (surface, context) => surface.DrawRectangle(
                    new PdfRectangle(0, 0, context.PageSize.WidthPoints, context.PageSize.HeightPoints),
                    new PdfPaint(PdfColor.FromRgb(247, 249, 252)),
                    stroke: null),
            },
            FirstPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("MIXED - {section}", style) },
            OddPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("Mixed - {section}", style) },
            EvenPageTemplate = new PdfReportPageTemplate { Header = PdfReportBand.Text("Mixed - {title}", style, PdfReportBandAlignment.Right) },
            ClosingBlock = new PdfReportClosingBlock(
                new PdfReportHeading("Totals", 2, style, new PdfReportBlockOptions(spaceBefore: 4, keepWithNext: true)),
                new PdfReportCallout("Closing total: 42.00", new PdfReportTextStyle(style), panel)),
        };
        var layout = new PdfReportLayout(options);
        layout
            .AddSection(new PdfReportSection("Overview"))
            .AddHeading("Mixed visual report", 1, style, new PdfReportBlockOptions(spaceAfter: 3, keepWithNext: true))
            .AddRichParagraph([PdfReportInline.Text("Rich flow paragraph above a styled table.", new PdfReportTextStyle(style))])
            .AddList([PdfReportListItem.Text("First mixed item", new PdfReportTextStyle(style)), PdfReportListItem.Text("Second mixed item", new PdfReportTextStyle(style))], new PdfReportListOptions(PdfReportListKind.Bullet, bulletGlyph: "-", markerStyle: new PdfReportTextStyle(style)))
            .AddTableOfContents(new PdfReportTableOfContentsOptions(new PdfReportTextStyle(style)));
        layout
            .AddTable(table, new PdfReportTableOptions(new PdfTextStyle(face, 8, PdfColor.White, 10), style, cellPadding: 1)
            {
                TableStyle = new PdfReportStyleOverride(
                    background: PdfReportFill.Solid(PdfColor.White),
                    border: PdfReportBorder.Uniform(0.5, PdfColor.Black),
                    padding: new PdfReportThickness(1, 3, 1, 3)),
            })
            .AddCallout("Composition callout after the table.", new PdfReportTextStyle(style), panel)
            .AddHorizontalRule(PdfReportBorderSide.Dashed(0.75, PdfColor.FromRgb(64, 64, 64)), 0.8)
            .AddSpacer(4);
        return layout;
    }

    private static async Task<long> StreamAsync(PdfReportLayout layout, PdfReportStreamingOptions streaming)
    {
        using var destination = new CountingStream();
        await layout.RenderAsync(destination, streaming).ConfigureAwait(false);
        return destination.Written;
    }

    private static async Task<byte[]> BuilderAsync(PdfReportLayout layout, PdfAuthoringOptions authoring) =>
        await Task.Run(() => layout.Render(PdfDocumentBuilder.Create(authoring)).ToArray()).ConfigureAwait(false);

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return sorted[sorted.Length / 2];
    }
}
