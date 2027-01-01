using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Opens a <see cref="PdfFileReader"/> through the seek-based path when the caller opted in and the
/// stream can seek, and otherwise through the contiguous byte-array path.
/// </summary>
internal static class PdfDocumentOpener
{
    /// <summary>Opens a document from a stream.</summary>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="content">The stream positioned at the start of the document; it is not disposed.</param>
    /// <param name="options">The engine options.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <param name="allowSeekBasedRead">
    /// Whether this operation may use the seek-based path; an incremental edit or a PDF/A analysis needs
    /// the contiguous bytes and passes <see langword="false"/>.
    /// </param>
    /// <returns>The opened document.</returns>
    public static async Task<PdfFileReader> OpenAsync(
        string sourceName,
        Stream content,
        PdfEngineOptions options,
        string? password,
        CancellationToken cancellationToken,
        bool allowSeekBasedRead = true)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);

        long origin = 0;
        long length = 0;
        var canSeek = content.CanSeek && TryGetLength(content, out origin, out length);
        var forcedSeek = allowSeekBasedRead && canSeek && options.UseSeekBasedRead;
        var automaticSeek = !forcedSeek
            && allowSeekBasedRead
            && canSeek
            && options.UseAutomaticSeekBasedRead
            && length >= options.AutomaticSeekBasedReadThresholdBytes;

        if (forcedSeek || automaticSeek)
        {
            PdfDocumentBuffer? buffer = null;

            try
            {
                var source = new PdfSeekSource(content, sourceName, options, cancellationToken);
                buffer = new PdfDocumentBuffer(source, options.SeekCacheBytes);
                return new PdfFileReader(buffer, sourceName, options, password);
            }
            catch (PdfSourceFormatException exception)
                when (exception.Detail.StartsWith(PdfCrossReferenceReader.SeekRecoveryRequiredDetail, StringComparison.Ordinal))
            {
                buffer?.Dispose();

                if (length > options.MaxSourceBytes)
                {
                    throw PdfLimitInfo.Attach(
                        new PdfSourceFormatException(
                            sourceName,
                            $"{exception.Detail} The fallback also refuses it because it is {length} bytes long, past MaxSourceBytes ({options.MaxSourceBytes}).",
                            exception),
                        new PdfLimitInfo
                        {
                            LimitName = PdfLimitNames.MaxSourceBytes,
                            Stage = PdfLimitStages.ReadSource,
                            Operation = "open document through the full-read fallback",
                            SourceName = sourceName,
                            ActualValue = length,
                            ConfiguredLimit = options.MaxSourceBytes,
                            Unit = "bytes",
                            Remedy = "Raise PdfEngineOptions.MaxSourceBytes or read the document through the seek-based path.",
                        });
                }

                content.Position = origin;
            }
            catch (PdfUnsupportedFeatureException exception)
                when (automaticSeek && exception.Feature == "seek-based read of encrypted documents")
            {
                buffer?.Dispose();

                if (length > options.MaxSourceBytes)
                {
                    throw PdfLimitInfo.Attach(
                        new PdfUnsupportedFeatureException(
                            sourceName,
                            exception.Feature,
                            $"the automatic seek-based read refuses encrypted documents, and the full-read fallback also refuses it because it is {length} bytes long, past MaxSourceBytes ({options.MaxSourceBytes})."),
                        new PdfLimitInfo
                        {
                            LimitName = PdfLimitNames.MaxSourceBytes,
                            Stage = PdfLimitStages.ReadSource,
                            Operation = "open document through the full-read fallback",
                            SourceName = sourceName,
                            ActualValue = length,
                            ConfiguredLimit = options.MaxSourceBytes,
                            Unit = "bytes",
                            Remedy = "Raise PdfEngineOptions.MaxSourceBytes or read the document through the seek-based path.",
                        });
                }

                content.Position = origin;
            }
            catch (NotSupportedException)
            {
                buffer?.Dispose();
                content.Position = origin;
            }
            catch
            {
                buffer?.Dispose();
                throw;
            }
        }

        var bytes = await PdfByteReader
            .ReadAllAsync(content, options.MaxSourceBytes, sourceName, cancellationToken)
            .ConfigureAwait(false);

        return new PdfFileReader(bytes, sourceName, options, password);
    }

    private static bool TryGetLength(Stream content, out long origin, out long length)
    {
        origin = 0;
        length = 0;

        try
        {
            origin = content.Position;
            length = content.Length - origin;
            return length >= 0;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }
}
