using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

// The forward-only link annotations: recorded as pages are drawn and serialized at completion, when
// every page object number is known and the annotation objects can be allocated deterministically.
public sealed partial class PdfStreamingDocumentWriter
{
    private readonly List<PageLinks> pagesWithLinks = [];
    private int linkCount;

    /// <summary>One link of a completed page, with its rectangle converted to page space.</summary>
    /// <param name="Rectangle">The clickable area in page space.</param>
    /// <param name="Destination">Where the link points.</param>
    internal sealed record StreamingLink(PdfRectangle Rectangle, PdfDestination Destination);

    /// <summary>Allocates and validates a link added to the active page.</summary>
    /// <param name="page">The active page.</param>
    /// <param name="rectangle">The clickable area in the page's top-left coordinates.</param>
    /// <param name="destination">Where the link points.</param>
    internal void AddLink(PdfStreamingPage page, PdfRectangle rectangle, PdfDestination destination)
    {
        ValidateLink(rectangle, destination);

        if (linkCount >= options.MaxLinks)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document has reached the limit of {options.MaxLinks} link annotations set by PdfStreamingWriterOptions.MaxLinks."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxLinks,
                    Stage = PdfLimitStages.StreamingWrite,
                    Operation = "add link annotation",
                    ActualValue = linkCount + 1L,
                    ConfiguredLimit = options.MaxLinks,
                    Unit = "links",
                    Remedy = "Raise PdfStreamingWriterOptions.MaxLinks or add fewer link annotations.",
                });
        }

        linkCount++;
        page.AddLinkRecord(new StreamingLink(ToPageSpace(rectangle, page.Height), destination));
    }

    /// <summary>Remembers the links of a completed page and the object number of its annotation array.</summary>
    /// <param name="pageIndex">The zero-based index of the page in the document.</param>
    /// <param name="annotationsNumber">The object number reserved for the annotation array, or zero.</param>
    /// <param name="links">The links of the page, or <see langword="null"/> when it has none.</param>
    private void RecordPageLinks(
        int pageIndex,
        int annotationsNumber,
        IReadOnlyList<StreamingLink>? links)
    {
        if (annotationsNumber == 0 || links is not { Count: > 0 })
        {
            return;
        }

        pagesWithLinks.Add(new PageLinks(pageIndex, annotationsNumber, [.. links]));
    }

    /// <summary>Validates the page numbers of every link against the completed page count.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A link points at a page the document does not have.</exception>
    private void ValidateLinkPages()
    {
        foreach (var page in pagesWithLinks)
        {
            foreach (var link in page.Links)
            {
                ValidateLinkTarget(link.Destination, page.PageIndex + 1);
            }
        }
    }

    /// <summary>Checks that a link destination names a page the document has.</summary>
    /// <param name="destination">The destination to check.</param>
    /// <param name="pageNumber">The one-based page the link sits on, used in the message.</param>
    /// <exception cref="ArgumentOutOfRangeException">The destination names a page past the last page.</exception>
    private void ValidateLinkTarget(PdfDestination destination, int pageNumber)
    {
        if (destination.PageNumber is { } target && target > pageNumbers.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(destination),
                target,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The link on page {pageNumber} points at page {target}, but the document has {pageNumbers.Count} page(s)."));
        }
    }

    /// <summary>Queues every annotation array and link annotation for writing at completion.</summary>
    private void QueueLinkAnnotations()
    {
        foreach (var page in pagesWithLinks)
        {
            var references = new PdfArray();

            foreach (var link in page.Links)
            {
                var number = sink.AllocateObject();
                sink.WriteObject(number, BuildLinkAnnotation(link));
                references.Add(new PdfReference(number, 0));
                AppendLinkHash(page.PageIndex, link);
            }

            sink.WriteObject(page.ArrayObjectNumber, references);
        }
    }

    /// <summary>Builds the link annotation dictionary of one recorded link.</summary>
    /// <param name="link">The link, with its destination already resolved against the page numbers.</param>
    /// <returns>The annotation dictionary.</returns>
    private PdfDictionary BuildLinkAnnotation(StreamingLink link)
    {
        var rectangle = link.Rectangle;
        var annotation = new PdfDictionary()
            .SetName("Type", "Annot")
            .SetName("Subtype", "Link")
            .Set("Rect", new PdfArray(
            [
                new PdfReal(rectangle.Left),
                new PdfReal(rectangle.Bottom),
                new PdfReal(rectangle.Right),
                new PdfReal(rectangle.Top),
            ]))
            .Set("Border", new PdfArray([new PdfInteger(0), new PdfInteger(0), new PdfInteger(0)]))
            .SetInteger("F", 4);

        annotation.Set("A", BuildLinkAction(link.Destination));
        return annotation;
    }

    /// <summary>Turns a link destination into the action the annotation carries.</summary>
    /// <param name="destination">The destination.</param>
    /// <returns>The action dictionary.</returns>
    private PdfDictionary BuildLinkAction(PdfDestination destination)
    {
        if (destination.Uri is { } uri)
        {
            return new PdfDictionary()
                .SetName("S", "URI")
                .Set("URI", PdfString.FromText(uri));
        }

        var page = destination.PageNumber
            ?? throw new InvalidOperationException("A link annotation has no destination after validation.");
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

    /// <summary>Appends a deterministic description of a link to the document digest.</summary>
    /// <param name="pageIndex">The zero-based page index the link belongs to.</param>
    /// <param name="link">The link.</param>
    private void AppendLinkHash(int pageIndex, StreamingLink link)
    {
        if (hash is null)
        {
            return;
        }

        var area = link.Destination.Area;
        var description = string.Create(
            CultureInfo.InvariantCulture,
            $"|link|{pageIndex}|{link.Rectangle.Left:R}|{link.Rectangle.Bottom:R}|{link.Rectangle.Right:R}|{link.Rectangle.Top:R}|{link.Destination.Uri}|{link.Destination.PageNumber}|{area?.Left:R}|{area?.Bottom:R}|{area?.Right:R}|{area?.Top:R}");
        hash.AppendData(Encoding.UTF8.GetBytes(description));
    }

    /// <summary>Validates the arguments of a link when it is added.</summary>
    /// <param name="rectangle">The rectangle in the page's top-left coordinates.</param>
    /// <param name="destination">The destination.</param>
    private static void ValidateLink(PdfRectangle rectangle, PdfDestination destination)
    {
        if (rectangle.IsEmpty)
        {
            throw new ArgumentException(
                "A link annotation needs a rectangle that encloses an area.",
                nameof(rectangle));
        }

        if (destination.FileName is { } file)
        {
            throw new PdfUnsupportedFeatureException(
                "an external file link destination",
                $"the link points at the file '{file}'. A streamed link points at one of its pages or at a URL.");
        }

        if (destination.NamedDestination is { } name)
        {
            throw new PdfUnsupportedFeatureException(
                "a named link destination",
                $"the link points at the name '{name}', and the streaming writer writes no name tree to resolve it against.");
        }

        var hasUri = destination.Uri is not null;
        var hasPage = destination.PageNumber is not null;

        if (hasUri == hasPage)
        {
            throw new ArgumentException(
                "A link annotation needs exactly one of a URL or a page of this document.",
                nameof(destination));
        }

        if (hasUri && string.IsNullOrWhiteSpace(destination.Uri))
        {
            throw new ArgumentException("The link URL must not be empty or whitespace.", nameof(destination));
        }

        if (destination.PageNumber is { } page && page < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(destination),
                page,
                "A link destination page number must be one-based.");
        }
    }

    /// <summary>Converts a rectangle from the page's top-left coordinates to PDF page space.</summary>
    /// <param name="rectangle">The rectangle in top-left coordinates.</param>
    /// <param name="height">The height of the page in points.</param>
    /// <returns>The rectangle in page space.</returns>
    private static PdfRectangle ToPageSpace(PdfRectangle rectangle, double height) =>
        new(rectangle.Left, height - rectangle.Top, rectangle.Right, height - rectangle.Bottom);

    /// <summary>The link state of one completed page.</summary>
    /// <param name="PageIndex">The zero-based index of the page.</param>
    /// <param name="ArrayObjectNumber">The object number reserved for its annotation array.</param>
    /// <param name="Links">The links of the page, in the order they were added.</param>
    private sealed record PageLinks(int PageIndex, int ArrayObjectNumber, IReadOnlyList<StreamingLink> Links);
}
