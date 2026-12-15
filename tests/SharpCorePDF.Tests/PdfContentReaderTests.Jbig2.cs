using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the JBIG2 route through the read model: a symbol dictionary the page names through
/// <c>/DecodeParms /JBIG2Globals</c> is resolved, and without the globals the same page is the variant the
/// boundary states rather than damaged pixels.
/// </summary>
public sealed partial class PdfContentReaderTests
{
    /// <summary>A JBIG2 page whose symbol dictionary lives in the globals stream reaches the caller as pixels.</summary>
    [Fact]
    public async Task Exposes_the_pixels_of_a_jbig2_page_whose_symbols_live_in_jbig2_globals()
    {
        var globals = Jbig2Fixture("jbig2-symbol-globals.bin");
        var page = Jbig2Fixture("jbig2-symbol-page.bin");
        var expected = Jbig2Fixture("jbig2-symbol.jb2.expected.bin");

        var result = await Reader().ReadImagesAsync(
            Source(PdfContentFixtures.Jbig2Image(page, 64, 32, globals), "globals.pdf"),
            PageRange.All,
            cancellationToken: Token);

        var image = Assert.Single(result.Items);

        Assert.True(image.IsDecodable, string.Join(" ", result.Warnings.Select(warning => warning.Message)));
        Assert.Equal("Gray8", image.PixelFormat);
        Assert.Equal(expected, image.Data!.Value.ToArray());
        Assert.Equal(Widen(expected, 64, 32), image.DecodedPixels!.Value.ToArray());
        Assert.DoesNotContain(result.Warnings, warning => warning.Kind == PdfWarningKind.ImageFilterVariantUnsupported);
    }

    /// <summary>The same page without its globals is a variant: its symbol dictionary is not present.</summary>
    [Fact]
    public async Task Reports_a_jbig2_page_missing_its_globals_as_an_unsupported_variant()
    {
        var page = Jbig2Fixture("jbig2-symbol-page.bin");

        var result = await Reader().ReadImagesAsync(
            Source(PdfContentFixtures.Jbig2Image(page, 64, 32), "no-globals.pdf"),
            PageRange.All,
            cancellationToken: Token);

        var image = Assert.Single(result.Items);

        Assert.False(image.IsDecodable);
        Assert.Null(image.PixelFormat);
        Assert.Null(image.DecodedPixels);
        Assert.Contains(result.Warnings, warning => warning.Kind == PdfWarningKind.ImageFilterVariantUnsupported);
    }

    /// <summary>The bytes of a committed JBIG2 fixture.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <returns>The bytes as committed.</returns>
    private static byte[] Jbig2Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(TestAssets.Folder, "jbig2", name));

    /// <summary>Widens packed one-bit rows to one byte per sample, one becoming 255.</summary>
    /// <param name="packed">The packed bitmap.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in rows.</param>
    /// <returns>The widened samples.</returns>
    private static byte[] Widen(byte[] packed, int width, int height)
    {
        var stride = (width + 7) / 8;
        var pixels = new byte[width * height];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var bit = (packed[(y * stride) + (x >> 3)] >> (7 - (x & 7))) & 1;
                pixels[(y * width) + x] = (byte)(bit == 0 ? 0 : 255);
            }
        }

        return pixels;
    }
}