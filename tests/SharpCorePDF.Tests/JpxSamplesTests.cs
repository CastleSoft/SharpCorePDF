using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the sample decoder: that a reversible codestream OpenJPEG wrote through Pillow 13.0.0 decodes to
/// the pixels committed beside it, and that everything outside the slice's stated boundary is refused.
/// </summary>
/// <remarks>
/// The reference is Pillow's decode of each fixture (<c>*.expected.bin</c>), which is OpenJPEG itself. A
/// reversible codestream must match it exactly, because nothing in the path from the code-block to the sample
/// is allowed to round; that is what makes this comparison the acceptance for the tier-1 and tier-2 port.
/// </remarks>
public sealed class JpxSamplesTests
{
    /// <summary>The sample budget the fixtures are decoded under: far more than a 16 x 16 image needs.</summary>
    private const int Budget = 1 << 20;

    /// <summary>One reversible fixture decodes to exactly the samples the reference committed beside it.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <param name="components">The number of components the image interleaves.</param>
    [Theory]
    [InlineData("jpx-gray-reversible.jp2", 1)]
    [InlineData("jpx-gray-raw.j2k", 1)]
    [InlineData("jpx-rgb-reversible.jp2", 3)]
    [InlineData("jpx-rgb-tiled.jp2", 3)]
    public void Decodes_a_reversible_fixture_to_the_reference_samples(string name, int components)
    {
        var payload = File.ReadAllBytes(Fixture(name));
        var expected = File.ReadAllBytes(Fixture(name + ".expected.bin"));

        Assert.True(JpxSamples.TryDecode(payload, Budget, out var image, out var outcome));
        Assert.Equal(JpxSampleOutcome.Decoded, outcome);
        Assert.Equal(16, image.Width);
        Assert.Equal(16, image.Height);
        Assert.Equal(components, image.Planes.Length);
        Assert.Equal(expected, Interleave(image, components));
    }

    /// <summary>
    /// A reversible fixture with a wavelet decomposition decodes to exactly the samples the reference
    /// committed beside it.
    /// </summary>
    /// <param name="name">The fixture file name.</param>
    /// <param name="components">The number of components the image interleaves.</param>
    /// <param name="width">The image width in samples.</param>
    /// <param name="height">The image height in samples.</param>
    [Theory]
    [InlineData("jpx-gray-wavelet.jp2", 1, 19, 13)]
    [InlineData("jpx-rgb-wavelet.jp2", 3, 16, 16)]
    [InlineData("jpx-rgb-wavelet-rct.jp2", 3, 16, 16)]
    [InlineData("jpx-rgb-tiled-wavelet.jp2", 3, 16, 16)]
    public void Decodes_a_reversible_fixture_with_a_wavelet_decomposition(
        string name,
        int components,
        int width,
        int height)
    {
        var payload = File.ReadAllBytes(Fixture(name));
        var expected = File.ReadAllBytes(Fixture(name + ".expected.bin"));

        Assert.True(JpxSamples.TryDecode(payload, Budget, out var image, out var outcome));
        Assert.Equal(JpxSampleOutcome.Decoded, outcome);
        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        Assert.Equal(components, image.Planes.Length);
        Assert.Equal(expected, Interleave(image, components));
    }

    /// <summary>The quantization marker's exponents are read for every sub-band, in the marker's order.</summary>
    [Fact]
    public void Reads_every_sub_band_exponent_a_wavelet_codestream_states()
    {
        Assert.True(JpxCodestream.TryReadLayout(File.ReadAllBytes(Fixture("jpx-gray-wavelet.jp2")), out var layout));

        Assert.Equal(2, layout.DecompositionLevels);
        Assert.Equal([8, 9, 9, 10, 9, 9, 10], layout.SubBandExponents);
        Assert.All(layout.SubBandMantissas, mantissa => Assert.Equal(0, mantissa));
    }

    /// <summary>A colour codestream that states the reversible component transform is recorded and applied.</summary>
    [Fact]
    public void Reads_the_reversible_component_transform_a_colour_codestream_states()
    {
        Assert.True(JpxCodestream.TryReadLayout(File.ReadAllBytes(Fixture("jpx-rgb-wavelet-rct.jp2")), out var layout));

        Assert.True(layout.ComponentTransform);
        Assert.True(layout.Reversible);
        Assert.Equal(3, layout.Components.Length);
    }

