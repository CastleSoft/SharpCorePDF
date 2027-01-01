using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;
using DomainMatrix = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Infrastructure;

// The page tree: allocates each page's object number, redirects the source tree and writes the pages node.
public sealed partial class PdfEditEngine
{
    /// <summary>The page entry that names the content streams of a page.</summary>
    private const string ContentsEntry = "Contents";

    /// <summary>Reserves the object number of every page that is written.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="layout">The pages in output order.</param>
    /// <param name="keepNumbersOf">The document an incremental update is appended to, whose pages keep their numbers, or <see langword="null"/>.</param>
    private static void AllocatePageTargets(PdfWriter writer, List<EditedPage> layout, PdfFileReader? keepNumbersOf)
    {
        var kept = new HashSet<long>();

        foreach (var page in layout)
        {
            // In an appended revision a page of the source stays the object it was; a second occurrence of the
            // same page — a duplicate — is a new page and gets a number of its own.
            page.TargetNumber = page.Reader == keepNumbersOf && kept.Add(page.Source.ObjectNumber)
                ? checked((int)page.Source.ObjectNumber)
                : writer.AllocateObject();
        }
    }

    /// <summary>Points every reference to a source page at the first page it survives as.</summary>
    /// <param name="reader">The source document, whose complete page list is redirected.</param>
    /// <param name="layout">The pages of the result that come from this source, in output order.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <remarks>
    /// A bookmark, a link or a form field keeps pointing at a real page even when its page was
    /// deleted or duplicated. The first occurrence of a source page is the one such a reference
    /// follows. A page that did not survive is folded onto the first page this source contributes,
    /// which is the same rule a merge uses for pages that were not selected.
    /// </remarks>
    private static void RedirectSourcePages(
        PdfFileReader reader,
        List<EditedPage> layout,
        PdfObjectCopier copier)
    {
        var firstTarget = layout[0].TargetNumber;
        var targetsBySource = new Dictionary<long, int>();

        foreach (var page in layout)
        {
            targetsBySource.TryAdd(page.Source.ObjectNumber, page.TargetNumber);
        }

        foreach (var objectNumber in reader.Pages.Select(page => page.ObjectNumber))
        {
            copier.Redirect(
                objectNumber,
                targetsBySource.TryGetValue(objectNumber, out var target) ? target : firstTarget);
        }
    }

    /// <summary>Redirects the source page tree nodes to the single page tree node of the result.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="pagesNodeNumber">The object number of the page tree node of the result.</param>
    private static void RedirectPageTree(PdfFileReader reader, PdfObjectCopier copier, int pagesNodeNumber)
    {
        foreach (var nodeNumber in reader.PageTree.NodeObjectNumbers)
        {
            copier.Redirect(nodeNumber, pagesNodeNumber);
        }
    }

    /// <summary>Builds and writes the dictionary of every page.</summary>
    /// <param name="sources">The documents of the edit.</param>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="pagesNodeNumber">The object number of the page tree node of the result.</param>
    /// <param name="layout">The pages in output order.</param>
    /// <param name="annotations">The annotations of the edit.</param>
    /// <param name="warnings">The list that receives the remarks made while writing.</param>
    private static void WritePages(
        EditSources sources,
        PdfWriter writer,
        int pagesNodeNumber,
        List<EditedPage> layout,
        AnnotationContext annotations,
        List<PdfWarning> warnings)
    {
        for (var index = 0; index < layout.Count; index++)
        {
            var entry = layout[index];
            // A resized page keeps its original content stream untouched. Two tiny streams around it
            // open a graphics state, apply the scale or the offset, and close it again; a viewer
            // concatenates the array, so the original bytes are still exactly the bytes that were read.
            WriteContentFrame(writer, entry);

            // The form XObject of an overlay or underlay and the stream that draws it are written
            // before the page, because the page names both of them.
            WriteOverlayLayers(sources, writer, entry);

            // The annotations of the page are written before it for the same reason: its /Annots array
            // names the objects, and an appearance is named by the annotation that owns it.
            WritePageAnnotations(writer, entry, annotations, layout, index + 1, warnings);

            // The page object itself is written directly: a duplicated page needs its own object,
            // while the resources and annotations it shares with the original are reserved once by
            // the copier and shared by reference. Each page is read through the copier of its own
            // document, so a page copied from another file is written exactly like a native one.
            writer.WriteObject(
                entry.TargetNumber,
                BuildPage(sources.CopierOf(entry.Reader), writer, entry, pagesNodeNumber));
        }
    }

