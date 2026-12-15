namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>The entry points of the JBIG2 decoder over a page stream and an optional globals stream.</summary>
/// <remarks>
/// The segment walk, page composition and region dispatch live in <see cref="Jbig2PageDecoder"/>. The
/// symbol dictionary and text region segments are decoded by <see cref="Jbig2SymbolCodec"/> and
/// <see cref="Jbig2TextCodec"/>; the generic region templates are the ported arithmetic loops.
/// </remarks>
internal static partial class Jbig2Segments
{
    /// <summary>Decodes a JBIG2 page stream into the one-bit bitmap its page is coded in.</summary>
    /// <param name="data">The JBIG2 payload: the segment stream a <c>JBIG2Decode</c> filter carries.</param>
    /// <param name="imageWidth">The width the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="imageHeight">The height the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="maxBytes">The largest bitmap that is kept; above it the length is still stated.</param>
    /// <param name="bitmap">The packed one-bit page bitmap, or <see langword="null"/>.</param>
    /// <param name="length">The bitmap length in bytes, whether or not it was kept.</param>
    /// <returns>What became of the page.</returns>
    public static Jbig2Outcome TryDecode(
        ReadOnlySpan<byte> data,
        int? imageWidth,
        int? imageHeight,
        int maxBytes,
        out byte[]? bitmap,
        out long length) =>
        TryDecode(
            ReadOnlySpan<byte>.Empty,
            data,
            imageWidth,
            imageHeight,
            maxBytes,
            out bitmap,
            out length);

    /// <summary>Decodes a JBIG2 page stream with the globals a PDF <c>JBIG2Globals</c> stream carries.</summary>
    /// <param name="globals">The segments of the globals stream, or an empty span.</param>
    /// <param name="data">The JBIG2 page stream.</param>
    /// <param name="imageWidth">The width the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="imageHeight">The height the image dictionary states, or <see langword="null"/>.</param>
    /// <param name="maxBytes">The largest bitmap that is kept; above it the length is still stated.</param>
    /// <param name="bitmap">The packed one-bit page bitmap, or <see langword="null"/>.</param>
    /// <param name="length">The bitmap length in bytes, whether or not it was kept.</param>
    /// <returns>What became of the page.</returns>
    public static Jbig2Outcome TryDecode(
        ReadOnlySpan<byte> globals,
        ReadOnlySpan<byte> data,
        int? imageWidth,
        int? imageHeight,
        int maxBytes,
        out byte[]? bitmap,
        out long length) =>
        Jbig2PageDecoder.TryDecode(globals, data, imageWidth, imageHeight, maxBytes, out bitmap, out length);
}