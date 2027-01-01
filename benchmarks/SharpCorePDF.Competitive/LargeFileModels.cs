namespace SharpCorePDF.Competitive;

internal sealed record LargeFilePin(string Subject, string Pin, string InformationalVersion);

internal sealed record LargeFileEnvironment(
    string Runtime,
    string OperatingSystem,
    string OperatingSystemArchitecture,
    string ProcessArchitecture,
    int LogicalProcessors,
    bool ServerGarbageCollection,
    int Warmups,
    int Iterations,
    string SharpCorePdfVersion,
    string OpenNetPdfVersion,
    string CommandLine);

internal sealed record LargeFileFixtureReport(
    int SizeMiB,
    long SizeBytes,
    string Sha256,
    string SourceSha256,
    string Description);

internal sealed record LargeFileRow(
    string Scenario,
    string Engine,
    string EngineVersion,
    int FixtureMiB,
    string Operation,
    string Mode,
    string LimitProfile,
    string Limits,
    string Status,
    int Samples,
    double? MedianMilliseconds,
    double? P95Milliseconds,
    double? MinMilliseconds,
    double? MaxMilliseconds,
    long? MedianAllocatedBytes,
    long? MinAllocatedBytes,
    long? MaxAllocatedBytes,
    string Work,
    string? LimitName,
    long? LimitValue,
    string? ErrorType,
    string? ErrorMessage);

internal sealed record LargeFileReport(
    DateTimeOffset GeneratedUtc,
    LargeFileEnvironment Environment,
    IReadOnlyList<LargeFilePin> PinnedSubjects,
    IReadOnlyList<LargeFileFixtureReport> Fixtures,
    IReadOnlyList<LargeFileRow> Rows,
    IReadOnlyList<string> Caveats);
