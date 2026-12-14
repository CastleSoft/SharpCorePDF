using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the tier-1 context labels (ISO/IEC 15444-1 Annex D): the zero-coding, sign, magnitude-refinement
/// and sign-prediction rules, pinned against the mappings OpenJPEG states in <c>t1_generate_luts.c</c> and
/// <c>t1.c</c>.
/// </summary>
public sealed class JpxContextLabelsTests
{
    /// <summary>The zero-coding context for a neighbour pattern and subband orientation.</summary>
    /// <param name="orientation">The orientation: 0 LL, 1 HL, 2 LH, 3 HH.</param>
    /// <param name="horizontal">The significant horizontal neighbours.</param>
    /// <param name="vertical">The significant vertical neighbours.</param>
    /// <param name="diagonal">The significant diagonal neighbours.</param>
    /// <param name="expected">The context in 0..8.</param>
    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 1, 1)]
    [InlineData(0, 0, 0, 2, 2)]
    [InlineData(0, 0, 1, 0, 3)]
    [InlineData(0, 0, 2, 0, 4)]
    [InlineData(0, 1, 0, 0, 5)]
    [InlineData(0, 1, 0, 1, 6)]
    [InlineData(0, 1, 1, 0, 7)]
    [InlineData(0, 2, 0, 0, 8)]
    [InlineData(1, 0, 0, 0, 0)]
    [InlineData(1, 1, 0, 1, 3)]
    [InlineData(1, 0, 1, 0, 5)]
    [InlineData(1, 2, 0, 0, 4)]
    [InlineData(2, 0, 0, 0, 0)]
    [InlineData(2, 0, 2, 0, 4)]
    [InlineData(2, 0, 1, 0, 3)]
    [InlineData(2, 2, 0, 0, 8)]
    [InlineData(3, 0, 0, 0, 0)]
    [InlineData(3, 1, 0, 0, 1)]
    [InlineData(3, 0, 1, 0, 1)]
    [InlineData(3, 1, 1, 0, 2)]
    [InlineData(3, 0, 0, 1, 3)]
    [InlineData(3, 1, 0, 1, 4)]
    [InlineData(3, 1, 1, 1, 5)]
    [InlineData(3, 0, 0, 2, 6)]
    [InlineData(3, 1, 0, 2, 7)]
    [InlineData(3, 0, 0, 3, 8)]
    public void Chooses_the_zero_coding_context(int orientation, int horizontal, int vertical, int diagonal, int expected) =>
        Assert.Equal(expected, JpxContextLabels.ZeroCodingContext(orientation, horizontal, vertical, diagonal));

    /// <summary>The sign context for the horizontal and vertical sign contributions.</summary>
    /// <param name="horizontal">The horizontal contribution.</param>
    /// <param name="vertical">The vertical contribution.</param>
    /// <param name="expected">The context in 9..13.</param>
    [Theory]
    [InlineData(0, 0, 9)]
    [InlineData(0, 1, 10)]
    [InlineData(0, -1, 10)]
    [InlineData(1, 0, 12)]
    [InlineData(1, 1, 13)]
    [InlineData(1, -1, 11)]
    [InlineData(-1, 0, 12)]
    [InlineData(-1, 1, 11)]
    [InlineData(-1, -1, 13)]
    public void Chooses_the_sign_context(int horizontal, int vertical, int expected) =>
        Assert.Equal(expected, JpxContextLabels.SignContext(horizontal, vertical));

    /// <summary>The magnitude-refinement context depends on neighbours and on an earlier refinement.</summary>
    /// <param name="hasSignificantNeighbours">Whether a neighbour is significant.</param>
    /// <param name="alreadyRefined">Whether the coefficient was refined before.</param>
    /// <param name="expected">The context in 14..16.</param>
    [Theory]
    [InlineData(false, false, 14)]
    [InlineData(true, false, 15)]
    [InlineData(false, true, 16)]
    [InlineData(true, true, 16)]
    public void Chooses_the_magnitude_context(bool hasSignificantNeighbours, bool alreadyRefined, int expected) =>
        Assert.Equal(expected, JpxContextLabels.MagnitudeContext(hasSignificantNeighbours, alreadyRefined));

    /// <summary>The sign prediction bit the cleanup pass exclusive-or's a coded sign with.</summary>
    /// <param name="horizontal">The horizontal contribution.</param>
    /// <param name="vertical">The vertical contribution.</param>
    /// <param name="expected">The predicted bit.</param>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(1, -1, 0)]
    [InlineData(0, -1, 1)]
    [InlineData(-1, 0, 1)]
    [InlineData(-1, 1, 1)]
    [InlineData(-1, -1, 1)]
    public void Predicts_the_sign_bit(int horizontal, int vertical, int expected) =>
        Assert.Equal(expected, JpxContextLabels.SignPrediction(horizontal, vertical));
}
