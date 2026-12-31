using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The page geometry, bands and guard rails of a paginated report.</summary>
/// <remarks>
/// The defaults are an A4 page with 36-point margins, no bands and no maximum page count. The header
/// occupies its height at the top of the content width, immediately after the top margin; the content
/// area starts below it. The footer occupies its height immediately before the bottom margin, and the
/// content area ends above it.
/// </remarks>
public sealed record PdfReportLayoutOptions
{
    /// <summary>Gets the size of every page of the report.</summary>
    public PdfPageSize PageSize { get; init; } = PdfPageSize.A4;

    /// <summary>Gets the outer margins of the page.</summary>
    public PdfReportMargins Margins { get; init; } = PdfReportMargins.Uniform(36d);

    /// <summary>Gets the header band drawn at the top of every page, or <see langword="null"/> for none.</summary>
    public PdfReportBand? Header { get; init; }

    /// <summary>Gets the footer band drawn at the bottom of every page, or <see langword="null"/> for none.</summary>
    public PdfReportBand? Footer { get; init; }

    /// <summary>Gets the maximum number of pages the report may produce, or <see langword="null"/> for no limit.</summary>
    public int? MaxPages { get; init; }
}
