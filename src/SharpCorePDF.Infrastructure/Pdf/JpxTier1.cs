namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The tier-1 bit-plane decoder of ISO/IEC 15444-1 Annex D, which turns one code-block's coding passes back
/// into the quantised coefficients of a sub-band.
/// </summary>
/// <remarks>
/// <para>
/// A code-block is decoded one coding pass at a time: a cleanup pass at its most significant bit-plane, then a
/// significance, a magnitude-refinement and a cleanup pass for every bit-plane below that one. Each pass walks
/// the coefficients in vertical stripes of four rows, and every decision is taken by <see cref="JpxMqDecoder"/>
/// with the context <see cref="JpxContextLabels"/> derives from the eight neighbours' significance and sign.
/// The cleanup pass also carries the run-length mode, which codes four insignificant coefficients of a stripe
/// with one aggregation bit and a two-bit index.
/// </para>
/// <para>
/// The values returned are in the doubled domain the coder reconstructs in: a coefficient whose most
/// significant bit-plane is <c>p</c> comes out as <c>±1.5 x 2^p</c>, twice the midpoint of the interval it
/// occupies. The reference decoder halves them when it copies a code-block into the tile buffer for the
/// reversible transform, and the caller here does the same.
/// </para>
/// <para>
/// Only the default code-block style is ported, so a block that selects the bypass, reset, termination,
/// vertical-causal, predictable-termination or segmentation-symbol modes is refused rather than decoded
/// wrongly; the caller then keeps the payload undecoded, which is the answer this library already gives for a
/// filter it cannot read.
/// </para>
/// </remarks>
internal static class JpxTier1
{
    /// <summary>The aggregation context the cleanup pass's run-length mode uses.</summary>
    private const int AggregationContext = 17;

    /// <summary>The uniform context the run-length mode's two-bit index uses.</summary>
    private const int UniformContext = 18;

    /// <summary>The zero-coding context of a coefficient with no significant neighbour, whose state the standard seeds.</summary>
    private const int NeutralZeroCodingContext = 0;

    /// <summary>The largest code-block edge this decoder accepts, so a lying header cannot ask for a huge buffer.</summary>
    private const int MaximumEdge = 1024;

    /// <summary>The largest number of bit-planes a code-block can state, within the sample precision the standard allows.</summary>
    private const int MaximumBitPlanes = 30;

    /// <summary>Decodes one code-block's coding passes into its reconstructed coefficients.</summary>
    /// <param name="codeBlock">The code-block's bytes, without any packet header.</param>
    /// <param name="parameters">The code-block's geometry, coding passes and style.</param>
    /// <param name="coefficients">The reconstructed values, row-major, in the doubled domain.</param>
    /// <returns><see langword="true"/> when the block was decoded within the boundary this type states.</returns>
    public static bool TryDecode(
        ReadOnlySpan<byte> codeBlock,
        Parameters parameters,
        out int[] coefficients)
    {
        coefficients = [];

        if (parameters.Width <= 0 || parameters.Height <= 0
            || parameters.Width > MaximumEdge || parameters.Height > MaximumEdge)
        {
            return false;
        }

        if (parameters.Orientation is < 0 or > 3
            || parameters.BitPlanes is < 1 or > MaximumBitPlanes
            || parameters.Passes < 0)
        {
            return false;
        }

        if (parameters.Style != 0)
        {
            return false;
        }

        var decoder = new Decoder(codeBlock, parameters.Width, parameters.Height, parameters.Orientation);
        decoder.Run(parameters.Passes, parameters.BitPlanes);
        coefficients = decoder.Coefficients;
        return true;
    }

    /// <summary>One code-block's geometry and coding parameters.</summary>
    /// <param name="Width">The code-block's width in coefficients.</param>
    /// <param name="Height">The code-block's height in coefficients.</param>
    /// <param name="Orientation">The sub-band orientation: <c>0</c> LL, <c>1</c> HL, <c>2</c> LH, <c>3</c> HH.</param>
    /// <param name="BitPlanes">The number of bit-planes the code-block states.</param>
    /// <param name="Passes">The number of coding passes the packets delivered.</param>
    /// <param name="Style">The code-block style the coding style marker states.</param>
    internal readonly record struct Parameters(
        int Width,
        int Height,
        int Orientation,
        int BitPlanes,
        int Passes,
        int Style);

