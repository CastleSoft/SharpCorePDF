using SharpCorePDF.Domain.ReadModels;

namespace SharpCorePDF.Application.Ports;

/// <summary>
/// Reads the structure of a PDF document from a stream. Implemented by the PDF engine.
/// </summary>
/// <remarks>
/// Kept deliberately narrow: the merging use case needs the version, the page count, the page
/// descriptions and the document level features, and nothing else.
/// </remarks>
public interface IPdfDocumentReader
{
    /// <summary>
    /// Gets a value indicating whether a merge or edit should hand this reader the source stream instead
    /// of the materialised bytes when the stream can seek.
    /// </summary>
    /// <remarks>
    /// The default is <see langword="false"/>, which keeps the materialised-bytes contract of
    /// <see cref="IPdfDocumentBytesReader"/>. A reader that implements the seek-based path overrides this
    /// so the application service does not materialise a document before the engine reads it.
    /// </remarks>
    bool PrefersSeekBasedRead => false;

    /// <summary>Reads the structure of a document.</summary>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="content">A readable stream positioned at the start of the document.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>What the document contains.</returns>
    Task<PdfDocumentInfo> ReadAsync(
        string sourceName,
        Stream content,
        string? password = null,
        CancellationToken cancellationToken = default);
}
