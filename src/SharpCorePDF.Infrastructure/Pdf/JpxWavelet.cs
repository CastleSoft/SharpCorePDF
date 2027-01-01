namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The inverse discrete wavelet transforms of ISO/IEC 15444-1 Annex F, one resolution level at a time over a
/// tile component's coefficient buffer.
/// </summary>
/// <remarks>
/// <para>
/// The reversible 5/3 lifting is a port of OpenJPEG's <c>dwt.c</c> two-pass form (<c>opj_dwt_decode_1_</c>):
/// the low-pass and high-pass coefficients are interleaved by the parity of the resolution's origin, the
/// low-pass samples are updated from their high-pass neighbours, and the high-pass samples are predicted from
/// the updated low-pass ones. Signal boundaries repeat the nearest sample, which is what the macros in the
/// reference do.
/// </para>
/// <para>
/// The buffer holds one tile component at full resolution, row-major, with the lowest resolution in its top-left
/// corner. Each higher resolution is laid out as the previous resolution beside the HL band, above the LH band,
/// and the HH band in the bottom-right corner, which is the layout the tier-1 copy already writes.
/// </para>
/// </remarks>
internal static class JpxWavelet
{
    /// <summary>The inverse 9/7 lifting coefficients, as OpenJPEG's <c>dwt.c</c> states them.</summary>
    private const float Alpha = -1.586134342f;

    /// <summary>The second inverse 9/7 lifting coefficient.</summary>
    private const float Beta = -0.052980118f;

    /// <summary>The third inverse 9/7 lifting coefficient.</summary>
    private const float Gamma = 0.882911075f;

    /// <summary>The fourth inverse 9/7 lifting coefficient.</summary>
    private const float Delta = 0.443506852f;

    /// <summary>The low-pass scaling of the inverse 9/7 transform.</summary>
    private const float ScaleLow = 1.230174105f;

    /// <summary>The high-pass scaling OpenJPEG uses for the irreversible transform.</summary>
    private const float ScaleHigh = 1.625732422f;

    /// <summary>Applies the inverse 9/7 lifting to every resolution level above the lowest.</summary>
    /// <param name="samples">The tile component's full-resolution buffer, row-major.</param>
    /// <param name="width">The full-resolution width of the tile component.</param>
    /// <param name="height">The full-resolution height of the tile component.</param>
    /// <param name="decompositionLevels">The wavelet decomposition levels <c>COD</c> states.</param>
    /// <param name="originX">The tile component's horizontal origin in component coordinates.</param>
    /// <param name="originY">The tile component's vertical origin in component coordinates.</param>
    /// <returns>
    /// <see langword="true"/> when every level was transformed, or there was none; <see langword="false"/> when
    /// the geometry cannot hold the levels the codestream states.
    /// </returns>
    public static bool Inverse97(
        float[] samples,
        int width,
        int height,
        int decompositionLevels,
        int originX,
        int originY)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (width <= 0 || height <= 0 || decompositionLevels < 0 || samples.Length < (long)width * height)
        {
            return false;
        }

        if (decompositionLevels == 0)
        {
            return true;
        }

        var workspace = new FloatWorkspace(Math.Max(width, height));
        var geometry = new LevelGeometry(width, height, originX, originY);
        var previousWidth = ResolutionExtent(originX, width, decompositionLevels);
        var previousHeight = ResolutionExtent(originY, height, decompositionLevels);

        if (previousWidth <= 0 || previousHeight <= 0)
        {
            return false;
        }

