using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using OpenNetPdf;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Sources;
using SharpCorePDF.Measure;

namespace SharpCorePDF.Competitive;

/// <summary>
/// Head-to-head large-file benchmarks for SharpCorePDF and OpenNetPDF on deterministic padded fixtures.
/// </summary>
/// <remarks>
/// Rows with <c>LimitProfile = "default"</c> show out-of-the-box limit behaviour; rows with a raised or
/// explicit profile show comparison capability with documented limits. Allocation is the process-wide
/// <see cref="GC.GetTotalAllocatedBytes(bool)"/> delta per operation; wall time is reported as a median
/// beside it and is never a regression gate on a shared host.
/// </remarks>
internal static class LargeFileBenchmarks
{
    private const long RaisedMaxSourceBytes = 1024L * 1024 * 1024;
    private const long RaisedMaxInputBytes = 1024L * 1024 * 1024;

    private static readonly string[] DefaultCaveats =
    [
        "Fixtures are generated deterministically in the local temp folder; no external PDF or network download is used.",
        "Managed allocation is GC.GetTotalAllocatedBytes(true) around one operation after warm-ups; RSS, native memory and process peak are not measured.",
        "The OS page cache is warm during repeated iterations; wall times are informational and not gated.",
        "Default-limit rows (LimitProfile=default) record refusals or out-of-the-box behaviour; raised-limit rows are not defaults and state their configured limits in the Limits column.",
        "OpenNetPDF's MaxInputBytes default is 256 MiB (refuses the 500 and 560 MiB fixtures); SharpCorePDF's MaxSourceBytes default is 512 MiB (refuses the 560 MiB fixture on the full-read path).",
    ];

    public static async Task<int> RunAsync(
        string root,
        string output,
        CliOptions options,
        string[] args,
        CancellationToken cancellationToken)
    {
        var sizes = ParseSizes(options.LargeFileSizes);

        if (sizes.Length == 0)
        {
            Console.Error.WriteLine("--large-file-sizes must name at least one positive MiB size, for example 100,500,560.");
            return 2;
        }

        var engines = ResolveEngines(options.Engine);
        if (engines.Length == 0)
        {
            Console.Error.WriteLine($"No large-file engine named '{options.Engine}'. Known engines: SharpCorePDF, OpenNetPDF.");
            return 2;
        }

        var scratch = Path.Combine(Path.GetTempPath(), "scpdf-assets");
        var fixtures = new List<LargeFileFixtureInfo>();
        foreach (var size in sizes)
        {
            Console.WriteLine($"Preparing deterministic {size} MiB fixture...");
            fixtures.Add(LargeFileFixture.Ensure(root, scratch, size));
        }

        var rows = new List<LargeFileRow>();
        foreach (var fixture in fixtures)
        {
            foreach (var engine in engines)
            {
                Console.WriteLine($"Running {engine} on {fixture.SizeMiB} MiB...");
                if (engine == "SharpCorePDF")
                {
                    rows.AddRange(await RunSharpCorePdfAsync(fixture, options, cancellationToken));
                }
                else
                {
                    rows.AddRange(await RunOpenNetPdfAsync(fixture, options, cancellationToken));
                }
            }
        }

        var sharpVersion = InformationalVersion(typeof(PdfDocumentReader).Assembly);
        var openNetVersion = InformationalVersion(typeof(PdfDocument).Assembly);
        var environment = new LargeFileEnvironment(
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.ProcessorCount,
            GCSettings.IsServerGC,
            options.Warmups,
            options.Iterations,
            sharpVersion,
            openNetVersion,
            string.Join(' ', args));
        var pins = new List<LargeFilePin>
        {
            new("SharpCorePDF", "repository commit under test", sharpVersion),
            new("OpenNetPDF", "NuGet OpenNetPdf 0.1.0 (pinned in packages.lock.json)", openNetVersion),
        };
        var report = new LargeFileReport(
            DateTimeOffset.UtcNow,
            environment,
            pins,
            fixtures.Select(fixture => new LargeFileFixtureReport(
                fixture.SizeMiB,
                fixture.SizeBytes,
                fixture.Sha256,
                fixture.SourceSha256,
                "2-page Lato TrueType sentinel document padded with 81-byte comment lines before startxref"))
                .ToArray(),
            rows,
            DefaultCaveats);

        var written = await LargeFileReportWriter.WriteAsync(output, report, cancellationToken);
        foreach (var path in written)
        {
            Console.WriteLine($"Wrote {path}");
        }

        var errors = rows.Count(row => row.Status == "Error");
        return errors == 0 ? 0 : 1;
    }

