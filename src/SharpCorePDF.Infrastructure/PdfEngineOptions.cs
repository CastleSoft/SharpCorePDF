namespace SharpCorePDF.Infrastructure;

/// <summary>
/// Limits and switches of the PDF engine.
/// </summary>
/// <remarks>
/// The defaults favour reading documents produced by the real world over strictness: they are what a
/// caller gets when nothing is configured.
/// </remarks>
public sealed record PdfEngineOptions
{
    /// <summary>Gets the default options.</summary>
    public static PdfEngineOptions Default { get; } = new();

    /// <summary>
    /// Gets the largest source the engine reads into memory. Documents above this limit are rejected
    /// instead of exhausting the process.
    /// </summary>
    public long MaxSourceBytes { get; init; } = 512L * 1024 * 1024;

    /// <summary>
    /// Gets the largest number of bytes one filter of one stream may decode to. A stream that would decode
    /// past it is refused with a <see cref="Domain.Exceptions.PdfSourceFormatException"/> instead of
    /// exhausting the process.
    /// </summary>
    /// <remarks>
    /// <see cref="MaxSourceBytes"/> bounds what is read, not what it decodes to: Flate reaches about a
    /// thousand to one, LZW four thousand and RunLength 128, so a one-megabyte document can ask for a
    /// gigabyte. The default of 128 MiB is far above any real content stream, object stream or font program,
    /// and low enough that refusing a stream at the limit — whose buffer doubles on the way there, on the
    /// large-object heap, which the collector does not compact by default — stays reliably inside a 1 GiB
    /// process when every read pass meets the same stream; the largest value accepted is the largest array
    /// the runtime allows. An image is not refused by this limit — its samples are kept only
    /// within <see cref="MaxInlineContentBytes"/> already — but every other stream the engine has to
    /// materialise is: content, forms, object streams, cross-reference streams and font programs.
    /// </remarks>
    public long MaxDecodedStreamBytes { get; init; } = 128L * 1024 * 1024;

    /// <summary>
    /// Gets the largest number of times the content of one page may paint a form XObject, counted across every
    /// level of forms inside forms. Past it the rest of the page is not read, and a
    /// <see cref="Domain.ValueObjects.PdfWarningKind.FormPaintLimitExceeded"/> remark says so.
    /// </summary>
    /// <remarks>
    /// <see cref="MaxNestingDepth"/> and the guard against a form that paints itself bound how deep a page goes
    /// and not how much it does: a form that paints the next form forty times, six levels down, is under both and
    /// asks for four billion paints from a document of a few kilobytes. The default of 100,000 is far above what a
    /// page that draws something needs. Alongside it, the forms of one page are read for at most 256 MiB of
    /// decoded content, which bounds a page whose few paints are of very large forms.
    /// </remarks>
    public int MaxFormPaintsPerPage { get; init; } = 100_000;

    /// <summary>Gets the maximum nesting depth of dictionaries and arrays.</summary>
    public int MaxNestingDepth { get; init; } = 64;

    /// <summary>Gets the maximum number of pages a single source may contribute.</summary>
    public int MaxPagesPerSource { get; init; } = 100_000;

