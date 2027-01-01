using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Tracks the bytes of plan state the streaming report planner holds at one time.</summary>
internal sealed class PdfReportPlanBudget
{
    private readonly int? maxBytes;
    private long currentBytes;

    /// <summary>Initializes a new instance of the <see cref="PdfReportPlanBudget"/> class.</summary>
    /// <param name="maxBytes">The largest number of bytes allowed, or <see langword="null"/> for no limit.</param>
    public PdfReportPlanBudget(int? maxBytes) => this.maxBytes = maxBytes;

    /// <summary>Reserves bytes before the state is built.</summary>
    /// <param name="bytes">The number of bytes to reserve.</param>
    /// <param name="what">A short description of what the state is for.</param>
    /// <exception cref="InvalidOperationException">The reservation exceeds the configured limit.</exception>
    public void Reserve(long bytes, string what)
    {
        if (bytes <= 0)
        {
            return;
        }

        var next = currentBytes + bytes;

        if (maxBytes is { } max && next > max)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The report plan state ({next} bytes) exceeds the MaxPlanBytes limit of {max} bytes while planning the {what}."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxPlanBytes,
                    Stage = PdfLimitStages.ReportPlan,
                    Operation = $"plan {what}",
                    ActualValue = next,
                    ConfiguredLimit = max,
                    Unit = "bytes",
                    Remedy = "Raise PdfReportStreamingOptions.MaxPlanBytes or split the report.",
                });
        }

        currentBytes = next;
    }

    /// <summary>Releases bytes that are no longer retained.</summary>
    /// <param name="bytes">The number of bytes to release.</param>
    public void Release(long bytes)
    {
        if (bytes > 0)
        {
            currentBytes = Math.Max(0, currentBytes - bytes);
        }
    }
}
