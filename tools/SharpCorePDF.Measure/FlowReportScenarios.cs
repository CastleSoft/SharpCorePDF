using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Measure;

/// <summary>
/// Measures the bounded-memory streaming report renderer on a 1,000-page mixed rich flow report and a
/// 2,000-page control: inline runs, nested lists, callouts, images, headings/outlines and footnotes.
/// </summary>
internal static class FlowReportScenarios
{
    private const int Rounds = 5;
    private const string SamplePngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAABgAAAAMCAYAAAB4MH11AAAAKUlEQVR4nGNkYJj2n4uBgYFWmIVBhIGmgGXUAkJgNIgIgtEgIghoHkQAddMDhf4wDO4AAAAASUVORK5CYII=";

    public static async Task RunAsync()
    {
        var helm = PdfTypeface.Standard(StandardFont.Helvetica);
        var authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = PdfContentCompression.Flate,
        };
        var options = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions { Authoring = authoring, LeaveOpen = true },
            Metadata = new PdfMetadata { Title = "Mixed rich flow report" },
        };

        Console.WriteLine(
            $"environment: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}, "
            + $"{Environment.ProcessorCount} logical cores, server GC {GCSettings.IsServerGC}");
        Console.WriteLine("flow report streaming: two-pass with header/footer {page} of {pages}; mixed rich content per page; destination counting only");
        Console.WriteLine();

        await RenderAsync(MixedReport(200, helm, maxFootnotes: 200), options).ConfigureAwait(false);

        foreach (var groups in new[] { 1_000, 2_000 })
        {
            var layout = MixedReport(groups, helm, maxFootnotes: groups);
            var results = new List<(long Allocated, double ElapsedMs, long Output, long Live)>();
            var outputHash = string.Empty;
            var pageCount = 0;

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
            }

            using (var buffered = new MemoryStream())
            {
                await layout.RenderAsync(buffered, options).ConfigureAwait(false);
                var bytes = buffered.ToArray();
                pageCount = (await new PdfInspectorService(new PdfDocumentReader())
                    .InspectAsync(new PdfByteArraySource(bytes, "mixed-flow-report.pdf"), cancellationToken: CancellationToken.None)
                    .ConfigureAwait(false)).PageCount;
                outputHash = Convert.ToHexString(SHA256.HashData(bytes));
            }

            var allocatedMedian = Median(results.Select(row => (double)row.Allocated));
            var elapsedMedian = Median(results.Select(row => row.ElapsedMs));
            var first = results[0];

            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{groups,5:N0} groups, {pageCount:N0} pages | allocated {allocatedMedian / 1024:N0} KB | wall {elapsedMedian:F2} ms | output {first.Output:N0} B | live after GC {first.Live / (1024d * 1024d):F2} MB"));

            if (groups == 1_000)
            {
                Console.WriteLine($"      deterministic SHA-256 (Flate, fixed identity): {outputHash}");
            }
        }
    }

    private static async Task RenderAsync(PdfReportLayout layout, PdfReportStreamingOptions options)
    {
        using var destination = new CountingStream();
        await layout.RenderAsync(destination, options).ConfigureAwait(false);
    }

    /// <summary>Builds the mixed rich flow report: one rich group per page.</summary>
    /// <param name="pages">The number of page groups.</param>
    /// <param name="face">The standard face.</param>
    /// <param name="maxFootnotes">The footnote quota; the default when omitted.</param>
    /// <returns>The layout.</returns>
    public static PdfReportLayout MixedReport(int pages, PdfTypeface face, int? maxFootnotes = null)
    {
        var bodyText = new PdfTextStyle(face, 9, leading: 11);
        var body = new PdfReportTextStyle(bodyText);
        var bold = new PdfReportTextStyle(new PdfTextStyle(PdfTypeface.Standard(StandardFont.HelveticaBold), 9, leading: 11));
        var accent = new PdfReportTextStyle(bodyText, new PdfColor(40, 90, 150), underline: true);
        var headingStyle = new PdfTextStyle(face, 10, leading: 13);
        var markerStyle = new PdfReportTextStyle(new PdfTextStyle(face, 9, leading: 11));
        var image = Convert.FromBase64String(SamplePngBase64);
        var listOptions = new PdfReportListOptions(PdfReportListKind.Numeric, markerStyle: markerStyle, indentPerLevel: 14, markerGap: 3);
        var childOptions = new PdfReportListOptions(PdfReportListKind.Bullet, bulletGlyph: "-", markerStyle: markerStyle, indentPerLevel: 14, markerGap: 3);
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(360, 230),
            Margins = PdfReportMargins.Uniform(16),
            Header = PdfReportBand.Text("Mixed rich flow report", new PdfTextStyle(face, 8, leading: 10)),
            Footer = PdfReportBand.Text("Page {page} of {pages}", new PdfTextStyle(face, 8, leading: 10), PdfReportBandAlignment.Right),
            MaxFootnotes = maxFootnotes ?? 1_000,
        });

        for (var index = 1; index <= pages; index++)
        {
            var page = index;
            layout
                .AddHeading(
                    string.Create(CultureInfo.InvariantCulture, $"Group {page}"),
                    headingStyle,
                    level: 1,
                    options: new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether))
                .AddRichParagraph(
                    [
                        PdfReportInline.Text(string.Create(CultureInfo.InvariantCulture, $"Group {page} "), body),
                        PdfReportInline.Text("rich", bold),
                        PdfReportInline.Text(" runs", body),
                        PdfReportInline.LineBreak,
                        PdfReportInline.Text("Line two wraps mixed styles with a link", body),
                        PdfReportInline.Text(" anchor", accent),
                        PdfReportInline.LineBreak,
                        PdfReportInline.Image(image, 24, 12, altText: "badge"),
                        PdfReportInline.Text(" inline image line", body),
                        PdfReportInline.LineBreak,
                        PdfReportInline.Text("Final line with a footnote", body),
                        PdfReportInline.Footnote(
                            string.Create(CultureInfo.InvariantCulture, $"Footnote body for group {page}."),
                            new PdfReportTextStyle(new PdfTextStyle(face, 8, leading: 10))),
                    ],
                    new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether))
                .AddList(
                    [
                        new PdfReportListItem(
                            [PdfReportInline.Text(string.Create(CultureInfo.InvariantCulture, $"Ordered item {page}"), body)],
                            children: [PdfReportListItem.Text("Child item", body)],
                            childOptions: childOptions),
                        PdfReportListItem.Text("Second item", body),
                    ],
                    listOptions)
                .AddRichCallout(
                    "Note",
                    [PdfReportInline.Text(string.Create(CultureInfo.InvariantCulture, $"Callout for group {page}."), body)],
                    new PdfReportBlockStyle
                    {
                        Background = PdfReportBlockStyle.Callout.Background,
                        AccentBar = PdfReportBlockStyle.Callout.AccentBar,
                        Padding = PdfReportThickness.Symmetric(8d, 4d),
                        SpaceAfter = 4d,
                    });
        }

        return layout;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return sorted[sorted.Length / 2];
    }
}
