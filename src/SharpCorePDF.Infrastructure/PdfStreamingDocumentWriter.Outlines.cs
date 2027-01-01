using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure;

// The bounded outline of a streaming document: headings and bookmarks are collected as compact
// records as pages are drawn and written directly at completion, after the page object numbers and
// offsets are known.
public sealed partial class PdfStreamingDocumentWriter
{
    private ChunkedList<BookmarkRecord> bookmarks = new();

    /// <summary>Sets the bookmark tree of the document.</summary>
    /// <param name="outline">The top level bookmarks, in the order a reader shows them.</param>
    /// <returns>This writer, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outline"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A bookmark is null, has no title, or states no child list.</exception>
    /// <exception cref="InvalidOperationException">The writer is not active, the outline contains more bookmarks than <see cref="PdfStreamingWriterOptions.MaxOutlines"/>, or nests deeper than <see cref="PdfStreamingWriterOptions.MaxOutlineDepth"/>.</exception>
    /// <remarks>
    /// Page numbers are checked when the document completes, because pages can be added after the outline
    /// is stated; a bookmark that names a page the document does not have is refused there rather than
    /// written dangling. This replaces any outline previously stated or collected on the writer.
    /// </remarks>
    public PdfStreamingDocumentWriter WithOutline(IReadOnlyList<PdfOutlineItem> outline)
    {
        ArgumentNullException.ThrowIfNull(outline);
        EnsureActiveState();
        var flattened = new ChunkedList<BookmarkRecord>();
        var count = 0;
        FlattenOutline(outline, 0, flattened, ref count);
        bookmarks = flattened;
        return this;
    }

    /// <summary>Appends one top-level bookmark, with its children, to the outline being collected.</summary>
    /// <param name="item">The bookmark to append.</param>
    /// <returns>This writer, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The bookmark or a child is null, has no title, or states no child list.</exception>
    /// <exception cref="InvalidOperationException">The writer is not active or a limit of <see cref="PdfStreamingWriterOptions"/> is reached.</exception>
    public PdfStreamingDocumentWriter AddOutlineItem(PdfOutlineItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        EnsureActiveState();
        var flattened = new ChunkedList<BookmarkRecord>();
        var count = bookmarks.Count;
        FlattenOutline([item], 0, flattened, ref count);
        bookmarks.AddAll(flattened);
        return this;
    }

    /// <summary>Adds one bookmark by nesting level to the outline being collected.</summary>
    /// <param name="title">The title of the bookmark.</param>
    /// <param name="destination">Where the bookmark points, or <see langword="null"/>.</param>
    /// <param name="level">
    /// The zero-based nesting level: zero is a top-level bookmark and one is a child of the previous
    /// top-level bookmark. A level may at most be one deeper than the previous bookmark's level.
    /// </param>
    /// <param name="isOpen">Whether a viewer shows the children of the bookmark.</param>
    /// <returns>This writer, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="title"/> is empty or whitespace, or <paramref name="level"/> skips a parent level.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The writer is not active or a limit of <see cref="PdfStreamingWriterOptions"/> is reached.</exception>
    public PdfStreamingDocumentWriter AddBookmark(
        string title,
        PdfDestination? destination = null,
        int level = 0,
        bool isOpen = true)
    {
        ArgumentNullException.ThrowIfNull(title);
        EnsureActiveState();

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("A bookmark needs a title.", nameof(title));
        }

