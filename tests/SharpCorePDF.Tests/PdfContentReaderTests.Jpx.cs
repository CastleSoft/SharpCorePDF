using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the JPEG 2000 route through the read model: a reversible codestream comes back as the pixels it
/// decodes to, the codestream itself stays the payload, and a codestream the port does not reconstruct is
/// refused with the answer that says which kind of refusal it was.
/// </summary>
/// <remarks>
/// The reference pixels are the ones committed beside each fixture, so these tests ask the question
/// <see cref="JpxSamplesTests"/> asks — does the decoder agree with OpenJPEG — and then the second one: does the
/// caller see that answer through <see cref="PdfImageInfo"/>. Each document is built around a committed
/// codestream rather than around a new one, so the image the reader is handed is a real JP2 a producer could
/// have written.
/// </remarks>
public sealed partial class PdfContentReaderTests
{
    /// <summary>A reversible grayscale JP2 is exposed as <c>Gray8</c> pixels, and its codestream is still the payload.</summary>
    [Fact]
    public async Task Exposes_the_samples_of_a_reversible_jp2_as_gray_pixels()
    {
        var codestream = JpxFixture("jpx-gray-reversible.jp2");

        var (image, _) = await ReadJpxImage(PdfContentFixtures.JpxImage(codestream, 16, 16), "gray.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal("Gray8", image.PixelFormat);
        Assert.Equal(JpxReference("jpx-gray-reversible.jp2"), image.DecodedPixels!.Value.ToArray());
        Assert.Equal(codestream, image.Data!.Value.ToArray());
        Assert.Equal(codestream.Length, image.ByteLength);
    }

    /// <summary>A raw codestream with no JP2 container around it answers the same way.</summary>
    [Fact]
    public async Task Exposes_the_samples_of_a_raw_codestream()
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture("jpx-gray-raw.j2k"), 16, 16),
            "gray.j2k");

        Assert.True(image.IsDecodable);
        Assert.Equal("Gray8", image.PixelFormat);
        Assert.Equal(JpxReference("jpx-gray-raw.j2k"), image.DecodedPixels!.Value.ToArray());
    }

    /// <summary>Three components arrive interleaved per pixel as <c>Rgb24</c>.</summary>
    [Fact]
    public async Task Exposes_a_colour_jp2_as_rgb_pixels()
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture("jpx-rgb-reversible.jp2"), 16, 16, "/DeviceRGB"),
            "rgb.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal("Rgb24", image.PixelFormat);
        Assert.Equal(JpxReference("jpx-rgb-reversible.jp2"), image.DecodedPixels!.Value.ToArray());
    }

    /// <summary>A tiled codestream is assembled across its tile-parts before the samples are handed back.</summary>
    [Fact]
    public async Task Exposes_the_samples_of_a_tiled_jp2()
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture("jpx-rgb-tiled.jp2"), 16, 16, "/DeviceRGB"),
            "tiled.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal(JpxReference("jpx-rgb-tiled.jp2"), image.DecodedPixels!.Value.ToArray());
    }

    /// <summary>A grayscale JP2 with a wavelet decomposition is exposed as its reference pixels.</summary>
    [Fact]
    public async Task Exposes_the_samples_of_a_wavelet_jp2_as_gray_pixels()
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture("jpx-gray-wavelet.jp2"), 19, 13),
            "wavelet.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal("Gray8", image.PixelFormat);
        Assert.Equal(JpxReference("jpx-gray-wavelet.jp2"), image.DecodedPixels!.Value.ToArray());
    }

    /// <summary>A tiled colour JP2 with a wavelet decomposition is assembled and lifted before it is handed back.</summary>
    [Fact]
    public async Task Exposes_the_samples_of_a_tiled_wavelet_jp2()
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture("jpx-rgb-tiled-wavelet.jp2"), 16, 16, "/DeviceRGB"),
            "tiled-wavelet.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal("Rgb24", image.PixelFormat);
        Assert.Equal(JpxReference("jpx-rgb-tiled-wavelet.jp2"), image.DecodedPixels!.Value.ToArray());
    }

    /// <summary>A colour JP2 with the reversible colour transform is exposed as RGB pixels.</summary>
    [Fact]
    public async Task Exposes_the_samples_of_a_colour_jp2_with_the_reversible_transform()
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture("jpx-rgb-wavelet-rct.jp2"), 16, 16, "/DeviceRGB"),
            "rct.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal("Rgb24", image.PixelFormat);
        Assert.Equal(JpxReference("jpx-rgb-wavelet-rct.jp2"), image.DecodedPixels!.Value.ToArray());
    }

    /// <summary>The lossy fixtures reach the read model as RGB pixels within the two-level tolerance.</summary>
    /// <param name="name">The fixture file name.</param>
    [Theory]
    [InlineData("jpx-rgb-lossy.jp2")]
    [InlineData("jpx-rgb-lossy-rct.jp2")]
    public async Task Exposes_the_samples_of_a_lossy_jp2_within_the_two_level_tolerance(string name)
    {
        var (image, _) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(JpxFixture(name), 16, 16, "/DeviceRGB"),
            "lossy.jp2");

        Assert.True(image.IsDecodable);
        Assert.Equal("Rgb24", image.PixelFormat);
        AssertPixelsWithin(JpxReference(name), image.DecodedPixels!.Value.ToArray(), 2);
    }

    /// <summary>
    /// A codestream the port does not reconstruct is a variant, not damage: the payload is kept, no pixels are
    /// claimed, and the warning is the kind a caller can tell apart from both other answers.
    /// </summary>
    [Fact]
    public async Task Reports_a_codestream_outside_the_subset_as_an_unsupported_variant()
    {
        var codestream = JpxFixture("jpx-gray-reversible.jp2");
        codestream[CodSegment(codestream)] = 1;
        var (image, warnings) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(codestream, 16, 16),
            "precincts.jp2");

        Assert.False(image.IsDecodable);
        Assert.Null(image.PixelFormat);
        Assert.Null(image.DecodedPixels);
        Assert.Equal(codestream, image.Data!.Value.ToArray());
        AssertWarning(warnings, PdfWarningKind.ImageFilterVariantUnsupported);
    }

    /// <summary>A codestream cut before its tile data is damaged, which is the other warning and not the same answer.</summary>
    [Fact]
    public async Task Reports_a_truncated_codestream_as_damaged()
    {
        var codestream = JpxFixture("jpx-gray-reversible.jp2");
        var (image, warnings) = await ReadJpxImage(
            PdfContentFixtures.JpxImage(codestream.AsSpan(0, codestream.Length / 2).ToArray(), 16, 16),
            "torn.jp2");

        Assert.False(image.IsDecodable);
        Assert.Null(image.DecodedPixels);
        AssertWarning(warnings, PdfWarningKind.ImageDataUnreadable);
    }

    /// <summary>
    /// A payload inside the inline budget whose samples are not is decoded as far as the budget allows: the
    /// codestream is still the payload, and the pixels are measured rather than held.
    /// </summary>
    [Fact]
    public async Task Leaves_the_pixels_of_an_image_above_the_budget_out_of_the_record()
    {
        var codestream = JpxFixture("jpx-rgb-reversible.jp2");

        // The codestream is 760 bytes and the samples it states are 768, so a budget of 764 holds the payload
        // and cannot hold the pixels.
        var options = new PdfEngineOptions { MaxInlineContentBytes = 764 };

        var result = await Reader(options).ReadImagesAsync(
            Source(PdfContentFixtures.JpxImage(codestream, 16, 16, "/DeviceRGB"), "budget.jp2"),
            PageRange.All,
            cancellationToken: Token);

        var image = Assert.Single(result.Items);

        Assert.True(image.IsDecodable);
        Assert.Null(image.DecodedPixels);
        Assert.Null(image.PixelFormat);
        Assert.NotNull(image.Data);
    }

    /// <summary>Reads the single image of a document built around a codestream.</summary>
    /// <param name="document">The document's bytes.</param>
    /// <param name="name">The source name the document is read as.</param>
    /// <returns>The image, and the warnings the read raised.</returns>
    private static async Task<(PdfImageInfo Image, IReadOnlyList<PdfWarning> Warnings)> ReadJpxImage(byte[] document, string name)
    {
        var result = await Reader().ReadImagesAsync(Source(document, name), PageRange.All, cancellationToken: Token);

        return (Assert.Single(result.Items), result.Warnings);
    }

    /// <summary>The bytes of a committed JPEG 2000 fixture.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <returns>The codestream as committed.</returns>
    private static byte[] JpxFixture(string name) => File.ReadAllBytes(Path.Combine(TestAssets.Folder, "jpx", name));

    /// <summary>The pixels committed beside a fixture.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <returns>The reference samples.</returns>
    private static byte[] JpxReference(string name) =>
        File.ReadAllBytes(Path.Combine(TestAssets.Folder, "jpx", name + ".expected.bin"));

    /// <summary>Finds a codestream's <c>COD</c> segment payload, insisting that the fixture carries one.</summary>
    /// <param name="payload">The codestream to search.</param>
    /// <returns>The index of the segment's first field.</returns>
    private static int CodSegment(byte[] payload)
    {
        for (var index = 0; index + 4 <= payload.Length; index++)
        {
            if (payload[index] == 0xFF && payload[index + 1] == 0x52)
            {
                return index + 4;
            }
        }

        Assert.Fail("the fixture has to carry a COD marker");
        return -1;
    }

    /// <summary>Asserts every sample is within the tolerance a lossy fixture allows.</summary>
    /// <param name="expected">The reference samples.</param>
    /// <param name="actual">The decoded samples.</param>
    /// <param name="tolerance">The largest allowed difference.</param>
    private static void AssertPixelsWithin(byte[] expected, byte[] actual, int tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);

        for (var index = 0; index < expected.Length; index++)
        {
            Assert.True(
                Math.Abs(actual[index] - expected[index]) <= tolerance,
                $"sample {index} differs by {Math.Abs(actual[index] - expected[index])}, above {tolerance}");
        }
    }
}
