using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Measure;

/// <summary>
/// Runs the release-mode memory-budget scenarios of epic #71 and writes a JSON report for
/// docs/tools/check-memory-budgets.py. Each scenario is rendered once for capture/validation (which also
/// warms the path), then measured on a counting, hashing destination without retaining the document.
/// </summary>
internal static partial class MemoryBudgetScenarios
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Runs every memory-budget scenario and optionally writes the JSON document.</summary>
    /// <param name="jsonPath">The output path, or <see langword="null"/> to print only.</param>
    /// <returns>A task that completes when all scenarios finished.</returns>
    public static async Task RunAsync(string? jsonPath)
    {
        var environment = CreateEnvironment();
        var results = new List<MemoryBudgetScenarioResult>();

        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"environment: {environment.Framework}, {environment.OsArchitecture}, {environment.ProcessorCount} logical cores, "
                + $"server GC {environment.ServerGarbageCollection}, latency {environment.GcLatencyMode}, configuration {environment.Configuration}, "
                + $"package {environment.PackageVersion}"));
        Console.WriteLine("memory budgets: fixed identity; capture render validates before the measured counting+hash render");
        Console.WriteLine();

        await AddTextAndNavigationScenariosAsync(results, environment).ConfigureAwait(false);
        await AddReportAndInMemoryScenariosAsync(results, environment).ConfigureAwait(false);
        ApplyComparison(results, "in-memory-statement-none-1000", "text-streaming-none");
        ApplyComparison(results, "in-memory-statement-flate-1000", "text-streaming-flate");
        ApplyComparison(results, "in-memory-report-layout-1000", "report-streaming-text-flate-1000");
        ApplyComparison(results, "in-memory-saveasync-1000", "text-streaming-none");

        foreach (var result in results)
        {
            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{result.Id,-36} | allocated {result.AllocatedBytes / 1024d,9:N0} KB | wall {result.WallMs,8:F2} ms | "
                    + $"output {result.OutputBytes,10:N0} B | live {result.LiveAfterGcBytes / (1024d * 1024d),6:F2} MB | "
                    + $"deterministic {result.Deterministic} | validated {result.Validated} | {result.Validation}"));

            if (result.ComparedTo is not null)
            {
                Console.WriteLine(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"      in-memory baseline comparison: {result.RatioToStreaming:F1}x the allocation of {result.ComparedTo}"));
            }
        }

        if (jsonPath is not null)
        {
            WriteDocument(jsonPath, environment, results);
        }
    }

    private static MemoryBudgetEnvironment CreateEnvironment()
    {
        var assembly = typeof(PdfDocumentBuilder).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var packageVersion = informational ?? assembly.GetName().Version?.ToString() ?? "unknown";
        var configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Release";

        return new MemoryBudgetEnvironment
        {
            Framework = RuntimeInformation.FrameworkDescription,
            RuntimeVersion = Environment.Version.ToString(),
            OsDescription = RuntimeInformation.OSDescription,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessorCount = Environment.ProcessorCount,
            ServerGarbageCollection = GCSettings.IsServerGC,
            GcLatencyMode = GCSettings.LatencyMode.ToString(),
            Configuration = configuration,
            PackageVersion = packageVersion,
            RecordedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        };
    }

    internal static PdfAuthoringOptions FixedAuthoring(PdfContentCompression compression = PdfContentCompression.None) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = compression,
        };

    internal static PdfTypeface LoadEmbeddedFace() =>
        PdfTypeface.FromTrueType(
            File.ReadAllBytes(Path.Combine("examples", "SharpCorePDF.Examples", "Assets", "DejaVuSans-subset.ttf")));

    internal static void CollectForMeasurement()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static async Task<(byte[] Bytes, string Hash, bool Validated, string Validation)> CaptureAndValidateAsync(
        Func<Stream, Task> render,
        Func<byte[], Task<(bool Validated, string Detail)>> validate)
    {
        using var captureStream = new MemoryStream();
        await render(captureStream).ConfigureAwait(false);
        var bytes = captureStream.ToArray();
        var (validated, detail) = await validate(bytes).ConfigureAwait(false);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        return (bytes, hash, validated, detail);
    }

    internal static async Task<MemoryBudgetScenarioResult> MeasureStreamingAsync(
        string id,
        string label,
        string workload,
        int pages,
        string compression,
        MemoryBudgetEnvironment environment,
        Func<Stream, Task> render,
        Func<byte[], Task<(bool Validated, string Detail)>> validate)
    {
        var capture = await CaptureAndValidateAsync(render, validate).ConfigureAwait(false);
        var capturedLength = capture.Bytes.Length;
        var captureHash = capture.Hash;
        var validated = capture.Validated;
        var validationDetail = capture.Validation;
        capture = default;
        var destination = new CountingHashStream();
        CollectForMeasurement();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        await render(destination).ConfigureAwait(false);
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        var measuredHash = destination.GetHash();
        var deterministic = capturedLength == destination.Written
            && string.Equals(captureHash, measuredHash, StringComparison.Ordinal);
        CollectForMeasurement();
        var live = GC.GetTotalMemory(forceFullCollection: true);

        return new MemoryBudgetScenarioResult
        {
            Id = id,
            Label = label,
            Workload = workload,
            Pages = pages,
            Compression = compression,
            AllocatedBytes = allocated,
            WallMs = watch.Elapsed.TotalMilliseconds,
            OutputBytes = destination.Written,
            LiveAfterGcBytes = live,
            Deterministic = deterministic,
            Sha256 = measuredHash,
            Validated = validated,
            Validation = validationDetail,
            Environment = environment,
        };
    }

    internal static async Task<MemoryBudgetScenarioResult> MeasureInMemoryAsync(
        string id,
        string label,
        string workload,
        int pages,
        string compression,
        MemoryBudgetEnvironment environment,
        Func<byte[]> render,
        Func<byte[], Task<(bool Validated, string Detail)>> validate)
    {
        var captured = render();
        var (validated, detail) = await validate(captured).ConfigureAwait(false);
        var captureHash = Convert.ToHexString(SHA256.HashData(captured));
        CollectForMeasurement();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        var measured = render();
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        var measuredHash = Convert.ToHexString(SHA256.HashData(measured));
        var deterministic = captured.AsSpan().SequenceEqual(measured)
            && string.Equals(captureHash, measuredHash, StringComparison.Ordinal);
        var outputBytes = measured.LongLength;
        captured = [];
        CollectForMeasurement();
        var live = GC.GetTotalMemory(forceFullCollection: true);

        return new MemoryBudgetScenarioResult
        {
            Id = id,
            Label = label,
            Workload = workload,
            Pages = pages,
            Compression = compression,
            AllocatedBytes = allocated,
            WallMs = watch.Elapsed.TotalMilliseconds,
            OutputBytes = outputBytes,
            LiveAfterGcBytes = live,
            Deterministic = deterministic,
            Sha256 = measuredHash,
            Validated = validated,
            Validation = detail,
            Environment = environment,
        };
    }

    private static void ApplyComparison(
        List<MemoryBudgetScenarioResult> results,
        string inMemoryId,
        string streamingId)
    {
        var inMemory = results.Find(item => item.Id == inMemoryId);
        var streaming = results.Find(item => item.Id == streamingId);

        if (inMemory is null || streaming is null || streaming.AllocatedBytes <= 0)
        {
            return;
        }

        inMemory.ComparedTo = streamingId;
        inMemory.RatioToStreaming = inMemory.AllocatedBytes / (double)streaming.AllocatedBytes;
    }

    private static void WriteDocument(
        string path,
        MemoryBudgetEnvironment environment,
        List<MemoryBudgetScenarioResult> results)
    {
        var document = new MemoryBudgetDocument
        {
            Schema = 1,
            Environment = environment,
            Scenarios = results,
        };
        var json = JsonSerializer.Serialize(document, JsonOptions);
        var directory = Path.GetDirectoryName(path);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, json);
        Console.WriteLine($"json: {results.Count} memory-budget scenario(s) -> {path}");
    }

    internal static async Task<(bool Validated, string Detail)> ValidatePdfAsync(
        byte[] bytes,
        int expectedPages,
        IReadOnlyList<(int Page, string Token)> tokens,
        int? expectedOutlines = null,
        int? expectedImages = null,
        int? expectedLinks = null)
    {
        var info = await new PdfInspectorService(new PdfDocumentReader())
            .InspectAsync(new PdfByteArraySource(bytes, "memory-budget.pdf"), cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);

        if (!info.IsReadable)
        {
            return (false, "document is not readable");
        }

        if (info.PageCount != expectedPages)
        {
            return (false, $"page count {info.PageCount}, expected {expectedPages}");
        }

        if (info.Warnings.Count != 0)
        {
            return (false, $"{info.Warnings.Count} inspection warning(s)");
        }

        if (expectedOutlines is { } outlines && info.OutlineItemCount != outlines)
        {
            return (false, $"outline count {info.OutlineItemCount}, expected {outlines}");
        }

        if (expectedImages is { } images || expectedLinks is { } links)
        {
            var latin = Encoding.Latin1.GetString(bytes);

            if (expectedImages is { } imageCount && CountOccurrences(latin, "/Subtype /Image") != imageCount)
            {
                return (false, "image object count mismatch");
            }

            if (expectedLinks is { } linkCount && CountOccurrences(latin, "/Subtype /Link") != linkCount)
            {
                return (false, "link annotation count mismatch");
            }
        }

        var reader = new PdfContentReaderService(new PdfPageContentReader());

        foreach (var (page, token) in tokens)
        {
            var result = await reader
                .ReadTextAsync(
                    new PdfByteArraySource(bytes, "memory-budget.pdf"),
                    PageRange.Single(page),
                    cancellationToken: CancellationToken.None)
                .ConfigureAwait(false);
            var text = Normalize(string.Join(" ", result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text)));

            if (!text.Contains(Normalize(token), StringComparison.Ordinal))
            {
                return (false, $"page {page} lacks '{token}'");
            }
        }

        return (true, $"readable, {expectedPages} pages, {tokens.Count} text checks");
    }

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}

