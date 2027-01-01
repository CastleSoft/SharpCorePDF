using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

// The catalog pass: what the result's catalog carries, the archival entries and the associated files it references.
public sealed partial class PdfEditEngine
{
    /// <summary>The catalog entry that names the name trees of a document.</summary>
    private const string NamesEntry = "Names";

    /// <summary>The catalog entry that names the interactive form of a document.</summary>
    private const string AcroFormEntry = "AcroForm";

    /// <summary>The catalog entry and stream type that name the XMP packet of a document.</summary>
    private const string MetadataEntry = "Metadata";

    /// <summary>The name tree that holds the embedded files of a document.</summary>
    private const string EmbeddedFilesEntry = "EmbeddedFiles";

    /// <summary>Carries the source document, writer and plan one catalog build needs.</summary>
    /// <param name="Reader">The source document.</param>
    /// <param name="Copier">The copier that writes the source objects into the result.</param>
    /// <param name="Writer">The writer of the result, which receives the archival entries.</param>
    /// <param name="Plan">The plan being applied.</param>
    /// <param name="Profile">The archival profile the result is written for, or <see langword="null"/>.</param>
    /// <param name="Metadata">The document information the XMP packet mirrors.</param>
    private readonly record struct CatalogBuildRequest(
        PdfFileReader Reader,
        PdfObjectCopier Copier,
        PdfWriter Writer,
        PdfEditPlan Plan,
        PdfAProfile? Profile,
        PdfMetadata Metadata);

    /// <summary>Builds the catalog of the edited document.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="pagesNodeNumber">The object number of the page tree node of the result.</param>
    /// <param name="layoutChanged">Whether an operation changed the order or number of pages.</param>
    /// <param name="pageNumbers">The object number of each page of the result, in output order.</param>
    /// <param name="acroFormNumber">The object number of the form the edit wrote, or zero for none.</param>
    /// <param name="formTouched">Whether the plan wrote the form itself, which decides whether the source's is copied.</param>
    /// <param name="warnings">The list that receives remarks about features an edit could not keep.</param>
    /// <returns>The catalog.</returns>
    /// <remarks>
    /// Page-independent features are carried over as they are. Features that name pages — bookmarks,
    /// named destinations, a form — are carried over too, with every reference to a source page
    /// redirected to the first page that survived. Page labels and XMP are the two features that
    /// cannot be carried over truthfully after an edit, so they are dropped and reported. An operation
    /// that states the bookmarks, the labels, the viewer preferences or the XMP packet replaces what
    /// the source carried; a profile replaces the XMP packet and the output intent with the ones it
    /// requires.
    /// </remarks>
    private static PdfDictionary BuildCatalog(
        CatalogBuildRequest request,
        int pagesNodeNumber,
        bool layoutChanged,
        IReadOnlyList<int> pageNumbers,
        int acroFormNumber,
        bool formTouched,
        List<PdfWarning> warnings)
    {
        var reader = request.Reader;
        var copier = request.Copier;
        var writer = request.Writer;
        var plan = request.Plan;
        var profile = request.Profile;
        var metadata = request.Metadata;
        var source = reader.Catalog;
        var catalog = new PdfDictionary();
        catalog.Set("Type", new PdfName("Catalog"));
        catalog.Set("Pages", new PdfReference(pagesNodeNumber, 0));

        var viewer = LastOperation<PdfSetViewerPreferencesOperation>(plan)?.Preferences;
        var labels = LastOperation<PdfSetPageLabelsOperation>(plan)?.Labels;
        var outline = LastOperation<PdfSetOutlineOperation>(plan)?.Outline;
        var xmp = LastOperation<PdfSetXmpOperation>(plan)?.Xmp;

        WriteCatalogViewerSection(request, catalog, viewer);
        WriteCatalogOutlineSection(request, catalog, outline, pageNumbers);

        var names = CopyNameTrees(reader, copier, source, catalog);
        WriteCatalogNameTrees(request, catalog, names);

        if (profile is null)
        {
            CopyFromSource(copier, source, catalog, "OutputIntents");
        }

        WriteCatalogForm(request, catalog, acroFormNumber, formTouched);
        WriteCatalogLabels(request, catalog, labels, layoutChanged, pageNumbers, warnings);
        WriteCatalogMetadata(request, catalog, xmp, warnings);

        if (profile is { } archival)
        {
            WriteArchivalEntries(
                writer,
                catalog,
                archival,
                metadata,
                plan.Output.OutputIntent,
                PdfAProfileRules.ReadsExtensionSchemas(archival) ? SourceExtensionSchemas(reader, source) : null);
        }

        return catalog;
    }

