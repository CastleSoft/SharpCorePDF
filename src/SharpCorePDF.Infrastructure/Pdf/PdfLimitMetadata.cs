namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Attaches machine-readable limit metadata to an exception that reports a configured resource limit.
/// </summary>
/// <remarks>
/// The keys live in <see cref="Exception.Data"/> so existing exception types, constructors and messages
/// stay unchanged: a caller can read <c>exception.Data["LimitName"]</c> and
/// <c>exception.Data["LimitValue"]</c> without matching the prose of <c>Detail</c> or <c>Message</c>.
/// </remarks>
internal static class PdfLimitMetadata
{
    /// <summary>The key that names the limit, for example <c>MaxSourceBytes</c>.</summary>
    public const string LimitNameKey = "LimitName";

    /// <summary>The key that holds the configured limit value.</summary>
    public const string LimitValueKey = "LimitValue";

    /// <summary>Attaches the limit name and value to an exception.</summary>
    /// <typeparam name="TException">The exception type.</typeparam>
    /// <param name="exception">The exception to annotate.</param>
    /// <param name="limitName">The option or limit name.</param>
    /// <param name="limitValue">The configured limit value.</param>
    /// <returns>The same exception, so it can be thrown in one expression.</returns>
    public static TException Attach<TException>(TException exception, string limitName, long limitValue)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(exception);
        exception.Data[LimitNameKey] = limitName;
        exception.Data[LimitValueKey] = limitValue;
        return exception;
    }
}
