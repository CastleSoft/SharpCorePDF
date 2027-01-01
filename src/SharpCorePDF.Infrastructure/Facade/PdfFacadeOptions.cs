using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.Facade;

/// <summary>
/// Limits, engine settings and document identity used by the task-oriented <see cref="PdfTasks"/> facade.
/// </summary>
/// <remarks>
/// The defaults keep the common merge-and-cover workflow bounded without configuration: at most 100 input
/// files, at most 100,000 pages and 2 GiB of input in one merge, and the opt-in seek-based reader enabled
/// for inspect and text reads so a large document does not have to be materialised in memory first.
/// </remarks>
public sealed record PdfFacadeOptions
{
    /// <summary>Gets the default facade options.</summary>
    public static PdfFacadeOptions Default { get; } = new();

    /// <summary>Gets the largest number of input documents one merge may contain; the default is 100.</summary>
    /// <remarks>The generated cover page is not an input document and does not count towards this limit.</remarks>
    public int MaxFiles { get; init; } = 100;

    /// <summary>
    /// Gets the largest number of pages one merge may read; the default is 100,000. The generated cover
    /// page counts towards the total.
    /// </summary>
    public int MaxTotalPages { get; init; } = 100_000;

    /// <summary>
    /// Gets the largest total size of the source documents one merge may read, in bytes; the default is
    /// 2 GiB. The generated cover page counts towards the total.
    /// </summary>
    public long MaxTotalInputBytes { get; init; } = 2L * 1024 * 1024 * 1024;

    /// <summary>Gets the engine limits used by the services the facade delegates to.</summary>
    public PdfEngineOptions EngineOptions { get; init; } = PdfEngineOptions.Default;

    /// <summary>
    /// Gets a value indicating whether inspect and text reads enable the seek-based low-memory reader by
    /// default. The default is <see langword="true"/>; set it to <see langword="false"/> to keep the
    /// materialised full-read path unless <see cref="EngineOptions"/> turns the seek path on.
    /// </summary>
    public bool LowMemoryReads { get; init; } = true;

    /// <summary>
    /// Gets the identity and compression options of the generated cover page. A fixed
    /// <see cref="PdfAuthoringOptions.CreationDate"/> and <see cref="PdfAuthoringOptions.DocumentId"/>
    /// make the cover reproducible byte for byte; the creation date also supplies the modification date
    /// of a merge whose <see cref="MergeOutput"/> does not state one.
    /// </summary>
    public PdfAuthoringOptions Authoring { get; init; } = PdfAuthoringOptions.Default;

    /// <summary>
    /// Gets the options of the merged document. When <see cref="MergeOutputOptions.ModificationDate"/> is
    /// <see langword="null"/> and <see cref="Authoring"/> states a creation date, that date is used so
    /// the merged bytes are reproducible.
    /// </summary>
    public MergeOutputOptions MergeOutput { get; init; } = MergeOutputOptions.Default;

    /// <summary>Creates options with a fixed identity for reproducible output.</summary>
    /// <param name="creationDate">The creation and modification date written to generated documents.</param>
    /// <param name="documentId">The 32 hexadecimal digits written as the document identifier, or <see langword="null"/> to derive it from the content.</param>
    /// <returns>The options.</returns>
    public PdfFacadeOptions WithFixedIdentity(DateTimeOffset creationDate, string? documentId = null) =>
        this with { Authoring = Authoring with { CreationDate = creationDate, DocumentId = documentId } };
}
