namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// The asynchronous, bounded destination of a streaming document: tracks the logical offset and writes
/// through the caller's stream without ever buffering the document.
/// </summary>
internal sealed class StreamingPdfOutput
{
    private readonly Stream destination;
    private readonly int bufferSize;

    /// <summary>Initializes a new instance of the <see cref="StreamingPdfOutput"/> class.</summary>
    /// <param name="destination">The caller's writable stream.</param>
    /// <param name="bufferSize">The largest slice sent to the destination in one write.</param>
    public StreamingPdfOutput(Stream destination, int bufferSize)
    {
        this.destination = destination;
        this.bufferSize = bufferSize;
    }

    /// <summary>Gets the number of bytes handed to the destination so far.</summary>
    public long Length { get; private set; }

    /// <summary>Writes bytes, awaiting the destination so backpressure reaches the caller.</summary>
    /// <param name="data">The bytes to write.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>A task that completes when the destination accepted the bytes.</returns>
    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (data.IsEmpty)
        {
            return;
        }

        await destination.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        Length += data.Length;
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Writes bytes in slices no larger than the configured buffer size.</summary>
    /// <param name="data">The bytes to write.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>A task that completes when every slice was accepted.</returns>
    public async Task WriteChunkedAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        while (!data.IsEmpty)
        {
            var length = Math.Min(bufferSize, data.Length);
            await WriteAsync(data[..length], cancellationToken).ConfigureAwait(false);
            data = data[length..];
        }
    }

    /// <summary>Flushes the destination.</summary>
    /// <param name="cancellationToken">A token to cancel the flush.</param>
    /// <returns>A task that completes when the destination is flushed.</returns>
    public Task FlushAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return destination.FlushAsync(cancellationToken);
    }

    /// <summary>Disposes the destination stream when the writer owns it.</summary>
    /// <returns>A task that completes when the destination is disposed.</returns>
    public ValueTask DisposeDestinationAsync() => destination.DisposeAsync();
}
