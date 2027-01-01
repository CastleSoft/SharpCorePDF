using System.Diagnostics;
using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Observes caller cancellation and the optional wall-clock deadline of one streaming report render.</summary>
internal sealed class PdfReportRenderGuard : IDisposable
{
    private readonly CancellationToken callerToken;
    private readonly CancellationTokenSource? deadlineSource;
    private readonly long started;
    private readonly long timeoutTicks;
    private readonly TimeSpan? deadline;

    /// <summary>Initializes a new instance of the <see cref="PdfReportRenderGuard"/> class.</summary>
    /// <param name="deadline">The maximum elapsed time, or <see langword="null"/> for none.</param>
    /// <param name="callerToken">The caller's cancellation token.</param>
    public PdfReportRenderGuard(TimeSpan? deadline, CancellationToken callerToken)
    {
        this.callerToken = callerToken;
        this.deadline = deadline;
        started = Stopwatch.GetTimestamp();

        if (deadline is { } value)
        {
            timeoutTicks = (long)(value.TotalSeconds * Stopwatch.Frequency);
            deadlineSource = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
            deadlineSource.CancelAfter(value);
            Token = deadlineSource.Token;
        }
        else
        {
            Token = callerToken;
        }
    }

    /// <summary>Gets the token the writer observes, cancelled by the caller or by the deadline.</summary>
    public CancellationToken Token { get; }

    /// <summary>Gets a value indicating whether the configured deadline has elapsed.</summary>
    public bool DeadlineExpired =>
        deadline is not null
        && ((deadlineSource?.IsCancellationRequested ?? false)
            || Stopwatch.GetTimestamp() - started > timeoutTicks);

    /// <summary>Throws when the caller cancelled or the deadline elapsed.</summary>
    /// <exception cref="OperationCanceledException">The caller's token was cancelled.</exception>
    /// <exception cref="TimeoutException">The deadline elapsed.</exception>
    public void ThrowIfStopped()
    {
        callerToken.ThrowIfCancellationRequested();

        if (DeadlineExpired)
        {
            ThrowDeadline();
        }

        Token.ThrowIfCancellationRequested();
    }

    /// <summary>Creates the timeout exception that reports the elapsed deadline.</summary>
    /// <param name="inner">The cancellation the deadline produced, when there is one.</param>
    /// <returns>The exception to throw.</returns>
    public TimeoutException CreateDeadlineException(Exception? inner = null) =>
        PdfLimitInfo.Attach(
            new TimeoutException(
                $"The streaming report render exceeded its Deadline of {deadline?.TotalMilliseconds:0.###} ms; raise PdfReportStreamingOptions.Deadline or split the report.",
                inner),
            new PdfLimitInfo
            {
                LimitName = PdfLimitNames.Deadline,
                Stage = PdfLimitStages.ReportStream,
                Operation = "render report",
                ActualValue = deadline is null
                    ? null
                    : (long)Math.Ceiling(Stopwatch.GetElapsedTime(started).TotalMilliseconds),
                ConfiguredLimit = deadline is null
                    ? null
                    : (long)Math.Ceiling(deadline.Value.TotalMilliseconds),
                Unit = "milliseconds",
                Remedy = "Raise PdfReportStreamingOptions.Deadline or split the report.",
            });

    /// <summary>Throws the timeout exception that reports the elapsed deadline.</summary>
    /// <exception cref="TimeoutException">Always thrown.</exception>
    public void ThrowDeadline() => throw CreateDeadlineException();

    /// <inheritdoc />
    public void Dispose() => deadlineSource?.Dispose();
}
