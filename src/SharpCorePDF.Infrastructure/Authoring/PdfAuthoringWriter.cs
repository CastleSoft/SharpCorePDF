using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// Assembles the pages of a <see cref="PdfDocumentBuilder"/> into a complete PDF document.
/// </summary>
/// <remarks>
/// The document uses the same writer as a merge: a classic cross-reference table, a document
/// information dictionary and an identifier in the trailer. Page content streams are written as plain
/// operators by default; <see cref="PdfAuthoringOptions.ContentCompression"/> can compress them with
/// Flate while images and font programs are Flate compressed on their own. The XMP packet and pages
/// imported from another document are never recompressed here.
/// </remarks>
internal static class PdfAuthoringWriter
{
    /// <summary>Writes an authored document.</summary>
    /// <param name="pages">The pages, in order: the ones the caller drew and the ones it imported.</param>
    /// <param name="metadata">The document information.</param>
    /// <param name="options">The options that control identity and reproducibility.</param>
    /// <param name="xmp">The XMP packet the catalog carries, or <see langword="null"/> for none.</param>
    /// <param name="bookmarks">The outline of the document, empty when it has none.</param>
    /// <returns>The bytes of the document.</returns>
    /// <exception cref="InvalidOperationException">There is no page, or the options are not usable.</exception>
    public static byte[] Write(
        IReadOnlyList<IAuthoredPage> pages,
        PdfMetadata metadata,
        PdfAuthoringOptions options,
        ReadOnlyMemory<byte>? xmp,
        IReadOnlyList<PdfOutlineItem> bookmarks)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(bookmarks);

