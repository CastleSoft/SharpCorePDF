using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Measure;

/// <summary>Text streaming, report streaming, navigation and composition memory-budget scenarios.</summary>
internal static partial class MemoryBudgetScenarios
{
    private const int TextStatementPages = 1_000;
    private const int TextLinesPerPage = 40;

    internal static async Task AddTextAndNavigationScenariosAsync(
        List<MemoryBudgetScenarioResult> results,
        MemoryBudgetEnvironment environment)
    {
        var face = LoadEmbeddedFace();

        foreach (var (id, compression) in new[]
        {
            ("text-streaming-none", PdfContentCompression.None),
            ("text-streaming-flate", PdfContentCompression.Flate),
        })
        {
            var options = new PdfStreamingWriterOptions
            {
                Authoring = FixedAuthoring(compression),
                LeaveOpen = true,
            };
            var tokens = new (int Page, string Token)[]
            {
                (1, "Statement page 1 of 1000"),
                (1, "Line 01 of statement 0001 for account 1234567890"),
                (1_000, "Statement page 1000 of 1000"),
                (1_000, "End of statement"),
            };
            results.Add(
                await MeasureStreamingAsync(
                    id,
                    $"1,000-page text streaming ({compression})",
                    "forward-only streaming statement, 1,000 pages x 40 lines",
                    TextStatementPages,
                    compression.ToString(),
                    environment,
                    destination => RenderTextStatementAsync(destination, options, face),
                    bytes => ValidatePdfAsync(bytes, TextStatementPages, tokens)).ConfigureAwait(false));
        }

        var style = new PdfTextStyle(face, 10, leading: 14);

        foreach (var pages in new[] { 1_000, 2_000 })
        {
            var layout = ReportStreamingScenarios.Statement(pages, face, style);
            var options = new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = FixedAuthoring(PdfContentCompression.Flate),
                    LeaveOpen = true,
                },
                Metadata = new PdfMetadata { Title = "Monthly statement" },
            };
            var tokens = new (int Page, string Token)[]
            {
                (1, "Monthly statement"),
                (1, "Statement line 00001"),
                (1, $"Page 1 of {pages}"),
                (pages, $"Statement line {pages * 42:D5}"),
                (pages, $"Page {pages} of {pages}"),
            };
            results.Add(
                await MeasureStreamingAsync(
                    $"report-streaming-text-flate-{pages}",
                    $"two-pass text report streaming ({pages:N0} pages, Flate)",
                    "two-pass report streaming with Page {page} of {pages}, 42 lines/page",
                    pages,
                    "Flate",
                    environment,
                    destination => layout.RenderAsync(destination, options, CancellationToken.None),
                    bytes => ValidatePdfAsync(bytes, pages, tokens)).ConfigureAwait(false));
        }

        foreach (var (id, compression) in new[]
        {
            ("navigation-none", PdfContentCompression.None),
            ("navigation-flate", PdfContentCompression.Flate),
        })
        {
            results.Add(
                await MeasureNavigationAsync(id, compression, face, environment).ConfigureAwait(false));
        }

        var compositionLayout = ReportCompositionScenarios.Statement(1_000, face, style);
        var compositionOptions = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = FixedAuthoring(PdfContentCompression.Flate),
                LeaveOpen = true,
            },
        };
        var compositionTokens = new (int Page, string Token)[]
        {
            (1, "First statement page"),
            (1, "Page 1 of 1001"),
            (2, "Even running header 2"),
            (1_001, "Statement closed"),
            (1_001, "Page 1001 of 1001"),
        };
        results.Add(
            await MeasureStreamingAsync(
                "composition-report-1000",
                "templated composition report streaming (1,001 pages, Flate)",
                "two-pass templates, running headers, closing block, Page {page} of {pages}",
                1_001,
                "Flate",
                environment,
                destination => compositionLayout.RenderAsync(destination, compositionOptions, CancellationToken.None),
                bytes => ValidatePdfAsync(bytes, 1_001, compositionTokens)).ConfigureAwait(false));
    }

    private static async Task<MemoryBudgetScenarioResult> MeasureNavigationAsync(
        string id,
        PdfContentCompression compression,
        PdfTypeface body,
        MemoryBudgetEnvironment environment)
    {
        var options = new PdfStreamingWriterOptions
        {
            Authoring = FixedAuthoring(compression),
            LeaveOpen = true,
        };
        var tokens = new (int Page, string Token)[]
        {
            (1, "Statement page 1 of 1000"),
            (1_000, "Statement page 1000 of 1000"),
        };

        using (var capture = new MemoryStream())
        {
            await RenderNavigationAsync(capture, options, body, withNavigation: true).ConfigureAwait(false);
            var captureBytes = capture.ToArray();
            var validation = await ValidatePdfAsync(
                captureBytes,
                TextStatementPages,
                tokens,
                expectedOutlines: 11,
                expectedLinks: 1_001).ConfigureAwait(false);
            var captureHash = Convert.ToHexString(SHA256.HashData(captureBytes));

            await RenderNavigationAsync(Stream.Null, options, body, withNavigation: false).ConfigureAwait(false);
            CollectForMeasurement();
            var baselineBefore = GC.GetTotalAllocatedBytes(precise: true);
            long baselineAllocated;

            using (var baseline = new CountingStream())
            {
                await RenderNavigationAsync(baseline, options, body, withNavigation: false).ConfigureAwait(false);
                baselineAllocated = GC.GetTotalAllocatedBytes(precise: true) - baselineBefore;
                _ = baseline.Written;
            }

            var destination = new CountingHashStream();
            CollectForMeasurement();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await RenderNavigationAsync(destination, options, body, withNavigation: true).ConfigureAwait(false);
            watch.Stop();
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            var hash = destination.GetHash();
            var deterministic = captureBytes.Length == destination.Written
                && string.Equals(captureHash, hash, StringComparison.Ordinal);
            captureBytes = [];
            CollectForMeasurement();
            var live = GC.GetTotalMemory(forceFullCollection: true);

            return new MemoryBudgetScenarioResult
            {
                Id = id,
                Label = $"1,000-page streaming navigation ({compression})",
                Workload = "1,000 pages, 1,000 URL links, 1 internal link, 11 bookmarks, 1 XMP packet",
                Pages = TextStatementPages,
                Compression = compression.ToString(),
                AllocatedBytes = allocated,
                WallMs = watch.Elapsed.TotalMilliseconds,
                OutputBytes = destination.Written,
                LiveAfterGcBytes = live,
                Deterministic = deterministic,
                Sha256 = hash,
                Validated = validation.Validated,
                Validation = validation.Detail,
                Environment = environment,
                BaselineAllocatedBytes = baselineAllocated,
                DeltaBytes = allocated - baselineAllocated,
            };
        }
    }

    private static async Task RenderTextStatementAsync(
        Stream destination,
        PdfStreamingWriterOptions options,
        PdfTypeface body)
    {
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);
        var header = new char[64];
        var line = new char[64];

        for (var index = 0; index < TextStatementPages; index++)
        {
            var number = index + 1;
            var page = writer.BeginPage(PdfPageSize.Letter);
            var headerLength = FormatHeader(header, number);
            page.DrawText(header.AsSpan(0, headerLength), 40, 36, body, 10, PdfColor.Black);

            for (var lineNumber = 1; lineNumber <= TextLinesPerPage; lineNumber++)
            {
                var lineLength = FormatLine(line, lineNumber, number);
                page.DrawText(line.AsSpan(0, lineLength), 40, 60 + (lineNumber * 14), body, 9, PdfColor.Black);
            }

            page.DrawText("End of statement", 40, 660, body, 9, PdfColor.Black);
            await writer.CompletePageAsync().ConfigureAwait(false);
        }

        await writer.CompleteAsync().ConfigureAwait(false);
    }

    private static async Task RenderNavigationAsync(
        Stream destination,
        PdfStreamingWriterOptions options,
        PdfTypeface body,
        bool withNavigation)
    {
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);

        if (withNavigation)
        {
            writer.WithMetadata(new PdfMetadata { Title = "Statement with report navigation" })
                .WithXmp(Encoding.UTF8.GetBytes(NavigationScenarios.NavigationPacket));
        }

        var header = new char[64];
        var line = new char[64];

        for (var index = 0; index < TextStatementPages; index++)
        {
            var number = index + 1;
            var page = writer.BeginPage(PdfPageSize.Letter);
            var headerLength = FormatHeader(header, number);
            page.DrawText(header.AsSpan(0, headerLength), 40, 36, body, 10, PdfColor.Black);

            for (var lineNumber = 1; lineNumber <= TextLinesPerPage; lineNumber++)
            {
                var lineLength = FormatLine(line, lineNumber, number);
                page.DrawText(line.AsSpan(0, lineLength), 40, 60 + (lineNumber * 14), body, 9, PdfColor.Black);
            }

            page.DrawText("End of statement", 40, 660, body, 9, PdfColor.Black);

            if (withNavigation)
            {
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
            }

            await writer.CompletePageAsync().ConfigureAwait(false);
        }

        await writer.CompleteAsync().ConfigureAwait(false);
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
}
