using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

/// <summary>
/// Writes a PDF document forward-only, one completed page at a time, to a caller-owned stream.
/// </summary>
/// <remarks>
/// <para>
/// Unlike <see cref="PdfDocumentBuilder"/>, this writer does not retain the pages it draws: each page's
/// content stream and page object are serialized and written when
/// <see cref="CompletePageAsync"/> is called, and the page's drawing state is reused for the next page.
/// Static resources — the embedded font subset, its program and any image — are written once at
/// completion, followed by the page tree, catalog, document information, cross-reference table and
/// trailer. Only the page numbers, the object offsets and the compressed glyph bookkeeping are retained.
/// </para>
/// <para>
/// The destination is caller-owned. With <see cref="PdfStreamingWriterOptions.LeaveOpen"/> set to
/// <see langword="false"/> (the default) disposing the writer disposes the destination; set it to
/// <see langword="true"/> to keep the destination open. The output is not a valid PDF until
/// <see cref="CompleteAsync"/> returns successfully. Until then it is a partial file and must be
/// discarded if the write fails or is cancelled; a failed or cancelled writer cannot be resumed.
/// </para>
/// <para>
/// Writes await the destination, so a slow or backpressured stream slows the writer rather than filling
/// memory, and every write observes the cancellation token. The writer is not thread safe.
/// </para>
/// </remarks>
public sealed partial class PdfStreamingDocumentWriter : IAsyncDisposable
{
    private enum WriterState
    {
        Active,
        Completing,
        Completed,
        Faulted,
        Disposed,
    }

    private static readonly byte[] Header =
    [
        (byte)'%', (byte)'P', (byte)'D', (byte)'F', (byte)'-', (byte)'1', (byte)'.', (byte)'7', (byte)'\n',
        (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n',
    ];

    private readonly PdfStreamingWriterOptions options;
    private readonly PdfAuthoringOptions authoring;
    private readonly int maxPages;
    private readonly StreamingPdfOutput output;
    private readonly StreamingObjectSink sink;
    private readonly AuthoringResources resources;
    private readonly ContentStreamBuilder content;
    private readonly PageResources pageResources;
    private readonly List<int> pageNumbers = [];
    private readonly StreamingByteBuffer pageBuffer = new();
    private readonly MemoryStream compressionBuffer = new();
    private readonly int catalogNumber;
    private readonly int pagesNumber;
    private IncrementalHash? hash;
    private PdfMetadata metadata = PdfMetadata.Empty;
    private PdfStreamingPage? activePage;
    private bool headerWritten;
    private WriterState state = WriterState.Active;
    private Exception? failure;
    private int? resourceLimit;
    private readonly DateTimeOffset started = DateTimeOffset.UtcNow;

    private PdfStreamingDocumentWriter(Stream destination, PdfStreamingWriterOptions options)
    {
        this.options = options;
        authoring = options.Authoring;
        maxPages = options.MaxPages;
        output = new StreamingPdfOutput(destination, options.BufferSize);
        sink = new StreamingObjectSink(output);
        resources = new AuthoringResources(sink);

        if (authoring.DocumentId is null)
        {
            hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("SharpCorePDF streaming document|"u8);
        }

        catalogNumber = sink.AllocateObject();
        pagesNumber = sink.AllocateObject();
        content = new ContentStreamBuilder(maxLength: options.MaxPageContentBytes);
        pageResources = new PageResources(resources);
    }

    /// <summary>Gets the options this writer was created with.</summary>
    public PdfStreamingWriterOptions Options => options;

    /// <summary>Gets the number of pages completed so far.</summary>
    public int PageCount => pageNumbers.Count;

    /// <summary>Gets the number of bytes written to the destination so far.</summary>
    public long BytesWritten => output.Length;

    /// <summary>Gets the document information that will be written.</summary>
    public PdfMetadata Metadata => metadata;

    /// <summary>Creates a forward-only document writer over a caller-owned destination.</summary>
    /// <param name="destination">The writable stream that receives the document.</param>
    /// <param name="options">The writer options; the defaults when omitted.</param>
    /// <returns>The writer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is not writable.</exception>
    /// <exception cref="InvalidOperationException">The options are not usable.</exception>
    public static PdfStreamingDocumentWriter Create(Stream destination, PdfStreamingWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        var effective = options ?? PdfStreamingWriterOptions.Default;
        var problems = effective.Validate();

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The streaming writer options are not usable: {string.Join(" ", problems)}");
        }

        return new PdfStreamingDocumentWriter(destination, effective);
    }

