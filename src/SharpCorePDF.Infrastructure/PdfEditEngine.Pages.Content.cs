using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;
using DomainMatrix = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Infrastructure;

// The content frame and the stationery: what is written around a page's own streams.
public sealed partial class PdfEditEngine
{
    /// <summary>
    /// Writes the streams that frame the original content of a page: the state it starts in is opened
    /// before its own streams and restored after them.
    /// </summary>
    /// <remarks>
    /// A page whose transform is the identity still gets the pair, because what it opens and closes is
    /// the state itself: a stream a page leaves unbalanced — a transform stated outside a <c>q</c>, as a
    /// browser's print output does — must not reach what the plan draws after it.
    /// </remarks>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="page">The page whose content is framed.</param>
    private static void WriteContentFrame(PdfWriter writer, EditedPage page)
    {
        if (!page.HasContentFrame)
        {
            return;
        }

        var matrix = page.Transform;
        var prefix = new StringBuilder("q\n");

        if (matrix != DomainMatrix.Identity)
        {
            prefix
                .Append(PdfNumberFormat.Format(matrix.A)).Append(' ')
                .Append(PdfNumberFormat.Format(matrix.B)).Append(' ')
                .Append(PdfNumberFormat.Format(matrix.C)).Append(' ')
                .Append(PdfNumberFormat.Format(matrix.D)).Append(' ')
                .Append(PdfNumberFormat.Format(matrix.E)).Append(' ')
                .Append(PdfNumberFormat.Format(matrix.F)).Append(" cm\n");
        }

        page.PrefixNumber = writer.AllocateObject();
        writer.WriteObject(
            page.PrefixNumber,
            new PdfStream(new PdfDictionary(), Encoding.ASCII.GetBytes(prefix.ToString())));

        page.SuffixNumber = writer.AllocateObject();
        writer.WriteObject(
            page.SuffixNumber,
            new PdfStream(new PdfDictionary(), "Q\n"u8.ToArray()));
    }

    /// <summary>Builds the content array of a framed page: the prefix, the original streams, the suffix.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="page">The framed page.</param>
    /// <param name="contents">The original <c>/Contents</c> value.</param>
    /// <returns>The content array.</returns>
    private static PdfArray FramedContents(
        PdfFileReader reader,
        PdfObjectCopier copier,
        PdfWriter writer,
        EditedPage page,
        PdfObject? contents)
    {
        var framed = new PdfArray();
        framed.Add(new PdfReference(page.PrefixNumber, 0));
        AddContentItems(reader, copier, writer, contents, framed);
        framed.Add(new PdfReference(page.SuffixNumber, 0));
        return framed;
    }

    /// <summary>Flattens the original content streams into a content array.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="copier">The copier that writes the source objects into the result.</param>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="value">The value to add, which may be a stream, a reference or an array.</param>
    /// <param name="destination">The content array that receives the streams.</param>
    private static void AddContentItems(
        PdfFileReader reader,
        PdfObjectCopier copier,
        PdfWriter writer,
        PdfObject? value,
        PdfArray destination)
    {
        var resolved = reader.Resolve(value);

        if (resolved is PdfArray array)
        {
            foreach (var item in array.Items)
            {
                AddContentItems(reader, copier, writer, item, destination);
            }

            return;
        }

        if (resolved is not PdfStream stream)
        {
            return;
        }

        if (value is PdfReference reference)
        {
            destination.Add(copier.Clone(reference));
            return;
        }

        // A stream that was stored directly in the page dictionary still has to become an indirect
        // object of its own, because a stream may not be written as a direct object.
        var number = writer.AllocateObject();
        writer.WriteObject(number, copier.Clone(stream));
        destination.Add(new PdfReference(number, 0));
    }

    /// <summary>Records the stationery template of every page the plan covers.</summary>
    /// <param name="sources">The documents of the edit.</param>
    /// <param name="layout">The pages of the edit, in output order.</param>
    /// <param name="stationery">The templates and the pages they cover.</param>
    /// <param name="index">The position of the operation, used in error messages.</param>
    /// <param name="documentName">The display name of the document being edited, used in error messages.</param>
    /// <exception cref="PdfEditPlanValidationException">
    /// A stationery document has fewer pages than the range it covers needs.
    /// </exception>
    private static void ApplyStationery(
        EditSources sources,
        List<EditedPage> layout,
        PdfStationery stationery,
        int index,
        string documentName)
    {
        for (var pageNumber = 1; pageNumber <= layout.Count; pageNumber++)
        {
            if (stationery.ResolveForPage(pageNumber) is not { Source: { } source } assignment)
            {
                // An assignment with no source, or no default at all, leaves the page as it is.
                continue;
            }

            var reader = sources.SourceOf(source);

            layout[pageNumber - 1].Overlays.Add(
                new OverlayLayer(
                    reader,
                    ResolveStationeryPage(reader, assignment, pageNumber, index, documentName),
                    assignment.Options,
                    PdfOverlayLayer.Under));
        }
    }

    /// <summary>Picks the stationery page recorded under one page of the edited document.</summary>
    /// <param name="reader">The stationery document.</param>
    /// <param name="assignment">The assignment that covers the page.</param>
    /// <param name="pageNumber">The one-based page of the edited document.</param>
    /// <param name="index">The position of the operation, used in error messages.</param>
    /// <param name="documentName">The display name of the document being edited, used in error messages.</param>
    /// <returns>The stationery page.</returns>
    /// <exception cref="PdfEditPlanValidationException">
    /// The stationery document has fewer pages than the range it covers needs.
    /// </exception>
    private static SourcePage ResolveStationeryPage(
        PdfFileReader reader,
        PdfStationeryAssignment assignment,
        int pageNumber,
        int index,
        string documentName)
    {
        // A one-page template repeats across the pages it covers; a multi-page one maps page for page,
        // starting at the first page of its assignment.
        if (reader.Pages.Count == 1)
        {
            return reader.Pages[0];
        }

        var offset = pageNumber - assignment.Pages.From;

        if (offset < 0 || offset >= reader.Pages.Count)
        {
            throw new PdfEditPlanValidationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"operation {index}: the stationery document '{reader.SourceName}' has {reader.Pages.Count} page(s), which cannot cover page {pageNumber} of '{documentName}'."));
        }

        return reader.Pages[offset];
    }

}
