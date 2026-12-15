namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The inverse multiple-component transform of ISO/IEC 15444-1 Annex G, which turns the luminance and chrominance
/// components a codestream stores back into red, green and blue.
/// </summary>
/// <remarks>
/// <para>
/// The reversible colour transform (RCT) is exact integer arithmetic: the green sample is the luminance less a
/// quarter of the summed chrominance, and red and blue add one chrominance back to that green. The shift is an
/// arithmetic one, so a negative sum floors, which is the rounding the standard states and OpenJPEG's
/// <c>opj_mct_decode</c> applies.
/// </para>
/// <para>
/// It runs on a tile component after the inverse wavelet and before the DC level shift, which is the order work
/// follows in <c>tcd.c</c>. The irreversible transform (ICT) is the floating-point counterpart the 9/7 path
/// uses, with the coefficients OpenJPEG's <c>opj_mct_decode_real</c> states.
/// </para>
/// </remarks>
internal static class JpxColourTransform
{
    /// <summary>Applies the inverse reversible colour transform to three component planes in place.</summary>
    /// <param name="planes">The three planes in the order <c>SIZ</c> states: luminance, blue chrominance, red chrominance.</param>
    /// <returns>
    /// <see langword="true"/> when the three planes have one length and were transformed; <see langword="false"/>
    /// for a plane set the transform cannot apply to.
    /// </returns>
    public static bool InverseRct(JpxPlane[] planes)
    {
        ArgumentNullException.ThrowIfNull(planes);

        if (planes.Length != 3)
        {
            return false;
        }

        var luminance = planes[0].Samples;
        var chromaBlue = planes[1].Samples;
        var chromaRed = planes[2].Samples;

        if (luminance.Length != chromaBlue.Length || luminance.Length != chromaRed.Length)
        {
            return false;
        }

        for (var index = 0; index < luminance.Length; index++)
        {
            var blue = chromaBlue[index];
            var red = chromaRed[index];
            var green = luminance[index] - ((blue + red) >> 2);

            luminance[index] = red + green;
            chromaBlue[index] = green;
            chromaRed[index] = blue + green;
        }

        return true;
    }

    /// <summary>Applies the inverse irreversible colour transform to three floating-point planes in place.</summary>
    /// <param name="luminance">The luminance plane.</param>
    /// <param name="chromaBlue">The blue chrominance plane.</param>
    /// <param name="chromaRed">The red chrominance plane.</param>
    /// <returns>
    /// <see langword="true"/> when the three planes have one length and were transformed; <see langword="false"/>
    /// for a plane set the transform cannot apply to.
    /// </returns>
    public static bool InverseIct(float[] luminance, float[] chromaBlue, float[] chromaRed)
    {
        ArgumentNullException.ThrowIfNull(luminance);
        ArgumentNullException.ThrowIfNull(chromaBlue);
        ArgumentNullException.ThrowIfNull(chromaRed);

        if (luminance.Length != chromaBlue.Length || luminance.Length != chromaRed.Length)
        {
            return false;
        }

        for (var index = 0; index < luminance.Length; index++)
        {
            var y = luminance[index];
            var u = chromaBlue[index];
            var v = chromaRed[index];

            luminance[index] = y + (v * 1.402f);
            chromaBlue[index] = y - (u * 0.34413f) - (v * 0.71414f);
            chromaRed[index] = y + (u * 1.772f);
        }

        return true;
    }
}
