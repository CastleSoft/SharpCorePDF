namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A page template for the first, odd, even or default pages of a report.
/// </summary>
/// <remarks>
/// <para>
/// A template is laid over the layout defaults and, when it is a first, odd or even template, over the
/// default page template. A null <see cref="Margins"/>, <see cref="Header"/> or <see cref="Footer"/>
/// inherits the value below it; set a band to <see cref="PdfReportBand.None"/> to suppress an inherited
/// band for the pages that use the template.
/// </para>
/// <para>
/// <see cref="BackgroundPainter"/> runs before the header and flow content, and
/// <see cref="WatermarkPainter"/> runs after the flow content and before the footer. Both receive the
/// shared <see cref="PdfReportPageSurface"/> and a <see cref="PdfReportPageContext"/>, so the same
/// painter works through the in-memory builder and through streaming rendering. A template painter is
/// treated as total-page-dependent because its context carries the final page count, so single-pass
/// streaming refuses it before touching the destination.
/// </para>
/// </remarks>
public sealed record PdfReportPageTemplate
{
    /// <summary>Gets the margins of pages that use the template, or <see langword="null"/> to inherit.</summary>
    public PdfReportMargins? Margins { get; init; }

    /// <summary>Gets the header band of pages that use the template, or <see langword="null"/> to inherit.</summary>
    public PdfReportBand? Header { get; init; }

    /// <summary>Gets the footer band of pages that use the template, or <see langword="null"/> to inherit.</summary>
    public PdfReportBand? Footer { get; init; }

    /// <summary>Gets a painter drawn before the header and content, or <see langword="null"/> for none.</summary>
    public Action<PdfReportPageSurface, PdfReportPageContext>? BackgroundPainter { get; init; }

    /// <summary>Gets a painter drawn after the content and before the footer, or <see langword="null"/> for none.</summary>
    public Action<PdfReportPageSurface, PdfReportPageContext>? WatermarkPainter { get; init; }
}
