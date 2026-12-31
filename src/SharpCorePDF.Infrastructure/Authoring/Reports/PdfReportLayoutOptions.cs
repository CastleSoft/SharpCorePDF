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

    /// <summary>Gets the deepest list nesting level the report allows; the default is 16.</summary>
    public int MaxNestingDepth { get; init; } = 16;

    /// <summary>Gets the largest number of list items one report may hold; the default is 100,000.</summary>
    public int MaxListItems { get; init; } = 100_000;

    /// <summary>Gets the largest number of footnote references one report may hold; the default is 1,000.</summary>
    public int MaxFootnotes { get; init; } = 1_000;

    /// <summary>Gets the largest number of footnotes one page may hold; the default is 50.</summary>
    public int MaxFootnotesPerPage { get; init; } = 50;

    /// <summary>Gets the largest number of table of contents entries one block may expand to; the default is 10,000.</summary>
    public int MaxTocEntries { get; init; } = 10_000;

    /// <summary>Gets the largest number of columns one section may have; the default is 16.</summary>
    public int MaxColumns { get; init; } = 16;
}