    /// <summary>Writes the viewer preferences and the page-independent catalog entries of the result.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="viewer">The preferences the plan states, or <see langword="null"/>.</param>
    private static void WriteCatalogViewerSection(
        CatalogBuildRequest request,
        PdfDictionary catalog,
        PdfViewerPreferences? viewer)
    {
        var source = request.Reader.Catalog;

        if (viewer is { } preferences)
        {
            WriteViewerPreferences(catalog, preferences);
        }
        else
        {
            CopyFromSource(request.Copier, source, catalog, "ViewerPreferences");
            CopyFromSource(request.Copier, source, catalog, "PageLayout");
            CopyFromSource(request.Copier, source, catalog, "PageMode");
        }

        CopyFromSource(request.Copier, source, catalog, "Lang");
        CopyFromSource(request.Copier, source, catalog, "MarkInfo");
    }

    /// <summary>Writes the bookmarks the plan states, or copies the ones of the source.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="outline">The bookmarks the plan states, or <see langword="null"/>.</param>
    /// <param name="pageNumbers">The object number of each page of the result, in output order.</param>
    private static void WriteCatalogOutlineSection(
        CatalogBuildRequest request,
        PdfDictionary catalog,
        PdfOutline? outline,
        IReadOnlyList<int> pageNumbers)
    {
        if (outline is { } bookmarks)
        {
            WriteOutline(request.Writer, catalog, bookmarks, pageNumbers);
        }
        else
        {
            CopyFromSource(request.Copier, request.Reader.Catalog, catalog, "Outlines");
        }
    }

    /// <summary>Writes the name trees of the result and associates its embedded files for PDF/A-3.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="names">The name trees of the result, or <see langword="null"/> when there are none.</param>
    private static void WriteCatalogNameTrees(
        CatalogBuildRequest request,
        PdfDictionary catalog,
        PdfDictionary? names)
    {
        if (request.Profile is { } archivalEmbedding && PdfAProfileRules.AllowsEmbeddedFiles(archivalEmbedding))
        {
            WriteAssociatedFiles(
                request.Reader,
                request.Copier,
                request.Writer,
                names,
                catalog,
                request.Plan.Output.AssociatedFileRelationship);
        }

        if (names is not null)
        {
            catalog.Set(NamesEntry, names);
        }
    }

    /// <summary>Writes or copies the interactive form of the result.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="acroFormNumber">The object number of the form the edit wrote, or zero for none.</param>
    /// <param name="formTouched">Whether the plan wrote the form itself.</param>
    private static void WriteCatalogForm(
        CatalogBuildRequest request,
        PdfDictionary catalog,
        int acroFormNumber,
        bool formTouched)
    {
        var reader = request.Reader;
        var copier = request.Copier;
        var source = reader.Catalog;

        if (formTouched)
        {
            // The edit wrote the form itself, so the source's is not copied: either this is the
            // dictionary the fields were written into, or the last widget was flattened away and the
            // document keeps no form at all.
            if (acroFormNumber != 0)
            {
                catalog.Set(AcroFormEntry, new PdfReference(acroFormNumber, 0));
            }
        }
        else if (request.Profile is null)
        {
            CopyFromSource(copier, source, catalog, AcroFormEntry);
        }
        else if (source is not null && reader.ResolveDictionary(source.Get(AcroFormEntry)) is { } sourceForm)
        {
            // PDF/A requires a reader to be able to paint the form without running anything, so the
            // flag that asks it to build appearances itself is cleared rather than copied.
            var form = (PdfDictionary)copier.Clone(sourceForm);
            form.Set("NeedAppearances", PdfBoolean.False);

            // An XFA form is a program a reader runs to build the form; the archival copy has to be painted
            // from the appearances the widgets already carry.
            form.Remove("XFA");
            catalog.Set(AcroFormEntry, form);
        }
    }

    /// <summary>Writes or copies the page labels of the result.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="labels">The page labels the plan states, or <see langword="null"/>.</param>
    /// <param name="layoutChanged">Whether an operation changed the order or number of pages.</param>
    /// <param name="pageNumbers">The object number of each page of the result, in output order.</param>
    /// <param name="warnings">The list that receives remarks about features an edit could not keep.</param>
    private static void WriteCatalogLabels(
        CatalogBuildRequest request,
        PdfDictionary catalog,
        PdfPageLabeling? labels,
        bool layoutChanged,
        IReadOnlyList<int> pageNumbers,
        List<PdfWarning> warnings)
    {
        var source = request.Reader.Catalog;

        if (labels is { } labeling)
        {
            if (labeling.Ranges.Count > 0)
            {
                EnsureLabelsFit(labeling, pageNumbers.Count);
                catalog.Set("PageLabels", BuildPageLabels(labeling));
            }
        }
        else if (source?.Get("PageLabels") is not null)
        {
            if (layoutChanged)
            {
                warnings.Add(new(
                    PdfWarningKind.PageLabelsDropped,
                    $"'{request.Reader.SourceName}': the page labels were dropped because the edit changed the order or number of pages."));
            }
            else
            {
                CopyFromSource(request.Copier, source, catalog, "PageLabels");
            }
        }
    }

