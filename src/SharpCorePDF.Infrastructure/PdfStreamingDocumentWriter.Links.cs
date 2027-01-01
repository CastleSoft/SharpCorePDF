using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure;

// The forward-only link annotations: recorded as compact structs as pages are drawn and serialized
// straight into the output at completion, when every page object number is known and the annotation
// objects can be allocated deterministically.
public sealed partial class PdfStreamingDocumentWriter
{
    private readonly ChunkedList<LinkRecord> links = new();
    private readonly ChunkedList<PageLinkRange> pagesWithLinks = new();
    private readonly StreamingByteBuffer linkBuffer = new();
    private readonly StreamingByteBuffer annotationArrayBuffer = new();
    private int activeLinkStart;
    private int linkCount;

    /// <summary>One link of a completed page, with its rectangle converted to page space.</summary>
    /// <param name="Rectangle">The clickable area in page space.</param>
    /// <param name="Destination">Where the link points.</param>
    internal sealed record StreamingLink(PdfRectangle Rectangle, PdfDestination Destination);

    /// <summary>Gets the number of links added to the active page.</summary>
    internal int ActivePageLinkCount => links.Count - activeLinkStart;

    /// <summary>Resets the link range of the page that is about to start.</summary>
    internal void BeginPageLinks() => activeLinkStart = links.Count;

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
        links.Add(new LinkRecord(
            rectangle.Left,
            page.Height - rectangle.Top,
            rectangle.Right,
            page.Height - rectangle.Bottom,
            LinkTargetRecord.From(destination)));
    }

    /// <summary>Allocates and validates a URL link added to the active page without a destination object.</summary>
    /// <param name="page">The active page.</param>
    /// <param name="rectangle">The clickable area in the page's top-left coordinates.</param>
    /// <param name="uri">The URL the link opens; already checked for null and whitespace.</param>
    internal void AddLink(PdfStreamingPage page, PdfRectangle rectangle, string uri)
    {
        if (rectangle.IsEmpty)
        {
            throw new ArgumentException(
                "A link annotation needs a rectangle that encloses an area.",
                nameof(rectangle));
        }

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
        links.Add(new LinkRecord(
            rectangle.Left,
            page.Height - rectangle.Top,
            rectangle.Right,
            page.Height - rectangle.Bottom,
            LinkTargetRecord.FromUri(uri)));
    }

    /// <summary>Gets the active page's links in the shape the internal surface test reads.</summary>
    /// <param name="page">The page being drawn.</param>
    /// <returns>The links of the active page, or <see langword="null"/> when it carries none.</returns>
    internal IReadOnlyList<StreamingLink>? GetActiveLinks(PdfStreamingPage page)
    {
        if (!ReferenceEquals(activePage, page) || ActivePageLinkCount == 0)
        {
            return null;
        }

        var result = new StreamingLink[ActivePageLinkCount];

        for (var index = 0; index < result.Length; index++)
        {
            var record = links[activeLinkStart + index];
            result[index] = new StreamingLink(
                new PdfRectangle(record.Left, record.Bottom, record.Right, record.Top),
                record.Target.ToDestination());
        }

        return result;
    }

    /// <summary>Remembers the links of a completed page and the object number of its annotation array.</summary>
    /// <param name="pageIndex">The zero-based index of the page in the document.</param>
    /// <param name="annotationsNumber">The object number reserved for the annotation array, or zero.</param>
    private void RecordPageLinks(int pageIndex, int annotationsNumber)
    {
        var count = ActivePageLinkCount;

        if (annotationsNumber == 0 || count <= 0)
        {
            return;
        }

        pagesWithLinks.Add(new PageLinkRange(pageIndex, annotationsNumber, activeLinkStart, count));
    }

    /// <summary>Validates the page numbers of every link against the completed page count.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A link points at a page the document does not have.</exception>
    private void ValidateLinkPages()
    {
        for (var pageRangeIndex = 0; pageRangeIndex < pagesWithLinks.Count; pageRangeIndex++)
        {
            var pageRange = pagesWithLinks[pageRangeIndex];

            for (var offset = 0; offset < pageRange.Count; offset++)
            {
                ValidateLinkTarget(links[pageRange.Start + offset].Target, pageRange.PageIndex + 1);
            }
        }
    }

    /// <summary>Checks that a link destination names a page the document has.</summary>
    /// <param name="destination">The destination to check.</param>
    /// <param name="pageNumber">The one-based page the link sits on, used in the message.</param>
    /// <exception cref="ArgumentOutOfRangeException">The destination names a page past the last page.</exception>
    private void ValidateLinkTarget(LinkTargetRecord destination, int pageNumber)
    {
        if (destination.IsPage && destination.PageNumber > pageNumbers.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(destination),
                destination.PageNumber,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The link on page {pageNumber} points at page {destination.PageNumber}, but the document has {pageNumbers.Count} page(s)."));
        }
    }

    /// <summary>Writes every annotation array and link annotation at completion.</summary>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>A task that completes when every link object was written.</returns>
    private async Task WriteLinkAnnotationsAsync(CancellationToken cancellationToken)
    {
        for (var pageRangeIndex = 0; pageRangeIndex < pagesWithLinks.Count; pageRangeIndex++)
        {
            var pageRange = pagesWithLinks[pageRangeIndex];
            annotationArrayBuffer.Reset();
            annotationArrayBuffer.WriteByte((byte)'[');

            for (var offset = 0; offset < pageRange.Count; offset++)
            {
                var link = links[pageRange.Start + offset];
                var number = sink.AllocateObject();
                linkBuffer.Reset();
                WriteLinkAnnotation(linkBuffer, link);
                sink.WriteRawObject(number, linkBuffer.WrittenMemory);
                AppendLinkHash(pageRange.PageIndex, link);

                if (offset > 0)
                {
                    annotationArrayBuffer.WriteByte((byte)' ');
                }

                annotationArrayBuffer.WriteInteger(number);
                annotationArrayBuffer.WriteAscii(" 0 R"u8);

                if (sink.RawBatchFull)
                {
                    await sink.FlushRawBatchAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            annotationArrayBuffer.WriteByte((byte)']');
            sink.WriteRawObject(pageRange.ArrayObjectNumber, annotationArrayBuffer.WrittenMemory);

            if (sink.RawBatchFull)
            {
                await sink.FlushRawBatchAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Serializes the link annotation dictionary of one recorded link.</summary>
    /// <param name="buffer">The buffer to write to.</param>
    /// <param name="link">The link, with its destination already resolved against the page numbers.</param>
    private void WriteLinkAnnotation(StreamingByteBuffer buffer, in LinkRecord link)
    {
        buffer.WriteAscii("<< /Type /Annot /Subtype /Link /Rect ["u8);
        WritePdfReal(buffer, link.Left);
        buffer.WriteByte((byte)' ');
        WritePdfReal(buffer, link.Bottom);
        buffer.WriteByte((byte)' ');
        WritePdfReal(buffer, link.Right);
        buffer.WriteByte((byte)' ');
        WritePdfReal(buffer, link.Top);
        buffer.WriteAscii("] /Border [0 0 0] /F 4 /A "u8);
        WriteLinkAction(buffer, link.Target);
        buffer.WriteAscii(" >>"u8);
    }

    /// <summary>Writes the action dictionary of one link destination.</summary>
    /// <param name="buffer">The buffer to write to.</param>
    /// <param name="target">The destination.</param>
    private void WriteLinkAction(StreamingByteBuffer buffer, in LinkTargetRecord target)
    {
        if (target.Kind == LinkTargetKind.Uri)
        {
            buffer.WriteAscii("<< /S /URI /URI "u8);
            WritePdfString(buffer, target.Uri!);
            buffer.WriteAscii(" >>"u8);
            return;
        }

        buffer.WriteAscii("<< /S /GoTo /D ["u8);
        buffer.WriteInteger(pageNumbers[target.PageNumber - 1]);
        buffer.WriteAscii(" 0 R"u8);

        switch (target.Kind)
        {
            case LinkTargetKind.FitR:
                buffer.WriteAscii(" /FitR "u8);
                WritePdfReal(buffer, target.AreaLeft);
                buffer.WriteByte((byte)' ');
                WritePdfReal(buffer, target.AreaBottom);
                buffer.WriteByte((byte)' ');
                WritePdfReal(buffer, target.AreaRight);
                buffer.WriteByte((byte)' ');
                WritePdfReal(buffer, target.AreaTop);
                break;

            case LinkTargetKind.Xyz:
                buffer.WriteAscii(" /XYZ "u8);
                WritePdfReal(buffer, target.AreaLeft);
                buffer.WriteByte((byte)' ');
                WritePdfReal(buffer, target.AreaTop);
                buffer.WriteAscii(" null"u8);
                break;

            default:
                buffer.WriteAscii(" /Fit"u8);
                break;
        }

        buffer.WriteAscii("] >>"u8);
    }

    /// <summary>Appends a deterministic description of a link to the document digest.</summary>
    /// <param name="pageIndex">The zero-based page index the link belongs to.</param>
    /// <param name="link">The link.</param>
    private void AppendLinkHash(int pageIndex, LinkRecord link)
    {
        if (hash is null)
        {
            return;
        }

        var target = link.Target;
        var hasArea = target.HasArea;
        double? left = hasArea ? target.AreaLeft : null;
        double? bottom = hasArea ? target.AreaBottom : null;
        double? right = hasArea ? target.AreaRight : null;
        double? top = hasArea ? target.AreaTop : null;
        int? page = target.IsPage ? target.PageNumber : null;
        var description = string.Create(
            CultureInfo.InvariantCulture,
            $"|link|{pageIndex}|{link.Left:R}|{link.Bottom:R}|{link.Right:R}|{link.Top:R}|{target.Uri}|{page}|{left:R}|{bottom:R}|{right:R}|{top:R}");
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

}
