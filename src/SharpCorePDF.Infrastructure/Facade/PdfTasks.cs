using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Entities;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Sources;

#pragma warning disable RS0026 // Additive overloads with optional parameters for console and batch callers.

namespace SharpCorePDF.Facade;

/// <summary>
/// A small, task-oriented facade over the common SharpCorePDF workflows: merge files with an optional
/// generated cover page, inspect a document, read selected-page text, and stream a large report.
/// </summary>
/// <remarks>
/// <para>
/// Every member delegates to the existing services and engine with the same plans, options, quotas,
/// warnings and exceptions as the layered API. Nothing is reimplemented here, so the facade can be
/// adopted for a simple console or batch job without giving up the dependency-injection registration or
/// the full merge, inspection and report APIs when a workflow needs them.
/// </para>
/// <para>
/// The facade lives in the <c>SharpCorePDF.Infrastructure</c> assembly and references no
/// <c>Microsoft.Extensions.*</c> package. Installing the <c>SharpCorePDF</c> meta package also makes it
/// available; there is no additional package to install.
/// </para>
/// </remarks>
public static partial class PdfTasks
{
    /// <summary>Merges files into a destination file, optionally with a generated cover page.</summary>
    /// <param name="sourcePaths">The paths of the PDF files to merge, in order.</param>
    /// <param name="destinationPath">The path of the file to create or overwrite.</param>
    /// <param name="cover">The optional cover page to generate and place first.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the merge.</param>
    /// <returns>A summary of what was written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sourcePaths"/> or <paramref name="destinationPath"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A path is empty or whitespace, or the destination is not writable.</exception>
    /// <exception cref="InvalidOperationException">The merge exceeds a limit stated by <see cref="PdfFacadeOptions"/>.</exception>
    public static async Task<MergeResult> MergeFilesAsync(
        IEnumerable<string> sourcePaths,
        string destinationPath,
        PdfCoverPage? cover = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var sources = MaterializeFiles(sourcePaths);
        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var file = new FileStream(
            fullPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 64 * 1024,
            useAsync: true);

        var result = await MergeSourcesCoreAsync(sources, file, cover, options, cancellationToken).ConfigureAwait(false);
        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Merges files into a destination stream, optionally with a generated cover page.</summary>
    /// <param name="sourcePaths">The paths of the PDF files to merge, in order.</param>
    /// <param name="destination">A writable stream that receives the merged document; it is not disposed.</param>
    /// <param name="cover">The optional cover page to generate and place first.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the merge.</param>
    /// <returns>A summary of what was written.</returns>
    public static Task<MergeResult> MergeFilesAsync(
        IEnumerable<string> sourcePaths,
        Stream destination,
        PdfCoverPage? cover = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return MergeSourcesCoreAsync(MaterializeFiles(sourcePaths), destination, cover, options, cancellationToken);
    }

    /// <summary>Merges files into a destination file, optionally with a generated cover page.</summary>
    /// <param name="sourcePaths">The paths of the PDF files to merge, in order.</param>
    /// <param name="destinationPath">The path of the file to create or overwrite.</param>
    /// <param name="cover">The optional cover page to generate and place first.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the merge.</param>
    /// <returns>A summary of what was written.</returns>
    public static MergeResult MergeFiles(
        IEnumerable<string> sourcePaths,
        string destinationPath,
        PdfCoverPage? cover = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MergeFilesAsync(sourcePaths, destinationPath, cover, options, cancellationToken)
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();

    /// <summary>Merges files into a byte array, optionally with a generated cover page.</summary>
    /// <param name="sourcePaths">The paths of the PDF files to merge, in order.</param>
    /// <param name="cover">The optional cover page to generate and place first.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the merge.</param>
    /// <returns>The bytes of the merged document.</returns>
    public static async Task<byte[]> MergeFilesToBytesAsync(
        IEnumerable<string> sourcePaths,
        PdfCoverPage? cover = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);

        using var buffer = new MemoryStream();
        await MergeSourcesCoreAsync(MaterializeFiles(sourcePaths), buffer, cover, options, cancellationToken)
            .ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>Merges source documents into a destination stream, optionally with a generated cover page.</summary>
    /// <param name="sources">The source documents to merge, in order.</param>
    /// <param name="destination">A writable stream that receives the merged document; it is not disposed.</param>
    /// <param name="cover">The optional cover page to generate and place first.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the merge.</param>
    /// <returns>A summary of what was written.</returns>
    public static Task<MergeResult> MergeSourcesAsync(
        IEnumerable<IPdfContentSource> sources,
        Stream destination,
        PdfCoverPage? cover = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return MergeSourcesCoreAsync(MaterializeSources(sources), destination, cover, options, cancellationToken);
    }

    /// <summary>Merges source documents into a byte array, optionally with a generated cover page.</summary>
    /// <param name="sources">The source documents to merge, in order.</param>
    /// <param name="cover">The optional cover page to generate and place first.</param>
    /// <param name="options">The limits and options; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the merge.</param>
    /// <returns>The bytes of the merged document.</returns>
    public static async Task<byte[]> MergeSourcesToBytesAsync(
        IEnumerable<IPdfContentSource> sources,
        PdfCoverPage? cover = null,
        PdfFacadeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);

        using var buffer = new MemoryStream();
        await MergeSourcesCoreAsync(MaterializeSources(sources), buffer, cover, options, cancellationToken)
            .ConfigureAwait(false);
        return buffer.ToArray();
    }

    private static List<IPdfContentSource> MaterializeFiles(IEnumerable<string> sourcePaths)
    {
        var sources = new List<IPdfContentSource>();

        foreach (var path in sourcePaths)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            sources.Add(PdfFileSource.From(path));
        }

        return sources;
    }