    /// <summary>Writes the XMP packet the plan states, or copies or drops the packet of the source.</summary>
    /// <param name="request">The source document, writer and plan.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="xmp">The packet the plan states, or <see langword="null"/>.</param>
    /// <param name="warnings">The list that receives remarks about features an edit could not keep.</param>
    private static void WriteCatalogMetadata(
        CatalogBuildRequest request,
        PdfDictionary catalog,
        ReadOnlyMemory<byte>? xmp,
        List<PdfWarning> warnings)
    {
        var reader = request.Reader;
        var source = reader.Catalog;

        if (xmp is { } packet)
        {
            WriteXmp(request.Writer, catalog, packet);
        }
        else if (request.Profile is null && source?.Get(MetadataEntry) is not null)
        {
            var informationOverridden = request.Plan.Output.Metadata is not null
                || request.Plan.Operations.Any(operation => operation is PdfSetMetadataOperation);

            if (!informationOverridden)
            {
                CopyFromSource(request.Copier, source, catalog, MetadataEntry);
            }
            else
            {
                warnings.Add(new(
                    PdfWarningKind.XmpPacketDropped,
                    $"'{reader.SourceName}': the XMP packet was dropped because the edit sets document information; the information dictionary holds the new values."));
            }
        }
    }

    /// <summary>
    /// Writes the XMP packet and the output intent a PDF/A profile requires, and points the catalog at
    /// them.
    /// </summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="profile">The profile the document is written for.</param>
    /// <param name="metadata">The document information the packet mirrors.</param>
    /// <param name="outputIntent">The intent the caller supplied, or <see langword="null"/> for sRGB.</param>
    /// <param name="extensionSchemas">The extension schema declarations of the source's packet, or <see langword="null"/>.</param>
    /// <remarks>
    /// The packet is never compressed, which PDF/A-1 requires and the later parts allow, and the output
    /// intent names the colour space the document states. Both replace whatever the source carried: a packet
    /// that describes a different document would contradict the information dictionary, and a copied intent
    /// would describe a colour space the pages may not use. What the packet keeps of the source is its
    /// extension schema declarations, because a page's own metadata may state a property of the schema the
    /// document's packet declares (6-6-2-3-2-t01-pass-b and -pass-d).
    /// </remarks>
    private static void WriteArchivalEntries(
        PdfWriter writer,
        PdfDictionary catalog,
        PdfAProfile profile,
        PdfMetadata metadata,
        PdfOutputIntent? outputIntent,
        string? extensionSchemas)
    {
        ReadOnlyMemory<byte> profileData = outputIntent?.IccProfile ?? SRgbColorProfile.Bytes;
        var components = outputIntent?.NumberOfComponents ?? 3;
        var identifier = outputIntent?.OutputConditionIdentifier ?? "sRGB IEC61966-2.1";
        var iccNumber = writer.AllocateObject();

        writer.WriteObject(
            iccNumber,
            new PdfStream(new PdfDictionary().SetInteger("N", components), profileData));

        var intent = new PdfDictionary()
            .SetName("Type", "OutputIntent")
            .SetName("S", "GTS_PDFA1")
            .Set("OutputCondition", PdfString.FromText(outputIntent?.OutputCondition ?? identifier))
            .Set("OutputConditionIdentifier", PdfString.FromText(identifier))
            .Set("Info", PdfString.FromText(outputIntent?.Info ?? identifier))
            .Set("DestOutputProfile", new PdfReference(iccNumber, 0));

        // The built-in intent names the ICC registry, because its identifier is a registered condition. A
        // caller's own identifier has no registry unless the caller names one, and inventing it would state
        // something about their profile that nobody verified.
        if (outputIntent is null)
        {
            intent.Set("RegistryName", PdfString.FromText(ColorRegistryName)); // NOSONAR S5332: an ICC registry identifier, not a request
        }
        else if (outputIntent.RegistryName is { Length: > 0 } registry)
        {
            intent.Set("RegistryName", PdfString.FromText(registry)); // NOSONAR S5332: an ICC registry identifier, not a request
        }

        var intentNumber = writer.AllocateObject();
        writer.WriteObject(intentNumber, intent);

        var packet = XmpPacket.Build(profile, metadata, extensionSchemas);
        var metadataNumber = writer.AllocateObject();

        writer.WriteObject(
            metadataNumber,
            new PdfStream(
                new PdfDictionary().SetName("Type", MetadataEntry).SetName("Subtype", "XML"),
                packet));

        catalog.Set("OutputIntents", new PdfArray([new PdfReference(intentNumber, 0)]));
        catalog.Set(MetadataEntry, new PdfReference(metadataNumber, 0));
    }