    /// <summary>One code-block's coefficient state and the three passes that read it out of the coder.</summary>
    private sealed class Decoder
    {
        private const byte Significant = 1;

        private const byte Visited = 2;

        /// <summary>Every flag bit except <see cref="Visited"/>, to clear it at the end of a cleanup pass.</summary>
        private const byte WithoutVisited = 0xFD;

        private const byte Refined = 4;

        private const byte Negative = 8;

        private readonly JpxMqDecoder mq;

        private readonly int width;

        private readonly int height;

        private readonly int orientation;

        private readonly byte[] flags;

        private readonly int[] values;

        /// <summary>Initializes a decoder over one code-block.</summary>
        /// <param name="codeBlock">The code-block's bytes.</param>
        /// <param name="width">The code-block's width.</param>
        /// <param name="height">The code-block's height.</param>
        /// <param name="orientation">The sub-band orientation.</param>
        public Decoder(ReadOnlySpan<byte> codeBlock, int width, int height, int orientation)
        {
            this.width = width;
            this.height = height;
            this.orientation = orientation;
            mq = new JpxMqDecoder(codeBlock);
            flags = new byte[width * height];
            values = new int[width * height];
        }

        /// <summary>The reconstructed coefficients, row-major, in the doubled domain.</summary>
        public int[] Coefficients => values;

        /// <summary>Runs the coding passes the packets delivered.</summary>
        /// <param name="passes">The number of coding passes.</param>
        /// <param name="bitPlanes">The number of bit-planes the code-block states.</param>
        public void Run(int passes, int bitPlanes)
        {
            mq.ResetStates();
            mq.SetState(UniformContext, mostProbable: false, stateIndex: 46);
            mq.SetState(AggregationContext, mostProbable: false, stateIndex: 3);
            mq.SetState(NeutralZeroCodingContext, mostProbable: false, stateIndex: 4);

            var bitPlane = bitPlanes;
            var passType = 2;

            for (var pass = 0; pass < passes && bitPlane >= 1; pass++)
            {
                switch (passType)
                {
                    case 0:
                        SignificancePass(bitPlane);
                        break;
                    case 1:
                        RefinementPass(bitPlane);
                        break;
                    default:
                        CleanupPass(bitPlane);
                        break;
                }

                if (++passType == 3)
                {
                    passType = 0;
                    bitPlane--;
                }
            }
        }

        /// <summary>The significance-propagation pass: a candidate coefficient is coded where its neighbours are.</summary>
        /// <param name="bitPlane">The bit-plane the pass belongs to.</param>
        private void SignificancePass(int bitPlane)
        {
            var onePlusHalf = (1 << bitPlane) | (1 << (bitPlane - 1));

            for (var stripe = 0; stripe < height; stripe += 4)
            {
                var rows = Math.Min(4, height - stripe);

                for (var x = 0; x < width; x++)
                {
                    for (var row = 0; row < rows; row++)
                    {
                        var y = stripe + row;
                        var index = (y * width) + x;

                        if ((flags[index] & (Significant | Visited)) != 0 || !HasSignificantNeighbour(x, y))
                        {
                            continue;
                        }

                        if (mq.Decode(ZeroCodingContext(x, y)) == 0)
                        {
                            flags[index] |= Visited;
                            continue;
                        }

                        DecodeSign(x, y, onePlusHalf);
                        flags[index] |= Visited;
                    }
                }
            }
        }