        for (var resolution = 1; resolution <= decompositionLevels; resolution++)
        {
            var levelNo = decompositionLevels - resolution;

            if (!TryTransformLevel97(samples, geometry, levelNo, workspace, ref previousWidth, ref previousHeight))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryTransformLevel97(
        float[] samples,
        LevelGeometry geometry,
        int levelNo,
        FloatWorkspace workspace,
        ref int previousWidth,
        ref int previousHeight)
    {
        var left = CeilDivPow2(geometry.OriginX, levelNo);
        var top = CeilDivPow2(geometry.OriginY, levelNo);
        var resolutionWidth = ResolutionExtent(geometry.OriginX, geometry.Width, levelNo);
        var resolutionHeight = ResolutionExtent(geometry.OriginY, geometry.Height, levelNo);

        if (resolutionWidth < previousWidth || resolutionHeight < previousHeight)
        {
            return false;
        }

        var horizontal = new LinePass(
            geometry.Width,
            resolutionWidth,
            resolutionHeight,
            previousWidth,
            resolutionWidth - previousWidth,
            left & 1);
        TransformRows97(samples, horizontal, workspace);

        var vertical = horizontal with
        {
            Sn = previousHeight,
            Dn = resolutionHeight - previousHeight,
            Cas = top & 1,
        };
        TransformColumns97(samples, vertical, workspace);

        previousWidth = resolutionWidth;
        previousHeight = resolutionHeight;
        return true;
    }

    private static void TransformRows97(float[] samples, LinePass pass, FloatWorkspace workspace)
    {
        for (var row = 0; row < pass.ResolutionHeight; row++)
        {
            var span = samples.AsSpan(row * pass.Width, pass.ResolutionWidth);

            Inverse97Line(span, workspace.Output, workspace.Work, pass.Sn, pass.Dn, pass.Cas);
            workspace.Output.AsSpan(0, pass.ResolutionWidth).CopyTo(span);
        }
    }

    private static void TransformColumns97(float[] samples, LinePass pass, FloatWorkspace workspace)
    {
        for (var column = 0; column < pass.ResolutionWidth; column++)
        {
            for (var row = 0; row < pass.ResolutionHeight; row++)
            {
                workspace.Line[row] = samples[(row * pass.Width) + column];
            }

            Inverse97Line(workspace.Line, workspace.Output, workspace.Work, pass.Sn, pass.Dn, pass.Cas);

            for (var row = 0; row < pass.ResolutionHeight; row++)
            {
                samples[(row * pass.Width) + column] = workspace.Output[row];
            }
        }
    }

    /// <summary>Applies the inverse 5/3 lifting to every resolution level above the lowest.</summary>
    /// <param name="samples">The tile component's full-resolution buffer, row-major.</param>
    /// <param name="width">The full-resolution width of the tile component.</param>
    /// <param name="height">The full-resolution height of the tile component.</param>
    /// <param name="decompositionLevels">The wavelet decomposition levels <c>COD</c> states.</param>
    /// <param name="originX">The tile component's horizontal origin in component coordinates.</param>
    /// <param name="originY">The tile component's vertical origin in component coordinates.</param>
    /// <returns>
    /// <see langword="true"/> when every level was transformed, or there was none; <see langword="false"/> when
    /// the geometry cannot hold the levels the codestream states.
    /// </returns>
    public static bool Inverse53(
        int[] samples,
        int width,
        int height,
        int decompositionLevels,
        int originX,
        int originY)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (width <= 0 || height <= 0 || decompositionLevels < 0 || samples.Length < (long)width * height)
        {
            return false;
        }

        if (decompositionLevels == 0)
        {
            return true;
        }

        var workspace = new IntWorkspace(Math.Max(width, height));
        var geometry = new LevelGeometry(width, height, originX, originY);
        var previousWidth = ResolutionExtent(originX, width, decompositionLevels);
        var previousHeight = ResolutionExtent(originY, height, decompositionLevels);

        if (previousWidth <= 0 || previousHeight <= 0)
        {
            return false;
        }

        for (var resolution = 1; resolution <= decompositionLevels; resolution++)
        {
            var levelNo = decompositionLevels - resolution;

            if (!TryTransformLevel53(samples, geometry, levelNo, workspace, ref previousWidth, ref previousHeight))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryTransformLevel53(
        int[] samples,
        LevelGeometry geometry,
        int levelNo,
        IntWorkspace workspace,
        ref int previousWidth,
        ref int previousHeight)
    {
        var left = CeilDivPow2(geometry.OriginX, levelNo);
        var top = CeilDivPow2(geometry.OriginY, levelNo);
        var resolutionWidth = ResolutionExtent(geometry.OriginX, geometry.Width, levelNo);
        var resolutionHeight = ResolutionExtent(geometry.OriginY, geometry.Height, levelNo);

        if (resolutionWidth < previousWidth || resolutionHeight < previousHeight)
        {
            return false;
        }

        var horizontal = new LinePass(
            geometry.Width,
            resolutionWidth,
            resolutionHeight,
            previousWidth,
            resolutionWidth - previousWidth,
            left & 1);
        TransformRows53(samples, horizontal, workspace);

        var vertical = horizontal with
        {
            Sn = previousHeight,
            Dn = resolutionHeight - previousHeight,
            Cas = top & 1,
        };
        TransformColumns53(samples, vertical, workspace);

        previousWidth = resolutionWidth;
        previousHeight = resolutionHeight;
        return true;
    }

    private static void TransformRows53(int[] samples, LinePass pass, IntWorkspace workspace)
    {
        for (var row = 0; row < pass.ResolutionHeight; row++)
        {
            var span = samples.AsSpan(row * pass.Width, pass.ResolutionWidth);

            Inverse53Line(span, workspace.Output, workspace.Work, pass.Sn, pass.Dn, pass.Cas);
            workspace.Output.AsSpan(0, pass.ResolutionWidth).CopyTo(span);
        }
    }

    private static void TransformColumns53(int[] samples, LinePass pass, IntWorkspace workspace)
    {
        for (var column = 0; column < pass.ResolutionWidth; column++)
        {
            for (var row = 0; row < pass.ResolutionHeight; row++)
            {
                workspace.Line[row] = samples[(row * pass.Width) + column];
            }

            Inverse53Line(workspace.Line, workspace.Output, workspace.Work, pass.Sn, pass.Dn, pass.Cas);

            for (var row = 0; row < pass.ResolutionHeight; row++)
            {
                samples[(row * pass.Width) + column] = workspace.Output[row];
            }
        }
    }

    /// <summary>The width or height of a resolution level, from the tile component's extent and origin.</summary>
    /// <param name="origin">The tile component's origin on that axis.</param>
    /// <param name="extent">The tile component's full-resolution extent on that axis.</param>
    /// <param name="power">The resolution level's power of two.</param>
    /// <returns>The number of samples the resolution level covers.</returns>
    private static int ResolutionExtent(int origin, int extent, int power) =>
        CeilDivPow2((long)origin + extent, power) - CeilDivPow2(origin, power);

    /// <summary>Inverse 5/3 lifting along one line of a tile component.</summary>
    /// <param name="source">The line's coefficients: low-pass samples first, then high-pass samples.</param>
    /// <param name="destination">The line after the transform, which must not overlap <paramref name="source"/>.</param>
    /// <param name="interleaved">Scratch space for the interleaved line.</param>
    /// <param name="sn">The number of low-pass samples.</param>
    /// <param name="dn">The number of high-pass samples.</param>
    /// <param name="cas">The parity of the line's first coordinate: <c>0</c> even, <c>1</c> odd.</param>
    private static void Inverse53Line(
        ReadOnlySpan<int> source,
        Span<int> destination,
        Span<int> interleaved,
        int sn,
        int dn,
        int cas)
    {
        var length = sn + dn;

        Interleave53(source, interleaved, sn, dn, cas);

        if (cas == 0)
        {
            if (dn > 0 || sn > 1)
            {
                Predict53Even(interleaved, sn, dn);
                Update53Even(interleaved, sn, dn);
            }
        }
        else if (sn == 0 && dn == 1)
        {
            interleaved[0] /= 2;
        }
        else
        {
            Predict53Odd(interleaved, sn, dn);
            Update53Odd(interleaved, sn, dn);
        }

        for (var index = 0; index < length; index++)
        {
            destination[index] = interleaved[index];
        }
    }

    private static void Interleave53(
        ReadOnlySpan<int> source,
        Span<int> interleaved,
        int sn,
        int dn,
        int cas)
    {
        for (var index = 0; index < sn; index++)
        {
            interleaved[cas + (index << 1)] = source[index];
        }

        for (var index = 0; index < dn; index++)
        {
            interleaved[1 - cas + (index << 1)] = source[sn + index];
        }
    }

    private static void Predict53Even(Span<int> interleaved, int sn, int dn)
    {
        for (var index = 0; index < sn; index++)
        {
            var previous = interleaved[1 + (Clamp(index - 1, dn) << 1)];
            var current = interleaved[1 + (Clamp(index, dn) << 1)];
            interleaved[index << 1] -= (previous + current + 2) >> 2;
        }
    }

    private static void Update53Even(Span<int> interleaved, int sn, int dn)
    {
        for (var index = 0; index < dn; index++)
        {
            var current = interleaved[Clamp(index, sn) << 1];
            var next = interleaved[Clamp(index + 1, sn) << 1];
            interleaved[1 + (index << 1)] += (current + next) >> 1;
        }
    }

    private static void Predict53Odd(Span<int> interleaved, int sn, int dn)
    {
        for (var index = 0; index < sn; index++)
        {
            var first = interleaved[Clamp(index, dn) << 1];
            var second = interleaved[Clamp(index + 1, dn) << 1];
            interleaved[1 + (index << 1)] -= (first + second + 2) >> 2;
        }
    }

    private static void Update53Odd(Span<int> interleaved, int sn, int dn)
    {
        for (var index = 0; index < dn; index++)
        {
            var current = interleaved[1 + (Clamp(index, sn) << 1)];
            var previous = interleaved[1 + (Clamp(index - 1, sn) << 1)];
            interleaved[index << 1] += (current + previous) >> 1;
        }
    }

    /// <summary>Inverse 9/7 lifting along one line of a tile component.</summary>
    /// <param name="source">The line's coefficients: low-pass samples first, then high-pass samples.</param>
    /// <param name="destination">The line after the transform, which must not overlap <paramref name="source"/>.</param>
    /// <param name="interleaved">Scratch space for the interleaved line.</param>
    /// <param name="sn">The number of low-pass samples.</param>
    /// <param name="dn">The number of high-pass samples.</param>
    /// <param name="cas">The parity of the line's first coordinate: <c>0</c> even, <c>1</c> odd.</param>
    private static void Inverse97Line(
        ReadOnlySpan<float> source,
        Span<float> destination,
        Span<float> interleaved,
        int sn,
        int dn,
        int cas)
    {
        var length = sn + dn;

        for (var index = 0; index < sn; index++)
        {
            interleaved[cas + (index << 1)] = source[index];
        }

        for (var index = 0; index < dn; index++)
        {
            interleaved[1 - cas + (index << 1)] = source[sn + index];
        }

        if ((cas == 0 && !(dn > 0 || sn > 1)) || (cas == 1 && !(sn > 0 || dn > 1)))
        {
            interleaved[..length].CopyTo(destination);

            return;
        }

        var lowParity = cas;
        var highParity = 1 - cas;
        var lowCount = sn;
        var highCount = dn;

        for (var index = 0; index < lowCount; index++)
        {
            interleaved[lowParity + (index << 1)] *= ScaleLow;
        }

        for (var index = 0; index < highCount; index++)
        {
            interleaved[highParity + (index << 1)] *= ScaleHigh;
        }

        Decode97Step2(
            interleaved,
            highParity,
            lowParity + 1,
            lowCount,
            Math.Min(lowCount, highCount - lowParity),
            -Delta);
        Decode97Step2(
            interleaved,
            lowParity,
            highParity + 1,
            highCount,
            Math.Min(highCount, lowCount - highParity),
            -Gamma);
        Decode97Step2(
            interleaved,
            highParity,
            lowParity + 1,
            lowCount,
            Math.Min(lowCount, highCount - lowParity),
            -Beta);
        Decode97Step2(
            interleaved,
            lowParity,
            highParity + 1,
            highCount,
            Math.Min(highCount, lowCount - highParity),
            -Alpha);

        interleaved[..length].CopyTo(destination);
    }

    /// <summary>One inverse 9/7 lifting step over the interleaved line, with OpenJPEG's edge rule.</summary>
    /// <param name="work">The interleaved line, updated in place.</param>
    /// <param name="l">The index of the neighbour the first sample reads.</param>
    /// <param name="w">The index of the sample after the first target.</param>
    /// <param name="end">The number of samples in the target pass.</param>
    /// <param name="m">The number of samples with both neighbours inside the line.</param>
    /// <param name="coefficient">The lifting coefficient.</param>
    private static void Decode97Step2(
        Span<float> work,
        int l,
        int w,
        int end,
        int m,
        float coefficient)
    {
        var limit = Math.Min(end, m);

        for (var index = 0; index < limit; index++)
        {
            work[w - 1] += (work[l] + work[w]) * coefficient;
            l = w;
            w += 2;
        }

        if (m < end)
        {
            coefficient *= 2;
            work[w - 1] += work[l] * coefficient;
        }
    }

    /// <summary>Clamps an index to the range of a count, repeating the nearest edge.</summary>
    /// <param name="index">The index to clamp.</param>
    /// <param name="count">The number of entries, at least one.</param>
    /// <returns>An index in <c>0..count-1</c>.</returns>
    private static int Clamp(int index, int count)
    {
        if (index < 0)
        {
            return 0;
        }

        return index >= count ? count - 1 : index;
    }

    /// <summary>Divides by a power of two, rounding towards positive infinity.</summary>
    /// <param name="value">The value to divide.</param>
    /// <param name="power">The exponent of the divisor, at most 30.</param>
    /// <returns>The ceiling of the quotient.</returns>
    private static int CeilDivPow2(long value, int power) =>
        (int)((value + (1L << power) - 1) >> power);

    private sealed class FloatWorkspace
    {
        public FloatWorkspace(int capacity)
        {
            Line = new float[capacity];
            Output = new float[capacity];
            Work = new float[capacity];
        }

        public float[] Line { get; }

        public float[] Output { get; }

        public float[] Work { get; }
    }

    private sealed class IntWorkspace
    {
        public IntWorkspace(int capacity)
        {
            Line = new int[capacity];
            Output = new int[capacity];
            Work = new int[capacity];
        }

        public int[] Line { get; }

        public int[] Output { get; }

        public int[] Work { get; }
    }

    private readonly record struct LevelGeometry(int Width, int Height, int OriginX, int OriginY);

    private readonly record struct LinePass(
        int Width,
        int ResolutionWidth,
        int ResolutionHeight,
        int Sn,
        int Dn,
        int Cas);
}
