namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>What became of a JBIG2 page the reader tried to reconstruct.</summary>
internal enum Jbig2Outcome
{
    /// <summary>The page decoded to the packed one-bit bitmap the decoder returned.</summary>
    Decoded,

    /// <summary>The page decoded, but the bitmap is larger than the caller's inline budget.</summary>
    TooLarge,

    /// <summary>The stream is well-formed JBIG2 in a form this build does not reconstruct.</summary>
    Variant,

    /// <summary>The stream is malformed or truncated.</summary>
    Failed,
}

/// <summary>
/// The JBIG2 half of the image filters: a segment walk that composites the regions of a page, and the
/// generic, symbol dictionary and text region forms it reconstructs.
/// </summary>
/// <remarks>
/// ADR-005 schedules <c>JBIG2Decode</c> after JPEG 2000 and asks for bit-exact bilevel output against
/// <c>jbig2dec</c>. The page is decoded into packed one-bit rows by <see cref="Jbig2PageDecoder"/>: a
/// generic region (MMR, or arithmetic for templates 0 to 3 with or without typical prediction), symbol
/// dictionaries and arithmetic text regions, and composition of several regions onto the page. Generic
/// refinement and the Huffman/refinement symbol forms are named <see cref="Jbig2Outcome.Variant"/> rather
/// than half-decoded; a malformed or truncated stream is <see cref="Jbig2Outcome.Failed"/>. The stored
/// payload is never re-encoded.
/// </remarks>
internal static partial class Jbig2Segments
{
}