    /// <summary>Sets the document information of the document.</summary>
    /// <param name="metadata">The title, author and other values to write.</param>
    /// <returns>This writer, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="metadata"/> is <see langword="null"/>.</exception>
    public PdfStreamingDocumentWriter WithMetadata(PdfMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        EnsureActiveState();
        this.metadata = metadata;
        return this;
    }

    /// <summary>Starts a new page, which is drawn through the returned surface.</summary>
    /// <param name="size">The size of the page.</param>
    /// <returns>The page to draw.</returns>
    /// <exception cref="InvalidOperationException">A page is already active, the page limit is reached, or the writer is not active.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> has no positive width or height.</exception>
    public PdfStreamingPage BeginPage(PdfPageSize size)
    {
        EnsureActiveState();

        if (activePage is not null)
        {
            throw new InvalidOperationException(
                "The active page must be completed before another page starts.");
        }

        if (pageNumbers.Count >= maxPages)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document has reached the limit of {maxPages} pages set by PdfStreamingWriterOptions.MaxPages."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxPages,
                    Stage = PdfLimitStages.StreamingWrite,
                    Operation = "begin page",
                    ActualValue = pageNumbers.Count + 1L,
                    ConfiguredLimit = maxPages,
                    Unit = "pages",
                    Remedy = "Raise PdfStreamingWriterOptions.MaxPages or write fewer pages.",
                });
        }

        if (size.WidthPoints <= 0d || size.HeightPoints <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(size),
                size,
                "A page needs a finite width and height greater than zero.");
        }

        content.Reset();
        pageResources.Reset();
        BeginPageLinks();
        activePage = new PdfStreamingPage(this, size);
        return activePage;
    }

    /// <summary>Finishes the active page and writes its content stream and page object.</summary>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>A task that completes when the page was written to the destination.</returns>
    /// <exception cref="InvalidOperationException">There is no active page, the page is unbalanced, or the writer is not active.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the partial output must be discarded.</exception>
    public async Task CompletePageAsync(CancellationToken cancellationToken = default)
    {
        EnsureActiveState();

        if (activePage is null)
        {
            throw new InvalidOperationException(
                "There is no active page to complete; call BeginPage first.");
        }

        var page = activePage;

        try
        {
            content.EnsureBalanced();
            cancellationToken.ThrowIfCancellationRequested();

            if (!headerWritten)
            {
                await output.WriteAsync(Header, cancellationToken).ConfigureAwait(false);
                headerWritten = true;
            }

            var flate = authoring.ContentCompression == PdfContentCompression.Flate;
            ReadOnlyMemory<byte> body;

            if (flate)
            {
                ContentStreamCompression.Compress(content.WrittenSpan, compressionBuffer);
                body = compressionBuffer.GetBuffer().AsMemory(0, (int)compressionBuffer.Length);
            }
            else
            {
                body = content.WrittenMemory;
            }

            if (hash is not null)
            {
                Span<byte> size = stackalloc byte[16];
                BinaryPrimitives.WriteDoubleBigEndian(size, page.Width);
                BinaryPrimitives.WriteDoubleBigEndian(size[8..], page.Height);
                hash.AppendData(size);
                hash.AppendData(content.WrittenSpan);
            }

            var contentNumber = sink.AllocateObject();
            var pageNumber = sink.AllocateObject();
            var annotationsNumber = ActivePageLinkCount > 0 ? sink.AllocateObject() : 0;

            await sink.WriteContentStreamAsync(contentNumber, body, flate, cancellationToken).ConfigureAwait(false);

            pageResources.AddGraphicsStates(content.Resources);
            pageBuffer.Reset();
            WritePageObject(pageBuffer, pageNumber, pagesNumber, contentNumber, page.Size, pageResources, annotationsNumber);
            await sink.WriteRawObjectAsync(pageNumber, pageBuffer.WrittenMemory, cancellationToken).ConfigureAwait(false);

            pageNumbers.Add(pageNumber);
            RecordPageLinks(pageNumbers.Count - 1, annotationsNumber);
            page.MarkCompleted();
            activePage = null;
        }
        catch (Exception exception)
        {
            MarkFaulted(exception);
            throw;
        }
    }

    /// <summary>Writes the resources, page tree, catalog, document information, cross-reference table and trailer.</summary>
    /// <param name="cancellationToken">A token to cancel the completion.</param>
    /// <returns>A task that completes when the document is valid and flushed to the destination.</returns>
    /// <exception cref="InvalidOperationException">No page was written, a page is still active, or the writer is not active.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the partial output must be discarded.</exception>
    public async Task CompleteAsync(CancellationToken cancellationToken = default)
    {
        if (state == WriterState.Completed)
        {
            return;
        }

        ObjectDisposedException.ThrowIf(state == WriterState.Disposed, this);

        if (state == WriterState.Faulted)
        {
            throw new InvalidOperationException(
                "The streaming writer failed or was cancelled earlier; the partial output is not a valid PDF and must be discarded.",
                failure);
        }

        if (state != WriterState.Active)
        {
            throw new InvalidOperationException("The streaming writer is already completing the document.");
        }

        if (activePage is not null)
        {
            throw new InvalidOperationException(
                "The active page must be completed before CompleteAsync.");
        }

        if (pageNumbers.Count == 0)
        {
            throw new InvalidOperationException(
                "An authored document needs at least one page; call BeginPage and CompletePageAsync before CompleteAsync.");
        }

        state = WriterState.Completing;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateReportFeatures();

            if (!headerWritten)
            {
                await output.WriteAsync(Header, cancellationToken).ConfigureAwait(false);
                headerWritten = true;
            }

            var creation = authoring.CreationDate ?? metadata.CreationDate ?? started;

            if (hash is not null)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"|{creation:O}|{metadata.Title}|{metadata.Author}|{metadata.Subject}|{metadata.Keywords}|{metadata.Creator}|{authoring.Producer}")));
            }

            resources.WriteObjects(hash);
            await sink.FlushPendingAsync(cancellationToken).ConfigureAwait(false);

            var metadataNumber = QueueXmpObject();

            if (metadataNumber is not null)
            {
                await sink.FlushPendingAsync(cancellationToken).ConfigureAwait(false);
            }

            var outlinesNumber = await WriteOutlineObjectsAsync(cancellationToken).ConfigureAwait(false);
            await WriteLinkAnnotationsAsync(cancellationToken).ConfigureAwait(false);
            await sink.FlushRawBatchAsync(cancellationToken).ConfigureAwait(false);

            await sink.WritePageTreeAsync(pagesNumber, pageNumbers, cancellationToken).ConfigureAwait(false);

            var catalog = new PdfDictionary()
                .SetName("Type", "Catalog")
                .Set("Pages", new PdfReference(pagesNumber, 0));

            if (metadataNumber is { } metadataObject)
            {
                catalog.Set("Metadata", new PdfReference(metadataObject, 0));
            }

            if (outlinesNumber is { } outlinesObject)
            {
                catalog.Set("Outlines", new PdfReference(outlinesObject, 0));
            }

            sink.WriteObject(catalogNumber, catalog);
            var informationNumber = PdfAuthoringWriter.WriteInformation(sink, metadata, authoring, creation);
            await sink.FlushPendingAsync(cancellationToken).ConfigureAwait(false);

            var identifier = PdfAuthoringWriter.BuildIdentifier(hash, authoring);
            var trailer = new PdfDictionary()
                .Set("Root", new PdfReference(catalogNumber, 0))
                .Set("Info", new PdfReference(informationNumber, 0))
                .Set("ID", new PdfArray([identifier, identifier]));
            trailer.SetInteger("Size", sink.HighestObjectNumber + 1);

            var startXref = output.Length;
            await sink.WriteCrossReferenceAsync(startXref, trailer, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);

            state = WriterState.Completed;
        }
        catch (Exception exception)
        {
            MarkFaulted(exception);
            throw;
        }
        finally
        {
            hash?.Dispose();
            hash = null;
        }
    }

    /// <summary>Releases the writer and, unless <see cref="PdfStreamingWriterOptions.LeaveOpen"/> is set, the destination.</summary>
    /// <returns>A task that completes when disposal is done.</returns>
    public async ValueTask DisposeAsync()
    {
        if (state == WriterState.Disposed)
        {
            return;
        }

        state = WriterState.Disposed;
        activePage = null;
        hash?.Dispose();
        hash = null;
        sink.Dispose();

        if (!options.LeaveOpen)
        {
            await output.DisposeDestinationAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Checks that the active page is still the one the caller is drawing into.</summary>
    /// <param name="page">The page.</param>
    internal void EnsurePageActive(PdfStreamingPage page)
    {
        ObjectDisposedException.ThrowIf(state == WriterState.Disposed, this);

        if (state == WriterState.Faulted)
        {
            throw new InvalidOperationException(
                "The streaming writer failed or was cancelled; discard the partial output.",
                failure);
        }

        if (state != WriterState.Active || !ReferenceEquals(activePage, page))
        {
            throw new InvalidOperationException(
                "The page is no longer active; drawing is only allowed on the page returned by BeginPage until CompletePageAsync.");
        }

        if (page.IsCompleted)
        {
            throw new InvalidOperationException("The page has already been completed.");
        }
    }

    internal ContentStreamBuilder ContentBuilder => content;

    internal PageResources PageResources => pageResources;

    internal int ResourceCount => resources.Count;

    internal int? ResourceLimit
    {
        get => resourceLimit;
        set
        {
            resourceLimit = value;
            resources.SetResourceLimit(value);
        }
    }

    private void EnsureActiveState()
    {
        ObjectDisposedException.ThrowIf(state == WriterState.Disposed, this);

        if (state == WriterState.Faulted)
        {
            throw new InvalidOperationException(
                "The streaming writer failed or was cancelled; discard the partial output.",
                failure);
        }

        if (state != WriterState.Active)
        {
            throw new InvalidOperationException(
                "The streaming writer is completing or has completed the document, so no more pages or metadata can be changed.");
        }
    }

    private void MarkFaulted(Exception exception)
    {
        state = WriterState.Faulted;
        failure = exception;
        activePage = null;
    }

    private void WritePageObject(
        StreamingByteBuffer buffer,
        int pageNumber,
        int pagesNumber,
        int contentNumber,
        PdfPageSize size,
        PageResources resources,
        int annotationsNumber)
    {
        _ = pageNumber;
        buffer.Reset();
        buffer.WriteAscii("<< /Type /Page /Parent ");
        buffer.WriteInteger(pagesNumber);
        buffer.WriteAscii(" 0 R /MediaBox [0 0 ");
        buffer.WriteNumber(size.WidthPoints);
        buffer.WriteByte((byte)' ');
        buffer.WriteNumber(size.HeightPoints);
        buffer.WriteAscii("] /Resources ");
        WritePageResources(buffer, resources);
        buffer.WriteAscii(" /Contents ");
        buffer.WriteInteger(contentNumber);
        buffer.WriteAscii(" 0 R");

        if (annotationsNumber != 0)
        {
            buffer.WriteAscii(" /Annots ");
            buffer.WriteInteger(annotationsNumber);
            buffer.WriteAscii(" 0 R");
        }

        buffer.WriteAscii(" >>");
    }

    private void WritePageResources(StreamingByteBuffer buffer, PageResources resources)
    {
        buffer.WriteAscii("<<");

        if (resources.Fonts.Count > 0)
        {
            buffer.WriteAscii(" /Font <<");

            foreach (var font in resources.Fonts)
            {
                buffer.WriteAscii(" /");
                buffer.WriteAscii(font.Name);
                buffer.WriteByte((byte)' ');
                buffer.WriteInteger(font.ObjectNumber);
                buffer.WriteAscii(" 0 R");
            }

            buffer.WriteAscii(" >>");
        }

        if (resources.Images.Count > 0)
        {
            buffer.WriteAscii(" /XObject <<");

            foreach (var image in resources.Images)
            {
                buffer.WriteAscii(" /");
                buffer.WriteAscii(image.Name);
                buffer.WriteByte((byte)' ');
                buffer.WriteInteger(image.Number);
                buffer.WriteAscii(" 0 R");
            }

            buffer.WriteAscii(" >>");
        }

        if (resources.GraphicsStates.Count > 0)
        {
            buffer.WriteAscii(" /ExtGState <<");

            foreach (var graphicsState in resources.GraphicsStates)
            {
                buffer.WriteAscii(" /");
                buffer.WriteAscii(graphicsState.Name);
                buffer.WriteByte((byte)' ');
                sink.AppendSerializedDictionary(buffer, graphicsState.Dictionary);
            }

            buffer.WriteAscii(" >>");
        }

        buffer.WriteAscii(" >>");
    }
}