        if (level < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "A bookmark level cannot be negative.");
        }

        CheckOutlineDepth(level);
        var lastLevel = bookmarks.Count == 0 ? -1 : bookmarks[bookmarks.Count - 1].Level;

        if (level > lastLevel + 1)
        {
            throw new ArgumentException(
                $"The bookmark level {level} skips a parent level after level {lastLevel}.",
                nameof(level));
        }

        if (bookmarks.Count >= options.MaxOutlines)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document has reached the limit of {options.MaxOutlines} bookmark(s) set by PdfStreamingWriterOptions.MaxOutlines."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxOutlines,
                    Stage = PdfLimitStages.StreamingWrite,
                    Operation = "add bookmark",
                    ActualValue = bookmarks.Count + 1L,
                    ConfiguredLimit = options.MaxOutlines,
                    Unit = "bookmarks",
                    Remedy = "Raise PdfStreamingWriterOptions.MaxOutlines or write fewer bookmarks.",
                });
        }

        bookmarks.Add(new BookmarkRecord(title, OutlineTargetRecord.From(destination), level, isOpen));
        return this;
    }

    /// <summary>Flattens a bookmark tree into ordered records, checking the structure and the limits.</summary>
    /// <param name="items">The bookmarks at one level.</param>
    /// <param name="level">The zero-based level of <paramref name="items"/>.</param>
    /// <param name="target">The list receiving the flattened records.</param>
    /// <param name="count">The total number of bookmarks collected so far, including the existing ones.</param>
    private void FlattenOutline(
        IReadOnlyList<PdfOutlineItem> items,
        int level,
        ChunkedList<BookmarkRecord> target,
        ref int count)
    {
        CheckOutlineDepth(level);

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];

            if (item is null)
            {
                throw new ArgumentException($"The bookmark at position {index} is null.", nameof(items));
            }

            if (string.IsNullOrWhiteSpace(item.Title))
            {
                throw new ArgumentException(
                    $"The bookmark at position {index} has no title, and a bookmark without one cannot be shown.",
                    nameof(items));
            }

            if (item.Children is null)
            {
                throw new ArgumentException(
                    $"The bookmark '{item.Title}' states no child list; use an empty one when it has no children.",
                    nameof(items));
            }

            count++;

            if (count > options.MaxOutlines)
            {
                throw PdfLimitInfo.Attach(
                    new InvalidOperationException(
                        $"The document has reached the limit of {options.MaxOutlines} bookmark(s) set by PdfStreamingWriterOptions.MaxOutlines."),
                    new PdfLimitInfo
                    {
                        LimitName = PdfLimitNames.MaxOutlines,
                        Stage = PdfLimitStages.StreamingWrite,
                        Operation = "set outline",
                        ActualValue = count,
                        ConfiguredLimit = options.MaxOutlines,
                        Unit = "bookmarks",
                        Remedy = "Raise PdfStreamingWriterOptions.MaxOutlines or write fewer bookmarks.",
                    });
            }

            target.Add(new BookmarkRecord(item.Title, OutlineTargetRecord.From(item.Destination), level, item.IsOpen));

            if (item.Children.Count > 0)
            {
                FlattenOutline(item.Children, level + 1, target, ref count);
            }
        }
    }

    /// <summary>Refuses a bookmark level at or beyond the configured depth.</summary>
    /// <param name="level">The zero-based level of the bookmark.</param>
    private void CheckOutlineDepth(int level)
    {
        if (level >= options.MaxOutlineDepth)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The outline is nested deeper than the limit of {options.MaxOutlineDepth} level(s) set by PdfStreamingWriterOptions.MaxOutlineDepth."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxOutlineDepth,
                    Stage = PdfLimitStages.StreamingWrite,
                    Operation = "set outline",
                    ActualValue = level + 1L,
                    ConfiguredLimit = options.MaxOutlineDepth,
                    Unit = "levels",
                    Remedy = "Raise PdfStreamingWriterOptions.MaxOutlineDepth or flatten the outline.",
                });
        }
    }

    /// <summary>Validates link and outline destinations against the completed page count.</summary>
    private void ValidateReportFeatures()
    {
        ValidateLinkPages();
        ValidateOutlineDestinations();
    }

    /// <summary>Checks the destinations of every bookmark in document order.</summary>
    private void ValidateOutlineDestinations()
    {
        for (var index = 0; index < bookmarks.Count; index++)
        {
            ValidateOutlineDestination(bookmarks[index]);
        }
    }

    private void ValidateOutlineDestination(in BookmarkRecord item)
    {
        var target = item.Target;

        switch (target.Kind)
        {
            case OutlineTargetKind.File:
                throw new PdfUnsupportedFeatureException(
                    "an external file destination",
                    $"the bookmark '{item.Title}' points at the file '{target.Text}'. A bookmark of an authored document points at one of its pages or at a URL.");

            case OutlineTargetKind.Named:
                throw new PdfUnsupportedFeatureException(
                    "a named destination",
                    $"the bookmark '{item.Title}' points at the name '{target.Text}', and an authored document writes no name tree to resolve it against.");

            case OutlineTargetKind.PageFit:
            case OutlineTargetKind.PageXyz:
                if (target.PageNumber < 1 || target.PageNumber > pageNumbers.Count)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(item),
                        target.PageNumber,
                        $"The bookmark '{item.Title}' points at page {target.PageNumber}, but the document has {pageNumbers.Count} page(s).");
                }

                break;
        }
    }
}
