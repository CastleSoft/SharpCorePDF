using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Measure;

/// <summary>
/// Measures the compact navigation workload (1,000 pages, 1,000 URL links, one internal link, 11
/// bookmarks and one XMP packet) beside the plain streaming statement for both compressions.
/// </summary>
internal static class NavigationScenarios
{
    private const int Rounds = 5;
    internal const string NavigationPacket = """
        <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
           <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Statement with report navigation</rdf:li></rdf:Alt></dc:title>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        <?xpacket end="w"?>
        """;

    public static async Task RunAsync()
    {
        var body = PdfTypeface.FromTrueType(
            File.ReadAllBytes(Path.Combine("examples", "SharpCorePDF.Examples", "Assets", "DejaVuSans-subset.ttf")));
        var authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
        };

        Console.WriteLine(
            $"environment: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}, "
            + $"{Environment.ProcessorCount} logical cores, server GC {GCSettings.IsServerGC}");
        Console.WriteLine("report navigation: 1,000 pages, 1,000 URL links, 1 internal link, 11 bookmarks, 1 XMP packet; fixed identity; destination counting only");
        Console.WriteLine();

        foreach (var compression in new[] { PdfContentCompression.None, PdfContentCompression.Flate })
        {
            var options = new PdfStreamingWriterOptions
            {
                Authoring = authoring with { ContentCompression = compression },
                LeaveOpen = true,
            };

            var baseline = await MeasureAsync(
                () => AuthoringScenarios.StatementStreamingAsync(options, body),
                capture: null).ConfigureAwait(false);
            var navigation = await MeasureAsync(
                () => AuthoringScenarios.StatementStreamingNavigationBudgetAsync(options, body, NavigationPacket),
                capture: () => CaptureAsync(options, body)).ConfigureAwait(false);

            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{compression,-5} plain statement    | allocated {baseline.Allocated / 1024:N0} KB | wall {baseline.ElapsedMs:F2} ms | output {baseline.Written:N0} B"));
            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{compression,-5} with navigation  | allocated {navigation.Allocated / 1024:N0} KB | wall {navigation.ElapsedMs:F2} ms | output {navigation.Written:N0} B | navigation delta {navigation.Allocated - baseline.Allocated:N0} B | live after GC {navigation.Live / (1024d * 1024d):F2} MB"));
            Console.WriteLine($"      deterministic SHA-256 ({compression}, fixed identity): {navigation.Hash}");
        }
    }

    private static async Task<byte[]> CaptureAsync(PdfStreamingWriterOptions options, PdfTypeface body)
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);
        writer.WithMetadata(new PdfMetadata { Title = "Statement with report navigation" })
            .WithXmp(System.Text.Encoding.UTF8.GetBytes(NavigationPacket));
        await RenderIntoAsync(writer, body).ConfigureAwait(false);
        await writer.CompleteAsync().ConfigureAwait(false);
        return destination.ToArray();
    }

    private static async Task RenderIntoAsync(PdfStreamingDocumentWriter writer, PdfTypeface body)
    {
        var header = new char[64];
        var line = new char[64];

        for (var index = 0; index < 1000; index++)
        {
            var number = index + 1;
            var page = writer.BeginPage(PdfPageSize.Letter);
            var headerLength = FormatHeader(header, number);
            page.DrawText(header.AsSpan(0, headerLength), 40, 36, body, 10, PdfColor.Black);

            for (var lineNumber = 1; lineNumber <= 40; lineNumber++)
            {
                var lineLength = FormatLine(line, lineNumber, number);
                page.DrawText(line.AsSpan(0, lineLength), 40, 60 + (lineNumber * 14), body, 9, PdfColor.Black);
            }

            page.DrawText("End of statement", 40, 660, body, 9, PdfColor.Black);
            page.AddLink(
                new PdfRectangle(360, 28, 572, 44),
                string.Create(CultureInfo.InvariantCulture, $"https://example.com/statement/{number}"));

            if (number == 1)
            {
                page.AddLink(new PdfRectangle(360, 40, 572, 52), new PdfDestination { PageNumber = 500 });
            }

            if (number == 1 || number % 100 == 0)
            {
                writer.AddBookmark(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number}"),
                    new PdfDestination { PageNumber = number, Area = new PdfRectangle(40, 40, 40, 40) });
            }

            await writer.CompletePageAsync().ConfigureAwait(false);
        }
    }

    private static int FormatHeader(Span<char> destination, int page)
    {
        const string Prefix = "Statement page ";
        const string Middle = " of 1000";
        Prefix.AsSpan().CopyTo(destination);
        var position = Prefix.Length;
        page.TryFormat(destination[position..], out var written, default, CultureInfo.InvariantCulture);
        position += written;
        Middle.AsSpan().CopyTo(destination[position..]);
        return position + Middle.Length;
    }

    private static int FormatLine(Span<char> destination, int line, int page)
    {
        const string Prefix = "Line ";
        const string Middle = " of statement ";
        const string Suffix = " for account 1234567890";
        Prefix.AsSpan().CopyTo(destination);
        var position = Prefix.Length;
        line.TryFormat(destination[position..], out var written, "00", CultureInfo.InvariantCulture);
        position += written;
        Middle.AsSpan().CopyTo(destination[position..]);
        position += Middle.Length;
        page.TryFormat(destination[position..], out written, "0000", CultureInfo.InvariantCulture);
        position += written;
        Suffix.AsSpan().CopyTo(destination[position..]);
        return position + Suffix.Length;
    }

    private static async Task<(long Allocated, double ElapsedMs, long Written, long Live, string Hash)> MeasureAsync(
        Func<Task<long>> build,
        Func<Task<byte[]>>? capture)
    {
        _ = await build().ConfigureAwait(false);
        var allocated = new List<long>(Rounds);
        var elapsed = new List<double>(Rounds);
        var size = 0L;

        for (var round = 0; round < Rounds; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            size = await build().ConfigureAwait(false);
            watch.Stop();
            allocated.Add(GC.GetTotalAllocatedBytes(precise: true) - before);
            elapsed.Add(watch.Elapsed.TotalMilliseconds);
        }

        allocated.Sort();
        elapsed.Sort();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var live = GC.GetTotalMemory(forceFullCollection: false);
        var hash = capture is null ? string.Empty : Convert.ToHexString(SHA256.HashData(await capture().ConfigureAwait(false)));
        _ = capture;
        return (allocated[Rounds / 2], elapsed[Rounds / 2], size, live, hash);
    }
}
