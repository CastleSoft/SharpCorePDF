namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Which page template a report page was selected for.</summary>
/// <remarks>
/// Selection is based on the report-local physical page index, starting at one: page one can use
/// <see cref="First"/>, even pages use <see cref="Even"/> and odd pages after the first use
/// <see cref="Odd"/>. A page with no specific template uses <see cref="Default"/>.
/// </remarks>
public enum PdfReportPageKind
{
    /// <summary>The default template, or no template when none is configured.</summary>
    Default = 0,

    /// <summary>The first-page template.</summary>
    First = 1,

    /// <summary>The odd-page template (pages 1, 3, 5, ... when no first-page template is used).</summary>
    Odd = 2,

    /// <summary>The even-page template (pages 2, 4, 6, ...).</summary>
    Even = 3,
}
