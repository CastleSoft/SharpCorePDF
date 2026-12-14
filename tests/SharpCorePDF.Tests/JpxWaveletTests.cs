using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the inverse 5/3 lifting on lines and tiles whose geometry the fixture set does not state, so the
/// parity of the origin and a line of one sample are pinned rather than assumed.
/// </summary>
/// <remarks>
/// The expected values follow the two-pass form of OpenJPEG's <c>opj_dwt_decode_1_</c>: the low-pass and
/// high-pass samples are interleaved by the origin's parity, the update step divides by four with a rounding of
/// two, and the prediction step halves. <see cref="JpxSamplesTests"/> holds the whole decoder to OpenJPEG's
/// pixels; these tests are the small cases around that comparison.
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
}