        /// <summary>The magnitude-refinement pass: an already significant coefficient codes its next bit.</summary>
        /// <param name="bitPlane">The bit-plane the pass belongs to.</param>
        private void RefinementPass(int bitPlane)
        {
            var half = 1 << (bitPlane - 1);

            for (var stripe = 0; stripe < height; stripe += 4)
            {
                var rows = Math.Min(4, height - stripe);

                for (var x = 0; x < width; x++)
                {
                    for (var row = 0; row < rows; row++)
                    {
                        var y = stripe + row;
                        var index = (y * width) + x;

                        if ((flags[index] & (Significant | Visited)) == Significant)
                        {
                            RefineCoefficient(x, y, index, half);
                        }
                    }
                }
            }
        }

        private void RefineCoefficient(int x, int y, int index, int half)
        {
            var context = JpxContextLabels.MagnitudeContext(
                HasSignificantNeighbour(x, y),
                (flags[index] & Refined) != 0);

            var bit = mq.Decode(context);
            var negative = values[index] < 0 ? 1 : 0;
            values[index] += (bit ^ negative) != 0 ? half : -half;
            flags[index] |= Refined;
        }

        /// <summary>The cleanup pass: every remaining coefficient codes its significance, four at a time where it can.</summary>
        /// <param name="bitPlane">The bit-plane the pass belongs to.</param>
        private void CleanupPass(int bitPlane)
        {
            var onePlusHalf = (1 << bitPlane) | (1 << (bitPlane - 1));

            for (var stripe = 0; stripe < height; stripe += 4)
            {
                var rows = Math.Min(4, height - stripe);

                for (var x = 0; x < width; x++)
                {
                    CleanupColumn(stripe, rows, x, onePlusHalf);
                }
            }
        }

        private void CleanupColumn(int stripe, int rows, int x, int onePlusHalf)
        {
            if (rows == 4 && IsGroupClean(stripe, x))
            {
                // One aggregation bit decides whether all four coefficients of the stripe are
                // insignificant; when one is not, a two-bit index names the first that is not.
                if (mq.Decode(AggregationContext) == 0)
                {
                    return;
                }

                var runLength = (mq.Decode(UniformContext) << 1) | mq.Decode(UniformContext);
                DecodeSign(x, stripe + runLength, onePlusHalf);

                for (var row = runLength + 1; row < 4; row++)
                {
                    CleanupStep(x, stripe + row, onePlusHalf);
                }
            }
            else
            {
                for (var row = 0; row < rows; row++)
                {
                    CleanupStep(x, stripe + row, onePlusHalf);
                }
            }

            for (var row = 0; row < rows; row++)
            {
                flags[((stripe + row) * width) + x] &= WithoutVisited;
            }
        }

        /// <summary>Decodes one coefficient's significance in the cleanup pass, when it is still a candidate.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <param name="onePlusHalf">The reconstruction level of a coefficient that becomes significant.</param>
        private void CleanupStep(int x, int y, int onePlusHalf)
        {
            var index = (y * width) + x;

            if ((flags[index] & (Significant | Visited)) != 0)
            {
                return;
            }

            if (mq.Decode(ZeroCodingContext(x, y)) != 0)
            {
                DecodeSign(x, y, onePlusHalf);
            }
        }

        /// <summary>Decodes a coefficient that just became significant: its sign, and the value that comes with it.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <param name="onePlusHalf">The reconstruction level of a coefficient that becomes significant.</param>
        private void DecodeSign(int x, int y, int onePlusHalf)
        {
            var horizontal = HorizontalSign(x, y);
            var vertical = VerticalSign(x, y);
            var bit = mq.Decode(JpxContextLabels.SignContext(horizontal, vertical))
                ^ JpxContextLabels.SignPrediction(horizontal, vertical);

            var index = (y * width) + x;
            var negative = bit != 0;

            flags[index] |= Significant;

            if (negative)
            {
                flags[index] |= Negative;
            }

            values[index] = negative ? -onePlusHalf : onePlusHalf;
        }

        /// <summary>Chooses the zero-coding context from the significance of the eight neighbours.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns>A context in <c>0..8</c>.</returns>
        private int ZeroCodingContext(int x, int y) => JpxContextLabels.ZeroCodingContext(
            orientation,
            HorizontalSignificance(x, y),
            VerticalSignificance(x, y),
            DiagonalSignificance(x, y));

