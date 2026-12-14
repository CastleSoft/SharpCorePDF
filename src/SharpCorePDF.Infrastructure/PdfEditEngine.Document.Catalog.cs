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
    /// <summary>Builds the catalog of the edited document.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="writer">The writer of the result, which receives the archival entries.</param>
    /// <param name="pagesNodeNumber">The object number of the page tree node of the result.</param>
    /// <param name="plan">The plan being applied.</param>
    /// <param name="profile">The archival profile the result is written for, or <see langword="null"/>.</param>
    /// <param name="metadata">The document information the XMP packet mirrors.</param>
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
        PdfFileReader reader,
        PdfObjectCopier copier,
        PdfWriter writer,
        int pagesNodeNumber,
        PdfEditPlan plan,
        PdfAProfile? profile,
        PdfMetadata metadata,
        bool layoutChanged,
        IReadOnlyList<int> pageNumbers,
        int acroFormNumber,
        bool formTouched,
        List<PdfWarning> warnings)
    {
        var source = reader.Catalog;
        var catalog = new PdfDictionary();
        catalog.Set("Type", new PdfName("Catalog"));
        catalog.Set("Pages", new PdfReference(pagesNodeNumber, 0));

        var viewer = LastOperation<PdfSetViewerPreferencesOperation>(plan)?.Preferences;
        var labels = LastOperation<PdfSetPageLabelsOperation>(plan)?.Labels;
        var outline = LastOperation<PdfSetOutlineOperation>(plan)?.Outline;
        var xmp = LastOperation<PdfSetXmpOperation>(plan)?.Xmp;

        if (viewer is { } preferences)
        {
            WriteViewerPreferences(catalog, preferences);
        }
        else
        {
            CopyFromSource(copier, source, catalog, "ViewerPreferences");
            CopyFromSource(copier, source, catalog, "PageLayout");
            CopyFromSource(copier, source, catalog, "PageMode");
        }

        CopyFromSource(copier, source, catalog, "Lang");
        CopyFromSource(copier, source, catalog, "MarkInfo");

        if (outline is { } bookmarks)
        {
            WriteOutline(writer, catalog, bookmarks, pageNumbers);
        }
        else
        {
            CopyFromSource(copier, source, catalog, "Outlines");
        }

        var names = CopyNameTrees(reader, copier, source, catalog);

        if (profile is { } archivalEmbedding && PdfAProfileRules.AllowsEmbeddedFiles(archivalEmbedding))
        {
            WriteAssociatedFiles(reader, copier, writer, names, catalog, plan.Output.AssociatedFileRelationship);
        }

        if (names is not null)
        {
            catalog.Set("Names", names);
        }

        if (profile is null)
        {
            CopyFromSource(copier, source, catalog, "OutputIntents");
        }

        if (formTouched)
        {
            // The edit wrote the form itself, so the source's is not copied: either this is the
            // dictionary the fields were written into, or the last widget was flattened away and the
            // document keeps no form at all.
            if (acroFormNumber != 0)
            {
                catalog.Set("AcroForm", new PdfReference(acroFormNumber, 0));
            }
        }
        else if (profile is null)
        {
            CopyFromSource(copier, source, catalog, "AcroForm");
        }
        else if (source is not null && reader.ResolveDictionary(source.Get("AcroForm")) is { } sourceForm)
        {
            // PDF/A requires a reader to be able to paint the form without running anything, so the
            // flag that asks it to build appearances itself is cleared rather than copied.
            var form = (PdfDictionary)copier.Clone(sourceForm);
            form.Set("NeedAppearances", PdfBoolean.False);

            // An XFA form is a program a reader runs to build the form; the archival copy has to be painted
            // from the appearances the widgets already carry.
            form.Remove("XFA");
            catalog.Set("AcroForm", form);
        }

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
                    $"'{reader.SourceName}': the page labels were dropped because the edit changed the order or number of pages."));
            }
            else
            {
                CopyFromSource(copier, source, catalog, "PageLabels");
            }
        }

        if (xmp is { } packet)
        {
            WriteXmp(writer, catalog, packet);
        }
        else if (profile is null && source?.Get("Metadata") is not null)
        {
            var informationOverridden = plan.Output.Metadata is not null
                || plan.Operations.Any(operation => operation is PdfSetMetadataOperation);

            if (!informationOverridden)
            {
                CopyFromSource(copier, source, catalog, "Metadata");
            }
            else
            {
                warnings.Add(new(
                    PdfWarningKind.XmpPacketDropped,
                    $"'{reader.SourceName}': the XMP packet was dropped because the edit sets document information; the information dictionary holds the new values."));
            }
        }

        if (profile is { } archival)
        {
            WriteArchivalEntries(writer, catalog, archival, metadata, plan.Output.OutputIntent);
        }

        return catalog;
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
    /// <remarks>
    /// The packet is never compressed, which PDF/A-1 requires and the later parts allow, and the output
    /// intent names the colour space the document states. Both replace whatever the source carried: a packet
    /// that describes a different document would contradict the information dictionary, and a copied intent
    /// would describe a colour space the pages may not use.
    /// </remarks>
    private static void WriteArchivalEntries(
        PdfWriter writer,
        PdfDictionary catalog,
        PdfAProfile profile,
        PdfMetadata metadata,
        PdfOutputIntent? outputIntent)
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

        var packet = XmpPacket.Build(profile, metadata);
        var metadataNumber = writer.AllocateObject();

        writer.WriteObject(
            metadataNumber,
            new PdfStream(
                new PdfDictionary().SetName("Type", "Metadata").SetName("Subtype", "XML"),
                packet));

        catalog.Set("OutputIntents", new PdfArray([new PdfReference(intentNumber, 0)]));
        catalog.Set("Metadata", new PdfReference(metadataNumber, 0));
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
        var sourceNames = reader.ResolveDictionary(source?.Get("Names"));
        var names = new PdfDictionary();

        if (sourceNames?.Get(DestsEntry) is { } dests)
        {
            names.Set(DestsEntry, copier.Clone(dests));
        }

        if (sourceNames?.Get("EmbeddedFiles") is { } embedded)
        {
            names.Set("EmbeddedFiles", copier.Clone(embedded));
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
        var sourceNames = reader.ResolveDictionary(reader.Catalog?.Get("Names"));

        if (sourceNames?.Get("EmbeddedFiles") is not { } embedded || names is null)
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
        names.Set("EmbeddedFiles", new PdfDictionary().Set("Names", flattened));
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

        if (reader.ResolveArray(dictionary.Get("Names")) is { } pairs)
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
