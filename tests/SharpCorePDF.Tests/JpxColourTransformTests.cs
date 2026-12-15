using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the inverse colour transforms: the reversible integer arithmetic the standard states, its arithmetic
/// floor on a negative sum, the irreversible floating-point matrix, and the plane sets both refuse.
/// </summary>
public sealed class JpxColourTransformTests
{
    /// <summary>Luminance and the two chrominances become red, green and blue in place.</summary>
    [Fact]
    public void Inverts_the_reversible_colour_transform()
    {
        var planes = Planes([10], [1], [2]);

        Assert.True(JpxColourTransform.InverseRct(planes));
        Assert.Equal([12], planes[0].Samples);
        Assert.Equal([10], planes[1].Samples);
        Assert.Equal([11], planes[2].Samples);
    }

    /// <summary>A negative chrominance sum floors, which is the arithmetic shift the standard states.</summary>
    [Fact]
    public void Floors_a_negative_chrominance_sum()
    {
        var planes = Planes([0], [-1], [-2]);

        Assert.True(JpxColourTransform.InverseRct(planes));
        Assert.Equal([-1], planes[0].Samples);
        Assert.Equal([1], planes[1].Samples);
        Assert.Equal([0], planes[2].Samples);
    }

    /// <summary>Every sample position is transformed from its own three input samples.</summary>
    [Fact]
    public void Transforms_every_sample_of_multi_sample_planes()
    {
        var planes = Planes([10, -5], [1, 3], [2, -4]);

        Assert.True(JpxColourTransform.InverseRct(planes));
        Assert.Equal([12, -8], planes[0].Samples);
        Assert.Equal([10, -4], planes[1].Samples);
        Assert.Equal([11, -1], planes[2].Samples);
    }

    /// <summary>A null plane set is a caller mistake rather than a refused transform.</summary>
    [Fact]
    public void Refuses_a_null_plane_set()
    {
        Assert.Throws<ArgumentNullException>(() => JpxColourTransform.InverseRct(null!));
    }

    /// <summary>A plane set that is not three equal-length planes is refused, leaving the samples untouched.</summary>
    [Fact]
    public void Refuses_a_plane_set_the_transform_cannot_apply_to()
    {
        Assert.False(JpxColourTransform.InverseRct([]));
        Assert.False(JpxColourTransform.InverseRct([new JpxPlane(1, 1, [1]), new JpxPlane(1, 1, [2])]));
        Assert.False(JpxColourTransform.InverseRct(Planes([1], [2], [3], [4])));

        var shortChromaBlue = Planes([1, 2], [3], [4, 5]);
        Assert.False(JpxColourTransform.InverseRct(shortChromaBlue));
        Assert.Equal([1, 2], shortChromaBlue[0].Samples);

        var uneven = Planes([1, 2], [3, 4], [5]);
        Assert.False(JpxColourTransform.InverseRct(uneven));
        Assert.Equal([1, 2], uneven[0].Samples);
    }

    /// <summary>The irreversible transform turns luminance and both chrominances into red, green and blue.</summary>
    [Fact]
    public void Inverts_the_irreversible_colour_transform()
    {
        float[] luminance = [100f, 10f];
        float[] chromaBlue = [10f, -5f];
        float[] chromaRed = [20f, -4f];

        Assert.True(JpxColourTransform.InverseIct(luminance, chromaBlue, chromaRed));
        Assert.Equal(128.04f, luminance[0], 2);
        Assert.Equal(82.276f, chromaBlue[0], 2);
        Assert.Equal(117.72f, chromaRed[0], 2);
        Assert.Equal(4.392f, luminance[1], 2);
        Assert.Equal(14.577f, chromaBlue[1], 2);
        Assert.Equal(1.14f, chromaRed[1], 2);
    }

    /// <summary>A null plane of the irreversible transform is a caller mistake rather than a refused transform.</summary>
    [Fact]
    public void Refuses_a_null_irreversible_plane()
    {
        Assert.Throws<ArgumentNullException>(() => JpxColourTransform.InverseIct(null!, [], []));
        Assert.Throws<ArgumentNullException>(() => JpxColourTransform.InverseIct([], null!, []));
        Assert.Throws<ArgumentNullException>(() => JpxColourTransform.InverseIct([], [], null!));
    }

    /// <summary>Irreversible planes whose lengths differ are refused, leaving the samples untouched.</summary>
    [Fact]
    public void Refuses_an_irreversible_plane_set_the_transform_cannot_apply_to()
    {
        float[] luminance = [1f, 2f];
        float[] chromaBlue = [3f, 4f];
        float[] shortRed = [5f];

        Assert.False(JpxColourTransform.InverseIct(luminance, chromaBlue, shortRed));
        Assert.Equal([1f, 2f], luminance);
        Assert.False(JpxColourTransform.InverseIct(luminance, [3f], chromaBlue));
        Assert.Equal([1f, 2f], luminance);
    }

    /// <summary>Builds one-sample-per-plane values into planes of the same length.</summary>
    /// <param name="first">The first plane's samples.</param>
    /// <param name="second">The second plane's samples.</param>
    /// <param name="third">The third plane's samples.</param>
    /// <returns>The planes.</returns>
    private static JpxPlane[] Planes(int[] first, int[] second, int[] third) =>
        [new JpxPlane(first.Length, 1, first), new JpxPlane(second.Length, 1, second), new JpxPlane(third.Length, 1, third)];

    /// <summary>Builds four equal-length planes.</summary>
    /// <param name="first">The first plane's samples.</param>
    /// <param name="second">The second plane's samples.</param>
    /// <param name="third">The third plane's samples.</param>
    /// <param name="fourth">The fourth plane's samples.</param>
    /// <returns>The four planes.</returns>
    private static JpxPlane[] Planes(int[] first, int[] second, int[] third, int[] fourth) =>
    [
        new JpxPlane(first.Length, 1, first),
        new JpxPlane(second.Length, 1, second),
        new JpxPlane(third.Length, 1, third),
        new JpxPlane(fourth.Length, 1, fourth),
    ];
}