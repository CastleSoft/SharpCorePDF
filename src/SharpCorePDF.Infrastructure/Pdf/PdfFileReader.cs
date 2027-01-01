using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Reads one PDF document: parses its header and cross-reference table, resolves indirect objects on
/// demand, and exposes its page tree.
/// </summary>
/// <remarks>
/// Every resolved object is cached, so resolving an object twice costs nothing. Objects stored inside
/// object streams are extracted the first time one of them is asked for.
/// </remarks>
internal sealed partial class PdfFileReader : IDisposable
{
    private readonly PdfDocumentBuffer data;
    private readonly PdfEngineOptions options;
    private readonly List<PdfWarning> warnings = [];
    private readonly Dictionary<long, PdfObject?> resolved = [];
    private readonly Dictionary<long, PdfObject> fromObjectStreams = [];
    private readonly HashSet<long> loadedObjectStreams = [];
    private readonly HashSet<long> resolvingObjectStreams = [];
    private readonly HashSet<long> resolvingLengths = [];
    private int lengthResolutionDepth;
    private PageTreeWalk? pageTree;
    private PdfDictionary? catalog;

    /// <summary>Initializes a new instance of the <see cref="PdfFileReader"/> class.</summary>
    /// <param name="data">The bytes of the document.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="options">The engine options.</param>
    /// <param name="password">The user or owner password, when the caller knows one.</param>
    /// <exception cref="SharpCorePDF.Domain.Exceptions.PdfSourceFormatException">The bytes are not a readable PDF document.</exception>
    /// <remarks>
    /// The cross-reference table is read without any decryption, because nothing it holds is
    /// encrypted, and the encryption is opened afterwards, so that every object resolved from then on
    /// is decrypted on the way in. That order is what keeps the <c>Encrypt</c> dictionary itself in
    /// the clear: it is read while the document is still closed.
    /// </remarks>
    public PdfFileReader(
        byte[] data,
        string sourceName,
        PdfEngineOptions options,
        string? password = null)
        : this(new PdfDocumentBuffer(data), sourceName, options, password)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PdfFileReader"/> class over a document buffer.</summary>
    /// <param name="data">The document buffer, contiguous or read through positioned reads.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="options">The engine options.</param>
    /// <param name="password">The user or owner password, when the caller knows one.</param>
    /// <exception cref="SharpCorePDF.Domain.Exceptions.PdfSourceFormatException">The buffer is not a readable PDF document.</exception>
    /// <exception cref="SharpCorePDF.Domain.Exceptions.PdfUnsupportedFeatureException">The seek-based path met an encrypted document.</exception>
    public PdfFileReader(
        PdfDocumentBuffer data,
        string sourceName,
        PdfEngineOptions options,
        string? password = null)
    {
        this.data = data ?? throw new ArgumentNullException(nameof(data));
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        SourceName = sourceName;

        Version = ReadVersion();
        CrossReferenceTable = new PdfCrossReferenceReader(data, sourceName, options, warnings).Read();
        OpenEncryption(password);
    }

    /// <summary>Gets the name of the source.</summary>
    public string SourceName { get; }

    /// <summary>Gets the raw bytes of the document when it is held as one contiguous array.</summary>
    /// <exception cref="NotSupportedException">The document is read through the seek-based buffer.</exception>
    public byte[] Data => data.OwnedArray
        ?? throw new NotSupportedException("The seek-based reader does not hold one contiguous byte array.");

    /// <summary>Gets a value indicating whether the document is read through positioned reads.</summary>
    internal bool IsSeekBased => data.IsSeekBased;

    /// <summary>Returns the cached pages of a seek-based read to the pool.</summary>
    /// <remarks>
    /// A contiguous read holds the caller's array and does nothing here. A seek-based read rents its
    /// cached pages from the shared pool, so disposing the reader at the end of an operation lets the
    /// next read reuse them instead of renting fresh 64 KiB pages each time.
    /// </remarks>
    public void Dispose() => data.Dispose();

    /// <summary>Gets the number of bytes the document occupies.</summary>
    internal long LengthBytes => data.Length;

    /// <summary>Gets the last byte of the document.</summary>
    internal byte LastDataByte => data.GetByte(data.Length - 1);

    /// <summary>Writes the document bytes into a destination without materialising a seek-based source.</summary>
    /// <param name="destination">The stream that receives the bytes.</param>
    internal void CopyDataTo(Stream destination) => data.CopyTo(destination);

    /// <summary>Gets the version from the file header.</summary>
    public PdfVersion Version { get; }

    /// <summary>Gets the merged cross-reference table.</summary>
    public PdfCrossReferenceTable CrossReferenceTable { get; }

    /// <summary>Gets the options the document was opened with.</summary>
    public PdfEngineOptions Options => options;

    /// <summary>Gets non-fatal remarks collected while reading.</summary>
    public IReadOnlyList<PdfWarning> Warnings => warnings;

    /// <summary>Records a non-fatal remark found by a walk that runs outside this class.</summary>
    /// <param name="warning">The remark.</param>
    /// <exception cref="ArgumentNullException"><paramref name="warning"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The page tree is walked from inside this class and hands its list straight to the walker; the
    /// signature search lives in its own namespace and records what it could not finish here instead, so
    /// every remark about a document sits in one place.
    /// </remarks>
    public void AddWarning(PdfWarning warning)
    {
        ArgumentNullException.ThrowIfNull(warning);
        warnings.Add(warning);
    }

