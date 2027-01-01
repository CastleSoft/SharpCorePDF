using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Facade;

/// <summary>Bounded-memory streaming report workflows of the facade.</summary>
public static partial class PdfTasks
{
    /// <summary>Renders a report to a caller-owned stream with the low-memory streaming renderer.</summary>
    /// <param name="report">The report layout to render.</param>
    /// <param name="destination">The writable stream that receives the PDF.</param>
    /// <param name="options">The streaming options, quotas and deadline; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the render.</param>
    /// <returns>A task that completes when the PDF is valid and flushed to the destination.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> or <paramref name="destination"/> is <see langword="null"/>.</exception>
    public static Task RenderReportAsync(
        PdfReportLayout report,
        Stream destination,
        PdfReportStreamingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(destination);
        return report.RenderAsync(destination, options, cancellationToken);
    }

    /// <summary>Renders a report to a file with the low-memory streaming renderer.</summary>
    /// <param name="report">The report layout to render.</param>
    /// <param name="destinationPath">The path of the file to create or overwrite.</param>
    /// <param name="options">The streaming options, quotas and deadline; the defaults when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the render.</param>
    /// <returns>A task that completes when the PDF is valid and flushed to the file.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> or <paramref name="destinationPath"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="destinationPath"/> is empty or whitespace.</exception>
    public static async Task RenderReportToFileAsync(
        PdfReportLayout report,
        string destinationPath,
        PdfReportStreamingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var effective = options ?? PdfReportStreamingOptions.Default;

        if (effective.WriterOptions is not null)
        {
            effective = effective with
            {
                WriterOptions = effective.WriterOptions with { LeaveOpen = true },
            };
        }

        await using var file = new FileStream(
            fullPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 64 * 1024,
            useAsync: true);

        await report.RenderAsync(file, effective, cancellationToken).ConfigureAwait(false);
        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
