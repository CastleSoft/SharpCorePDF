using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

/// <summary>
/// The annotation half of <see cref="PdfEditEngine"/>: what a page carries on top of its content, added,
/// replaced and removed in the page's <c>/Annots</c> array.
/// </summary>
/// <remarks>
/// <para>
/// The annotations a page already had are copied, by reference, exactly as the copier copies them
/// anywhere else; the ones the plan creates are written here, each with an appearance stream of its
/// own. The content of the page is never touched, which is the guarantee the contract states: an
/// annotation is something a viewer draws over a page, not something a page draws.
/// </para>
/// <para>
/// The page's array is rebuilt rather than mutated in place, because the objects it names belong to the
/// source document and are never modified: a page that shared an annotation with another page keeps it
/// there, and an annotation the plan removes simply stops being reachable — and therefore stops being
/// written at all.
/// </para>
/// </remarks>
public sealed partial class PdfEditEngine
{
    /// <summary>Adds one annotation change to a page, validating it against that page's own array.</summary>
    /// <param name="layout">The pages in the state the operation leaves them in.</param>
    /// <param name="pageNumber">The one-based page number.</param>
    /// <param name="change">The change to record.</param>
    /// <param name="index">The index of the operation, for diagnostics.</param>
    /// <param name="sourceName">The name of the document being edited.</param>
    /// <exception cref="PdfEditPlanValidationException">The annotation an update or a removal names is not on the page.</exception>
    private static void ApplyAnnotation(
        List<EditedPage> layout,
        int pageNumber,
        AnnotationChange change,
        int index,
        string sourceName)
    {
        EnsurePage(layout, pageNumber, index, sourceName);

        var page = layout[pageNumber - 1];
        page.AnnotationChanges.Add(change);

        // The slots are what the page will actually carry, so resolving them now proves the update or
        // the removal names an annotation that exists before a single byte is written.
        page.AnnotationSlots = ResolveSlots(page, pageNumber);
    }

    /// <summary>Writes the annotation objects of one page and resolves the array the page will carry.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="page">The page.</param>
    /// <param name="context">The annotations of the whole edit.</param>
    /// <param name="layout">The pages in output order.</param>
    /// <param name="pageNumber">The one-based number of the page in the result.</param>
    /// <param name="warnings">The list that receives the remarks made while writing.</param>
    private static void WritePageAnnotations(
        PdfWriter writer,
        EditedPage page,
        AnnotationContext context,
        List<EditedPage> layout,
        int pageNumber,
        List<PdfWarning> warnings)
    {
        if (page.AnnotationChanges.Count == 0)
        {
            // Nothing was asked of this page, so its array is copied by the copier along with the rest
            // of the dictionary.
            return;
        }

        var slots = page.AnnotationSlots ??= ResolveSlots(page, pageNumber);
        var kept = new List<AnnotationSlot>(slots.Count);
        var regenerated = false;
        var session = new AnnotationWriteSession(writer, context, layout, warnings);

        foreach (var slot in slots)
        {
            if (slot.Change is not { } change)
            {
                kept.Add(slot);
                continue;
            }

            if (change.WrittenNumber == 0)
            {
                change.WrittenNumber = WriteAnnotation(page, change, pageNumber, ref regenerated, session);
            }

            if (change.WrittenNumber != 0)
            {
                kept.Add(slot);
            }
        }

        if (regenerated)
        {
            warnings.Add(new(
                PdfWarningKind.AnnotationAppearanceRegenerated,
                $"the annotations of page {pageNumber} carry an appearance stream the engine drew, so a viewer that does not synthesise one still shows them."));
        }

        page.AnnotationSlots = kept;
    }