    /// <summary>A component transform over anything but three components is refused rather than guessed at.</summary>
    [Fact]
    public void Refuses_a_component_transform_outside_three_components()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));
        payload[CodSegment(payload) + 4] = 1;

        Assert.False(JpxSamples.TryDecode(payload, Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>The interleaving the read model ships agrees with the one this file compares against.</summary>
    [Fact]
    public void Interleaves_the_planes_the_way_the_read_model_states_them()
    {
        Assert.True(JpxSamples.TryDecode(File.ReadAllBytes(Fixture("jpx-rgb-reversible.jp2")), Budget, out var image, out _));

        var (format, pixels) = JpxSamples.Interleave(image);

        Assert.Equal("Rgb24", format);
        Assert.Equal(Interleave(image, 3), pixels.ToArray());
    }

    /// <summary>An image whose samples do not fit the caller's budget is measured and refused, not decoded.</summary>
    [Fact]
    public void Refuses_an_image_that_needs_more_samples_than_the_budget()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-rgb-reversible.jp2"));

        Assert.False(JpxSamples.TryDecode(payload, 767, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.TooLarge, outcome);
    }

    /// <summary>A budget of zero holds nothing, which is not the same answer as damage.</summary>
    [Fact]
    public void Holds_nothing_for_a_budget_of_zero()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));

        Assert.False(JpxSamples.TryDecode(payload, 0, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.TooLarge, outcome);
    }

    /// <summary>
    /// A lossy fixture decodes within the two levels ADR-005 allows for the irreversible transform, with and
    /// without the irreversible colour transform.
    /// </summary>
    /// <param name="name">The fixture file name.</param>
    [Theory]
    [InlineData("jpx-rgb-lossy.jp2")]
    [InlineData("jpx-rgb-lossy-rct.jp2")]
    public void Decodes_a_lossy_fixture_within_the_two_level_tolerance(string name)
    {
        var payload = File.ReadAllBytes(Fixture(name));
        var expected = File.ReadAllBytes(Fixture(name + ".expected.bin"));

        Assert.True(JpxSamples.TryDecode(payload, Budget, out var image, out var outcome));
        Assert.Equal(JpxSampleOutcome.Decoded, outcome);
        Assert.Equal(16, image.Width);
        Assert.Equal(16, image.Height);
        Assert.Equal(3, image.Planes.Length);

        var actual = Interleave(image, 3);
        var worst = 0;

        for (var index = 0; index < actual.Length; index++)
        {
            worst = Math.Max(worst, Math.Abs(actual[index] - expected[index]));
        }

        Assert.True(worst <= 2, $"{name} differs by {worst} level(s), above the two ADR-005 allows");
    }

    /// <summary>Every variant fixture this build refuses is reported as a variant, not as damage.</summary>
    /// <param name="name">The fixture file name.</param>
    [Theory]
    [InlineData("jpx-variant-bypass.jp2")]
    [InlineData("jpx-variant-reset.jp2")]
    [InlineData("jpx-variant-termination.jp2")]
    [InlineData("jpx-variant-vertical-causal.jp2")]
    [InlineData("jpx-variant-segmentsymbol.jp2")]
    [InlineData("jpx-variant-precincts.jp2")]
    [InlineData("jpx-variant-progression.jp2")]
    [InlineData("jpx-variant-subsampling.jp2")]
    [InlineData("jpx-variant-tileorigin.jp2")]
    [InlineData("jpx-variant-tileparts.jp2")]
    public void Refuses_a_variant_fixture_as_a_variant(string name)
    {
        Assert.False(JpxSamples.TryDecode(File.ReadAllBytes(Fixture(name)), Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>The variant fixtures state the fields whose refusal they pin.</summary>
    [Fact]
    public void Reads_the_fields_the_variant_fixtures_state()
    {
        Assert.Equal(1, Layout("jpx-variant-bypass.jp2").CodeBlockStyle);
        Assert.Equal(2, Layout("jpx-variant-reset.jp2").CodeBlockStyle);
        Assert.Equal(4, Layout("jpx-variant-termination.jp2").CodeBlockStyle);
        Assert.Equal(8, Layout("jpx-variant-vertical-causal.jp2").CodeBlockStyle);
        Assert.Equal(32, Layout("jpx-variant-segmentsymbol.jp2").CodeBlockStyle);
        Assert.Equal(1, Layout("jpx-variant-precincts.jp2").CodingStyle);
        Assert.Equal(1, Layout("jpx-variant-progression.jp2").ProgressionOrder);
        Assert.Equal(2, Layout("jpx-variant-subsampling.jp2").Components[0].HorizontalSubsampling);
        Assert.Equal(2, Layout("jpx-variant-subsampling.jp2").Components[0].VerticalSubsampling);
        Assert.Equal(2, Layout("jpx-variant-tileorigin.jp2").OriginX);
        Assert.Equal(1, Layout("jpx-variant-tileorigin.jp2").TileOriginX);
        Assert.Equal(3, File.ReadAllBytes(Fixture("jpx-variant-tileparts.jp2")).Count(value => value == 0x90));
    }

    /// <summary>The scalar expounded quantization a lossy codestream states is read in full.</summary>
    [Fact]
    public void Reads_the_scalar_expounded_quantization_a_lossy_codestream_states()
    {
        Assert.True(JpxCodestream.TryReadLayout(File.ReadAllBytes(Fixture("jpx-rgb-lossy-rct.jp2")), out var layout));

        Assert.Equal(2, layout.QuantizationStyle);
        Assert.Equal(2, layout.GuardBits);
        Assert.False(layout.Reversible);
        Assert.True(layout.ComponentTransform);
        Assert.Equal([13, 13, 13, 13, 12, 12, 12, 10, 10, 10, 10, 10, 10], layout.SubBandExponents);
        Assert.Equal([1824, 1792, 1792, 1760, 1872, 1872, 1896, 5, 5, 71, 2003, 2003, 1890], layout.SubBandMantissas);
    }

    /// <summary>A payload cut in half states no end and cannot be decoded to the samples it promises.</summary>
    [Fact]
    public void Refuses_a_payload_cut_before_its_last_tile_part()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));

        Assert.False(JpxSamples.TryDecode(payload.AsSpan(0, payload.Length / 2).ToArray(), Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Damaged, outcome);
    }

    /// <summary>A per-component override marker is refused rather than read as the shared markers.</summary>
    [Fact]
    public void Refuses_a_codestream_with_a_component_override()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-raw.j2k"));
        var start = 0;

        while (start + 1 < payload.Length && !(payload[start] == 0xFF && payload[start + 1] == 0x90))
        {
            start++;
        }

        Assert.True(start + 1 < payload.Length);

        // A QCC marker segment before the first tile-part: Cqcc 0, one exponent byte.
        byte[] overrideMarker = [0xFF, 0x5D, 0x00, 0x05, 0x00, 0x01, 0x00];
        var withOverride = payload[..start].Concat(overrideMarker).Concat(payload[start..]).ToArray();

        Assert.False(JpxSamples.TryDecode(withOverride, Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>A codestream whose wavelet and quantization style disagree is refused.</summary>
    [Fact]
    public void Refuses_a_codestream_that_states_the_irreversible_wavelet_with_no_quantization()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));
        payload[CodSegment(payload) + 9] = 0;

        Assert.False(JpxSamples.TryDecode(payload, Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>
    /// A codestream whose <c>COD</c> states a decomposition level the <c>QCD</c> has no exponents for is
    /// refused rather than read against the wrong bands.
    /// </summary>
    [Fact]
    public void Refuses_a_decomposition_the_quantization_does_not_cover()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));
        payload[CodSegment(payload) + 5] = 1;

        Assert.False(JpxSamples.TryDecode(payload, Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>A codestream that states precincts is refused: only one precinct per band is read.</summary>
    [Fact]
    public void Refuses_a_codestream_that_states_precincts()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));
        payload[CodSegment(payload)] = 1;

        Assert.False(JpxSamples.TryDecode(payload, Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>A codestream whose code-blocks state a coding style beyond the default is refused.</summary>
    [Fact]
    public void Refuses_a_codestream_that_states_a_code_block_style()
    {
        var payload = File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2"));
        payload[CodSegment(payload) + 8] = 1;

        Assert.False(JpxSamples.TryDecode(payload, Budget, out _, out var outcome));
        Assert.Equal(JpxSampleOutcome.Variant, outcome);
    }

    /// <summary>The path of a committed JPEG 2000 fixture.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <returns>The absolute path under the test assets folder.</returns>
    private static string Fixture(string name) => Path.Combine(TestAssets.Folder, "jpx", name);

    /// <summary>Reads a fixture's main-header layout, insisting that it parses.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <returns>The layout.</returns>
    private static JpxLayout Layout(string name)
    {
        Assert.True(JpxCodestream.TryReadLayout(File.ReadAllBytes(Fixture(name)), out var layout));
        return layout;
    }

    /// <summary>Finds where a codestream's <c>COD</c> segment starts, insisting that the fixture carries one.</summary>
    /// <param name="payload">The codestream to search.</param>
    /// <returns>The index of the segment's first field, after the marker and its length.</returns>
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

    /// <summary>Interleaves the planes the way a reader hands pixels back.</summary>
    /// <param name="image">The decoded image.</param>
    /// <param name="components">The number of components to interleave.</param>
    /// <returns>One byte per sample, components interleaved per pixel.</returns>
    private static byte[] Interleave(JpxSampleImage image, int components)
    {
        var width = image.Planes[0].Width;
        var height = image.Planes[0].Height;
        var bytes = new byte[width * height * components];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                for (var component = 0; component < components; component++)
                {
                    var sample = image.Planes[component].Samples[(y * width) + x];
                    bytes[(((y * width) + x) * components) + component] = (byte)sample;
                }
            }
        }

        return bytes;
    }
}
