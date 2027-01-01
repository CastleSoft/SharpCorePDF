using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure;

// The bounded outline of a streaming document: headings and bookmarks are collected as pages are
// drawn and written at completion, after the page object numbers and offsets are known.
public sealed partial class PdfStreamingDocumentWriter
{
    private readonly List<StreamingBookmark> bookmarks = [];

    /// <summary>One bookmark collected while streaming.</summary>
    /// <param name="Title">The title of the bookmark.</param>
    /// <param name="Destination">Where it points, or <see langword="null"/>.</param>
    /// <param name="IsOpen">Whether a viewer shows its children.</param>
    /// <param name="Level">Its zero-based nesting level.</param>
    private sealed record StreamingBookmark(string Title, PdfDestination? Destination, bool IsOpen, int Level);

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
        var flattened = new List<StreamingBookmark>();
        var count = 0;
        FlattenOutline(outline, 0, flattened, ref count);
        bookmarks.Clear();
        bookmarks.AddRange(flattened);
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
        var flattened = new List<StreamingBookmark>();
        var count = bookmarks.Count;
        FlattenOutline([item], 0, flattened, ref count);
        bookmarks.AddRange(flattened);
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
        var lastLevel = bookmarks.Count == 0 ? -1 : bookmarks[^1].Level;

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

        bookmarks.Add(new StreamingBookmark(title, destination, isOpen, level));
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
        List<StreamingBookmark> target,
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

            target.Add(new StreamingBookmark(item.Title, item.Destination, item.IsOpen, level));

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

    /// <summary>Rebuilds the nested bookmark tree from the flattened records.</summary>
    /// <returns>The top-level bookmarks, with their children.</returns>
    private PdfOutlineItem[] BuildOutlineTree()
    {
        if (bookmarks.Count == 0)
        {
            return [];
        }

        var roots = new List<OutlineNode>();
        var stack = new List<OutlineNode>();

        foreach (var bookmark in bookmarks)
        {
            while (stack.Count > bookmark.Level)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            var node = new OutlineNode(bookmark);

            if (stack.Count == 0)
            {
                roots.Add(node);
            }
            else
            {
                stack[^1].Children.Add(node);
            }

            stack.Add(node);
        }

        return [.. roots.Select(ToOutlineItem)];

        static PdfOutlineItem ToOutlineItem(OutlineNode node) => new()
        {
            Title = node.Bookmark.Title,
            Destination = node.Bookmark.Destination,
            IsOpen = node.Bookmark.IsOpen,
            Children = node.Children.Count == 0 ? [] : [.. node.Children.Select(ToOutlineItem)],
        };
    }

    /// <summary>Validates the feature destinations and returns the outline tree to write.</summary>
    /// <returns>The top-level bookmarks, empty when the document has no outline.</returns>
    private PdfOutlineItem[] ValidateReportFeatures()
    {
        ValidateLinkPages();
        var tree = BuildOutlineTree();

        if (tree.Length > 0)
        {
            PdfOutlineWriter.ValidateDestinations(tree, pageNumbers);
        }

        return tree;
    }

    /// <summary>Queues the outline objects for writing at completion.</summary>
    /// <param name="tree">The validated bookmark tree.</param>
    /// <returns>The object number of the outline root, or <see langword="null"/> when there is no outline.</returns>
    private int? QueueOutlineObjects(PdfOutlineItem[] tree)
    {
        if (tree.Length == 0)
        {
            return null;
        }

        return PdfOutlineWriter.Write(sink, tree, pageNumbers, hash);
    }

    /// <summary>One node of the bookmark tree while it is rebuilt for writing.</summary>
    /// <param name="bookmark">The bookmark the node carries.</param>
    private sealed class OutlineNode(StreamingBookmark bookmark)
    {
        /// <summary>Gets the bookmark.</summary>
        public StreamingBookmark Bookmark { get; } = bookmark;

        /// <summary>Gets the children of the bookmark.</summary>
        public List<OutlineNode> Children { get; } = [];
    }
}
