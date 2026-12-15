namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>A one-bit bitmap as a JBIG2 symbol, text region or page carries it.</summary>
/// <remarks>
/// Packed most-significant bit first, the polarity <see cref="Jbig2Segments"/> already gives a page. A
/// bitmap is internal to the decoder: the public read model still receives the packed bytes it received
/// before the symbol paths existed.
/// </remarks>
internal sealed class Jbig2Bitmap
{
    /// <summary>Initializes a bitmap cleared to zero.</summary>
    /// <param name="width">The bitmap width in pixels.</param>
    /// <param name="height">The bitmap height in rows.</param>
    public Jbig2Bitmap(int width, int height)
    {
        Width = width;
        Height = height;
        Stride = (width + 7) / 8;
        Data = new byte[Stride * height];
    }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in rows.</summary>
    public int Height { get; }

    /// <summary>Gets the packed row length in bytes.</summary>
    public int Stride { get; }

    /// <summary>Gets the packed one-bit pixels.</summary>
    public byte[] Data { get; }

    /// <summary>Fills the bitmap with one value.</summary>
    /// <param name="black">The value to fill with, zero or one.</param>
    public void Clear(int black) => Array.Fill(Data, black == 0 ? (byte)0 : (byte)0xFF);

    /// <summary>Reads one pixel, zero outside the bitmap.</summary>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <returns>The bit, zero or one.</returns>
    public int GetPixel(int x, int y)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return 0;
        }

        return (Data[(y * Stride) + (x >> 3)] >> (7 - (x & 7))) & 1;
    }

    /// <summary>Writes one pixel inside the bitmap, ignoring positions outside it.</summary>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <param name="value">The bit, zero or one.</param>
    public void SetPixel(int x, int y, int value)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return;
        }

        var mask = (byte)(1 << (7 - (x & 7)));
        var at = (y * Stride) + (x >> 3);

        if (value != 0)
        {
            Data[at] |= mask;
        }
        else
        {
            Data[at] &= (byte)~mask;
        }
    }

    /// <summary>Composes another bitmap onto this one with a JBIG2 combination operator.</summary>
    /// <param name="source">The source bitmap.</param>
    /// <param name="x">The destination column of the source's top-left corner.</param>
    /// <param name="y">The destination row of the source's top-left corner.</param>
    /// <param name="op">The combination operator: 0 OR, 1 AND, 2 XOR, 3 XNOR, 4 replace.</param>
    public void Compose(Jbig2Bitmap source, int x, int y, int op)
    {
        var left = Math.Max(0, x);
        var top = Math.Max(0, y);
        var right = Math.Min(Width, x + source.Width);
        var bottom = Math.Min(Height, y + source.Height);

        for (var row = top; row < bottom; row++)
        {
            for (var column = left; column < right; column++)
            {
                var s = source.GetPixel(column - x, row - y);
                var d = GetPixel(column, row);
                var result = op switch
                {
                    1 => d & s,
                    2 => d ^ s,
                    3 => (d ^ s) ^ 1,
                    4 => s,
                    _ => d | s,
                };
                SetPixel(column, row, result);
            }
        }
    }
}

/// <summary>One arithmetic-coded context pool: the state index and most-probable bit per context.</summary>
internal sealed class Jbig2ContextModel
{
    private readonly byte[] states;
    private readonly bool[] mostProbable;

    /// <summary>Initializes a model with every context in its initial state.</summary>
    /// <param name="count">The number of contexts.</param>
    public Jbig2ContextModel(int count)
    {
        states = new byte[count];
        mostProbable = new bool[count];
    }

    /// <summary>Decodes one bit for a context.</summary>
    /// <param name="decoder">The arithmetic engine over the segment's bytes.</param>
    /// <param name="context">The context index.</param>
    /// <returns>The decoded bit.</returns>
    public int Decode(Jbig2ArithDecoder decoder, int context) =>
        decoder.Decode(states, mostProbable, context);
}

/// <summary>The arithmetic integer coding procedure of ISO/IEC 14492-2 Annex A.2.</summary>
internal static class Jbig2ArithInt
{
    private static readonly int[] TailBits = [2, 4, 6, 8, 12, 32];
    private static readonly int[] TailOffsets = [0, 4, 20, 84, 340, 4436];

    /// <summary>Decodes one arithmetic integer.</summary>
    /// <param name="decoder">The arithmetic engine over the segment's bytes.</param>
    /// <param name="contexts">The 512-context integer model.</param>
    /// <param name="value">The decoded value.</param>
    /// <returns>0 for a value, 1 when the sign bit is set and the value is zero (the OOB signal).</returns>
    /// <remarks>A port of <c>jbig2dec</c>'s <c>jbig2_arith_int_decode</c>, including its 32-bit clamp.</remarks>
    public static int Decode(Jbig2ArithDecoder decoder, Jbig2ContextModel contexts, out int value)
    {
        var previous = 1;
        var sign = contexts.Decode(decoder, previous);
        previous = (previous << 1) | sign;

        var choice = 0;
        var bit = 0;

        for (var index = 0; index < 5; index++)
        {
            bit = contexts.Decode(decoder, previous);
            previous = (previous << 1) | bit;

            if (bit == 0)
            {
                break;
            }

            choice++;
        }

        var magnitude = 0;

        for (var index = 0; index < TailBits[choice]; index++)
        {
            bit = contexts.Decode(decoder, previous);
            previous = ((previous << 1) & 511) | (previous & 256) | bit;
            magnitude = (magnitude << 1) | bit;
        }

        var offset = TailOffsets[choice];

        if (magnitude > int.MaxValue - offset)
        {
            magnitude = int.MaxValue;
        }
        else
        {
            magnitude += offset;
        }

        value = sign != 0 ? -magnitude : magnitude;
        return sign != 0 && magnitude == 0 ? 1 : 0;
    }
}

/// <summary>The arithmetic symbol-ID coding procedure of ISO/IEC 14492-2 Annex A.3.</summary>
internal static class Jbig2ArithIaid
{
    /// <summary>Decodes one symbol ID.</summary>
    /// <param name="decoder">The arithmetic engine over the segment's bytes.</param>
    /// <param name="contexts">The model sized to the symbol-ID code length.</param>
    /// <param name="codeLength">The number of bits in a symbol ID.</param>
    /// <returns>The symbol ID.</returns>
    public static int Decode(Jbig2ArithDecoder decoder, Jbig2ContextModel contexts, int codeLength)
    {
        var previous = 1;

        for (var index = 0; index < codeLength; index++)
        {
            previous = (previous << 1) | contexts.Decode(decoder, previous);
        }

        return previous - (1 << codeLength);
    }
}