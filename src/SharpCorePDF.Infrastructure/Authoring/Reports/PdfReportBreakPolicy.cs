namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a report block treats a page break before or after itself.</summary>
public enum PdfReportBreakPolicy
{
    /// <summary>Break only when the block does not fit the remaining space.</summary>
    Auto = 0,

    /// <summary>Avoid a break at this boundary: equivalent to keep-with-previous before or keep-with-next after.</summary>
    Avoid = 1,

    /// <summary>Force a page break at this boundary before the next content is placed.</summary>
    Force = 2,
}