    /// <summary>Gets a value indicating whether the document declares encryption.</summary>
    public bool IsEncrypted => CrossReferenceTable.Trailer.ContainsKey("Encrypt");

    /// <summary>
    /// Gets a value indicating whether a password is needed to read the document: it is encrypted and
    /// the password that was supplied — possibly none at all — did not open it.
    /// </summary>
    public bool RequiresPassword { get; private set; }

    /// <summary>
    /// Gets the revision of the standard security handler the document declares, or
    /// <see langword="null"/> when the document declares no encryption or no integer <c>R</c> entry.
    /// </summary>
    /// <remarks>
    /// It is a property of the document rather than of the handler, so it is available for an
    /// encrypted document whose encryption stayed closed — which is the case a caller has to decide
    /// about before asking for a password.
    /// </remarks>
    public int? DeclaredSecurityHandlerRevision => declaredSecurityHandlerRevision;

    /// <summary>
    /// Gets the handler that decrypts the strings and streams of the document, or
    /// <see langword="null"/> when the document is not encrypted or its encryption stayed closed.
    /// </summary>
    /// <remarks>
    /// The handler is what proves the document can be read: a reader that has one exposes every
    /// string and every stream in the clear, and a reader without one that still reports
    /// <see cref="IsEncrypted"/> must not have its streams copied anywhere.
    /// </remarks>
    public PdfSecurityHandler? Security { get; private set; }

    /// <summary>Gets the reference to the document catalog.</summary>
    public PdfReference? RootReference => CrossReferenceTable.Trailer.GetReference("Root");

    /// <summary>Gets the object number of the document catalog, or zero.</summary>
    public long RootObjectNumber => RootReference?.ObjectNumber ?? 0;

    /// <summary>Gets the document catalog.</summary>
    /// <remarks>
    /// Resolving the catalog is also what identifies the object that holds the metadata stream of a
    /// document that stores that one stream in the clear, so this is a method rather than a one-line
    /// property.
    /// </remarks>
    public PdfDictionary? Catalog
    {
        get
        {
            if (catalog is null)
            {
                catalog = ResolveDictionary(RootReference);
                NoteClearTextMetadata(catalog);
            }

            return catalog;
        }
    }

    /// <summary>Gets the walked page tree.</summary>
    public PageTreeWalk PageTree => pageTree ??= PdfPageTree.Walk(this, warnings, options.MaxNestingDepth);

    /// <summary>Gets the pages of the document in document order.</summary>
    public IReadOnlyList<SourcePage> Pages => PageTree.Pages;

    /// <summary>Gets the document information dictionary.</summary>
    public PdfDictionary? Information => ResolveDictionary(CrossReferenceTable.Trailer.Get("Info"));

    /// <summary>Resolves an indirect object.</summary>
    /// <param name="objectNumber">The object number.</param>
    /// <returns>The object, or <see langword="null"/> when it does not exist.</returns>
    public PdfObject? Resolve(long objectNumber)
    {
        if (objectNumber < 0)
        {
            return null;
        }

        if (resolved.TryGetValue(objectNumber, out var cached))
        {
            return cached;
        }

        var entry = CrossReferenceTable.Get(objectNumber);

        if (entry is not { } xref || !xref.IsInUse)
        {
            resolved[objectNumber] = null;
            return null;
        }

        var value = xref.Type == XrefEntryType.Compressed
            ? ResolveFromObjectStream(xref)
            : ParseObjectAt((int)xref.Offset, objectNumber);

        resolved[objectNumber] = value;
        return value;
    }

    /// <summary>Resolves an indirect reference.</summary>
    /// <param name="reference">The reference.</param>
    /// <returns>
    /// The object, or <see langword="null"/> — also for a generation other than the one the table lists for
    /// the number, which names an object that no longer exists (ISO 32000-1, 7.3.10).
    /// </returns>
    /// <remarks>
    /// Only an entry of the table states a generation: an object in an object stream has generation zero by
    /// definition, and the entry of a compressed object holds its index there instead, so it is not compared.
    /// </remarks>
    public PdfObject? Resolve(PdfReference? reference)
    {
        if (reference is null)
        {
            return null;
        }

        if (CrossReferenceTable.Get(reference.ObjectNumber) is { Type: XrefEntryType.Uncompressed } entry
            && entry.Generation != reference.Generation)
        {
            return null;
        }

        return Resolve(reference.ObjectNumber);
    }

    /// <summary>Resolves a value that may be a reference, leaving anything else as it is.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The object the value refers to, or the value itself when it is not a reference.</returns>
    public PdfObject? Resolve(PdfObject? value) => value is PdfReference reference ? Resolve(reference) : value;

    /// <summary>Resolves a value that may be a dictionary or a reference to one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The dictionary, or <see langword="null"/>.</returns>
    public PdfDictionary? ResolveDictionary(PdfObject? value) => value switch
    {
        PdfDictionary dictionary => dictionary,
        PdfReference reference => Resolve(reference) as PdfDictionary,
        _ => null,
    };

    /// <summary>Resolves a value that may be an array or a reference to one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The array, or <see langword="null"/>.</returns>
    public PdfArray? ResolveArray(PdfObject? value) => value switch
    {
        PdfArray array => array,
        PdfReference reference => Resolve(reference) as PdfArray,
        _ => null,
    };
}
