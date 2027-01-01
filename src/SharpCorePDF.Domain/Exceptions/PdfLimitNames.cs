namespace SharpCorePDF.Domain.Exceptions;

/// <summary>
/// Stable machine-readable names of the resource-limit families SharpCorePDF refuses work with.
/// </summary>
/// <remarks>
/// Each constant is the option name that configures the limit, so a caller can match on
/// <see cref="PdfLimitInfo.LimitName"/> and point at the option to raise. Two option families share
/// a name (<c>MaxPages</c> and <c>MaxNestingDepth</c>); <see cref="PdfLimitInfo.Stage"/> tells which
/// path refused the work.
/// </remarks>
public static class PdfLimitNames
{
    /// <summary>The largest source document read into memory (<c>PdfEngineOptions.MaxSourceBytes</c>).</summary>
    public const string MaxSourceBytes = "MaxSourceBytes";

    /// <summary>The largest decoded size of one stream (<c>PdfEngineOptions.MaxDecodedStreamBytes</c>).</summary>
    public const string MaxDecodedStreamBytes = "MaxDecodedStreamBytes";

    /// <summary>The deepest object or report nesting allowed (<c>PdfEngineOptions.MaxNestingDepth</c> or <c>PdfReportLayoutOptions.MaxNestingDepth</c>).</summary>
    public const string MaxNestingDepth = "MaxNestingDepth";

    /// <summary>The largest number of pages one source document may contain (<c>PdfEngineOptions.MaxPagesPerSource</c>).</summary>
    public const string MaxPagesPerSource = "MaxPagesPerSource";

    /// <summary>The largest number of bytes positioned reads may take (<c>PdfEngineOptions.MaxSeekReadBytes</c>).</summary>
    public const string MaxSeekReadBytes = "MaxSeekReadBytes";

    /// <summary>The wall-clock deadline of one seek-based read (<c>PdfEngineOptions.SeekReadTimeout</c>).</summary>
    public const string SeekReadTimeout = "SeekReadTimeout";

    /// <summary>The largest number of form paints per page before the page read stops with a warning (<c>PdfEngineOptions.MaxFormPaintsPerPage</c>).</summary>
    public const string MaxFormPaintsPerPage = "MaxFormPaintsPerPage";

    /// <summary>The largest image, mask or embedded-file payload carried inline (<c>PdfEngineOptions.MaxInlineContentBytes</c>).</summary>
    public const string MaxInlineContentBytes = "MaxInlineContentBytes";

    /// <summary>The largest number of pages a streaming writer or report may write (<c>PdfStreamingWriterOptions.MaxPages</c> or <c>PdfReportLayoutOptions.MaxPages</c>).</summary>
    public const string MaxPages = "MaxPages";

    /// <summary>The largest uncompressed content stream of one streamed page (<c>PdfStreamingWriterOptions.MaxPageContentBytes</c>).</summary>
    public const string MaxPageContentBytes = "MaxPageContentBytes";

    /// <summary>The largest number of link annotations in a streamed document (<c>PdfStreamingWriterOptions.MaxLinks</c>).</summary>
    public const string MaxLinks = "MaxLinks";

    /// <summary>The largest number of bookmarks in a streamed outline (<c>PdfStreamingWriterOptions.MaxOutlines</c>).</summary>
    public const string MaxOutlines = "MaxOutlines";

    /// <summary>The deepest bookmark nesting of a streamed outline (<c>PdfStreamingWriterOptions.MaxOutlineDepth</c>).</summary>
    public const string MaxOutlineDepth = "MaxOutlineDepth";

    /// <summary>The largest XMP packet a streaming writer accepts (<c>PdfStreamingWriterOptions.MaxXmpBytes</c>).</summary>
    public const string MaxXmpBytes = "MaxXmpBytes";

    /// <summary>The largest number of list items one report may hold (<c>PdfReportLayoutOptions.MaxListItems</c>).</summary>
    public const string MaxListItems = "MaxListItems";

    /// <summary>The largest number of footnote references one report may hold (<c>PdfReportLayoutOptions.MaxFootnotes</c>).</summary>
    public const string MaxFootnotes = "MaxFootnotes";

    /// <summary>The largest number of footnotes one report page may hold (<c>PdfReportLayoutOptions.MaxFootnotesPerPage</c>).</summary>
    public const string MaxFootnotesPerPage = "MaxFootnotesPerPage";

    /// <summary>The largest number of table-of-contents entries one report block may expand to (<c>PdfReportLayoutOptions.MaxTocEntries</c>).</summary>
    public const string MaxTocEntries = "MaxTocEntries";

    /// <summary>The largest number of columns one report section may have (<c>PdfReportLayoutOptions.MaxColumns</c>).</summary>
    public const string MaxColumns = "MaxColumns";

    /// <summary>The largest number of bytes of plan state a streaming report may hold (<c>PdfReportStreamingOptions.MaxPlanBytes</c>).</summary>
    public const string MaxPlanBytes = "MaxPlanBytes";

    /// <summary>The largest number of placed lines one report planning pass may produce (<c>PdfReportStreamingOptions.MaxWork</c>).</summary>
    public const string MaxWork = "MaxWork";

    /// <summary>The largest number of distinct fonts and images a streaming report may register (<c>PdfReportStreamingOptions.MaxResources</c>).</summary>
    public const string MaxResources = "MaxResources";

    /// <summary>The wall-clock deadline of one streaming report render (<c>PdfReportStreamingOptions.Deadline</c>).</summary>
    public const string Deadline = "Deadline";

    /// <summary>The largest number of input documents one facade merge may contain (<c>PdfFacadeOptions.MaxFiles</c>).</summary>
    public const string MaxFiles = "MaxFiles";

    /// <summary>The largest cumulative number of pages a facade merge or read may handle (<c>PdfFacadeOptions.MaxTotalPages</c>).</summary>
    public const string MaxTotalPages = "MaxTotalPages";

    /// <summary>The largest cumulative input size a facade merge or read may handle (<c>PdfFacadeOptions.MaxTotalInputBytes</c>).</summary>
    public const string MaxTotalInputBytes = "MaxTotalInputBytes";
}