    private static async Task<IReadOnlyList<LargeFileRow>> RunSharpCorePdfAsync(
        LargeFileFixtureInfo fixture,
        CliOptions options,
        CancellationToken cancellationToken)
    {
        var path = fixture.Path;
        var defaultOptions = PdfEngineOptions.Default;
        var raisedOptions = PdfEngineOptions.Default with { MaxSourceBytes = RaisedMaxSourceBytes };
        var lazyOptions = PdfEngineOptions.Default with { UseSeekBasedRead = true };
        var automaticOptions = PdfEngineOptions.Default with { UseAutomaticSeekBasedRead = true };
        var version = InformationalVersion(typeof(PdfDocumentReader).Assembly);
        var rows = new List<LargeFileRow>();

        rows.Add(await MeasureAsync(
            "sharp-full-inspect-default", "SharpCorePDF", version, fixture, "inspect", "full", "default",
            "MaxSourceBytes=512MiB (default); full-read path", options,
            token => InspectSharpAsync(path, defaultOptions, token), cancellationToken));
        var defaultLimitBinds = fixture.SizeBytes > defaultOptions.MaxSourceBytes;
        if (defaultLimitBinds)
        {
            // For 100/500 MiB the default 512 MiB limit does not bind, so the default full-read rows
            // already measure the full path; only sizes above it need a raised-limit comparison.
            rows.Add(await MeasureAsync(
                "sharp-full-inspect-raised", "SharpCorePDF", version, fixture, "inspect", "full", "raised",
                "MaxSourceBytes=1GiB", options,
                token => InspectSharpAsync(path, raisedOptions, token), cancellationToken));
        }

        rows.Add(await MeasureAsync(
            "sharp-lazy-inspect", "SharpCorePDF", version, fixture, "inspect", "lazy", "explicit",
            "UseSeekBasedRead=true; SeekCacheBytes=4MiB", options,
            token => InspectSharpAsync(path, lazyOptions, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "sharp-auto-inspect", "SharpCorePDF", version, fixture, "inspect", "auto", "automatic",
            "UseAutomaticSeekBasedRead=true; AutomaticSeekBasedReadThresholdBytes=64MiB", options,
            token => InspectSharpAsync(path, automaticOptions, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "sharp-full-text-page-1-default", "SharpCorePDF", version, fixture, "text-page-1", "full", "default",
            "MaxSourceBytes=512MiB (default); full-read path", options,
            token => ReadSharpTextAsync(path, defaultOptions, 1, LargeFileFixture.FirstPageText, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "sharp-full-text-last-page-default", "SharpCorePDF", version, fixture, "text-last-page", "full", "default",
            "MaxSourceBytes=512MiB (default); full-read path", options,
            token => ReadSharpTextAsync(path, defaultOptions, LargeFileFixture.SentinelPages, LargeFileFixture.LastPageText, token), cancellationToken));
        if (defaultLimitBinds)
        {
            rows.Add(await MeasureAsync(
                "sharp-full-text-page-1-raised", "SharpCorePDF", version, fixture, "text-page-1", "full", "raised",
                "MaxSourceBytes=1GiB", options,
                token => ReadSharpTextAsync(path, raisedOptions, 1, LargeFileFixture.FirstPageText, token), cancellationToken));
            rows.Add(await MeasureAsync(
                "sharp-full-text-last-page-raised", "SharpCorePDF", version, fixture, "text-last-page", "full", "raised",
                "MaxSourceBytes=1GiB", options,
                token => ReadSharpTextAsync(path, raisedOptions, LargeFileFixture.SentinelPages, LargeFileFixture.LastPageText, token), cancellationToken));
        }
        rows.Add(await MeasureAsync(
            "sharp-lazy-text-page-1", "SharpCorePDF", version, fixture, "text-page-1", "lazy", "explicit",
            "UseSeekBasedRead=true; SeekCacheBytes=4MiB", options,
            token => ReadSharpTextAsync(path, lazyOptions, 1, LargeFileFixture.FirstPageText, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "sharp-lazy-text-last-page", "SharpCorePDF", version, fixture, "text-last-page", "lazy", "explicit",
            "UseSeekBasedRead=true; SeekCacheBytes=4MiB", options,
            token => ReadSharpTextAsync(path, lazyOptions, LargeFileFixture.SentinelPages, LargeFileFixture.LastPageText, token), cancellationToken));
        return rows;
    }

    private static async Task<IReadOnlyList<LargeFileRow>> RunOpenNetPdfAsync(
        LargeFileFixtureInfo fixture,
        CliOptions options,
        CancellationToken cancellationToken)
    {
        var path = fixture.Path;
        var version = InformationalVersion(typeof(PdfDocument).Assembly);
        var rows = new List<LargeFileRow>();

        rows.Add(await MeasureAsync(
            "opennet-preview-inspect-default", "OpenNetPDF", version, fixture, "inspect", "preview", "default",
            "MaxInputBytes=256MiB (default)", options,
            token => OpenNetInspectAsync(path, new PdfOpenOptions(), "preview", token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-lazy-inspect-default", "OpenNetPDF", version, fixture, "inspect", "lazy", "default",
            "MaxInputBytes=256MiB (default)", options,
            token => OpenNetInspectAsync(path, new PdfOpenOptions(), "lazy", token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-full-inspect-default", "OpenNetPDF", version, fixture, "inspect", "full", "default",
            "MaxInputBytes=256MiB (default)", options,
            token => OpenNetInspectAsync(path, new PdfOpenOptions(), "full", token), cancellationToken));

        var raised = CreateRaisedOpenOptions();
        rows.Add(await MeasureAsync(
            "opennet-preview-inspect", "OpenNetPDF", version, fixture, "inspect", "preview", "raised",
            "MaxInputBytes=1GiB; work/lifetime limits raised; deadline=5m", options,
            token => OpenNetInspectAsync(path, raised, "preview", token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-lazy-inspect", "OpenNetPDF", version, fixture, "inspect", "lazy", "raised",
            "MaxInputBytes=1GiB; work/lifetime limits raised; deadline=5m", options,
            token => OpenNetInspectAsync(path, raised, "lazy", token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-full-inspect", "OpenNetPDF", version, fixture, "inspect", "full", "raised",
            "MaxInputBytes=1GiB; work/lifetime limits raised; deadline=5m", options,
            token => OpenNetInspectAsync(path, raised, "full", token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-full-text-page-1", "OpenNetPDF", version, fixture, "text-page-1", "full", "raised",
            "MaxInputBytes=1GiB; extraction limits raised; deadline=5m", options,
            token => ReadOpenNetTextAsync(path, raised, 1, LargeFileFixture.FirstPageText, lazy: false, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-full-text-last-page", "OpenNetPDF", version, fixture, "text-last-page", "full", "raised",
            "MaxInputBytes=1GiB; extraction limits raised; deadline=5m", options,
            token => ReadOpenNetTextAsync(path, raised, LargeFileFixture.SentinelPages, LargeFileFixture.LastPageText, lazy: false, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-lazy-text-page-1", "OpenNetPDF", version, fixture, "text-page-1", "lazy", "raised",
            "MaxInputBytes=1GiB; extraction limits raised; deadline=5m", options,
            token => ReadOpenNetTextAsync(path, raised, 1, LargeFileFixture.FirstPageText, lazy: true, token), cancellationToken));
        rows.Add(await MeasureAsync(
            "opennet-lazy-text-last-page", "OpenNetPDF", version, fixture, "text-last-page", "lazy", "raised",
            "MaxInputBytes=1GiB; extraction limits raised; deadline=5m", options,
            token => ReadOpenNetTextAsync(path, raised, LargeFileFixture.SentinelPages, LargeFileFixture.LastPageText, lazy: true, token), cancellationToken));
        return rows;
    }

    private static async Task<string> InspectSharpAsync(string path, PdfEngineOptions options, CancellationToken cancellationToken)
    {
        var info = await new PdfInspectorService(new PdfDocumentReader(options))
            .InspectAsync(new PdfFileSource(path), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return $"pages={info.PageCount}; warnings={info.Warnings.Count}";
    }

    private static async Task<string> ReadSharpTextAsync(
        string path,
        PdfEngineOptions options,
        int page,
        string sentinel,
        CancellationToken cancellationToken)
    {
        var result = await new PdfContentReaderService(new PdfPageContentReader(options))
            .ReadTextAsync(new PdfFileSource(path), PageRange.Single(page), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var text = string.Join('\n', result.Items.Select(item => item.Text));
        var found = text.Contains(sentinel, StringComparison.Ordinal);
        return $"chars={text.Length}; blocks={result.Items.Count}; warnings={result.Warnings.Count}; sentinel={(found ? "present" : "missing")}";
    }

    private static Task<string> OpenNetInspectAsync(
        string path,
        PdfOpenOptions options,
        string mode,
        CancellationToken cancellationToken)
    {
        using var stream = Open(path);
        int pages;

        if (mode == "preview")
        {
            var preview = PdfDocument.OpenPreview(stream, options, cancellationToken);
            pages = preview.PageCount;
        }
        else if (mode == "lazy")
        {
            using var lazy = PdfDocument.OpenLazy(stream, options, cancellationToken);
            pages = lazy.PageCount;
        }
        else
        {
            using var document = PdfDocument.Open(stream, options, cancellationToken);
            pages = document.PageCount;
        }

        return Task.FromResult(string.Create(CultureInfo.InvariantCulture, $"pages={pages}"));
    }

    private static Task<string> ReadOpenNetTextAsync(
        string path,
        PdfOpenOptions options,
        int page,
        string sentinel,
        bool lazy,
        CancellationToken cancellationToken)
    {
        using var stream = Open(path);
        var extraction = CreateRaisedExtractionOptions();
        string text;

        if (lazy)
        {
            using var document = PdfDocument.OpenLazy(stream, options, cancellationToken);
            var pageText = document.GetPageText(page - 1, extraction, cancellationToken);
            text = pageText.Text;
        }
        else
        {
            using var document = PdfDocument.Open(stream, options, cancellationToken);
            var pageText = document.GetPageText(page - 1, extraction, cancellationToken);
            text = pageText.Text;
        }

        var found = text.Contains(sentinel, StringComparison.Ordinal);
        return Task.FromResult(string.Create(
            CultureInfo.InvariantCulture,
            $"chars={text.Length}; sentinel={(found ? "present" : "missing")}"));
    }

    private static PdfOpenOptions CreateRaisedOpenOptions() => new()
    {
        MaxInputBytes = RaisedMaxInputBytes,
        MaxPages = 10_000,
        MaxWorkPerOperation = 1_000_000_000,
        MaxLifetimeWork = 10_000_000_000,
        MaxLifetimeContentBytes = 2_000_000_000,
        MaxContentOperatorsPerPage = 1_000_000,
        Deadline = TimeSpan.FromMinutes(5),
    };

    private static PdfTextExtractionOptions CreateRaisedExtractionOptions() => new()
    {
        MaxGlyphs = 1_000_000,
        MaxTextCodeUnits = 10_000_000,
        Deadline = TimeSpan.FromMinutes(5),
    };

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: false);

    private static async Task<LargeFileRow> MeasureAsync(
        string scenario,
        string engine,
        string version,
        LargeFileFixtureInfo fixture,
        string operation,
        string mode,
        string limitProfile,
        string limits,
        CliOptions options,
        Func<CancellationToken, Task<string>> action,
        CancellationToken cancellationToken)
    {
        var allocations = new List<long>();
        var timings = new List<double>();
        var work = string.Empty;

        try
        {
            for (var warmup = 0; warmup < options.Warmups; warmup++)
            {
                work = await action(cancellationToken).ConfigureAwait(false);
            }

            for (var iteration = 0; iteration < options.Iterations; iteration++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var before = GC.GetTotalAllocatedBytes(precise: true);
                var started = Stopwatch.GetTimestamp();
                work = await action(cancellationToken).ConfigureAwait(false);
                var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
                allocations.Add(allocated);
                timings.Add(elapsed);
            }

            allocations.Sort();
            timings.Sort();
            var completed = new LargeFileRow(
                scenario, engine, version, fixture.SizeMiB, operation, mode, limitProfile, limits,
                "Completed", allocations.Count,
                Median(timings), Percentile(timings, 0.95d), timings[0], timings[^1],
                MedianLong(allocations), allocations[0], allocations[^1],
                work, null, null, null, null);
            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {scenario,-38} {completed.Status,-9} {completed.MedianAllocatedBytes,12:N0} B {completed.MedianMilliseconds,8:N2} ms  {work}"));
            return completed;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var refused = exception is SharpCorePDF.Domain.Exceptions.PdfException or OpenNetPdf.PdfException;
            string? limitName = exception.Data["LimitName"] as string;
            long? limitValue = exception.Data["LimitValue"] is long value ? value : null;

            if (exception is OpenNetPdf.PdfException pdfException)
            {
                limitName ??= pdfException.LimitName;
            }

            var failed = new LargeFileRow(
                scenario, engine, version, fixture.SizeMiB, operation, mode, limitProfile, limits,
                refused ? "Refused" : "Error", 0, null, null, null, null, null, null, null,
                work, limitName, limitValue, exception.GetType().Name, exception.Message);
            Console.WriteLine(
                $"  {scenario,-38} {failed.Status,-9} {exception.GetType().Name}: {exception.Message}");
            return failed;
        }
    }

    private static string[] ResolveEngines(string? engine)
    {
        var known = new[] { "SharpCorePDF", "OpenNetPDF" };
        return string.IsNullOrWhiteSpace(engine)
            ? known
            : known.Where(name => string.Equals(name, engine, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private static int[] ParseSizes(string sizes) =>
        sizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) && size > 0
                ? size
                : -1)
            .Where(size => size > 0)
            .Distinct()
            .Order()
            .ToArray();

    private static string InformationalVersion(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? assembly.GetName().Version?.ToString()
        ?? "unknown";

    private static double Median(List<double> sorted)
    {
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2d : sorted[middle];
    }

    private static long MedianLong(List<long> sorted)
    {
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
    }

    private static double Percentile(List<double> sorted, double percentile)
    {
        var index = Math.Max(0, (int)Math.Ceiling(sorted.Count * percentile) - 1);
        return sorted[index];
    }
}