    /// <summary>
    /// Gets a value indicating whether a damaged or missing cross-reference table is rebuilt by
    /// scanning the file for object headers.
    /// </summary>
    public bool ReconstructCrossReferenceOnFailure { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the engine re-reads its own output before returning, to prove
    /// that the merged document is well formed.
    /// </summary>
    /// <remarks>This doubles the work for a merge; it is off by default and useful in tests and diagnostics.</remarks>
    public bool VerifyOutput { get; init; }

    /// <summary>
    /// Gets a value indicating whether the binary marker comment is written behind the file header,
    /// which tells transfer tools that the file is binary.
    /// </summary>
    public bool WriteBinaryMarker { get; init; } = true;

    /// <summary>
    /// Gets the largest image, mask or embedded file payload a read model carries inline. A payload
    /// above this budget is left out of the record — <c>Data</c> is <see langword="null"/> — and the
    /// caller fetches it with the copy route instead, so enumerating a document full of large images or
    /// attachments does not grow the working set with the total size of what it found.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The default of 256 KiB covers the material a caller usually wants inline — icons, logos, small
    /// attachments — while a scan or a video stays out of the report. <c>0</c> means metadata only:
    /// every entry is described, nothing is carried, and the copy route is the only way to bytes.
    /// </para>
    /// <para>
    /// The budget never raises a warning when it bites, because nothing failed: <c>Data</c> being
    /// <see langword="null"/> while <c>IsBuffered</c> is <see langword="false"/> and
    /// <c>ByteLength</c> is truthful is the contract, not a defect.
    /// </para>
    /// </remarks>
    public int MaxInlineContentBytes { get; init; } = 256 * 1024;

    /// <summary>
    /// Gets a value indicating whether a seekable source is read through positioned reads instead of being
    /// materialised into one array first.
    /// </summary>
    /// <remarks>
    /// The default is <see langword="false"/>: every read keeps the <c>byte[]</c> path unless a caller opts
    /// in. When enabled, a stream whose <see cref="System.IO.Stream.CanSeek"/> is <see langword="true"/> is
    /// read through a bounded page cache, so opening and inspecting a document does not allocate its size
    /// and is not refused by <see cref="MaxSourceBytes"/>. A non-seekable stream and a document that needs
    /// whole-file cross-reference recovery keep the full-read path; an encrypted document is refused by the
    /// seek path because its objects are required in ciphertext order and the lazy path does not offer it.
    /// </remarks>
    public bool UseSeekBasedRead { get; init; }

    /// <summary>
    /// Gets a value indicating whether a large seekable source is read through the seek-based path
    /// automatically, without the caller having to set <see cref="UseSeekBasedRead"/>.
    /// </summary>
    /// <remarks>
    /// The default is <see langword="false"/>, so existing callers keep the full-read path unchanged. When
    /// enabled and <see cref="UseSeekBasedRead"/> is left off, a seekable source whose length is at least
    /// <see cref="AutomaticSeekBasedReadThresholdBytes"/> uses the seek-based path; smaller seekable sources
    /// and non-seekable streams keep the full-read path. An encrypted document found by automatic selection
    /// falls back to the full-read path when it fits <see cref="MaxSourceBytes"/> and is refused when it does
    /// not; a recovery-damaged table follows the same fallback and refusal rule as the explicit path. Setting
    /// <see cref="UseSeekBasedRead"/> as well forces the seek-based path for every seekable source and keeps
    /// the explicit encrypted-document refusal, because the caller asked for it directly.
    /// </remarks>
    public bool UseAutomaticSeekBasedRead { get; init; }

    /// <summary>
    /// Gets the smallest source length, in bytes, at which <see cref="UseAutomaticSeekBasedRead"/> selects
    /// the seek-based path for a seekable source. The default is 64 MiB.
    /// </summary>
    public long AutomaticSeekBasedReadThresholdBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>
    /// Gets the largest number of bytes the seek-based page cache keeps alive. The default of 4 MiB is
    /// independent of the document size.
    /// </summary>
    public int SeekCacheBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>
    /// Gets the largest number of bytes one seek-based read may take from the stream through positioned
    /// reads. Past it a <see cref="Domain.Exceptions.PdfReadLimitException"/> is thrown.
    /// </summary>
    public long MaxSeekReadBytes { get; init; } = 1024L * 1024 * 1024;

    /// <summary>
    /// Gets the wall-clock deadline of one seek-based read. Past it a
    /// <see cref="Domain.Exceptions.PdfReadLimitException"/> is thrown.
    /// </summary>
    public TimeSpan SeekReadTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Validates these options.</summary>
    /// <returns>Every problem found, or an empty list when the options are usable.</returns>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (MaxSourceBytes < 1024)
        {
            errors.Add($"MaxSourceBytes must be at least 1024, but is {MaxSourceBytes}.");
        }

        if (MaxDecodedStreamBytes < 1024 || MaxDecodedStreamBytes > Array.MaxLength)
        {
            errors.Add($"MaxDecodedStreamBytes must be between 1024 and {Array.MaxLength}, but is {MaxDecodedStreamBytes}.");
        }

        if (MaxFormPaintsPerPage < 1)
        {
            errors.Add($"MaxFormPaintsPerPage must be at least 1, but is {MaxFormPaintsPerPage}.");
        }

        if (MaxNestingDepth is < 4 or > 1024)
        {
            errors.Add($"MaxNestingDepth must be between 4 and 1024, but is {MaxNestingDepth}.");
        }

        if (MaxPagesPerSource < 1)
        {
            errors.Add($"MaxPagesPerSource must be at least 1, but is {MaxPagesPerSource}.");
        }

        if (MaxInlineContentBytes < 0)
        {
            errors.Add($"MaxInlineContentBytes must be at least 0, but is {MaxInlineContentBytes}.");
        }

        if (SeekCacheBytes < 64 * 1024 || SeekCacheBytes > 256 * 1024 * 1024)
        {
            errors.Add($"SeekCacheBytes must be between 65536 and 268435456, but is {SeekCacheBytes}.");
        }

        if (MaxSeekReadBytes < 1024)
        {
            errors.Add($"MaxSeekReadBytes must be at least 1024, but is {MaxSeekReadBytes}.");
        }

        if (SeekReadTimeout <= TimeSpan.Zero)
        {
            errors.Add($"SeekReadTimeout must be greater than zero, but is {SeekReadTimeout}.");
        }

        if (AutomaticSeekBasedReadThresholdBytes < 0)
        {
            errors.Add($"AutomaticSeekBasedReadThresholdBytes must be at least 0, but is {AutomaticSeekBasedReadThresholdBytes}.");
        }

        return errors;
    }
}