        /// <summary>Whether any of the eight neighbours is significant.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns><see langword="true"/> while at least one neighbour carries the significance flag.</returns>
        private bool HasSignificantNeighbour(int x, int y) =>
            HorizontalSignificance(x, y) + VerticalSignificance(x, y) + DiagonalSignificance(x, y) != 0;

        /// <summary>Counts the significant horizontal neighbours, in <c>0..2</c>.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns>The number of significant neighbours to the left and right.</returns>
        private int HorizontalSignificance(int x, int y) =>
            (IsSignificant(x - 1, y) ? 1 : 0) + (IsSignificant(x + 1, y) ? 1 : 0);

        /// <summary>Counts the significant vertical neighbours, in <c>0..2</c>.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns>The number of significant neighbours above and below.</returns>
        private int VerticalSignificance(int x, int y) =>
            (IsSignificant(x, y - 1) ? 1 : 0) + (IsSignificant(x, y + 1) ? 1 : 0);

        /// <summary>Counts the significant diagonal neighbours, in <c>0..4</c>.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns>The number of significant neighbours on the four diagonals.</returns>
        private int DiagonalSignificance(int x, int y) =>
            (IsSignificant(x - 1, y - 1) ? 1 : 0)
            + (IsSignificant(x + 1, y - 1) ? 1 : 0)
            + (IsSignificant(x - 1, y + 1) ? 1 : 0)
            + (IsSignificant(x + 1, y + 1) ? 1 : 0);

        /// <summary>The horizontal sign contribution the sign context and its prediction are chosen from.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns>A contribution in <c>-1..1</c>.</returns>
        private int HorizontalSign(int x, int y)
        {
            var sum = SignContribution(x - 1, y) + SignContribution(x + 1, y);
            return sum == 0 ? 0 : Math.Sign(sum);
        }

        /// <summary>The vertical sign contribution the sign context and its prediction are chosen from.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns>A contribution in <c>-1..1</c>.</returns>
        private int VerticalSign(int x, int y)
        {
            var sum = SignContribution(x, y - 1) + SignContribution(x, y + 1);
            return sum == 0 ? 0 : Math.Sign(sum);
        }

        /// <summary>One neighbour's contribution to a sign decision: its sign when it is significant, else nothing.</summary>
        /// <param name="x">The neighbour's column.</param>
        /// <param name="y">The neighbour's row.</param>
        /// <returns><c>+1</c>, <c>-1</c> or <c>0</c>.</returns>
        private int SignContribution(int x, int y)
        {
            if (!IsSignificant(x, y))
            {
                return 0;
            }

            return (flags[(y * width) + x] & Negative) != 0 ? -1 : 1;
        }

        /// <summary>Whether a coefficient is significant, treating everything outside the block as not.</summary>
        /// <param name="x">The coefficient's column.</param>
        /// <param name="y">The coefficient's row.</param>
        /// <returns><see langword="true"/> when the coefficient carries the significance flag.</returns>
        private bool IsSignificant(int x, int y) =>
            x >= 0 && x < width && y >= 0 && y < height && (flags[(y * width) + x] & Significant) != 0;

        /// <summary>Whether a stripe's four coefficients, and every one of their neighbours, are still insignificant.</summary>
        /// <param name="stripe">The stripe's first row.</param>
        /// <param name="x">The column, which is fixed within a stripe.</param>
        /// <returns><see langword="true"/> when the run-length mode may code the stripe.</returns>
        /// <remarks>
        /// The aggregation bit is only used where the whole neighbourhood is empty: the standard aggregates a
        /// column group whose samples and neighbours are all insignificant, so a group beside one that became
        /// significant is coded sample by sample even though its own four carry no flag yet.
        /// </remarks>
        private bool IsGroupClean(int stripe, int x)
        {
            for (var row = 0; row < 4; row++)
            {
                var y = stripe + row;

                if (flags[(y * width) + x] != 0 || HasSignificantNeighbour(x, y))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
