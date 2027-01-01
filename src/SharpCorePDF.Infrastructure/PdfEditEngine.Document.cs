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

/// <summary>
/// The document structure half of <see cref="PdfEditEngine"/>: the catalog, the features carried over
/// from the source, the document information and the trailer.
/// </summary>
public sealed partial class PdfEditEngine
{
    /// <summary>The name of the tree of named destinations, which is carried over as a whole.</summary>
    private const string DestsEntry = "Dests";

    /// <summary>The registry the sRGB output condition of an archival document is registered with.</summary>
    private const string ColorRegistryName = "https://www.color.org";

    /// <summary>Copies one catalog entry of the source into the catalog of the result.</summary>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="source">The catalog of the source.</param>
    /// <param name="target">The catalog being built.</param>
    /// <param name="key">The entry to copy.</param>
    private static void CopyFromSource(
        PdfObjectCopier copier,
        PdfDictionary? source,
        PdfDictionary target,
        string key)
    {
        if (source?.Get(key) is { } value)
        {
            target.Set(key, copier.Clone(value));
        }
    }

    /// <summary>Finds the last operation of a kind, when the plan states one.</summary>
    /// <typeparam name="TOperation">The kind of operation to look for.</typeparam>
    /// <param name="plan">The plan being applied.</param>
    /// <returns>The last operation of that kind, or <see langword="null"/>.</returns>
    /// <remarks>
    /// An operation that states a document-level value replaces the one a preceding operation of the
    /// same kind stated, so the plan reads the same way for a caller as it does here.
    /// </remarks>
    private static TOperation? LastOperation<TOperation>(PdfEditPlan plan)
        where TOperation : PdfEditOperation =>
        plan.Operations.OfType<TOperation>().LastOrDefault();

    /// <summary>Writes the bookmarks an operation states, in place of the ones the source carried.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="outline">The bookmarks to write.</param>
    /// <param name="pageNumbers">The object number of each page of the result, in output order.</param>
    private static void WriteOutline(
        PdfWriter writer,
        PdfDictionary catalog,
        PdfOutline outline,
        IReadOnlyList<int> pageNumbers)
    {
        if (outline.Items.Count == 0)
        {
            // An outline with no bookmark is how an edit removes the panel: no /Outlines entry is
            // written, so a viewer shows none.
            return;
        }

        EnsureOutlinePages(outline, pageNumbers.Count);
        catalog.Set("Outlines", new PdfReference(PdfOutlineWriter.Write(writer, outline.Items, pageNumbers), 0));
    }

    /// <summary>Checks that every bookmark names a page the edited document has.</summary>
    /// <param name="outline">The bookmarks to write.</param>
    /// <param name="pageCount">The number of pages the edited document has.</param>
    /// <exception cref="PdfEditPlanValidationException">A bookmark names a page beyond the last page.</exception>
    private static void EnsureOutlinePages(PdfOutline outline, int pageCount)
    {
        var pending = new Stack<PdfOutlineItem>(outline.Items);

        while (pending.Count > 0)
        {
            var item = pending.Pop();

            if (item.Destination?.PageNumber is { } page && page > pageCount)
            {
                throw new PdfEditPlanValidationException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"the bookmark '{item.Title}' points at page {page}, but the edited document has {pageCount} page(s)."));
            }

