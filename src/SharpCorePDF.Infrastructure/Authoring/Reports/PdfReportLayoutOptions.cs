using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The page geometry, bands and guard rails of a paginated report.</summary>
/// <remarks>
/// <para>
/// The defaults are an A4 page with 36-point margins, no bands and no maximum page count. The header
/// occupies its height at the top of the content width, immediately after the top margin; the content
/// area starts below it. The footer occupies its height immediately before the bottom margin, and the
/// content area ends above it.
/// </para>
/// <para>
/// First, odd, even and default page templates can override margins and bands per page, and add
/// background and watermark painters. Report-local sections can change the page-number style, restart the
/// number or suppress it, and the closing block renders once after the final content.
/// </para>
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

    /// <summary>Gets the report title used by the <c>{title}</c> placeholder, or <see langword="null"/> for an empty title.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the page-number style of the first section; decimal when omitted.</summary>
    public PdfReportPageNumberStyle PageNumberStyle { get; init; } = PdfReportPageNumberStyle.Decimal;

    /// <summary>Gets the displayed number of the first report page; one when omitted.</summary>
    public int PageNumberStart { get; init; } = 1;

    /// <summary>Gets a value indicating whether the first section suppresses page numbers.</summary>
    public bool SuppressPageNumbers { get; init; }

    /// <summary>Gets the default page template, or <see langword="null"/> to use the layout's own margins, header and footer.</summary>
    public PdfReportPageTemplate? DefaultPageTemplate { get; init; }

    /// <summary>Gets the first-page template, or <see langword="null"/> to fall back to the odd/default template.</summary>
    public PdfReportPageTemplate? FirstPageTemplate { get; init; }

    /// <summary>Gets the odd-page template, or <see langword="null"/> to fall back to the default template.</summary>
    public PdfReportPageTemplate? OddPageTemplate { get; init; }

    /// <summary>Gets the even-page template, or <see langword="null"/> to fall back to the default template.</summary>
    public PdfReportPageTemplate? EvenPageTemplate { get; init; }

    /// <summary>Gets the closing block drawn once after the report's final content, or <see langword="null"/> for none.</summary>
    public PdfReportClosingBlock? ClosingBlock { get; init; }

    /// <summary>Gets the optional callback that receives a placed heading's outline/bookmark hint.</summary>
    public Action<PdfReportOutlineHint>? OutlineHintHandler { get; init; }
}
