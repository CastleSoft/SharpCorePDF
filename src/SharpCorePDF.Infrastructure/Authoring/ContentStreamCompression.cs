using System.IO.Compression;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// Compresses authored page content with the zlib wrapper a <c>FlateDecode</c> stream expects.
/// </summary>
internal static class ContentStreamCompression
{
    /// <summary>Compresses a content stream with zlib-wrapped DEFLATE.</summary>
    /// <param name="content">The uncompressed PDF operators.</param>
    /// <returns>The compressed bytes, including the zlib header and Adler-32 checksum.</returns>
    public static byte[] Compress(ReadOnlySpan<byte> content)
    {
        using var output = new MemoryStream();

        using (var compressor = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            compressor.Write(content);
        }

        return output.ToArray();
    }

    /// <summary>Compresses a content stream into a reusable destination, keeping its capacity for the next page.</summary>
    /// <param name="content">The uncompressed PDF operators.</param>
    /// <param name="destination">A stream whose content is replaced with the compressed bytes.</param>
    public static void Compress(ReadOnlySpan<byte> content, MemoryStream destination)
    {
        destination.SetLength(0);
        destination.Position = 0;

        using (var compressor = new ZLibStream(destination, CompressionLevel.Optimal, leaveOpen: true))
        {
            compressor.Write(content);
        }
    }
}
