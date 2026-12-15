namespace SharpCorePDF.Tests;

/// <summary>
/// Checks the committed JPEG 2000 fixture folder as evidence: five codestreams, each with the pixels Pillow
/// decoded from it committed beside it, and nothing else.
/// </summary>
/// <remarks>
/// The count is asserted rather than taken from what the folder happens to hold, because a loop over an empty
/// folder passes without asking anything — zero fixtures is not a pass. A codestream added without its
/// reference pixels, or a reference whose codestream was removed, fails here before the decode tests report a
/// mismatch that reads like a decoder defect.
/// </remarks>
public sealed class JpxFixtureSetTests
{
    private const string ReferenceSuffix = ".expected.bin";

    /// <summary>Every codestream has its reference pixels, every reference belongs to a codestream, and nothing else is there.</summary>
    [Fact]
    public void Holds_twenty_codestreams_each_with_its_reference_pixels()
    {
        var folder = Path.Combine(TestAssets.Folder, "jpx");
        var files = Directory
            .EnumerateFiles(folder)
            .Select(path => Path.GetFileName(path)!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var codestreams = files.Where(IsCodestream).ToArray();
        var references = files.Where(file => file.EndsWith(ReferenceSuffix, StringComparison.Ordinal)).ToArray();

        Assert.Equal(20, codestreams.Length);
        Assert.Equal(codestreams.Length * 2, files.Length);

        foreach (var codestream in codestreams)
        {
            var reference = Path.Combine(folder, codestream + ReferenceSuffix);

            Assert.True(File.Exists(reference), $"{codestream} has no reference pixels beside it.");
            Assert.True(new FileInfo(reference).Length > 0, $"{reference} is empty.");
        }

        foreach (var reference in references)
        {
            var codestream = reference[..^ReferenceSuffix.Length];

            Assert.True(
                File.Exists(Path.Combine(folder, codestream)),
                $"{reference} belongs to no codestream in the folder.");
        }
    }

    /// <summary>Whether a file name is one of the two codestream framings the fixtures use.</summary>
    /// <param name="file">The file name.</param>
    /// <returns><see langword="true"/> for a JP2 file or a raw J2K codestream.</returns>
    private static bool IsCodestream(string file) =>
        file.EndsWith(".jp2", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".j2k", StringComparison.OrdinalIgnoreCase);
}
