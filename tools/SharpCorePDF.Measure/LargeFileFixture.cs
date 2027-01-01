using System.Globalization;
using System.Security.Cryptography;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Measure;

/// <summary>The deterministic large-file sentinel fixture shared by the Measure and competitive harnesses.</summary>
/// <param name="SizeMiB">The padded size in MiB.</param>
/// <param name="Path">The padded fixture path.</param>
/// <param name="SizeBytes">The padded fixture size in bytes.</param>
/// <param name="Sha256">The SHA-256 of the padded fixture.</param>
/// <param name="SourceSha256">The SHA-256 of the unpadded 2-page source document.</param>
internal sealed record LargeFileFixtureInfo(int SizeMiB, string Path, long SizeBytes, string Sha256, string SourceSha256);

/// <summary>
/// Builds and pads the deterministic 2-page Lato TrueType sentinel document used for large-file
/// benchmarks. Keeping the generator in one linked source file prevents the Measure and competitive
/// harnesses from drifting to different fixtures.
/// </summary>
internal static class LargeFileFixture
{
    /// <summary>The number of pages in the unpadded sentinel document.</summary>
    public const int SentinelPages = 2;

    /// <summary>The first-page sentinel text extracted by the large-file benchmarks.</summary>
    public const string FirstPageText = "FIRST-PAGE-SENTINEL";

    /// <summary>The last-page sentinel text extracted by the large-file benchmarks.</summary>
    public const string LastPageText = "LAST-PAGE-SENTINEL";

    /// <summary>Builds the deterministic 2-page Lato TrueType sentinel document.</summary>
    /// <param name="root">The repository root.</param>
    /// <returns>The document bytes.</returns>
    public static byte[] SentinelDocument(string root)
    {
        var fontBytes = File.ReadAllBytes(
            Path.Combine(root, "examples", "SharpCorePDF.XlsxFontAdapter", "Assets", "Lato-Regular.ttf"));
        var typeface = PdfTypeface.FromTrueType(fontBytes);
        var builder = PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
        });

        foreach (var pageNumber in Enumerable.Range(1, SentinelPages))
        {
            var sentinel = pageNumber == 1 ? FirstPageText : LastPageText;
            builder.AddPage(PdfPageSize.A4, page =>
            {
                page.DrawText("SharpCorePDF large-file sentinel fixture", 40, 800, typeface, 12);
                page.DrawText(sentinel, 40, 780, typeface, 12);
                page.DrawText($"Page {pageNumber} of {SentinelPages}", 40, 40, typeface, 10);
            });
        }

        return builder.ToArray();
    }

    /// <summary>Writes or reuses the padded fixture for a size and returns its hashes.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="scratch">The folder that holds generated fixtures.</param>
    /// <param name="megabytes">The padded size in MiB.</param>
    /// <returns>The fixture metadata.</returns>
    public static LargeFileFixtureInfo Ensure(string root, string scratch, int megabytes)
    {
        Directory.CreateDirectory(scratch);
        var sourcePath = Path.Combine(scratch, "large-sentinel-source.pdf");
        var sourceBytes = SentinelDocument(root);

        if (!File.Exists(sourcePath) || new FileInfo(sourcePath).Length != sourceBytes.Length)
        {
            File.WriteAllBytes(sourcePath, sourceBytes);
        }

        var path = Path.Combine(scratch, $"large-sentinel-{megabytes}mb.pdf");
        var expected = (long)megabytes * 1024 * 1024;

        if (!File.Exists(path) || new FileInfo(path).Length != expected)
        {
            // Pad places the comment block before startxref, keeping object offsets unchanged; it produces
            // exactly the requested total size when the source is no larger than it (it is ~12 KB).
            if (sourceBytes.Length >= expected)
            {
                File.WriteAllBytes(path, sourceBytes);
            }
            else
            {
                Pad(sourcePath, path, (int)expected);
            }
        }

        return new LargeFileFixtureInfo(
            megabytes,
            path,
            new FileInfo(path).Length,
            Sha256(path),
            Sha256(sourceBytes));
    }

    /// <summary>Pads a source PDF to a target size with comment lines before startxref.</summary>
    /// <param name="source">The source PDF path.</param>
    /// <param name="destination">The padded destination path.</param>
    /// <param name="size">The requested total size in bytes.</param>
    /// <returns>The destination path.</returns>
    public static string Pad(string source, string destination, int size)
    {
        var bytes = File.ReadAllBytes(source);

        if (bytes.Length >= size)
        {
            File.WriteAllBytes(destination, bytes);
            return destination;
        }

        var at = bytes.AsSpan().LastIndexOf("startxref"u8);

        if (at < 0)
        {
            at = bytes.Length;
        }

        var extra = size - bytes.Length;
        var line = new byte[81];
        line[0] = (byte)'%';
        line.AsSpan(1, 79).Fill((byte)'p');
        line[80] = (byte)'\n';
        var spaces = new byte[128];
        spaces.AsSpan().Fill((byte)' ');
        var directory = Path.GetDirectoryName(destination);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var output = File.Create(destination);
        output.Write(bytes.AsSpan(0, at));

        var remaining = extra;

        while (remaining >= line.Length)
        {
            output.Write(line);
            remaining -= line.Length;
        }

        while (remaining > 0)
        {
            var take = Math.Min(remaining, spaces.Length);
            output.Write(spaces.AsSpan(0, take));
            remaining -= take;
        }

        output.Write(bytes.AsSpan(at));
        return destination;
    }

    /// <summary>Computes the SHA-256 of bytes as upper-case hexadecimal.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The hexadecimal digest.</returns>
    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>Computes the SHA-256 of a file by streaming, without materialising it.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The hexadecimal digest.</returns>
    public static string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Formats a size in MiB with invariant culture.</summary>
    /// <param name="bytes">The byte count.</param>
    /// <returns>The formatted text.</returns>
    public static string FormatMiB(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024.0:N1} MiB");
}
