namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A report-local section marker with an optional title and page-numbering changes.
/// </summary>
/// <remarks>
/// <para>
/// A section is report-local: it does not open an independent PDF page-label namespace or outline. By
/// default a section starts on a new page when the current page already has content; a section at the
/// start of a report configures page one without adding a blank page, and a section at the end adds no
/// blank page. With <see cref="StartOnNewPage"/> false, the section state applies to pages started after
/// the marker while the current page keeps the header it already painted.
/// </para>
/// <para>
/// A null numbering option inherits the state of the preceding section (or the layout defaults before
/// the first section); a set <see cref="StartPageNumber"/> restarts numbering at the next page.
/// </para>
/// </remarks>
public sealed record PdfReportSection
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportSection"/> record.</summary>
    /// <param name="title">The section title used by the <c>{section}</c> placeholder; empty when omitted.</param>
    /// <param name="pageNumberStyle">The page-number style, or <see langword="null"/> to inherit.</param>
    /// <param name="startPageNumber">The page number the next page starts at, or <see langword="null"/> to continue.</param>
    /// <param name="suppressPageNumbers">Whether to suppress page numbers, or <see langword="null"/> to inherit.</param>
    /// <param name="startOnNewPage">Whether the section starts on a new page when the current page has content.</param>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="pageNumberStyle"/> is not defined or <paramref name="startPageNumber"/> is not greater than zero.
    /// </exception>
    public PdfReportSection(
        string title,
        PdfReportPageNumberStyle? pageNumberStyle = null,
        int? startPageNumber = null,
        bool? suppressPageNumbers = null,
        bool startOnNewPage = true)
    {
        ArgumentNullException.ThrowIfNull(title);

        if (pageNumberStyle is { } style && !Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumberStyle), style, "The page-number style is not one the report layout defines.");
        }

        if (startPageNumber is { } start && start <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startPageNumber), start, "A section restart page number must be greater than zero.");
        }

        Title = title;
        PageNumberStyle = pageNumberStyle;
        StartPageNumber = startPageNumber;
        SuppressPageNumbers = suppressPageNumbers;
        StartOnNewPage = startOnNewPage;
    }

    /// <summary>Gets the section title used by the <c>{section}</c> placeholder.</summary>
    public string Title { get; }

    /// <summary>Gets the page-number style, or <see langword="null"/> to inherit.</summary>
    public PdfReportPageNumberStyle? PageNumberStyle { get; }

    /// <summary>Gets the page number the next page starts at, or <see langword="null"/> to continue.</summary>
    public int? StartPageNumber { get; }

    /// <summary>Gets a value indicating whether page numbers are suppressed, or <see langword="null"/> to inherit.</summary>
    public bool? SuppressPageNumbers { get; }

    /// <summary>Gets a value indicating whether the section starts on a new page when the current page has content.</summary>
    public bool StartOnNewPage { get; }
}
