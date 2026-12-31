namespace SharpCorePDF.Infrastructure;

/// <summary>
/// Controls the destination, buffering, identity and limits of a
/// <see cref="PdfStreamingDocumentWriter"/>.
/// </summary>
/// <remarks>
/// The authoring identity and content compression are the <see cref="PdfAuthoringOptions"/> the
/// in-memory builder uses, so a streaming document with a fixed <see cref="PdfAuthoringOptions.CreationDate"/>
/// and <see cref="PdfAuthoringOptions.DocumentId"/> is reproducible byte for byte. The remaining
/// settings bound what the writer buffers and how much it accepts before refusing work.
/// </remarks>
public sealed record PdfStreamingWriterOptions
{
    /// <summary>Gets the default options.</summary>
    public static PdfStreamingWriterOptions Default { get; } = new();

    /// <summary>Gets the identity and compression options of the document.</summary>
    public PdfAuthoringOptions Authoring { get; init; } = PdfAuthoringOptions.Default;

    /// <summary>
    /// Gets a value indicating whether the destination stream is left open when the writer is disposed.
    /// The default is <see langword="false"/>: disposing the writer disposes the destination.
    /// </summary>
    public bool LeaveOpen { get; init; }

    /// <summary>
    /// Gets the largest slice the writer hands to the destination in one write. The default is 64 KiB.
    /// </summary>
    public int BufferSize { get; init; } = 64 * 1024;

    /// <summary>Gets the largest number of pages the writer accepts. The default is 100,000.</summary>
    public int MaxPages { get; init; } = 100_000;

    /// <summary>
    /// Gets the largest uncompressed content stream one page may produce, in bytes. The default is
    /// 16 MiB. A page that exceeds it is refused while it is being drawn.
    /// </summary>
    public int MaxPageContentBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// Gets the largest number of link annotations the writer accepts across all pages. The default is
    /// 100,000. Zero refuses every link; the limit is checked when a link is added.
    /// </summary>
    public int MaxLinks { get; init; } = 100_000;

    /// <summary>
    /// Gets the largest number of bookmarks the outline may contain. The default is 10,000. Zero refuses
    /// every bookmark; the limit is checked when the outline is stated or a bookmark is added.
    /// </summary>
    public int MaxOutlines { get; init; } = 10_000;

    /// <summary>
    /// Gets the largest nesting depth of the outline, counting a top-level bookmark as the first level.
    /// The default is 8, matching <see cref="SharpCorePDF.Domain.ValueObjects.PdfOutline.MaximumDepth"/>.
    /// </summary>
    public int MaxOutlineDepth { get; init; } = 8;

    /// <summary>
    /// Gets the largest XMP packet the writer accepts, in bytes. The default is 16 MiB. Zero refuses every
    /// packet; the limit is checked when the packet is set.
    /// </summary>
    public int MaxXmpBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>Validates these options.</summary>
    /// <returns>Every problem found, or an empty list when the options are usable.</returns>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (Authoring is null)
        {
            errors.Add("the authoring options must be supplied.");
        }
        else
        {
            foreach (var problem in Authoring.Validate())
            {
                errors.Add($"Authoring: {problem}");
            }
        }

        if (BufferSize is < 1024 or > 1024 * 1024)
        {
            errors.Add($"BufferSize must be between 1024 and 1048576 bytes, but is {BufferSize}.");
        }

        if (MaxPages < 1)
        {
            errors.Add($"MaxPages must be at least 1, but is {MaxPages}.");
        }

        if (MaxPageContentBytes < 1024 || MaxPageContentBytes > Array.MaxLength)
        {
            errors.Add($"MaxPageContentBytes must be between 1024 and {Array.MaxLength}, but is {MaxPageContentBytes}.");
        }

        if (MaxLinks < 0)
        {
            errors.Add($"MaxLinks must be at least 0, but is {MaxLinks}.");
        }

        if (MaxOutlines < 0)
        {
            errors.Add($"MaxOutlines must be at least 0, but is {MaxOutlines}.");
        }

        if (MaxOutlineDepth is < 1 or > 32)
        {
            errors.Add($"MaxOutlineDepth must be between 1 and 32, but is {MaxOutlineDepth}.");
        }

        if (MaxXmpBytes < 0 || MaxXmpBytes > Array.MaxLength)
        {
            errors.Add($"MaxXmpBytes must be between 0 and {Array.MaxLength}, but is {MaxXmpBytes}.");
        }

        return errors;
    }
}