        var problems = options.Validate();

        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"The authoring options are not usable: {string.Join(" ", problems)}");
        }

        if (pages.Count == 0)
        {
            throw new InvalidOperationException(
                "An authored document needs at least one page; call AddPage before Build.");
        }

        var creation = options.CreationDate ?? metadata.CreationDate ?? DateTimeOffset.UtcNow;

        using var buffer = new MemoryStream();
        var writer = new PdfWriter(buffer, PdfVersion.V1_7, PdfEngineOptions.Default);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        hash.AppendData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"SharpCorePDF authored document|{creation:O}|{pages.Count}")));

        var resources = new AuthoringResources(writer);
        var catalogNumber = writer.AllocateObject();
        var pagesNumber = writer.AllocateObject();
        var pageNumbers = new List<int>(pages.Count);
        var pendingAnnotations = ValidateReportAnnotations(pages, options);
        Span<byte> size = stackalloc byte[16];

        foreach (var page in pages)
        {
            switch (page)
            {
                case DrawnPage drawn:
                    pageNumbers.Add(WriteDrawnPage(
                        writer,
                        resources,
                        drawn.Canvas,
                        pagesNumber,
                        hash,
                        size,
                        options.ContentCompression,
                        pendingAnnotations,
                        pageNumbers.Count + 1));
                    break;

                case ImportedPage imported:
                    pageNumbers.Add(WriteImportedPage(writer, imported, pagesNumber, hash));
                    break;

                default:
                    throw new InvalidOperationException(
                        $"The page type '{page.GetType().Name}' is not one the authoring writer knows.");
            }
        }

        WriteReportAnnotations(writer, pendingAnnotations, pageNumbers, hash);
        resources.WriteObjects(hash);

        hash.AppendData(Encoding.UTF8.GetBytes(
            $"{metadata.Title}|{metadata.Author}|{metadata.Subject}|{metadata.Keywords}|{metadata.Creator}|{options.Producer}"));

        writer.WriteObject(
            pagesNumber,
            new PdfDictionary()
                .SetName("Type", "Pages")
                .Set("Kids", new PdfArray(pageNumbers.Select(number => (PdfObject)new PdfReference(number, 0))))
                .SetInteger("Count", pageNumbers.Count));

        var catalog = new PdfDictionary()
            .SetName("Type", "Catalog")
            .Set("Pages", new PdfReference(pagesNumber, 0));

        if (xmp is { Length: > 0 } packet)
        {
            // The packet is written as the caller stated it, uncompressed: a validator compares the
            // bytes it reads with the ones a producer signed, and PDF/A-1 forbids compressing them.
            var metadataNumber = writer.AllocateObject();

            writer.WriteObject(
                metadataNumber,
                new PdfStream(
                    new PdfDictionary().SetName("Type", "Metadata").SetName("Subtype", "XML"),
                    packet.ToArray()));

            catalog.Set("Metadata", new PdfReference(metadataNumber, 0));
            hash.AppendData(packet.Span);
        }

        if (bookmarks.Count > 0)
        {
            catalog.Set("Outlines", new PdfReference(
                PdfOutlineWriter.Write(writer, bookmarks, pageNumbers, hash),
                0));
        }

        writer.WriteObject(catalogNumber, catalog);

        var informationNumber = WriteInformation(writer, metadata, options, creation);
        var identifier = BuildIdentifier(hash, options);

        writer.Complete(
            new PdfDictionary()
                .Set("Root", new PdfReference(catalogNumber, 0))
                .Set("Info", new PdfReference(informationNumber, 0))
                .Set("ID", new PdfArray([identifier, identifier])));

        return buffer.ToArray();
    }

    /// <summary>Writes a page the caller drew, and returns the object number it was given.</summary>
    /// <param name="writer">The writer of the document.</param>
    /// <param name="resources">The fonts and images of the document.</param>
    /// <param name="canvas">The canvas the page was drawn with.</param>
    /// <param name="pagesNumber">The object number of the page tree node.</param>
    /// <param name="hash">The digest that identifies the document.</param>
    /// <param name="size">Scratch space for the page size, which the digest receives.</param>
    /// <param name="compression">Whether the content stream is Flate compressed.</param>
    /// <param name="pendingAnnotations">The list that records pages carrying link annotations.</param>
    /// <param name="documentPageNumber">The one-based page number in the document.</param>
    /// <returns>The object number of the page.</returns>
    private static int WriteDrawnPage(
        PdfWriter writer,
        AuthoringResources resources,
        PdfPageCanvas canvas,
        int pagesNumber,
        IncrementalHash hash,
        Span<byte> size,
        PdfContentCompression compression,
        List<PendingReportAnnotations> pendingAnnotations,
        int documentPageNumber)
    {
        BinaryPrimitives.WriteDoubleBigEndian(size, canvas.Width);
        BinaryPrimitives.WriteDoubleBigEndian(size[8..], canvas.Height);
        hash.AppendData(size);

        var pageResources = resources.BeginPage();
        var content = PageContentWriter.Write(canvas, pageResources, hash);
        var contentNumber = writer.AllocateObject();
        var contentDictionary = new PdfDictionary();
        ReadOnlyMemory<byte> contentBody = content;

        if (compression == PdfContentCompression.Flate)
        {
            contentDictionary.SetName("Filter", "FlateDecode");
            contentBody = ContentStreamCompression.Compress(content);
        }

        writer.WriteObject(contentNumber, new PdfStream(contentDictionary, contentBody));

        var pageNumber = writer.AllocateObject();
        var annotations = canvas.ReportAnnotations;
        var annotationsNumber = annotations is { Count: > 0 } ? writer.AllocateObject() : 0;
        var pageDictionary = new PdfDictionary()
            .SetName("Type", "Page")
            .Set("Parent", new PdfReference(pagesNumber, 0))
            .Set(
                "MediaBox",
                new PdfArray(
                [
                    new PdfInteger(0),
                    new PdfInteger(0),
                    new PdfReal(canvas.Width),
                    new PdfReal(canvas.Height),
                ]))
            .Set("Resources", pageResources.ToDictionary())
            .Set("Contents", new PdfReference(contentNumber, 0));

        if (annotationsNumber != 0)
        {
            pageDictionary.Set("Annots", new PdfReference(annotationsNumber, 0));
            pendingAnnotations.Add(new PendingReportAnnotations(
                documentPageNumber,
                annotationsNumber,
                [.. annotations!]));
        }

        writer.WriteObject(pageNumber, pageDictionary);

        return pageNumber;
    }

    /// <summary>Validates the report link annotations of every drawn page against the document page count.</summary>
    /// <param name="pages">The pages of the document.</param>
    /// <param name="options">The authoring options, used in diagnostics.</param>
    /// <returns>The mutable list that receives each page's annotations while pages are written.</returns>
    private static List<PendingReportAnnotations> ValidateReportAnnotations(
        IReadOnlyList<IAuthoredPage> pages,
        PdfAuthoringOptions options)
    {
        _ = options;
        var pending = new List<PendingReportAnnotations>();

        foreach (var page in pages)
        {
            if (page is not DrawnPage drawn || drawn.Canvas.ReportAnnotations is not { Count: > 0 } annotations)
            {
                continue;
            }

            foreach (var annotation in annotations)
            {
                var problems = annotation.Validate();

                if (problems.Count > 0)
                {
                    throw new ArgumentException(
                        $"A report link annotation is not valid: {string.Join(" ", problems)}",
                        nameof(pages));
                }

                if (annotation.Kind != PdfAnnotationKind.Link || annotation.Destination is not { } destination)
                {
                    throw new NotSupportedException(
                        "The authored report pages write link annotations only.");
                }

                if (destination.FileName is { } file)
                {
                    throw new ArgumentException(
                        $"A report link annotation points at the external file '{file}'; link to a URL or a page of this document.",
                        nameof(pages));
                }

                if (destination.NamedDestination is { } name)
                {
                    throw new ArgumentException(
                        $"A report link annotation points at the named destination '{name}', which this writer does not define.",
                        nameof(pages));
                }

                if (destination.PageNumber is { } target && (target < 1 || target > pages.Count))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(pages),
                        target,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"A report link annotation points at page {target}, but the document has {pages.Count} page(s)."));
                }
            }
        }

        return pending;
    }

    /// <summary>Writes the annotation arrays and link annotation dictionaries of report pages.</summary>
    /// <param name="writer">The writer of the document.</param>
    /// <param name="pending">The pages with annotations.</param>
    /// <param name="pageNumbers">The page object numbers of the document.</param>
    /// <param name="hash">The document digest.</param>
    private static void WriteReportAnnotations(
        PdfWriter writer,
        List<PendingReportAnnotations> pending,
        IReadOnlyList<int> pageNumbers,
        IncrementalHash hash)
    {
        foreach (var page in pending)
        {
            var references = new PdfArray();

            foreach (var annotation in page.Annotations)
            {
                var number = writer.AllocateObject();
                writer.WriteObject(number, BuildReportLinkAnnotation(annotation, pageNumbers));
                references.Add(new PdfReference(number, 0));
                AppendReportLinkHash(hash, page.PageNumber, annotation);
            }

            writer.WriteObject(page.ArrayObjectNumber, references);
        }
    }

    /// <summary>Builds the link annotation dictionary of one report page annotation.</summary>
    /// <param name="annotation">The validated link annotation.</param>
    /// <param name="pageNumbers">The page object numbers of the document.</param>
    /// <returns>The annotation dictionary.</returns>
    private static PdfDictionary BuildReportLinkAnnotation(
        PdfAnnotation annotation,
        IReadOnlyList<int> pageNumbers)
    {
        var rectangle = annotation.Rectangle;
        var dictionary = new PdfDictionary()
            .SetName("Type", "Annot")
            .SetName("Subtype", "Link")
            .Set(
                "Rect",
                new PdfArray(
                [
                    new PdfReal(rectangle.Left),
                    new PdfReal(rectangle.Bottom),
                    new PdfReal(rectangle.Right),
                    new PdfReal(rectangle.Top),
                ]))
            .Set("Border", new PdfArray([new PdfInteger(0), new PdfInteger(0), new PdfInteger(0)]))
            .SetInteger("F", 4);
        dictionary.Set("A", BuildReportLinkAction(annotation.Destination!, pageNumbers));
        return dictionary;
    }

    /// <summary>Turns a report link destination into the PDF action dictionary.</summary>
    /// <param name="destination">The validated destination.</param>
    /// <param name="pageNumbers">The page object numbers of the document.</param>
    /// <returns>The action dictionary.</returns>
    private static PdfDictionary BuildReportLinkAction(
        PdfDestination destination,
        IReadOnlyList<int> pageNumbers)
    {
        if (destination.Uri is { } uri)
        {
            return new PdfDictionary()
                .SetName("S", "URI")
                .Set("URI", PdfString.FromText(uri));
        }

        var page = destination.PageNumber
            ?? throw new InvalidOperationException("A report link annotation has no destination after validation.");
        var target = new PdfReference(pageNumbers[page - 1], 0);
        PdfArray viewer;

        if (destination.Area is { } area && area.Width > 0 && area.Height > 0)
        {
            viewer = new PdfArray(
            [
                target,
                new PdfName("FitR"),
                new PdfReal(area.Left),
                new PdfReal(area.Bottom),
                new PdfReal(area.Right),
                new PdfReal(area.Top),
            ]);
        }
        else if (destination.Area is { } corner)
        {
            viewer = new PdfArray(
            [
                target,
                new PdfName("XYZ"),
                new PdfReal(corner.Left),
                new PdfReal(corner.Top),
                PdfNull.Instance,
            ]);
        }
        else
        {
            viewer = new PdfArray([target, new PdfName("Fit")]);
        }

        return new PdfDictionary().SetName("S", "GoTo").Set("D", viewer);
    }

    private static void AppendReportLinkHash(IncrementalHash hash, int pageNumber, PdfAnnotation annotation)
    {
        var rectangle = annotation.Rectangle;
        var destination = annotation.Destination;
        var area = destination?.Area;
        var description = string.Create(
            CultureInfo.InvariantCulture,
            $"|annot|{pageNumber}|{rectangle.Left:R}|{rectangle.Bottom:R}|{rectangle.Right:R}|{rectangle.Top:R}|{destination?.Uri}|{destination?.PageNumber}|{area?.Left:R}|{area?.Bottom:R}|{area?.Right:R}|{area?.Top:R}");
        hash.AppendData(Encoding.UTF8.GetBytes(description));
    }

    private sealed record PendingReportAnnotations(
        int PageNumber,
        int ArrayObjectNumber,
        IReadOnlyList<PdfAnnotation> Annotations);

    /// <summary>
    /// Copies one page of another document into this one and returns the object number it was given.
    /// </summary>
    /// <param name="writer">The writer of the document.</param>
    /// <param name="page">The page to copy, with the reader of its document.</param>
    /// <param name="pagesNumber">The object number of the page tree node of this document.</param>
    /// <param name="hash">The digest that identifies the document.</param>
    /// <returns>The object number of the copied page.</returns>
    /// <remarks>
    /// The page, its content streams, its resources, its annotations, its rotation and everything else
    /// it refers to are copied as they are; the copier in the merge engine does the work, so an imported
    /// page keeps exactly what a merged page keeps. Attributes the page inherited from its own page tree
    /// are stated on the copy, because this document has a single flat page tree.
    /// </remarks>
    private static int WriteImportedPage(
        PdfWriter writer,
        ImportedPage page,
        int pagesNumber,
        IncrementalHash hash)
    {
        var reader = page.Reader;
        var sourcePages = reader.Pages;
        var source = sourcePages[page.PageNumber - 1];
        var copier = new PdfObjectCopier(reader, writer);
        var target = copier.Reserve(source.ObjectNumber);

        copier.Override(
            source.ObjectNumber,
            body => MaterialiseImportedPage(copier, body, source, pagesNumber));

        // A link or a bookmark that points at a page this document does not have would dangle, so every
        // other page of the source is folded onto the one that was imported, as a merge does.
        foreach (var other in sourcePages
            .Select(other => other.ObjectNumber)
            .Where(number => number != source.ObjectNumber))
        {
            copier.Redirect(other, target);
        }

        foreach (var node in reader.PageTree.NodeObjectNumbers)
        {
            copier.Redirect(node, pagesNumber);
        }

        hash.AppendData(reader.Data);
        copier.Flush();

        return target;
    }

    /// <summary>Turns the copied body of a source page into a page of this document.</summary>
    /// <param name="copier">The copier that maps the source onto this document.</param>
    /// <param name="body">The copied page dictionary.</param>
    /// <param name="page">The page as the source stated it, with what it inherited.</param>
    /// <param name="pagesNumber">The object number of the page tree node of this document.</param>
    /// <returns>The page dictionary of this document.</returns>
    private static PdfDictionary MaterialiseImportedPage(
        PdfObjectCopier copier,
        PdfObject body,
        SourcePage page,
        int pagesNumber)
    {
        var copy = body as PdfDictionary ?? new PdfDictionary();
        var imported = new PdfDictionary();

        foreach (var entry in page.Inherited.Entries.Where(entry => !copy.ContainsKey(entry.Key)))
        {
            imported.Set(entry.Key, copier.Clone(entry.Value));
        }

        foreach (var entry in copy.Entries)
        {
            imported.Set(entry.Key, entry.Value);
        }

        imported
            .Set("Type", new PdfName("Page"))
            .Set("Parent", new PdfReference(pagesNumber, 0));

        return imported;
    }

    /// <summary>Writes the document information dictionary.</summary>
    /// <param name="writer">The object sink of the document.</param>
    /// <param name="metadata">The values the caller supplied.</param>
    /// <param name="options">The authoring options, which state the producer.</param>
    /// <param name="creation">The creation date the document is stamped with.</param>
    /// <returns>The object number of the dictionary.</returns>
    internal static int WriteInformation(
        IPdfObjectSink writer,
        PdfMetadata metadata,
        PdfAuthoringOptions options,
        DateTimeOffset creation)
    {
        var number = writer.AllocateObject();
        var information = new PdfDictionary()
            .Set("Title", Text(metadata.Title))
            .Set("Author", Text(metadata.Author))
            .Set("Subject", Text(metadata.Subject))
            .Set("Keywords", Text(metadata.Keywords))
            .Set("Creator", Text(metadata.Creator));

        foreach (var property in metadata.CustomProperties.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            information.Set(property.Key, Text(property.Value));
        }

        // The producer and the dates always describe the document that was just written, so they are
        // written after the custom properties and cannot be replaced by one of them.
        information
            .Set("Producer", Text(options.Producer))
            .Set("CreationDate", PdfString.FromText(PdfDate.Format(creation)))
            .Set("ModDate", PdfString.FromText(PdfDate.Format(metadata.ModificationDate ?? creation)));

        writer.WriteObject(number, information);
        return number;
    }

    /// <summary>Builds the identifier written twice in the trailer.</summary>
    /// <param name="hash">The digest of the document so far.</param>
    /// <param name="options">The options, which may state the identifier explicitly.</param>
    /// <returns>The identifier as a hexadecimal string.</returns>
    internal static PdfString BuildIdentifier(IncrementalHash? hash, PdfAuthoringOptions options)
    {
        if (options.DocumentId is { } explicitId)
        {
            return new PdfString(Convert.FromHexString(explicitId), isHexadecimal: true);
        }

        return new PdfString(
            hash!.GetHashAndReset()[..16],
            isHexadecimal: true);
    }

    /// <summary>Creates a PDF string for a text entry, or nothing when the text is empty.</summary>
    /// <param name="value">The text, or <see langword="null"/>.</param>
    /// <returns>The string, or <see langword="null"/>.</returns>
    private static PdfString? Text(string? value) =>
        string.IsNullOrEmpty(value) ? null : PdfString.FromText(value);

    /// <summary>Creates a PDF string for a text entry, or nothing when the text is empty.</summary>
    /// <param name="value">The text, or <see langword="null"/>.</param>
    /// <returns>The string, or <see langword="null"/>.</returns>
    internal static PdfString? TextOrNull(string? value) => Text(value);
}
