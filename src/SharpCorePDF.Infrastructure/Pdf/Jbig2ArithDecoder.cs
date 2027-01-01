namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The JBIG2 arithmetic decoder of ISO/IEC 14492-2 (T.88) Annex E — the MQ coder JBIG2 shares with JPEG 2000,
/// driven by however many contexts a region's template states (65 536 for template 0).
/// </summary>
/// <remarks>
/// <para>
/// This is a port of the decoder <c>jbig2dec</c> carries (`jbig2_arith.c`), which ADR-005 names as the reader this
/// slice is held to. It differs from the JPEG 2000 MQ decoder <see cref="JpxMqDecoder"/> in two ways that matter
/// and are easy to get wrong: the <c>C</c> register starts as the one's complement of the first byte
/// (<c>~B &lt;&lt; 16</c>), and each byte is added complemented (<c>0xFF00 - (B &lt;&lt; 8)</c>). Both are the
/// standard's, not a preference, and the committed fixture is what proves the pair end to end.
/// </para>
/// <para>
/// The context state is kept as a state index per context plus a most-probable-symbol bit, the same shape
/// <see cref="JpxMqDecoder"/> uses, over the probability table both share (<see cref="JpxMqTables"/>).
/// </para>
/// </remarks>
internal sealed class Jbig2ArithDecoder
{
    private static readonly ushort[] Qe = JpxMqTables.Qe;
    private static readonly byte[] NextMps = JpxMqTables.NextMps;
    private static readonly byte[] NextLps = JpxMqTables.NextLps;
    private static readonly bool[] SwitchMps = JpxMqTables.SwitchMps;

    private readonly byte[] data;
    private readonly byte[] state;
    private readonly bool[] mostProbable;

    private uint nextWord;
    private int nextWordBytes;
    private int offset;
    private uint c;
    private uint a;
    private int ct;

    /// <summary>Initializes the decoder over one segment's arithmetic-coded bytes, with no model of its own.</summary>
    /// <param name="data">The arithmetic-coded bytes, without the segment header.</param>
    public Jbig2ArithDecoder(ReadOnlySpan<byte> data)
        : this(data, 1)
    {
    }

    /// <summary>Initializes the decoder over one region's arithmetic-coded bytes.</summary>
    /// <param name="data">The arithmetic-coded bytes, without the region header.</param>
    /// <param name="contextCount">The number of contexts the region's template uses.</param>
    public Jbig2ArithDecoder(ReadOnlySpan<byte> data, int contextCount)
    {
        this.data = data.ToArray();
        state = new byte[contextCount];
        mostProbable = new bool[contextCount];

        nextWordBytes = GetWord(0, out nextWord);
        offset += nextWordBytes;
        c = ~(nextWord >> 8) & 0xFF0000u;
        ByteIn();
        c <<= 7;
        ct -= 7;
        a = 0x8000;
    }

    /// <summary>Reads up to four bytes from a position, left-aligned as <c>jbig2dec</c>'s word stream does.</summary>
    /// <param name="at">The byte position to read from.</param>
    /// <param name="word">The bytes, the first at the most significant position.</param>
    /// <returns>How many bytes were read, or zero past the end.</returns>
    private int GetWord(int at, out uint word)
    {
        var count = Math.Min(4, data.Length - at);

        if (count <= 0)
        {
            word = 0;
            return 0;
        }

        word = 0;

        for (var index = 0; index < count; index++)
        {
            word |= (uint)data[at + index] << (8 * (3 - index));
        }

        return count;
    }
    /// <summary>Reads the next byte into the interval, the way T.88 Figure F.3 does.</summary>
    private void ByteIn()
    {
        unchecked
        {
            var b = (byte)(nextWord >> 24);

            if (b == 0xFF)
            {
                HandleMarkerByte();
                return;
            }

            if (AdvanceNonMarkerByte())
            {
                return;
            }

            b = (byte)(nextWord >> 24);
            c += 0xFF00 - ((uint)b << 8);
            ct = 8;
        }
    }

    private bool AdvanceNonMarkerByte()
    {
        nextWord <<= 8;
        nextWordBytes--;

        if (nextWordBytes != 0)
        {
            return false;
        }

        nextWordBytes = GetWord(offset, out nextWord);

        if (nextWordBytes == 0)
        {
            HandleEndOfData();
            return true;
        }

        offset += nextWordBytes;
        return false;
    }

