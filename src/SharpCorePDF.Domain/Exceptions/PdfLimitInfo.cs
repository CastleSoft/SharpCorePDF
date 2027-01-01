using System.Globalization;

namespace SharpCorePDF.Domain.Exceptions;

/// <summary>
/// Machine-readable metadata attached to an exception when a resource limit refuses work.
/// </summary>
/// <remarks>
/// <para>
/// The contract is additive: existing exception types, base classes and messages are unchanged, so
/// existing catch blocks keep working. The metadata is stored in <see cref="Exception.Data"/> under
/// <see cref="DataKey"/> and retrieved with <see cref="TryGet"/> or <see cref="Get"/> for any exception,
/// or through <see cref="PdfException.Limit"/> for an exception derived from <see cref="PdfException"/>.
/// A non-limit exception (including <see cref="OperationCanceledException"/> from a caller token)
/// carries no metadata.
/// </para>
/// <para>
/// <see cref="ActualValue"/> and <see cref="ConfiguredLimit"/> are in <see cref="Unit"/> when the unit
/// is known, for example bytes, pages, items, levels, resources or milliseconds. Values that are not
/// known or not applicable are <see langword="null"/>; a decode refusal stopped at the limit reports the
/// bytes observed when it stopped.
/// </para>
/// </remarks>
public sealed record PdfLimitInfo
{
    /// <summary>The <see cref="Exception.Data"/> key under which the metadata is stored.</summary>
    public const string DataKey = "SharpCorePDF.Limit";

    /// <summary>Gets the stable limit name, one of the constants in <see cref="PdfLimitNames"/>.</summary>
    public required string LimitName { get; init; }

    /// <summary>Gets the stable stage name, one of the constants in <see cref="PdfLimitStages"/>.</summary>
    public required string Stage { get; init; }

    /// <summary>Gets a short description of the operation that was refused, or <see langword="null"/>.</summary>
    public string? Operation { get; init; }

    /// <summary>Gets the display name of the offending source document when there is one, or <see langword="null"/>.</summary>
    public string? SourceName { get; init; }

    /// <summary>Gets the value that exceeded the limit, when it is known.</summary>
    public long? ActualValue { get; init; }

    /// <summary>Gets the configured limit that was exceeded, when it is known.</summary>
    public long? ConfiguredLimit { get; init; }

    /// <summary>Gets the unit of <see cref="ActualValue"/> and <see cref="ConfiguredLimit"/>, such as <c>bytes</c> or <c>pages</c>.</summary>
    public string? Unit { get; init; }

    /// <summary>Gets an optional remedy that suggests how to raise or avoid the limit.</summary>
    public string? Remedy { get; init; }

    /// <summary>Gets the limit metadata attached to an exception, or <see langword="null"/> when it has none.</summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <returns>The metadata, or <see langword="null"/>.</returns>
    public static PdfLimitInfo? Get(Exception? exception) =>
        TryGet(exception, out var info) ? info : null;

    /// <summary>Attempts to get the limit metadata attached to an exception.</summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <param name="info">The metadata when present.</param>
    /// <returns><see langword="true"/> when the exception carries limit metadata.</returns>
    public static bool TryGet(Exception? exception, out PdfLimitInfo? info)
    {
        if (exception is not null && exception.Data[DataKey] is PdfLimitInfo stored)
        {
            info = stored;
            return true;
        }

        info = null;
        return false;
    }

    /// <summary>Attaches limit metadata to an exception without changing its type or message.</summary>
    /// <typeparam name="TException">The exception type.</typeparam>
    /// <param name="exception">The exception to annotate.</param>
    /// <param name="info">The metadata to attach.</param>
    /// <returns>The same exception, so throw sites can construct and attach in one expression.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> or <paramref name="info"/> is <see langword="null"/>.</exception>
    public static TException Attach<TException>(TException exception, PdfLimitInfo info)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(info);
        exception.Data[DataKey] = info;

        // Keep the pre-1.14.0 reader diagnostics keys available so callers reading LimitName/LimitValue
        // directly keep working alongside the typed PdfLimitInfo surface.
        exception.Data["LimitName"] = info.LimitName;

        if (info.ConfiguredLimit is { } configuredLimit)
        {
            exception.Data["LimitValue"] = configuredLimit;
        }

        return exception;
    }

    /// <summary>Formats the limit metadata for diagnostics.</summary>
    /// <returns>A compact summary of the limit name, stage and values.</returns>
    public override string ToString()
    {
        var unit = string.IsNullOrEmpty(Unit) ? string.Empty : $" {Unit}";

        return (ActualValue, ConfiguredLimit) switch
        {
            ({ } actual, { } limit) => string.Create(
                CultureInfo.InvariantCulture,
                $"{LimitName} ({Stage}): actual {actual}{unit}, limit {limit}{unit}"),
            (null, { } limit) => string.Create(
                CultureInfo.InvariantCulture,
                $"{LimitName} ({Stage}): limit {limit}{unit}"),
            ({ } actual, null) => string.Create(
                CultureInfo.InvariantCulture,
                $"{LimitName} ({Stage}): actual {actual}{unit}"),
            _ => $"{LimitName} ({Stage})",
        };
    }
}
