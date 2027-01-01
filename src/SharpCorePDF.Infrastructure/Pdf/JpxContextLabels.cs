namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The tier-1 context labels of ISO/IEC 15444-1 Annex D, which choose one of the nineteen MQ contexts a
/// code-block uses.
/// </summary>
/// <remarks>
/// <para>
/// The nineteen contexts are laid out as nine zero-coding (<c>0..8</c>), five sign (<c>9..13</c>), three
/// magnitude-refinement (<c>14..16</c>), one aggregation (<c>17</c>) and one uniform (<c>18</c>). This type
/// covers the labels the three bit-plane passes need; the aggregation and uniform contexts are used by the
/// run-length and cleanup rules and are named there.
/// </para>
/// <para>
/// The rules are the ones OpenJPEG states in <c>t1_generate_luts.c</c> and <c>t1.c</c>, ported as functions
/// rather than as a hand-typed table, so a neighbour count is tested as a count instead of a packed flag word.
/// </para>
/// </remarks>
internal static class JpxContextLabels
{
    /// <summary>The first zero-coding context.</summary>
    public const int ZeroCodingBase = 0;

    /// <summary>The first sign context.</summary>
    public const int SignBase = 9;

    /// <summary>The first magnitude-refinement context.</summary>
    public const int MagnitudeBase = 14;

    /// <summary>Chooses the zero-coding context a coefficient's neighbours select.</summary>
    /// <param name="orientation">The subband orientation: <c>0</c> LL, <c>1</c> HL, <c>2</c> LH, <c>3</c> HH.</param>
    /// <param name="horizontal">The number of significant horizontal neighbours (<c>0..2</c>).</param>
    /// <param name="vertical">The number of significant vertical neighbours (<c>0..2</c>).</param>
    /// <param name="diagonal">The number of significant diagonal neighbours (<c>0..4</c>).</param>
    /// <returns>A context in <c>0..8</c>.</returns>
    public static int ZeroCodingContext(int orientation, int horizontal, int vertical, int diagonal)
    {
        if (orientation == 1)
        {
            (horizontal, vertical) = (vertical, horizontal);
            orientation = 0;
        }

        if (orientation == 3)
        {
            return ZeroCodingHighHighContext(horizontal, vertical, diagonal);
        }

        if (horizontal == 0)
        {
            return ZeroCodingWithoutHorizontalContext(vertical, diagonal);
        }

        if (horizontal == 1)
        {
            return ZeroCodingWithOneHorizontalContext(vertical, diagonal);
        }

        return 8;
    }

    private static int ZeroCodingHighHighContext(int horizontal, int vertical, int diagonal)
    {
        var sum = horizontal + vertical;

        if (diagonal == 0)
        {
            return HighHighNoDiagonalContext(sum);
        }

        if (diagonal == 1)
        {
            return HighHighOneDiagonalContext(sum);
        }

        if (diagonal == 2)
        {
            return sum == 0 ? 6 : 7;
        }

        return 8;
    }

    private static int HighHighNoDiagonalContext(int sum)
    {
        if (sum == 0)
        {
            return 0;
        }

        return sum == 1 ? 1 : 2;
    }

    private static int HighHighOneDiagonalContext(int sum)
    {
        if (sum == 0)
        {
            return 3;
        }

        return sum == 1 ? 4 : 5;
    }

    private static int ZeroCodingWithoutHorizontalContext(int vertical, int diagonal)
    {
        if (vertical == 0)
        {
            if (diagonal == 0)
            {
                return 0;
            }

            return diagonal == 1 ? 1 : 2;
        }

        return vertical == 1 ? 3 : 4;
    }

    private static int ZeroCodingWithOneHorizontalContext(int vertical, int diagonal)
    {
        if (vertical == 0)
        {
            return diagonal == 0 ? 5 : 6;
        }

        return 7;
    }

    /// <summary>Chooses the sign context from the horizontal and vertical sign contributions.</summary>
    /// <param name="horizontalSign">The horizontal contribution, in <c>-1..1</c>.</param>
    /// <param name="verticalSign">The vertical contribution, in <c>-1..1</c>.</param>
    /// <returns>A context in <c>9..13</c>.</returns>
    public static int SignContext(int horizontalSign, int verticalSign)
    {
        if (horizontalSign < 0)
        {
            horizontalSign = -horizontalSign;
            verticalSign = -verticalSign;
        }

        if (horizontalSign == 0)
        {
            return verticalSign == 0 ? SignBase : SignBase + 1;
        }

        if (verticalSign == -1)
        {
            return SignBase + 2;
        }

        if (verticalSign == 0)
        {
            return SignBase + 3;
        }

        return SignBase + 4;
    }

    /// <summary>Chooses the magnitude-refinement context for a coefficient that is already significant.</summary>
    /// <param name="hasSignificantNeighbours">Whether any of its eight neighbours is significant.</param>
    /// <param name="alreadyRefined">Whether it has been refined in an earlier bit-plane.</param>
    /// <returns>A context in <c>14..16</c>.</returns>
    public static int MagnitudeContext(bool hasSignificantNeighbours, bool alreadyRefined)
    {
        if (alreadyRefined)
        {
            return MagnitudeBase + 2;
        }

        return hasSignificantNeighbours ? MagnitudeBase + 1 : MagnitudeBase;
    }

    /// <summary>Predicts a coefficient's sign bit from its horizontal and vertical neighbours.</summary>
    /// <param name="horizontalSign">The horizontal contribution, in <c>-1..1</c>.</param>
    /// <param name="verticalSign">The vertical contribution, in <c>-1..1</c>.</param>
    /// <returns><c>0</c> or <c>1</c>, the bit the coded sign is exclusive-or'd with.</returns>
    public static int SignPrediction(int horizontalSign, int verticalSign)
    {
        if (horizontalSign == 0 && verticalSign == 0)
        {
            return 0;
        }

        if (horizontalSign > 0 || (horizontalSign == 0 && verticalSign > 0))
        {
            return 0;
        }

        return 1;
    }
}