    /// <summary>Builds one page dictionary of the result.</summary>
    /// <param name="copier">The copier that writes the objects of the document the page comes from.</param>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="entry">The page and the changes the plan applied to it.</param>
    /// <param name="pagesNodeNumber">The object number of the page tree node of the result.</param>
    /// <returns>The page dictionary.</returns>
    private static PdfDictionary BuildPage(
        PdfObjectCopier copier,
        PdfWriter writer,
        EditedPage entry,
        int pagesNodeNumber)
    {
        var source = entry.Source.Dictionary;
        var page = new PdfDictionary();
        var layered = entry.HasLayer;

        // Attributes the page inherited from its ancestors travel with the page, because the edited
        // document has one flat page tree; the page's own entries always win.
        CopyInheritedEntries(copier, page, entry);

        foreach (var item in source.Entries)
        {
            if (item.Key is "Parent" or "Rotate" or "MediaBox" or "CropBox" or ContentsEntry
                || (layered && item.Key is "Resources")
                || (entry.AnnotationSlots is not null && item.Key is "Annots"))
            {
                continue;
            }

            page.Set(item.Key, copier.Clone(item.Value));
        }

        page.Set("Type", new PdfName("Page"));
        page.Set("Parent", new PdfReference(pagesNodeNumber, 0));
        page.Set("MediaBox", ToArray(entry.MediaBox));

        if (entry.CropBox is { } cropBox)
        {
            page.Set("CropBox", ToArray(cropBox));
        }

        var rotation = entry.EffectiveRotation;

        if (rotation != PageRotation.None)
        {
            page.SetInteger("Rotate", rotation.Degrees);
        }

        if (layered)
        {
            // An overlay or underlay is content, not an annotation: the streams the page already had
            // are kept byte for byte and wrapped in q/Q, so a reader that ignores the layer still
            // shows every byte the page carried before the edit.
            page.Set(ContentsEntry, LayeredContents(copier, writer, entry));
            page.Set("Resources", LayeredResources(copier, entry));
        }
        else if (entry.HasContentFrame)
        {
            page.Set(ContentsEntry, FramedContents(entry.Reader, copier, writer, entry, source.Get(ContentsEntry)));
        }
        else if (source.Get(ContentsEntry) is { } content)
        {
            page.Set(ContentsEntry, copier.Clone(content));
        }

        // The array is rebuilt from the slots the page kept, so a removed annotation is simply absent
        // and an added one names the object written for it.
        if (entry.AnnotationSlots is not null)
        {
            page.Set("Annots", BuildAnnots(copier, entry));
        }

        return page;
    }

    /// <summary>Copies the attributes the page inherited from its ancestors, unless the page states them itself.</summary>
    /// <param name="copier">The copier that writes the objects of the document the page comes from.</param>
    /// <param name="page">The page dictionary being built.</param>
    /// <param name="entry">The page and the changes the plan applied to it.</param>
    private static void CopyInheritedEntries(PdfObjectCopier copier, PdfDictionary page, EditedPage entry)
    {
        var own = entry.Source.Dictionary;
        var layered = entry.HasLayer;

        foreach (var inherited in entry.Source.Inherited.Entries.Where(item =>
            !own.ContainsKey(item.Key) && !(layered && item.Key is "Resources")))
        {
            page.Set(inherited.Key, copier.Clone(inherited.Value));
        }
    }

    /// <summary>Writes the single page tree node of the edited document.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="pagesNodeNumber">The object number of the page tree node.</param>
    /// <param name="layout">The pages in output order.</param>
    private static void WritePagesNode(PdfWriter writer, int pagesNodeNumber, List<EditedPage> layout)
    {
        var kids = new PdfArray();

        foreach (var page in layout)
        {
            kids.Add(new PdfReference(page.TargetNumber, 0));
        }

        var node = new PdfDictionary();
        node.Set("Type", new PdfName("Pages"));
        node.Set("Kids", kids);
        node.SetInteger("Count", kids.Count);

        writer.WriteObject(pagesNodeNumber, node);
    }

}