/// <summary>Environment, package and GC metadata recorded with a memory-budget run.</summary>
internal sealed class MemoryBudgetEnvironment
{
    public required string Framework { get; init; }

    public required string RuntimeVersion { get; init; }

    public required string OsDescription { get; init; }

    public required string OsArchitecture { get; init; }

    public required int ProcessorCount { get; init; }

    public required bool ServerGarbageCollection { get; init; }

    public required string GcLatencyMode { get; init; }

    public required string Configuration { get; init; }

    public required string PackageVersion { get; init; }

    public required string RecordedUtc { get; init; }
}

/// <summary>One measured memory-budget scenario.</summary>
internal sealed class MemoryBudgetScenarioResult
{
    public required string Id { get; init; }

    public required string Label { get; init; }

    public required string Workload { get; init; }

    public required int Pages { get; init; }

    public required string Compression { get; init; }

    public required long AllocatedBytes { get; init; }

    public required double WallMs { get; init; }

    public required long OutputBytes { get; init; }

    public required long LiveAfterGcBytes { get; init; }

    public required bool Deterministic { get; init; }

    public required string Sha256 { get; init; }

    public required bool Validated { get; init; }

    public required string Validation { get; init; }

    public required MemoryBudgetEnvironment Environment { get; init; }

    public long? BaselineAllocatedBytes { get; init; }

    public long? DeltaBytes { get; init; }

    public string? ComparedTo { get; set; }

    public double? RatioToStreaming { get; set; }
}

/// <summary>The JSON document written by <c>--memory-budgets --json</c>.</summary>
internal sealed class MemoryBudgetDocument
{
    public required int Schema { get; init; }

    public required MemoryBudgetEnvironment Environment { get; init; }

    public required IReadOnlyList<MemoryBudgetScenarioResult> Scenarios { get; init; }
}
