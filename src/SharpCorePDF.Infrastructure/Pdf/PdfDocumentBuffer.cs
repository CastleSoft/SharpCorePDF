using System.Buffers;
using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The bytes the parser reads, either as the caller's contiguous array or as a bounded page cache over
/// positioned reads.
/// </summary>
/// <remarks>
/// The contiguous mode is the path every caller gets by default and is a direct array view. The seek
/// mode keeps at most the configured cache worth of 64 KiB pages alive and reads a page from the stream
/// only when the parser asks for a byte inside it. The cache bounds managed memory independently of the
/// file size; the positioned reads themselves are limited by <see cref="PdfSeekSource"/>.
/// </remarks>
internal sealed class PdfDocumentBuffer : IDisposable
{
    /// <summary>The size of one cached page in the seek-based mode.</summary>
    public const int PageSize = 64 * 1024;

    private readonly byte[]? owned;
    private readonly PdfSeekSource? seek;
    private readonly int length;
    private readonly int pageCapacity;
    private readonly Dictionary<int, CacheEntry> pages = [];
    private readonly LinkedList<int> lru = [];
    private bool disposed;

    /// <summary>Initializes a buffer over a contiguous array.</summary>
    /// <param name="data">The document bytes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
    public PdfDocumentBuffer(byte[] data)
    {
        owned = data ?? throw new ArgumentNullException(nameof(data));
        length = data.Length;
        pageCapacity = 0;
    }

    /// <summary>Initializes a bounded page cache over a seek-based source.</summary>
    /// <param name="seek">The positioned-read source.</param>
    /// <param name="cacheBytes">The largest number of bytes the page cache may hold.</param>
    /// <exception cref="ArgumentNullException"><paramref name="seek"/> is <see langword="null"/>.</exception>
    public PdfDocumentBuffer(PdfSeekSource seek, int cacheBytes)
    {
        this.seek = seek ?? throw new ArgumentNullException(nameof(seek));
        length = checked((int)seek.Length);
        pageCapacity = Math.Max(1, cacheBytes / PageSize);
    }

    /// <summary>Gets a value indicating whether bytes are read through positioned reads.</summary>
    public bool IsSeekBased => seek is not null;

    /// <summary>Gets the length of the document.</summary>
    public int Length => length;

    /// <summary>Gets the underlying array in contiguous mode, or <see langword="null"/> in seek mode.</summary>
    public byte[]? OwnedArray => owned;

