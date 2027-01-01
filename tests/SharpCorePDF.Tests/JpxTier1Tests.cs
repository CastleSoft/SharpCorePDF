using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the tier-1 bit-plane decoder's boundary and of the case where there is nothing to decode: a block
/// that states no pass carries no coefficient, and a block outside the geometry or style this port states is
/// refused rather than decoded wrongly.
/// </summary>
/// <remarks>
/// What the three passes actually reconstruct is pinned end to end by <see cref="JpxSamplesTests"/>, which
/// compares a decoded OpenJPEG codestream with the pixels committed beside it. These tests cover the answers
/// that comparison cannot reach because they need no bitstream.
/// </remarks>
public sealed class JpxTier1Tests
{
    /// <summary>A code-block that states no coding pass carries no coefficient at all.</summary>
    [Fact]
    public void Returns_no_coefficient_for_a_code_block_without_passes()
    {
        Assert.True(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 2, 0, 1, 0, 0), out var coefficients));
        Assert.Equal(new int[4], coefficients);
    }

    /// <summary>A code-block style beyond the default is refused rather than decoded as if it were absent.</summary>
    /// <param name="style">The code-block style flags.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(0x20)]
    public void Refuses_a_code_block_style_that_is_not_the_default(int style) =>
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 2, 0, 1, 1, style), out _));

    /// <summary>A geometry or bit-plane count outside what this decoder accepts is refused.</summary>
    [Fact]
    public void Refuses_a_request_outside_the_geometry_it_accepts()
    {
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(0, 2, 0, 1, 1, 0), out _));
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 0, 0, 1, 1, 0), out _));
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(1025, 2, 0, 1, 1, 0), out _));
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 2, 4, 1, 1, 0), out _));
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 2, 0, 0, 1, 0), out _));
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 2, 0, 31, 1, 0), out _));
        Assert.False(JpxTier1.TryDecode([0x00, 0x00], new JpxTier1.Parameters(2, 2, 0, 1, -1, 0), out _));
    }
}
