using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpCorePDF.Competitive;

/// <summary>Writes the large-file benchmark report as machine-readable JSON and a readable Markdown table.</summary>
internal static class LargeFileReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static async Task<IReadOnlyList<string>> WriteAsync(
        string outputFolder,
        LargeFileReport report,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputFolder);
        var jsonPath = Path.Combine(outputFolder, "large-files.json");
        var markdownPath = Path.Combine(outputFolder, "large-files.md");
        await File.WriteAllTextAsync(
            jsonPath,
            JsonSerializer.Serialize(report, JsonOptions) + Environment.NewLine,
            new UTF8Encoding(false),
            cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(
            markdownPath,
            Markdown(report),
            new UTF8Encoding(false),
            cancellationToken).ConfigureAwait(false);
        return [jsonPath, markdownPath];
    }

    private static string Markdown(LargeFileReport report)
    {
        var text = new StringBuilder();
        text.AppendLine("# SharpCorePDF vs OpenNetPDF large-file reading");
        text.AppendLine();
        text.AppendLine($"Generated (UTC): {report.GeneratedUtc:O}.");
        text.AppendLine();
        text.AppendLine("## Environment and pins");
        text.AppendLine();
        text.AppendLine($"- Runtime: {report.Environment.Runtime}; {report.Environment.OperatingSystem}; {report.Environment.ProcessArchitecture}; logical processors {report.Environment.LogicalProcessors}; server GC {report.Environment.ServerGarbageCollection}.");
        text.AppendLine($"- Warm-ups / measured iterations: {report.Environment.Warmups} / {report.Environment.Iterations}.");
        text.AppendLine($"- Command: `{report.Environment.CommandLine}`.");
        text.AppendLine();
        text.AppendLine("| Subject | Pin | Informational version |");
        text.AppendLine("| --- | --- | --- |");
        foreach (var pin in report.PinnedSubjects)
        {
            text.AppendLine($"| {pin.Subject} | {pin.Pin} | `{pin.InformationalVersion}` |");
        }

        text.AppendLine();
        text.AppendLine("## Fixtures");
        text.AppendLine();
        text.AppendLine("| Fixture | Bytes | SHA-256 | Source SHA-256 | Description |");
        text.AppendLine("| --- | ---: | --- | --- | --- |");
        foreach (var fixture in report.Fixtures)
        {
            text.AppendLine($"| {fixture.SizeMiB} MiB | {fixture.SizeBytes.ToString("N0", CultureInfo.InvariantCulture)} | `{fixture.Sha256}` | `{fixture.SourceSha256}` | {fixture.Description} |");
        }

        text.AppendLine();
        text.AppendLine("## Rows");
        text.AppendLine();
        text.AppendLine("| Scenario | Fixture | Op | Mode | Limit profile | Status | Median ms | Median allocated B | Work / error |");
        text.AppendLine("| --- | ---: | --- | --- | --- | --- | ---: | ---: | --- |");
        foreach (var row in report.Rows)
        {
            var detail = row.Status == "Completed"
                ? row.Work
                : $"{row.ErrorType}: {row.ErrorMessage}"
                    + (row.LimitName is null ? string.Empty : $" [LimitName={row.LimitName}; LimitValue={row.LimitValue?.ToString(CultureInfo.InvariantCulture) ?? "n/a"}]");
            text.AppendLine(
                $"| {row.Scenario} | {row.FixtureMiB} MiB | {row.Operation} | {row.Mode} | {row.LimitProfile} | {row.Status} | "
                + $"{Format(row.MedianMilliseconds, "N2")} | {Format(row.MedianAllocatedBytes, "N0")} | {Escape(detail)} |");
        }

        text.AppendLine();
        text.AppendLine("## Caveats");
        text.AppendLine();
        foreach (var caveat in report.Caveats)
        {
            text.AppendLine($"- {caveat}");
        }

        return text.ToString();
    }

    private static string Format(double? value, string pattern) =>
        value is { } number ? number.ToString(pattern, CultureInfo.InvariantCulture) : "n/a";

    private static string Format(long? value, string pattern) =>
        value is { } number ? number.ToString(pattern, CultureInfo.InvariantCulture) : "n/a";

    private static string Escape(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
