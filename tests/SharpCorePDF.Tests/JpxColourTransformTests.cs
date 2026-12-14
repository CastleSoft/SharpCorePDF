using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the inverse reversible colour transform: the arithmetic the standard states, its arithmetic floor on
/// a negative sum, and the plane sets it refuses.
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

    /// <summary>A plane set that is not three equal-length planes is refused, leaving the samples untouched.</summary>
    [Fact]
    public void Refuses_a_plane_set_the_transform_cannot_apply_to()
    {
        Assert.False(JpxColourTransform.InverseRct([]));
        Assert.False(JpxColourTransform.InverseRct([new JpxPlane(1, 1, [1]), new JpxPlane(1, 1, [2])]));

        var uneven = Planes([1, 2], [3, 4], [5]);
        Assert.False(JpxColourTransform.InverseRct(uneven));
        Assert.Equal([1, 2], uneven[0].Samples);
    }

    /// <summary>Builds one-sample-per-plane values into planes of the same length.</summary>
    /// <param name="first">The first plane's samples.</param>
    /// <param name="second">The second plane's samples.</param>
    /// <param name="third">The third plane's samples.</param>
    /// <returns>The planes.</returns>
    private static JpxPlane[] Planes(int[] first, int[] second, int[] third) =>
        [new JpxPlane(first.Length, 1, first), new JpxPlane(second.Length, 1, second), new JpxPlane(third.Length, 1, third)];
}