    /// <summary>Builds the <c>/Annots</c> array of a page from the slots that survived the edit.</summary>
    /// <param name="copier">The copier of the document the page comes from.</param>
    /// <param name="page">The page.</param>
    /// <returns>The array, or <see langword="null"/> for a page that carries no annotation.</returns>
    private static PdfArray? BuildAnnots(PdfObjectCopier copier, EditedPage page)
    {
        if (page.AnnotationSlots is not { } slots)
        {
            return null;
        }

        var array = new PdfArray();

        foreach (var slot in slots)
        {
            if (slot.Change is { WrittenNumber: > 0 } written)
            {
                array.Add(new PdfReference(written.WrittenNumber, 0));
            }
            else if (slot.DirectNumber > 0)
            {
                array.Add(new PdfReference(slot.DirectNumber, 0));
            }
            else if (slot.Source is { } source)
            {
                array.Add(copier.Clone(source));
            }
        }

        return array.Count == 0 ? null : array;
    }

    /// <summary>
    /// Resolves the annotations a page carries after its changes: the ones the source states, minus the
    /// ones removed, with the ones replaced and added in their place.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="pageNumber">The one-based page number, for diagnostics.</param>
    /// <returns>The slots, in the order the page states them.</returns>
    /// <exception cref="PdfEditPlanValidationException">An update or a removal names an annotation the page does not carry.</exception>
    private static List<AnnotationSlot> ResolveSlots(EditedPage page, int pageNumber)
    {
        var slots = new List<AnnotationSlot>();
        var annots = page.Reader.ResolveArray(page.Source.Dictionary.Get("Annots"));

        if (annots is not null)
        {
            foreach (var item in annots.Items)
            {
                slots.Add(new AnnotationSlot(item, NameOf(page.Reader, item)));
            }
        }

        foreach (var change in page.AnnotationChanges)
        {
            var index = IndexOf(slots, change.Id);

            switch (change.Kind)
            {
                case AnnotationChangeKind.Add:
                    slots.Add(new AnnotationSlot(null, change.Name) { Change = change });
                    break;

                case AnnotationChangeKind.Update when index >= 0:
                    slots[index] = new AnnotationSlot(null, change.Id) { Change = change };
                    break;

                case AnnotationChangeKind.Remove when index >= 0:
                    slots.RemoveAt(index);
                    break;

                case AnnotationChangeKind.Update:
                    throw new PdfEditPlanValidationException(
                        $"page {pageNumber} carries no annotation '{change.Id}', so there is nothing to update. The identifier is the one the annotation was written with, its /NM entry.");

                case AnnotationChangeKind.Remove:
                    throw new PdfEditPlanValidationException(
                        $"page {pageNumber} carries no annotation '{change.Id}', so there is nothing to remove. The identifier is the one the annotation was written with, its /NM entry.");
            }
        }

        return slots;
    }

    /// <summary>Finds the slot that carries an identifier.</summary>
    /// <param name="slots">The slots of a page.</param>
    /// <param name="name">The identifier.</param>
    /// <returns>The index of the first slot that carries it, or <c>-1</c>.</returns>
    private static int IndexOf(List<AnnotationSlot> slots, string? name) =>
        name is null ? -1 : slots.FindIndex(slot => string.Equals(slot.Name, name, StringComparison.Ordinal));

    /// <summary>Reads the identifier a source annotation states in its <c>/NM</c> entry.</summary>
    /// <param name="reader">The document the annotation belongs to.</param>
    /// <param name="item">The annotation as the page's array states it.</param>
    /// <returns>The identifier, or <see langword="null"/> for an annotation that states none.</returns>
    private static string? NameOf(PdfFileReader reader, PdfObject item) =>
        reader.ResolveDictionary(item) is { } dictionary
            && reader.Resolve(dictionary.Get("NM")) is PdfString name
            ? name.ToText()
            : null;

    /// <summary>
    /// One change of a page's annotations, and the object it was written as.
    /// </summary>
    /// <remarks>
    /// The change travels with the page it was applied to, so a duplicate made after it carries the same
    /// annotation; <see cref="WrittenNumber"/> is what keeps that annotation one object rather than two.
    /// </remarks>
    private sealed class AnnotationChange
    {
        /// <summary>Gets what the plan does.</summary>
        public required AnnotationChangeKind Kind { get; init; }