    /// <summary>Reads the extension schema declarations the source's packet states for the packets it keeps.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="source">The catalog of the source, or <see langword="null"/>.</param>
    /// <returns>The declaration as XML, or <see langword="null"/> when no kept packet needs one.</returns>
    /// <remarks>
    /// The packet a profile writes replaces the source's, and a page's own metadata is copied as it stands: a
    /// page that states a property of a schema the document's packet declares needs that declaration to stay,
    /// or the property is defined by no schema at all — which is what veraPDF refuses on 6-6-2-3-2-t01-pass-b
    /// and -pass-d. A declaration nothing else uses is not carried: the corpus carries documents whose own
    /// metadata uses a malformed schema (6-6-2-3-3-t01..t04-fail-*), and dropping both the property and its
    /// declaration conforms where carrying the declaration would not.
    /// </remarks>
    private static string? SourceExtensionSchemas(PdfFileReader reader, PdfDictionary? source)
    {
        if (source?.Get(MetadataEntry) is not { } value || reader.Resolve(value) is not PdfStream stream)
        {
            return null;
        }

        var catalogNumber = value is PdfReference reference ? reference.ObjectNumber : -1;

        try
        {
            return XmpPacket.ExtensionSchemas(
                PdfFilters.Decode(stream, reader.SourceName, reader.Options.MaxDecodedStreamBytes),
                KeptMetadataPackets(reader, catalogNumber));
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
        {
            return null;
        }
    }

    /// <summary>Reads the metadata streams of a source other than the catalog's own.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="catalogNumber">The object number of the catalog's metadata stream, or <c>-1</c> when it is a direct object.</param>
    /// <returns>The packets, as the source states them, which the writer copies as they stand.</returns>
    private static List<byte[]> KeptMetadataPackets(PdfFileReader reader, long catalogNumber)
    {
        var packets = new List<byte[]>();

        foreach (var number in reader.CrossReferenceTable.Entries.Keys)
        {
            if (number == catalogNumber)
            {
                continue;
            }

            try
            {
                if (reader.Resolve(new PdfReference(number, 0)) is not PdfStream candidate
                    || candidate.Dictionary.GetName("Type") != MetadataEntry)
                {
                    continue;
                }

                packets.Add(PdfFilters.Decode(candidate, reader.SourceName, reader.Options.MaxDecodedStreamBytes));
            }
            catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
            {
                // An object this reader cannot decode states no packet a schema has to serve.
            }
        }

        return packets;
    }

    /// <summary>Copies named destinations and embedded files from the source.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="source">The catalog of the source.</param>
    /// <param name="catalog">The catalog being built.</param>
    private static PdfDictionary? CopyNameTrees(
        PdfFileReader reader,
        PdfObjectCopier copier,
        PdfDictionary? source,
        PdfDictionary catalog)
    {
        var sourceNames = reader.ResolveDictionary(source?.Get(NamesEntry));
        var names = new PdfDictionary();

        if (sourceNames?.Get(DestsEntry) is { } dests)
        {
            names.Set(DestsEntry, copier.Clone(dests));
        }

        if (sourceNames?.Get(EmbeddedFilesEntry) is { } embedded)
        {
            names.Set(EmbeddedFilesEntry, copier.Clone(embedded));
        }

        // The older catalog-level /Dests entry is still written by some producers.
        CopyFromSource(copier, source, catalog, DestsEntry);

        return names.Count > 0 ? names : null;
    }

    /// <summary>The deepest chain of name tree nodes the walk of the embedded files follows.</summary>
    private const int MaxNameTreeDepth = 32;

    /// <summary>
    /// Associates every embedded file with the document, as PDF/A-3 requires, and flattens the name tree
    /// so that the association and the tree name the same objects.
    /// </summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="writer">The writer of the result, for a specification with no object of its own.</param>
    /// <param name="names">The name trees of the result, or <see langword="null"/> when there are none.</param>
    /// <param name="catalog">The catalog being built, which receives the associations.</param>
    /// <param name="relationship">The relationship to state when a file states none.</param>
    /// <remarks>
    /// ISO 19005-3 requires each embedded file to be reachable from the <c>EmbeddedFiles</c> name tree and to
    /// be associated with the document, and the association has to name the relationship. A file that already
    /// states one keeps it: the source's claim is evidence this writer does not have.
    /// </remarks>
    private static void WriteAssociatedFiles(
        PdfFileReader reader,
        PdfObjectCopier copier,
        PdfWriter writer,
        PdfDictionary? names,
        PdfDictionary catalog,
        PdfAssociatedFileRelationship relationship)
    {
        var files = new List<(string Name, PdfObject Value)>();
        var sourceNames = reader.ResolveDictionary(reader.Catalog?.Get(NamesEntry));

        if (sourceNames?.Get(EmbeddedFilesEntry) is not { } embedded || names is null)
        {
            return;
        }

        // The walk reads the source tree, not the copy: the copy holds object numbers of the result, and
        // this reader resolves the numbers of the source.
        CollectEmbeddedFiles(reader, embedded, files, 0);

        if (files.Count == 0)
        {
            return;
        }

        var associated = new PdfArray();
        var flattened = new PdfArray();

        foreach (var (name, value) in files)
        {
            var reference = WriteAssociatedFile(reader, copier, writer, value, relationship);

            flattened.Add(PdfString.FromText(name));
            flattened.Add(reference);
            associated.Add(reference);
        }

        catalog.Set("AF", associated);
        names.Set(EmbeddedFilesEntry, new PdfDictionary().Set(NamesEntry, flattened));
    }

    /// <summary>Walks an embedded-file name tree and collects its pairs, depth first.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="node">The node, or a reference to it.</param>
    /// <param name="files">The list the pairs are added to.</param>
    /// <param name="depth">How deep the walk already is.</param>
    private static void CollectEmbeddedFiles(
        PdfFileReader reader,
        PdfObject? node,
        List<(string Name, PdfObject Value)> files,
        int depth)
    {
        if (depth > MaxNameTreeDepth || reader.Resolve(node) is not PdfDictionary dictionary)
        {
            return;
        }

        if (reader.ResolveArray(dictionary.Get(NamesEntry)) is { } pairs)
        {
            for (var index = 0; index + 1 < pairs.Items.Count; index += 2)
            {
                if (reader.Resolve(pairs.Items[index]) is PdfString name)
                {
                    files.Add((name.ToText(), pairs.Items[index + 1]));
                }
            }
        }

        if (reader.ResolveArray(dictionary.Get("Kids")) is { } kids)
        {
            foreach (var kid in kids.Items)
            {
                CollectEmbeddedFiles(reader, kid, files, depth + 1);
            }
        }
    }

    /// <summary>Writes one embedded file's specification as an object the association can point at.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="value">The file specification, or a reference to it.</param>
    /// <param name="relationship">The relationship to state when the source states none.</param>
    /// <returns>The reference the name tree and the association both use.</returns>
    private static PdfReference WriteAssociatedFile(
        PdfFileReader reader,
        PdfObjectCopier copier,
        PdfWriter writer,
        PdfObject value,
        PdfAssociatedFileRelationship relationship)
    {
        if (value is PdfReference source)
        {
            var target = copier.Reserve(source.ObjectNumber);

            if (reader.Resolve(source) is PdfDictionary)
            {
                copier.Override(source.ObjectNumber, body =>
                {
                    if (body is PdfDictionary specification)
                    {
                        StateRelationship(specification, relationship);
                    }

                    return body;
                });
            }

            return new PdfReference(target, 0);
        }

        // A specification written as a direct dictionary has no object to point an association at, so it is
        // written as one: the name tree and the association then name the same object rather than two
        // dictionaries that describe the same file.
        var number = writer.AllocateObject();
        var body = (PdfDictionary)copier.Clone(value);

        StateRelationship(body, relationship);
        writer.WriteObject(number, body);

        return new PdfReference(number, 0);
    }

    /// <summary>States the relationship on a file specification that does not state one already.</summary>
    /// <param name="specification">The file specification, in the result.</param>
    /// <param name="relationship">The relationship the caller asked for.</param>
    private static void StateRelationship(
        PdfDictionary specification,
        PdfAssociatedFileRelationship relationship)
    {
        if (specification.Get("AFRelationship") is null)
        {
            specification.Set(
                "AFRelationship",
                new PdfName(PdfAProfileRules.RelationshipName(relationship)));
        }
    }

}
