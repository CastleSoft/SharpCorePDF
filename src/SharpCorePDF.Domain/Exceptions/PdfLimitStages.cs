namespace SharpCorePDF.Domain.Exceptions;

/// <summary>Stable stage names used by <see cref="PdfLimitInfo.Stage"/> to say where a limit was enforced.</summary>
public static class PdfLimitStages
{
    /// <summary>Opening or reading a source document into memory.</summary>
    public const string ReadSource = "read.source";

    /// <summary>Decoding one compressed stream.</summary>
    public const string ReadDecode = "read.decode";

    /// <summary>Parsing objects and containers.</summary>
    public const string ReadParse = "read.parse";

    /// <summary>Walking a document page tree.</summary>
    public const string ReadPages = "read.pages";

    /// <summary>Reading through the seek-based positioned-read path.</summary>
    public const string ReadSeek = "read.seek";

    /// <summary>Writing through the forward-only streaming writer.</summary>
    public const string StreamingWrite = "write.stream";

    /// <summary>Scanning and validating report flow content before planning.</summary>
    public const string ReportScan = "report.scan";

    /// <summary>Planning report pages, lines and plan state.</summary>
    public const string ReportPlan = "report.plan";

    /// <summary>Rendering and emitting a streaming report.</summary>
    public const string ReportStream = "report.stream";

    /// <summary>A task-facade cumulative limit.</summary>
    public const string Facade = "facade";
}
