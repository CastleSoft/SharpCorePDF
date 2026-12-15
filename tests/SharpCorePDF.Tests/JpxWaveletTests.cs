using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the inverse 5/3 and 9/7 lifting on lines and tiles whose geometry the fixture set does not state, so
/// the parity of the origin and a line of one sample are pinned rather than assumed.
/// </summary>
/// <remarks>
/// The 5/3 expected values follow the two-pass form of OpenJPEG's <c>opj_dwt_decode_1_</c>: the low-pass and
/// high-pass samples are interleaved by the origin's parity, the update step divides by four with a rounding of
/// two, and the prediction step halves. The 9/7 values follow <c>opj_v8dwt_decode</c>: scaling by K and the
/// reference's high-pass factor, then the four lifting steps with repeated edge samples.
/// <see cref="JpxSamplesTests"/> holds the whole decoder to OpenJPEG's pixels; these tests are the small cases
/// around that comparison.
/// </remarks>
public sealed class JpxWaveletTests
{
    /// <summary>A four-sample line with an even origin lifts to the interleaved values the standard states.</summary>
    [Fact]
    public void Inverts_a_line_whose_origin_is_even()
    {
        var samples = new[] { 10, 20, 1, 2 };

        Assert.True(JpxWavelet.Inverse53(samples, 4, 1, decompositionLevels: 1, originX: 0, originY: 0));
        Assert.Equal([9, 15, 19, 21], samples);
    }

    /// <summary>A line whose first coordinate is odd interleaves the other way round.</summary>
    [Fact]
    public void Inverts_a_line_whose_origin_is_odd()
    {
        var samples = new[] { 10, 1, 2 };

        Assert.True(JpxWavelet.Inverse53(samples, 3, 1, decompositionLevels: 1, originX: 1, originY: 0));
        Assert.Equal([10, 9, 11], samples);
    }

    /// <summary>A single sample is left alone, not divided or refused.</summary>
    [Fact]
    public void Leaves_a_single_sample_alone()
    {
        var samples = new[] { 7 };

        Assert.True(JpxWavelet.Inverse53(samples, 1, 1, decompositionLevels: 1, originX: 0, originY: 0));
        Assert.Equal([7], samples);
    }

    /// <summary>A geometry that cannot hold the levels a header states is refused rather than read past.</summary>
    [Fact]
    public void Refuses_a_geometry_whose_resolutions_would_be_empty()
    {
        var samples = new int[4];

        Assert.False(JpxWavelet.Inverse53(samples, 2, 2, decompositionLevels: 2, originX: 1, originY: 1));
        Assert.False(JpxWavelet.Inverse53([], 0, 1, decompositionLevels: 0, originX: 0, originY: 0));
    }

    /// <summary>A four-sample floating-point line with an even origin lifts to the reference values.</summary>
    [Fact]
    public void Inverts_a_9_7_line_whose_origin_is_even()
    {
        var samples = new[] { 10f, 20f, 1f, 2f };

        Assert.True(JpxWavelet.Inverse97(samples, 4, 1, decompositionLevels: 1, originX: 0, originY: 0));
        Assert.Equal(7.91662f, samples[0], 3);
        Assert.Equal(14.9843f, samples[1], 3);
        Assert.Equal(19.04176f, samples[2], 3);
        Assert.Equal(24.03126f, samples[3], 3);
    }

    /// <summary>A floating-point line whose first coordinate is odd interleaves the other way round.</summary>
    [Fact]
    public void Inverts_a_9_7_line_whose_origin_is_odd()
    {
        var samples = new[] { 10f, 1f, 2f };

        Assert.True(JpxWavelet.Inverse97(samples, 3, 1, decompositionLevels: 1, originX: 1, originY: 0));
        Assert.Equal(10.68708f, samples[0], 3);
        Assert.Equal(8.50005f, samples[1], 3);
        Assert.Equal(12.31282f, samples[2], 3);
    }

    /// <summary>A single floating-point sample is left alone, not scaled or refused.</summary>
    [Fact]
    public void Leaves_a_single_sample_alone_with_the_9_7_transform()
    {
        var samples = new[] { 7f };

        Assert.True(JpxWavelet.Inverse97(samples, 1, 1, decompositionLevels: 1, originX: 0, originY: 0));
        Assert.Equal([7f], samples);
    }

    /// <summary>The 9/7 transform refuses a null buffer, a bad extent and empty resolutions.</summary>
    [Fact]
    public void Refuses_arguments_the_9_7_transform_cannot_apply_to()
    {
        Assert.Throws<ArgumentNullException>(() => JpxWavelet.Inverse97(null!, 1, 1, 0, 0, 0));
        Assert.False(JpxWavelet.Inverse97([1f], 0, 1, decompositionLevels: 0, originX: 0, originY: 0));
        Assert.False(JpxWavelet.Inverse97([1f], 1, 1, decompositionLevels: -1, originX: 0, originY: 0));
        Assert.False(JpxWavelet.Inverse97(new float[4], 2, 2, decompositionLevels: 2, originX: 1, originY: 1));
        Assert.False(JpxWavelet.Inverse97([], 1, 1, decompositionLevels: 1, originX: 0, originY: 0));
    }

    /// <summary>Zero decomposition levels leave the 9/7 buffer untouched.</summary>
    [Fact]
    public void Leaves_a_9_7_buffer_without_decomposition_levels_alone()
    {
        var samples = new[] { 1.5f, -2.5f };

        Assert.True(JpxWavelet.Inverse97(samples, 2, 1, decompositionLevels: 0, originX: 0, originY: 0));
        Assert.Equal([1.5f, -2.5f], samples);
    }
}
