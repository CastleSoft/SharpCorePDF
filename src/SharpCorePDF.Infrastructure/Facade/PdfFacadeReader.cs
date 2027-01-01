using SharpCorePDF.Application.Ports;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.Facade;

/// <summary>
/// Wraps the engine reader with the facade's cumulative page and input-size limits so an oversized merge
/// is refused while the sources are being read, before a destination is written.
/// </summary>
internal sealed class PdfFacadeReader : IPdfDocumentReader, IPdfDocumentBytesReader
{
    private readonly PdfDocumentReader inner;
    private readonly int maxPages;
    private readonly long maxBytes;
    private long totalPages;
    private long totalBytes;

    /// <summary>Initializes the wrapper around a reader with the given engine options.</summary>
    /// <param name="options">The engine options.</param>
    /// <param name="maxPages">The largest cumulative page count; zero or less removes the limit.</param>
    /// <param name="maxBytes">The largest cumulative input size in bytes; zero or less removes the limit.</param>
    public PdfFacadeReader(PdfEngineOptions options, int maxPages, long maxBytes)
    {
        inner = new PdfDocumentReader(options);
        this.maxPages = maxPages;
        this.maxBytes = maxBytes;
    }

    /// <inheritdoc />
    public bool PrefersSeekBasedRead => inner.PrefersSeekBasedRead;

    /// <inheritdoc />
    public async Task<PdfDocumentInfo> ReadAsync(
        string sourceName,
        Stream content,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        var info = await inner.ReadAsync(sourceName, content, password, cancellationToken).ConfigureAwait(false);
        Account(info);
        return info;
    }

    /// <inheritdoc />
    public async Task<PdfDocumentBytes> ReadWithBytesAsync(
        string sourceName,
        Stream content,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        var result = await inner.ReadWithBytesAsync(sourceName, content, password, cancellationToken).ConfigureAwait(false);
        Account(result.Info);
        return result;
    }

    private void Account(PdfDocumentInfo info)
    {
        totalPages += info.PageCount;

        if (maxPages > 0 && totalPages > maxPages)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The input documents contain more than the PdfFacadeOptions.MaxTotalPages limit of {maxPages} page(s)."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxTotalPages,
                    Stage = PdfLimitStages.Facade,
                    Operation = "merge sources",
                    ActualValue = totalPages,
                    ConfiguredLimit = maxPages,
                    Unit = "pages",
                    Remedy = "Raise PdfFacadeOptions.MaxTotalPages or split the merge.",
                });
        }

        totalBytes += info.SourceLengthBytes ?? 0L;

        if (maxBytes > 0 && totalBytes > maxBytes)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The input documents exceed the PdfFacadeOptions.MaxTotalInputBytes limit of {maxBytes} byte(s)."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxTotalInputBytes,
                    Stage = PdfLimitStages.Facade,
                    Operation = "merge sources",
                    ActualValue = totalBytes,
                    ConfiguredLimit = maxBytes,
                    Unit = "bytes",
                    Remedy = "Raise PdfFacadeOptions.MaxTotalInputBytes or split the merge.",
                });
        }
    }
}
