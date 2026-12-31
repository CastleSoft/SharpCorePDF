namespace SharpCorePDF.Domain.Exceptions;

/// <summary>
/// Thrown when a read stops because it reached a configured budget or deadline.
/// </summary>
/// <remarks>
/// A limit is not a claim that the document is malformed: the same document reads when the caller raises
/// <c>PdfEngineOptions.MaxSeekReadBytes</c> or <c>PdfEngineOptions.SeekReadTimeout</c>. A caller that
/// cancels through its own <see cref="CancellationToken"/> receives <see cref="OperationCanceledException"/>.
/// </remarks>
public sealed class PdfReadLimitException : PdfException
{
    /// <summary>Initializes a new instance of the <see cref="PdfReadLimitException"/> class.</summary>
    /// <param name="sourceName">The display name of the source that passed the limit.</param>
    /// <param name="detail">Which limit was reached and how it is configured.</param>
    public PdfReadLimitException(string sourceName, string detail)
        : base($"'{sourceName}' exceeded a read limit: {detail}")
    {
        SourceName = sourceName;
        Detail = detail;
    }

    /// <summary>Gets the display name of the source.</summary>
    public string SourceName { get; }

    /// <summary>Gets the limit that was reached and how to change it.</summary>
    public string Detail { get; }
}
