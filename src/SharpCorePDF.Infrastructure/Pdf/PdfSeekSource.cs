using System.Diagnostics;
using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Positioned reads over a seekable stream, bounded by a byte budget, a wall-clock deadline and a
/// cancellation token.
/// </summary>
/// <remarks>
/// Every read seeks the caller's stream directly instead of buffering it, so a document is never
/// materialised as a whole. Each read checks the token before touching the stream, the byte budget
/// before a read starts and the deadline before and after each chunk, so cancellation and limits apply
/// to the positioned reads themselves and not only at the outer API.
/// </remarks>
internal sealed class PdfSeekSource
{
    private readonly Stream stream;
    private readonly long origin;
    private readonly long length;
    private readonly string sourceName;
    private readonly long maxBytes;
    private readonly CancellationToken cancellationToken;
    private readonly long started;
    private readonly long timeoutTicks;
    private readonly long timeoutMilliseconds;
    private long bytesRead;

    /// <summary>Initializes a new instance over a stream positioned at the start of the document.</summary>
    /// <param name="stream">The seekable stream; it stays owned by the caller and is not disposed here.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="options">The engine options that carry the cache, budget and deadline limits.</param>
    /// <param name="cancellationToken">The token that cancels a positioned read.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The stream cannot report its length or seek.</exception>
    public PdfSeekSource(
        Stream stream,
        string sourceName,
        PdfEngineOptions options,
        CancellationToken cancellationToken)
    {
        this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
        this.sourceName = sourceName;
        this.cancellationToken = cancellationToken;
        ArgumentNullException.ThrowIfNull(options);

        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new NotSupportedException("The stream must be readable and seekable.");
        }

        origin = stream.Position;
        length = stream.Length - origin;

        if (length < 0)
        {
            throw new NotSupportedException("The stream length is smaller than its current position.");
        }

        if (length > int.MaxValue)
        {
            throw new PdfUnsupportedFeatureException(
                sourceName,
                "seek-based read",
                $"the document is {length} bytes long, which is past the {int.MaxValue} byte offset range the parser addresses.");
        }

        maxBytes = options.MaxSeekReadBytes;
        started = Stopwatch.GetTimestamp();
        timeoutMilliseconds = (long)options.SeekReadTimeout.TotalMilliseconds;
        timeoutTicks = options.SeekReadTimeout <= TimeSpan.Zero
            ? 0
            : (long)(options.SeekReadTimeout.TotalSeconds * Stopwatch.Frequency);
        timeoutMilliseconds = options.SeekReadTimeout <= TimeSpan.Zero
            ? 0
            : (long)Math.Ceiling(options.SeekReadTimeout.TotalMilliseconds);
    }

    /// <summary>Gets the number of bytes the document occupies from its starting position.</summary>
    public long Length => length;

    /// <summary>Gets the number of bytes read from the stream so far.</summary>
    public long BytesRead => Volatile.Read(ref bytesRead);

    /// <summary>Reads exactly <paramref name="destination"/>.Length bytes at an offset.</summary>
    /// <param name="offset">The zero-based offset from the start of the document.</param>
    /// <param name="destination">The buffer to fill.</param>
    /// <exception cref="PdfSourceFormatException">The range lies outside the document.</exception>
    /// <exception cref="PdfReadLimitException">The byte budget or the deadline was reached.</exception>
    /// <exception cref="OperationCanceledException">The cancellation token was cancelled.</exception>
    public void Read(long offset, Span<byte> destination)
    {
        if (offset < 0 || offset > length || destination.Length > length - offset)
        {
            throw new PdfSourceFormatException(
                sourceName,
                $"the document ends at byte {length}, so the {destination.Length} byte(s) at offset {offset} cannot be read.");
        }

        if (destination.Length == 0)
        {
            return;
        }

        CheckLimits(destination.Length);

        var total = 0;

        try
        {
            stream.Seek(origin + offset, SeekOrigin.Begin);

            while (total < destination.Length)
            {
                CheckLimits(0);

                var read = stream.Read(destination[total..]);

                if (read == 0)
                {
                    throw new PdfSourceFormatException(
                        sourceName,
                        $"the document ended unexpectedly at byte {offset + total} while {destination.Length} bytes were expected.");
                }

                total += read;
                Interlocked.Add(ref bytesRead, read);
            }

            CheckLimits(0);
        }
        catch (IOException exception)
        {
            throw new PdfSourceFormatException(sourceName, $"the document could not be read at offset {offset}.", exception);
        }
        catch (NotSupportedException exception)
        {
            throw new PdfSourceFormatException(sourceName, $"the document could not be sought at offset {offset}.", exception);
        }
    }

    private void CheckLimits(int requested)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (timeoutTicks > 0 && Stopwatch.GetTimestamp() - started > timeoutTicks)
        {
            throw PdfLimitInfo.Attach(
                new PdfReadLimitException(
                    sourceName,
                    $"the seek-based read took longer than {sourceName}'s SeekReadTimeout; raise PdfEngineOptions.SeekReadTimeout or read the document through the full-read path."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.SeekReadTimeout,
                    Stage = PdfLimitStages.ReadSeek,
                    Operation = "read positioned range",
                    SourceName = sourceName,
                    ActualValue = (long)Math.Ceiling(Stopwatch.GetElapsedTime(started).TotalMilliseconds),
                    ConfiguredLimit = timeoutMilliseconds > 0 ? timeoutMilliseconds : null,
                    Unit = "milliseconds",
                    Remedy = "Raise PdfEngineOptions.SeekReadTimeout or read the document through the full-read path.",
                });
        }

        if (requested > 0 && BytesRead + requested > maxBytes)
        {
            throw PdfLimitInfo.Attach(
                new PdfReadLimitException(
                    sourceName,
                    $"the seek-based read asked for more than {maxBytes} byte(s) of positioned reads; raise PdfEngineOptions.MaxSeekReadBytes or read the document through the full-read path."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxSeekReadBytes,
                    Stage = PdfLimitStages.ReadSeek,
                    Operation = "read positioned range",
                    SourceName = sourceName,
                    ActualValue = BytesRead + requested,
                    ConfiguredLimit = maxBytes,
                    Unit = "bytes",
                    Remedy = "Raise PdfEngineOptions.MaxSeekReadBytes or read the document through the full-read path.",
                });
        }
    }
}
