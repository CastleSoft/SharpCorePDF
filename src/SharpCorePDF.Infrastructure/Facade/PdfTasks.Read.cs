using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Sources;

#pragma warning disable RS0026 // Additive overloads with optional parameters for console and batch callers.

namespace SharpCorePDF.Facade;

/// <summary>Inspection and selected-page text workflows of the facade.</summary>
public static partial class PdfTasks
{
    /// <summary>Inspects a PDF file without changing it.</summary>
    /// <param name="path">The path of the PDF file.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the inspection.</param>
    /// <returns>The document description.</returns>
    public static Task<PdfDocumentInfo> InspectAsync(
        string path,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return InspectAsync(PdfFileSource.From(path), password, options, cancellationToken);
    }

    /// <summary>Inspects a PDF stream without changing it.</summary>
    /// <param name="content">The stream that holds the document; it is read and not disposed.</param>
    /// <param name="displayName">The display name used in diagnostics; defaults to <c>document.pdf</c>.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the inspection.</param>
    /// <returns>The document description.</returns>
    public static Task<PdfDocumentInfo> InspectAsync(
        Stream content,
        string displayName = "document.pdf",
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return InspectAsync(new PdfStreamSource(content, displayName), password, options, cancellationToken);
    }

    /// <summary>Inspects a PDF content source without changing it.</summary>
    /// <param name="source">The content source.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the inspection.</param>
    /// <returns>The document description.</returns>
    public static async Task<PdfDocumentInfo> InspectAsync(
        IPdfContentSource source,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= PdfFacadeOptions.Default;
        EnsureValidOptions(options);

        var info = await RunReadAsync(
            options,
            (engineOptions, token) => new PdfInspectorService(new PdfDocumentReader(engineOptions))
                .InspectAsync(source, password, token),
            cancellationToken).ConfigureAwait(false);

        EnsureSingleDocumentLimits(info, options);
        return info;
    }

    /// <summary>Inspects a PDF file without changing it.</summary>
    /// <param name="path">The path of the PDF file.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the inspection.</param>
    /// <returns>The document description.</returns>
    public static PdfDocumentInfo Inspect(
        string path,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default) =>
        InspectAsync(path, password, options, cancellationToken)
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();

    /// <summary>Extracts the text blocks of selected pages of a PDF file.</summary>
    /// <param name="path">The path of the PDF file.</param>
    /// <param name="pages">The one-based page range, such as <c>"1-3"</c>; <see langword="null"/> reads every page.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The text blocks and the warnings of the read.</returns>
    public static Task<PdfReadResult<PdfTextBlock>> ReadTextAsync(
        string path,
        string? pages = null,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return ReadTextAsync(PdfFileSource.From(path), ResolveRange(pages), password, options, cancellationToken);
    }

    /// <summary>Extracts the text blocks of selected pages of a PDF stream.</summary>
    /// <param name="content">The stream that holds the document; it is read and not disposed.</param>
    /// <param name="pages">The one-based page range, such as <c>"1-3"</c>; <see langword="null"/> reads every page.</param>
    /// <param name="displayName">The display name used in diagnostics; defaults to <c>document.pdf</c>.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The text blocks and the warnings of the read.</returns>
    public static Task<PdfReadResult<PdfTextBlock>> ReadTextAsync(
        Stream content,
        string? pages = null,
        string displayName = "document.pdf",
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return ReadTextAsync(new PdfStreamSource(content, displayName), ResolveRange(pages), password, options, cancellationToken);
    }

    /// <summary>Extracts the text blocks of selected pages from a PDF content source.</summary>
    /// <param name="source">The content source.</param>
    /// <param name="pages">The one-based page range, such as <c>"1-3"</c>; <see langword="null"/> reads every page.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The text blocks and the warnings of the read.</returns>
    public static Task<PdfReadResult<PdfTextBlock>> ReadTextAsync(
        IPdfContentSource source,
        string? pages = null,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ReadTextAsync(source, ResolveRange(pages), password, options, cancellationToken);
    }

    /// <summary>Extracts the text blocks of a page range from a PDF content source.</summary>
    /// <param name="source">The content source.</param>
    /// <param name="pages">The pages to read.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The text blocks and the warnings of the read.</returns>
    public static async Task<PdfReadResult<PdfTextBlock>> ReadTextAsync(
        IPdfContentSource source,
        PageRange pages,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= PdfFacadeOptions.Default;
        EnsureValidOptions(options);

        return await RunReadAsync(
            options,
            (engineOptions, token) => new PdfContentReaderService(new PdfPageContentReader(engineOptions))
                .ReadTextAsync(source, pages, password, token),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Extracts the text blocks of selected pages of a PDF file.</summary>
    /// <param name="path">The path of the PDF file.</param>
    /// <param name="pages">The one-based page range, such as <c>"1-3"</c>; <see langword="null"/> reads every page.</param>
    /// <param name="password">The user or owner password, when the document is encrypted.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The text blocks and the warnings of the read.</returns>
    public static PdfReadResult<PdfTextBlock> ReadText(
        string path,
        string? pages = null,
        string? password = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ReadTextAsync(path, pages, password, options, cancellationToken)
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();

    private static PageRange ResolveRange(string? pages) =>
        string.IsNullOrWhiteSpace(pages) ? PageRange.All : PageRange.Parse(pages);

    private static async Task<T> RunReadAsync<T>(
        PdfFacadeOptions options,
        Func<PdfEngineOptions, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        var engineOptions = options.EngineOptions with
        {
            UseSeekBasedRead = options.LowMemoryReads || options.EngineOptions.UseSeekBasedRead,
        };

        try
        {
            return await read(engineOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (PdfUnsupportedFeatureException exception)
            when (engineOptions.UseSeekBasedRead
                && string.Equals(exception.Feature, "seek-based read of encrypted documents", StringComparison.Ordinal))
        {
            return await read(engineOptions with { UseSeekBasedRead = false }, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void EnsureSingleDocumentLimits(PdfDocumentInfo info, PdfFacadeOptions options)
    {
        if (info.PageCount > options.MaxTotalPages)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document has {info.PageCount} page(s), more than the PdfFacadeOptions.MaxTotalPages limit of {options.MaxTotalPages}."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxTotalPages,
                    Stage = PdfLimitStages.Facade,
                    Operation = "inspect document",
                    SourceName = info.SourceName,
                    ActualValue = info.PageCount,
                    ConfiguredLimit = options.MaxTotalPages,
                    Unit = "pages",
                    Remedy = "Raise PdfFacadeOptions.MaxTotalPages or split the document.",
                });
        }

        if (info.SourceLengthBytes is { } length && length > options.MaxTotalInputBytes)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document is {length} bytes long, more than the PdfFacadeOptions.MaxTotalInputBytes limit of {options.MaxTotalInputBytes} byte(s)."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxTotalInputBytes,
                    Stage = PdfLimitStages.Facade,
                    Operation = "inspect document",
                    SourceName = info.SourceName,
                    ActualValue = length,
                    ConfiguredLimit = options.MaxTotalInputBytes,
                    Unit = "bytes",
                    Remedy = "Raise PdfFacadeOptions.MaxTotalInputBytes or inspect through the engine with larger options.",
                });
        }
    }
}