        /// <summary>Gets the annotation the change writes, for an addition or a replacement.</summary>
        public PdfAnnotation? Annotation { get; init; }

        /// <summary>Gets the identifier an update or a removal names.</summary>
        public string? Id { get; init; }

        /// <summary>Gets the identifier the annotation is written with.</summary>
        public required string Name { get; init; }

        /// <summary>Gets or sets the object number the annotation was written as, or zero before it is.</summary>
        public int WrittenNumber { get; set; }
    }

    /// <summary>One annotation a page carries: either one of the source's, or one the plan wrote.</summary>
    /// <param name="source">The annotation as the source page states it, or <see langword="null"/> for one the plan wrote.</param>
    /// <param name="name">The identifier the annotation carries.</param>
    /// <param name="directNumber">The object number of an object this edit wrote, or zero for one the copier copies.</param>
    private sealed class AnnotationSlot(PdfObject? source, string? name, int directNumber = 0)
    {
        /// <summary>Gets the annotation of the source, which the copier copies.</summary>
        public PdfObject? Source { get; } = source;

        /// <summary>Gets the identifier the annotation carries.</summary>
        public string? Name { get; } = name;

        /// <summary>
        /// Gets the object number of an object this edit wrote, or zero for one that is copied from the
        /// source. A form widget the plan created is written by the form half of the engine, so its
        /// number is already known and must not be copied from a document that never carried it.
        /// </summary>
        public int DirectNumber { get; } = directNumber;

        /// <summary>Gets or sets the change that wrote the annotation, or <see langword="null"/> for one of the source's.</summary>
        public AnnotationChange? Change { get; set; }
    }

    /// <summary>The annotations of one edit: the fonts their appearances share and the moment they state.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="modified">The moment written as the modification date of every annotation.</param>
    private sealed class AnnotationContext(PdfWriter writer, DateTimeOffset modified)
    {
        private readonly Dictionary<StandardFont, int> fonts = [];

        /// <summary>Gets the moment written as the modification date of every annotation.</summary>
        public DateTimeOffset Modified { get; } = modified;

        /// <summary>Gets the object number of a standard font, writing it the first time it is asked for.</summary>
        /// <param name="font">The font.</param>
        /// <returns>The object number.</returns>
        public int FontOf(StandardFont font)
        {
            if (fonts.TryGetValue(font, out var existing))
            {
                return existing;
            }

            var number = writer.AllocateObject();
            writer.WriteObject(
                number,
                new PdfDictionary()
                    .SetName("Type", "Font")
                    .SetName("Subtype", "Type1")
                    .SetName("BaseFont", BaseFont(font))
                    .SetName("Encoding", "WinAnsiEncoding"));
            fonts[font] = number;
            return number;
        }

        /// <summary>Gets the name a standard font is written as.</summary>
        /// <param name="font">The font.</param>
        /// <returns>The base font name.</returns>
        private static string BaseFont(StandardFont font) => font switch
        {
            StandardFont.Helvetica => "Helvetica",
            StandardFont.HelveticaBold => "Helvetica-Bold",
            StandardFont.HelveticaOblique => "Helvetica-Oblique",
            StandardFont.HelveticaBoldOblique => "Helvetica-BoldOblique",
            StandardFont.TimesRoman => "Times-Roman",
            StandardFont.TimesBold => "Times-Bold",
            StandardFont.TimesItalic => "Times-Italic",
            StandardFont.TimesBoldItalic => "Times-BoldItalic",
            StandardFont.Courier => "Courier",
            StandardFont.CourierBold => "Courier-Bold",
            StandardFont.CourierOblique => "Courier-Oblique",
            StandardFont.CourierBoldOblique => "Courier-BoldOblique",
            _ => throw new ArgumentOutOfRangeException(nameof(font), font, "The font is not a standard font."),
        };
    }
}
