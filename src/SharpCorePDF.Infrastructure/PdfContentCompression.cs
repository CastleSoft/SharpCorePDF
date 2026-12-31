namespace SharpCorePDF.Infrastructure;

/// <summary>
/// Controls whether authored page content streams are compressed.
/// </summary>
public enum PdfContentCompression
{
    /// <summary>
    /// Content streams are written as plain PDF operators without a filter. This is the default, so
    /// existing documents keep the exact bytes they were written with before content compression
    /// existed.
    /// </summary>
    None = 0,

    /// <summary>
    /// Content streams are compressed with zlib-wrapped DEFLATE and written with
    /// <c>/Filter /FlateDecode</c>. Flate is accepted by every PDF/A profile the engine writes.
    /// </summary>
    Flate = 1,
}
