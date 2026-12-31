using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The destination settings, pass mode, quotas and deadline of a streaming report render.</summary>
/// <remarks>
/// <para>
/// <see cref="WriterOptions"/> carries the forward-only writer's identity, compression, destination
/// ownership (<see cref="PdfStreamingWriterOptions.LeaveOpen"/>), write buffer size, page limit and
/// per-page content limit. This record adds the report-specific pass mode, metadata, resource and plan
/// quotas and a wall-clock deadline.
/// </para>
/// <para>
/// The quotas default to finite bounds: <see cref="MaxPlanBytes"/> is 16 MiB,
/// <see cref="MaxWork"/> is ten million placed lines and <see cref="MaxResources"/> is 1,024 distinct
/// fonts and images. Set a quota to <see langword="null"/> to remove it.
/// </para>
/// </remarks>
public sealed record PdfReportStreamingOptions
{
    /// <summary>Gets the default report streaming options.</summary>
    public static PdfReportStreamingOptions Default { get; } = new();

    /// <summary>Gets the forward-only writer options, including compression and <c>LeaveOpen</c>.</summary>
    public PdfStreamingWriterOptions WriterOptions { get; init; } = PdfStreamingWriterOptions.Default;

    /// <summary>Gets the document metadata applied to the writer before pages are emitted.</summary>
    public PdfMetadata? Metadata { get; init; }

    /// <summary>Gets how the report chooses between counting and direct emission.</summary>
    public PdfReportStreamingMode Mode { get; init; } = PdfReportStreamingMode.Auto;

    /// <summary>
    /// Gets the largest number of bytes of plan state the streaming planner may hold at one time, or
    /// <see langword="null"/> for no limit. The default is 16 MiB.
    /// </summary>
    public int? MaxPlanBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// Gets the largest number of placed lines one planning pass may produce, or <see langword="null"/>
    /// for no limit. The default is ten million.
    /// </summary>
    public long? MaxWork { get; init; } = 10_000_000;

    /// <summary>
    /// Gets the largest number of distinct fonts and images the document may register, or
    /// <see langword="null"/> for no limit. The default is 1,024.
    /// </summary>
    public int? MaxResources { get; init; } = 1_024;

    /// <summary>
    /// Gets the wall-clock deadline of the whole render, or <see langword="null"/> for none. Past it
    /// the render throws <see cref="TimeoutException"/>.
    /// </summary>
    public TimeSpan? Deadline { get; init; }

    /// <summary>Validates these options.</summary>
    /// <returns>Every problem found, or an empty list when the options are usable.</returns>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (WriterOptions is null)
        {
            errors.Add("the writer options must be supplied.");
        }
        else
        {
            foreach (var problem in WriterOptions.Validate())
            {
                errors.Add($"WriterOptions: {problem}");
            }
        }

        if (!Enum.IsDefined(Mode))
        {
            errors.Add($"the streaming mode '{Mode}' is not one the report layout supports.");
        }

        if (MaxPlanBytes is { } maxPlanBytes && maxPlanBytes <= 0)
        {
            errors.Add($"MaxPlanBytes must be greater than zero when it is set, but is {maxPlanBytes}.");
        }

        if (MaxWork is { } maxWork && maxWork <= 0)
        {
            errors.Add($"MaxWork must be greater than zero when it is set, but is {maxWork}.");
        }

        if (MaxResources is { } maxResources && maxResources <= 0)
        {
            errors.Add($"MaxResources must be greater than zero when it is set, but is {maxResources}.");
        }

        if (Deadline is { } deadline && deadline <= TimeSpan.Zero)
        {
            errors.Add($"Deadline must be greater than zero when it is set, but is {deadline}.");
        }

        return errors;
    }
}
