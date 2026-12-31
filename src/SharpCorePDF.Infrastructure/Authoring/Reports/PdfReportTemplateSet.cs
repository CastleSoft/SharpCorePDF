using System.Collections.ObjectModel;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A page template after inheriting the layout defaults and default template.</summary>
internal sealed record PdfReportResolvedTemplate(
    PdfReportMargins Margins,
    PdfReportBand? Header,
    PdfReportBand? Footer,
    Action<PdfReportPageSurface, PdfReportPageContext>? BackgroundPainter,
    Action<PdfReportPageSurface, PdfReportPageContext>? WatermarkPainter,
    PdfReportPageKind Kind);

/// <summary>The resolved default, first, odd and even page templates of a report.</summary>
internal sealed class PdfReportTemplateSet
{
    private readonly PdfReportResolvedTemplate first;
    private readonly PdfReportResolvedTemplate odd;
    private readonly PdfReportResolvedTemplate even;
    private readonly ReadOnlyCollection<PdfReportResolvedTemplate> all;

    private PdfReportTemplateSet(
        PdfReportResolvedTemplate defaultTemplate,
        PdfReportResolvedTemplate first,
        PdfReportResolvedTemplate odd,
        PdfReportResolvedTemplate even,
        ReadOnlyCollection<PdfReportResolvedTemplate> all)
    {
        Default = defaultTemplate;
        this.first = first;
        this.odd = odd;
        this.even = even;
        this.all = all;
    }

    /// <summary>Gets the resolved default template.</summary>
    public PdfReportResolvedTemplate Default { get; }

    /// <summary>Gets every resolved template that selects pages, for validation.</summary>
    public IReadOnlyList<PdfReportResolvedTemplate> All => all;

    /// <summary>Resolves the templates of a layout from its options.</summary>
    /// <param name="options">The layout options.</param>
    /// <returns>The resolved templates.</returns>
    public static PdfReportTemplateSet Create(PdfReportLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var defaultTemplate = Overlay(
            options.Margins,
            options.Header,
            options.Footer,
            background: null,
            watermark: null,
            options.DefaultPageTemplate,
            PdfReportPageKind.Default);

        var first = options.FirstPageTemplate is null
            ? defaultTemplate
            : OverlayTemplate(defaultTemplate, options.FirstPageTemplate, PdfReportPageKind.First);
        var odd = options.OddPageTemplate is null
            ? defaultTemplate
            : OverlayTemplate(defaultTemplate, options.OddPageTemplate, PdfReportPageKind.Odd);
        var even = options.EvenPageTemplate is null
            ? defaultTemplate
            : OverlayTemplate(defaultTemplate, options.EvenPageTemplate, PdfReportPageKind.Even);

        var distinct = new List<PdfReportResolvedTemplate> { defaultTemplate };

        if (!ReferenceEquals(first, defaultTemplate))
        {
            distinct.Add(first);
        }

        if (!ReferenceEquals(odd, defaultTemplate))
        {
            distinct.Add(odd);
        }

        if (!ReferenceEquals(even, defaultTemplate))
        {
            distinct.Add(even);
        }

        return new PdfReportTemplateSet(
            defaultTemplate,
            first,
            odd,
            even,
            new ReadOnlyCollection<PdfReportResolvedTemplate>(distinct));
    }

    /// <summary>Selects the template for a one-based report-local physical page number.</summary>
    /// <param name="pageNumber">The one-based physical page number.</param>
    /// <returns>The resolved template.</returns>
    public PdfReportResolvedTemplate Select(int pageNumber)
    {
        if (pageNumber == 1 && first.Kind == PdfReportPageKind.First)
        {
            return first;
        }

        return (pageNumber & 1) == 0 ? even : odd;
    }

    /// <summary>Gets a value indicating whether any band or template painter needs the final page count.</summary>
    public bool RequiresPageCount
    {
        get
        {
            foreach (var template in all)
            {
                if ((template.Header?.RequiresPageCount ?? false)
                    || (template.Footer?.RequiresPageCount ?? false)
                    || template.BackgroundPainter is not null
                    || template.WatermarkPainter is not null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static PdfReportResolvedTemplate OverlayTemplate(
        PdfReportResolvedTemplate baseTemplate,
        PdfReportPageTemplate template,
        PdfReportPageKind kind) =>
        Overlay(
            baseTemplate.Margins,
            baseTemplate.Header,
            baseTemplate.Footer,
            baseTemplate.BackgroundPainter,
            baseTemplate.WatermarkPainter,
            template,
            kind);

    private static PdfReportResolvedTemplate Overlay(
        PdfReportMargins margins,
        PdfReportBand? header,
        PdfReportBand? footer,
        Action<PdfReportPageSurface, PdfReportPageContext>? background,
        Action<PdfReportPageSurface, PdfReportPageContext>? watermark,
        PdfReportPageTemplate? template,
        PdfReportPageKind kind)
    {
        if (template is not null)
        {
            margins = template.Margins ?? margins;
            header = template.Header is null ? header : Normalize(template.Header);
            footer = template.Footer is null ? footer : Normalize(template.Footer);
            background = template.BackgroundPainter ?? background;
            watermark = template.WatermarkPainter ?? watermark;
        }

        return new PdfReportResolvedTemplate(
            margins,
            Normalize(header),
            Normalize(footer),
            background,
            watermark,
            kind);
    }

    private static PdfReportBand? Normalize(PdfReportBand? band) =>
        band is null || band.IsNone ? null : band;
}
