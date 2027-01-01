using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Report link annotation validation and serialization for authored documents.</summary>
internal static partial class PdfAuthoringWriter
{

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
}