    private static List<IPdfContentSource> MaterializeSources(IEnumerable<IPdfContentSource> sources)
    {
        var materialized = new List<IPdfContentSource>();

        foreach (var source in sources)
        {
            ArgumentNullException.ThrowIfNull(source);
            materialized.Add(source);
        }

        return materialized;
    }

    private static async Task<MergeResult> MergeSourcesCoreAsync(
        List<IPdfContentSource> sources,
        Stream destination,
        PdfCoverPage? cover,
        PdfFacadeOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        options ??= PdfFacadeOptions.Default;
        EnsureValidOptions(options);

        if (sources.Count > options.MaxFiles)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The merge contains {sources.Count} input document(s), more than the PdfFacadeOptions.MaxFiles limit of {options.MaxFiles}."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxFiles,
                    Stage = PdfLimitStages.Facade,
                    Operation = "merge files",
                    ActualValue = sources.Count,
                    ConfiguredLimit = options.MaxFiles,
                    Unit = "files",
                    Remedy = "Raise PdfFacadeOptions.MaxFiles or split the merge.",
                });
        }

        var output = options.MergeOutput;

        if (output.ModificationDate is null && options.Authoring.CreationDate is { } creationDate)
        {
            output = output with { ModificationDate = creationDate };
        }

        var plan = MergePlan.Create(output);

        if (cover is not null)
        {
            var coverBytes = await PdfCoverPageRenderer
                .RenderAsync(cover, options, cancellationToken)
                .ConfigureAwait(false);
            plan = plan.AddSource(PdfSource.Create(new PdfByteArraySource(coverBytes, "cover.pdf")));
        }

        foreach (var source in sources)
        {
            plan = plan.AddSource(PdfSource.Create(source));
        }

        var reader = new PdfFacadeReader(options.EngineOptions, options.MaxTotalPages, options.MaxTotalInputBytes);
        var merger = new PdfMergerService(reader, new PdfMergeEngine(options.EngineOptions));
        return await merger.MergeAsync(plan, destination, cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureValidOptions(PdfFacadeOptions options)
    {
        if (options.MaxFiles < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxFiles,
                "PdfFacadeOptions.MaxFiles must be at least 1.");
        }

        if (options.MaxTotalPages < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxTotalPages,
                "PdfFacadeOptions.MaxTotalPages must be at least 1.");
        }

        if (options.MaxTotalInputBytes < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxTotalInputBytes,
                "PdfFacadeOptions.MaxTotalInputBytes must be at least 1.");
        }
    }
}