            foreach (var child in item.Children)
            {
                pending.Push(child);
            }
        }
    }

    /// <summary>Checks that every label range starts on a page the edited document has.</summary>
    /// <param name="labeling">The labels to write.</param>
    /// <param name="pageCount">The number of pages the edited document has.</param>
    /// <exception cref="PdfEditPlanValidationException">A range starts beyond the last page.</exception>
    private static void EnsureLabelsFit(PdfPageLabeling labeling, int pageCount)
    {
        var beyond = labeling.Ranges.FirstOrDefault(range => range.StartPage > pageCount);

        if (beyond is not null)
        {
            throw new PdfEditPlanValidationException(string.Create(
                CultureInfo.InvariantCulture,
                $"the page labels start a range at page {beyond.StartPage}, but the edited document has {pageCount} page(s)."));
        }
    }

    /// <summary>Builds the number tree that states the page labels.</summary>
    /// <param name="labeling">The labels to write.</param>
    /// <returns>The <c>/PageLabels</c> dictionary.</returns>
    private static PdfDictionary BuildPageLabels(PdfPageLabeling labeling)
    {
        var nums = new PdfArray();

        foreach (var range in labeling.Ranges)
        {
            // The number tree is keyed by the zero-based index of the first page of the range, which
            // is the only place in the file format where a page is numbered from zero this way.
            nums.Add(new PdfInteger(range.StartPage - 1));
            nums.Add(LabelDictionary(range));
        }

        return new PdfDictionary().Set("Nums", nums);
    }

    /// <summary>Builds the label of one range of pages.</summary>
    /// <param name="range">The range.</param>
    /// <returns>The label dictionary.</returns>
    private static PdfDictionary LabelDictionary(PdfPageLabelRange range)
    {
        var label = new PdfDictionary();

        if (range.Style is not PageLabelStyle.NoNumber)
        {
            label.SetName("S", StyleName(range.Style));

            // The default is 1, so it is stated only when the range says something else.
            if (range.StartNumber != 1)
            {
                label.SetInteger("St", range.StartNumber);
            }
        }

        if (!string.IsNullOrEmpty(range.Prefix))
        {
            label.Set("P", PdfString.FromText(range.Prefix));
        }

        return label;
    }

    /// <summary>Gets the name of a numbering style as PDF writes it.</summary>
    /// <param name="style">The style.</param>
    /// <returns>The PDF name.</returns>
    private static string StyleName(PageLabelStyle style) => style switch
    {
        PageLabelStyle.Decimal => "D",
        PageLabelStyle.UpperRoman => "R",
        PageLabelStyle.LowerRoman => "r",
        PageLabelStyle.UpperLetters => "A",
        PageLabelStyle.LowerLetters => "a",
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, "The numbering style is not one the engine writes."),
    };

    /// <summary>Writes the viewer preferences an operation states, in place of the ones of the source.</summary>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="preferences">The preferences to write.</param>
    /// <remarks>
    /// The page layout and the page mode are catalog entries rather than entries of the preference
    /// dictionary, so they are written beside it; the rest is written where a viewer looks for it.
    /// </remarks>
    private static void WriteViewerPreferences(PdfDictionary catalog, PdfViewerPreferences preferences)
    {
        catalog.SetName("PageLayout", PageLayoutName(preferences.PageLayout));
        catalog.SetName("PageMode", PageModeName(preferences.PageMode));

        var viewer = new PdfDictionary()
            .Set("HideToolbar", PdfBoolean.From(preferences.HideToolbar))
            .Set("HideMenubar", PdfBoolean.From(preferences.HideMenubar))
            .Set("HideWindowUI", PdfBoolean.From(preferences.HideWindowUi))
            .Set("FitWindow", PdfBoolean.From(preferences.FitWindow))
            .Set("CenterWindow", PdfBoolean.From(preferences.CenterWindow))
            .Set("DisplayDocTitle", PdfBoolean.From(preferences.DisplayDocTitle))
            .SetName("Direction", preferences.ReadingDirection is PdfReadingDirection.RightToLeft ? "R2L" : "L2R")
            .SetName("PrintScaling", preferences.PrintScaling is PdfPrintScaling.None ? "None" : "AppDefault");

        catalog.Set("ViewerPreferences", viewer);
    }

    /// <summary>Gets the name of a page layout as PDF writes it.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>The PDF name.</returns>
    private static string PageLayoutName(PdfPageLayout layout) => layout switch
    {
        PdfPageLayout.OneColumn => "OneColumn",
        PdfPageLayout.TwoColumnLeft => "TwoColumnLeft",
        PdfPageLayout.TwoColumnRight => "TwoColumnRight",
        PdfPageLayout.TwoPageLeft => "TwoPageLeft",
        PdfPageLayout.TwoPageRight => "TwoPageRight",
        _ => "SinglePage",
    };

    /// <summary>Gets the name of a page mode as PDF writes it.</summary>
    /// <param name="mode">The page mode.</param>
    /// <returns>The PDF name.</returns>
    private static string PageModeName(PdfPageMode mode) => mode switch
    {
        PdfPageMode.UseOutlines => "UseOutlines",
        PdfPageMode.UseThumbnails => "UseThumbnails",
        PdfPageMode.FullScreen => "FullScreen",
        PdfPageMode.UseOptionalContent => "UseOC",
        PdfPageMode.UseAttachments => "UseAttachments",
        _ => "UseNone",
    };

    /// <summary>Writes the XMP packet an operation states, in place of the one of the source.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="catalog">The catalog being built.</param>
    /// <param name="packet">The packet, as UTF-8 XML.</param>
    /// <remarks>
    /// The packet is written exactly as the caller handed it over and is never compressed, which
    /// PDF/A-1 requires and the later parts of the standard allow.
    /// </remarks>
    private static void WriteXmp(PdfWriter writer, PdfDictionary catalog, ReadOnlyMemory<byte> packet)
    {
        var number = writer.AllocateObject();

        writer.WriteObject(
            number,
            new PdfStream(
                new PdfDictionary().SetName("Type", "Metadata").SetName("Subtype", "XML"),
                packet));

        catalog.Set("Metadata", new PdfReference(number, 0));
    }

    /// <summary>Resolves the document information the result is written with.</summary>

    /// <param name="reader">The source document.</param>
    /// <param name="plan">The plan being applied.</param>
    /// <param name="modificationDate">The moment written as the modification date.</param>
    /// <returns>The document information of the result.</returns>
    private static PdfMetadata ResolveMetadata(
        PdfFileReader reader,
        PdfEditPlan plan,
        DateTimeOffset modificationDate)
    {
        var metadata = PdfDocumentInspection.ReadMetadata(reader);

        foreach (var operation in plan.Operations.OfType<PdfSetMetadataOperation>())
        {
            metadata = PdfMetadata.Merge(metadata, operation.Metadata);
        }

        if (plan.Output.Metadata is { } outputMetadata)
        {
            metadata = PdfMetadata.Merge(metadata, outputMetadata);
        }

        // The producer and the modification date always describe the document that was just written,
        // never the document it was made from.
        return metadata with
        {
            Producer = plan.Output.Producer,
            ModificationDate = modificationDate,
        };
    }

    /// <summary>Writes the document information dictionary and returns its object number.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="metadata">The document information of the result.</param>
    /// <param name="existingNumber">The number the dictionary already has in the revision an update is appended to, or <see langword="null"/> to number it anew.</param>
    /// <returns>The object number of the document information dictionary.</returns>
    private static int WriteInformation(PdfWriter writer, PdfMetadata metadata, int? existingNumber = null)
    {
        var number = existingNumber ?? writer.AllocateObject();
        var information = new PdfDictionary();

        information.Set("Title", Text(metadata.Title));
        information.Set("Author", Text(metadata.Author));
        information.Set("Subject", Text(metadata.Subject));
        information.Set("Keywords", Text(metadata.Keywords));
        information.Set("Creator", Text(metadata.Creator));

        if (metadata.CreationDate is { } created)
        {
            information.Set("CreationDate", PdfString.FromText(PdfDate.Format(created)));
        }

        foreach (var property in metadata.CustomProperties.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            information.Set(property.Key, Text(property.Value));
        }

        information.Set("Producer", Text(metadata.Producer));
        information.Set(
            "ModDate",
            PdfString.FromText(PdfDate.Format(metadata.ModificationDate ?? DateTimeOffset.UtcNow)));

        writer.WriteObject(number, information);
        return number;
    }

    /// <summary>The revision entries the trailer of a result states beside its catalog.</summary>
    /// <param name="InfoNumber">The object number of the document information dictionary, or <see langword="null"/> when the profile forbids it.</param>
    /// <param name="Identifier">The identifier of this revision: the second element of the <c>ID</c> entry, and the first too unless a permanent one is given.</param>
    /// <param name="Security">The encryption of the result, or <see langword="null"/> when it is written in the clear.</param>
    /// <param name="PreviousXref">The cross-reference section this revision chains to, or <see langword="null"/> for a complete document.</param>
    /// <param name="PermanentIdentifier">The first element of the source's <c>ID</c>, kept by an appended revision, or <see langword="null"/>.</param>
    /// <param name="AsStream">Whether the section is a cross-reference stream, because the document the revision is appended to uses them.</param>
    private readonly record struct TrailerRevision(
        int? InfoNumber,
        PdfString Identifier,
        PdfSecurityWriter? Security,
        long? PreviousXref,
        PdfString? PermanentIdentifier,
        bool AsStream);

    /// <summary>Writes the cross-reference table, the trailer and the closing bytes of the document.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="catalogNumber">The object number of the catalog.</param>
    /// <param name="revision">The revision entries the trailer states.</param>
    private static void WriteTrailer(PdfWriter writer, int catalogNumber, TrailerRevision revision)
    {
        var trailer = new PdfDictionary();
        trailer.Set("Root", new PdfReference(catalogNumber, 0));
        if (revision.InfoNumber is { } info)
        {
            trailer.Set("Info", new PdfReference(info, 0));
        }

        // The first element is permanent: an appended revision keeps the one the document was created with,
        // and only the second, which identifies this revision, is new.
        trailer.Set(
            "ID",
            new PdfArray(new PdfObject[]
            {
                revision.PermanentIdentifier ?? revision.Identifier,
                revision.Identifier,
            }));

        if (revision.PreviousXref is { } previous)
        {
            // The chain is what makes the earlier revisions part of the document: a reader that follows
            // /Prev reaches every object it did not find in this section.
            trailer.SetInteger("Prev", previous);
        }

        if (revision.Security is not null)
        {
            // The trailer is written in the clear, so its strings are never encrypted: a reader has to
            // reach the encryption dictionary before it has a key.
            trailer.Set("Encrypt", new PdfReference(writer.WriteEncryptionDictionary(revision.Security), 0));
        }

        writer.Complete(trailer, revision.AsStream);
    }

    /// <summary>Builds the identifier written twice in the trailer of the result.</summary>
    /// <param name="plan">The plan being applied.</param>
    /// <param name="version">The PDF version of the result.</param>
    /// <param name="pageCount">The number of pages the result contains.</param>
    /// <param name="modificationDate">The moment written as the modification date of the result.</param>
    /// <returns>The identifier as a hexadecimal string.</returns>
    /// <remarks>
    /// The seed describes the document that is being written rather than the document it came from:
    /// the operations it applies, its page count, its version and its moment are what make two edits
    /// of the same source reproducible. A fixed <see cref="PdfEditOutputOptions.ModificationDate"/>
    /// and <see cref="PdfEditOutputOptions.DocumentId"/> therefore produce the same bytes.
    /// </remarks>
    private static PdfString BuildFileIdentifier(
        PdfEditPlan plan,
        PdfVersion version,
        int pageCount,
        DateTimeOffset modificationDate)
    {
        var seed = string.Create(
            CultureInfo.InvariantCulture,
            $"{version}|{plan.Output.PdfAProfile}|{modificationDate:O}|{pageCount}|{plan.Output.DocumentId}|{string.Join(';', plan.Operations)}");

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));

        return new PdfString(hash.AsSpan(0, 16).ToArray(), isHexadecimal: true);
    }

    /// <summary>Creates a PDF string for a text entry, or nothing when the text is empty.</summary>
    /// <param name="value">The text, or <see langword="null"/>.</param>
    /// <returns>The string, or <see langword="null"/>.</returns>
    private static PdfString? Text(string? value) =>
        string.IsNullOrEmpty(value) ? null : PdfString.FromText(value);
}