    /// <summary>Reads one byte.</summary>
    /// <param name="index">The zero-based offset.</param>
    /// <returns>The byte at the offset.</returns>
    public byte GetByte(int index)
    {
        if ((uint)index >= (uint)length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return owned is not null ? owned[index] : PageForOffset(index)[index % PageSize];
    }

    /// <summary>Gets a contiguous view of a range, copying only when the range crosses a page.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>The bytes of the range.</returns>
    public ReadOnlySpan<byte> GetSpan(int start, int count)
    {
        ValidateRange(start, count);

        if (owned is not null)
        {
            return owned.AsSpan(start, count);
        }

        var pageOffset = start % PageSize;
        var page = PageForOffset(start);

        if (pageOffset + count <= page.Length)
        {
            return page.Slice(pageOffset, count);
        }

        var copy = new byte[count];
        CopyTo(start, copy);
        return copy;
    }

    /// <summary>Reads a range into memory, materialising it in seek mode.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>The bytes of the range.</returns>
    public ReadOnlyMemory<byte> GetMemory(int start, int count)
    {
        ValidateRange(start, count);

        if (owned is not null)
        {
            return owned.AsMemory(start, count);
        }

        var copy = new byte[count];
        CopyTo(start, copy);
        return copy;
    }

    /// <summary>Defers materialising a range until the returned callback is called.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>A callback that reads the range.</returns>
    public Func<ReadOnlyMemory<byte>> DeferMemory(int start, int count) => () => GetMemory(start, count);

    /// <summary>Copies a range into a destination.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="destination">The buffer to fill.</param>
    public void CopyTo(int start, Span<byte> destination)
    {
        ValidateRange(start, destination.Length);

        if (owned is not null)
        {
            owned.AsSpan(start, destination.Length).CopyTo(destination);
            return;
        }

        var position = start;
        var remaining = destination.Length;

        while (remaining > 0)
        {
            var page = PageForOffset(position);
            var pageOffset = position % PageSize;
            var take = Math.Min(remaining, page.Length - pageOffset);

            page.Slice(pageOffset, take).CopyTo(destination[..take]);
            destination = destination[take..];
            position += take;
            remaining -= take;
        }
    }

    /// <summary>Copies the whole document into a destination stream without materialising it as one array.</summary>
    /// <param name="destination">The stream to write to.</param>
    /// <remarks>
    /// A contiguous buffer writes its array directly. A seek-based buffer streams through a pooled 64 KiB
    /// scratch block and its bounded page cache, so copying a large prior revision for an incremental
    /// update does not allocate the document size.
    /// </remarks>
    public void CopyTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ValidateRange(0, length);

        if (owned is not null)
        {
            destination.Write(owned, 0, length);
            return;
        }

        var scratch = ArrayPool<byte>.Shared.Rent(PageSize);

        try
        {
            var offset = 0;

            while (offset < length)
            {
                var take = Math.Min(scratch.Length, length - offset);
                CopyTo(offset, scratch.AsSpan(0, take));
                destination.Write(scratch, 0, take);
                offset += take;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    /// <summary>Finds a byte pattern in a range.</summary>
    /// <param name="pattern">The pattern to find.</param>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes to search.</param>
    /// <returns>The offset of the first match, or -1.</returns>
    public int IndexOf(ReadOnlySpan<byte> pattern, int start, int count)
    {
        ValidateRange(start, count);

        if (pattern.IsEmpty)
        {
            return start;
        }

        if (owned is not null)
        {
            var found = owned.AsSpan(start, count).IndexOf(pattern);
            return found < 0 ? -1 : start + found;
        }

        return SearchChunks(pattern, start, count, forward: true);
    }

    /// <summary>Finds the last occurrence of a byte pattern in a range.</summary>
    /// <param name="pattern">The pattern to find.</param>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes to search.</param>
    /// <returns>The offset of the last match, or -1.</returns>
    public int LastIndexOf(ReadOnlySpan<byte> pattern, int start, int count)
    {
        ValidateRange(start, count);

        if (pattern.IsEmpty)
        {
            return start + count;
        }

        if (owned is not null)
        {
            var found = owned.AsSpan(start, count).LastIndexOf(pattern);
            return found < 0 ? -1 : start + found;
        }

        return SearchChunks(pattern, start, count, forward: false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;

        foreach (var entry in pages.Values)
        {
            ArrayPool<byte>.Shared.Return(entry.Buffer);
        }

        pages.Clear();
        lru.Clear();
    }

    private ReadOnlySpan<byte> PageForOffset(int index)
    {
        var pageIndex = index / PageSize;
        var pageStart = pageIndex * PageSize;
        var pageLength = Math.Min(PageSize, length - pageStart);

        if (pages.TryGetValue(pageIndex, out var existing))
        {
            lru.Remove(existing.Node);
            lru.AddFirst(existing.Node);
            return existing.Buffer.AsSpan(0, pageLength);
        }

        if (pages.Count >= pageCapacity)
        {
            var oldest = lru.Last!;
            var evicted = pages[oldest.Value];
            lru.RemoveLast();
            pages.Remove(oldest.Value);
            ArrayPool<byte>.Shared.Return(evicted.Buffer);
        }

        var buffer = ArrayPool<byte>.Shared.Rent(PageSize);
        seek!.Read(pageStart, buffer.AsSpan(0, pageLength));

        var node = lru.AddFirst(pageIndex);
        pages[pageIndex] = new CacheEntry(buffer, node);
        return buffer.AsSpan(0, pageLength);
    }

    private int SearchChunks(ReadOnlySpan<byte> pattern, int start, int count, bool forward)
    {
        const int ChunkSize = 32 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSize + pattern.Length);
        try
        {
            return forward
                ? SearchForward(pattern, start, count, buffer, ChunkSize)
                : SearchBackward(pattern, start, count, buffer, ChunkSize);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private int SearchForward(ReadOnlySpan<byte> pattern, int start, int count, byte[] buffer, int chunkSize)
    {
        var end = start + count;
        var position = start;
        var overlap = pattern.Length - 1;

        while (position < end)
        {
            var take = Math.Min(chunkSize, end - position);
            CopyTo(position, buffer.AsSpan(0, take));

            var found = buffer.AsSpan(0, take).IndexOf(pattern);

            if (found >= 0)
            {
                return position + found;
            }

            if (position + take >= end)
            {
                break;
            }

            var next = position + take - overlap;
            position = next > position ? next : position + 1;
        }

        return -1;
    }

    private int SearchBackward(ReadOnlySpan<byte> pattern, int start, int count, byte[] buffer, int chunkSize)
    {
        var position = start + count;
        var overlap = pattern.Length - 1;

        while (position > start)
        {
            var take = Math.Min(chunkSize, position - start);
            var chunkStart = position - take;
            CopyTo(chunkStart, buffer.AsSpan(0, take));

            var found = buffer.AsSpan(0, take).LastIndexOf(pattern);

            if (found >= 0)
            {
                return chunkStart + found;
            }

            var next = chunkStart + overlap;
            position = next < position ? next : position - 1;
        }

        return -1;
    }

    private void ValidateRange(int start, int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        if (start < 0 || count < 0 || start > length - count)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"The range {start}+{count} lies outside the document of {length} byte(s).");
        }
    }

    private sealed class CacheEntry(byte[] buffer, LinkedListNode<int> node)
    {
        public byte[] Buffer { get; } = buffer;

        public LinkedListNode<int> Node { get; } = node;
    }
}