    private void HandleEndOfData()
    {
        unchecked
        {
            nextWord = 0xFF900000;
            nextWordBytes = 2;
            c += 0xFF00;
            ct = 8;
        }
    }

    private void HandleMarkerByte()
    {
        if (nextWordBytes <= 1)
        {
            RefillMarkerByte();
            return;
        }

        var b1 = (byte)(nextWord >> 16);

        if (b1 > 0x8F)
        {
            ct = 8;
            return;
        }

        unchecked
        {
            nextWordBytes--;
            nextWord <<= 8;
            c += 0xFE00 - ((uint)b1 << 9);
            ct = 7;
        }
    }

    private void RefillMarkerByte()
    {
        nextWordBytes = GetWord(offset, out nextWord);

        if (nextWordBytes == 0)
        {
            HandleEndOfData();
            return;
        }

        offset += nextWordBytes;
        var b1 = (byte)(nextWord >> 24);

        if (b1 > 0x8F)
        {
            unchecked
            {
                ct = 8;
                nextWord = 0xFF000000 | (nextWord >> 8);
                nextWordBytes = 2;
                offset -= 1;
            }

            return;
        }

        unchecked
        {
            c += 0xFE00 - ((uint)b1 << 9);
            ct = 7;
        }
    }

    /// <summary>Renormalises the interval, reading bytes as the counter runs out.</summary>
    private void Renorm()
    {
        do
        {
            if (ct == 0)
            {
                ByteIn();
            }

            a <<= 1;
            c <<= 1;
            ct--;
        }
        while ((a & 0x8000) == 0);
    }

    /// <summary>Decodes one binary decision for a context of this decoder's own model.</summary>
    /// <param name="context">The context index the region's template built.</param>
    /// <returns>The decoded symbol, 0 or 1.</returns>
    public int Decode(int context) => Decode(state, mostProbable, context);

    /// <summary>Decodes one binary decision for a context of a model the caller owns.</summary>
    /// <param name="states">The state index per context.</param>
    /// <param name="mostProbable">The most-probable-symbol bit per context.</param>
    /// <param name="context">The context index.</param>
    /// <returns>The decoded symbol, 0 or 1.</returns>
    /// <remarks>
    /// A JBIG2 segment can code several regions over one arithmetic state while each region pool of
    /// probability estimates persists across them (a symbol dictionary's height, width, exclusion and
    /// generic-region contexts, or a text region's strip and symbol contexts). The arithmetic engine is
    /// therefore separate from the context model, the same split <c>jbig2dec</c> makes between
    /// <c>Jbig2ArithState</c> and <c>Jbig2ArithCx</c>.
    /// </remarks>
    public int Decode(byte[] states, bool[] mostProbable, int context)
    {
        unchecked
        {
            var index = states[context];
            var symbol = mostProbable[context];
            var qe = Qe[index];

            a -= qe;

            return (c >> 16) < a
                ? DecodeBelowInterval(states, mostProbable, context, index, symbol, qe)
                : DecodeAtOrAboveInterval(states, mostProbable, context, index, symbol, qe);
        }
    }

    private int DecodeBelowInterval(
        byte[] states,
        bool[] mostProbable,
        int context,
        int index,
        bool symbol,
        ushort qe)
    {
        if ((a & 0x8000) != 0)
        {
            return symbol ? 1 : 0;
        }

        if (a < qe)
        {
            states[context] = NextLps[index];
            SwitchMostProbable(mostProbable, context, index, symbol);
            Renorm();
            return symbol ? 0 : 1;
        }

        states[context] = NextMps[index];
        Renorm();
        return symbol ? 1 : 0;
    }

    private int DecodeAtOrAboveInterval(
        byte[] states,
        bool[] mostProbable,
        int context,
        int index,
        bool symbol,
        ushort qe)
    {
        unchecked
        {
            c -= a << 16;

            if (a < qe)
            {
                a = qe;
                states[context] = NextMps[index];
                Renorm();
                return symbol ? 1 : 0;
            }

            a = qe;
            states[context] = NextLps[index];
            SwitchMostProbable(mostProbable, context, index, symbol);
            Renorm();
            return symbol ? 0 : 1;
        }
    }

    private static void SwitchMostProbable(bool[] mostProbable, int context, int index, bool symbol)
    {
        if (SwitchMps[index])
        {
            mostProbable[context] = !symbol;
        }
    }
}
