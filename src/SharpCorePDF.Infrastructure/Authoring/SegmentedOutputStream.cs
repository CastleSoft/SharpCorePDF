namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Collects written bytes in segments so a document can be materialized once into an exact array.</summary>
internal sealed class SegmentedOutputStream : Stream
{
    private const int SegmentSize = 64 * 1024;
    private readonly List<byte[]> segments = [];
    private readonly List<int> lengths = [];
    private long length;
    private int currentLength;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => length;

    public override long Position
    {
        get => length;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            if (segments.Count == 0 || currentLength == SegmentSize)
            {
                segments.Add(new byte[SegmentSize]);
                lengths.Add(0);
                currentLength = 0;
            }

            var remaining = SegmentSize - currentLength;
            var take = Math.Min(remaining, buffer.Length);
            buffer[..take].CopyTo(segments[^1].AsSpan(currentLength));
            currentLength += take;
            lengths[^1] = currentLength;
            length += take;
            buffer = buffer[take..];
        }
    }

    /// <summary>Writes the collected segments to a destination without materializing one full array.</summary>
    /// <param name="destination">The stream that receives the bytes.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    public async Task WriteToAsync(Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        for (var index = 0; index < segments.Count; index++)
        {
            await destination
                .WriteAsync(segments[index].AsMemory(0, lengths[index]), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Copies the collected bytes into one exact array.</summary>
    public byte[] ToArray()
    {
        var result = new byte[length];
        var offset = 0;

        for (var index = 0; index < segments.Count; index++)
        {
            var count = lengths[index];
            segments[index].AsSpan(0, count).CopyTo(result.AsSpan(offset));
            offset += count;
        }

        return result;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            segments.Clear();
            lengths.Clear();
            length = 0;
            currentLength = 0;
        }

        base.Dispose(disposing);
    }
}
