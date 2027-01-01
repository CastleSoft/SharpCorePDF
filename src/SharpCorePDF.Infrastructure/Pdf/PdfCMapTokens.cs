using System.Text;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Splits the bytes of a CMap — an embedded CMap or a <c>ToUnicode</c> one — into the tokens its sections
/// are written with.
/// </summary>
/// <remarks>
/// A CMap is PostScript, but only its literal form is read here: numbers, names, hexadecimal strings and the
/// keywords that open and close a section. A comment runs from a percent sign to the end of its line, and a
/// literal string is skipped because no section that maps anything states one.
/// </remarks>
internal static class PdfCMapTokens
{
    /// <summary>Splits the bytes of a CMap into tokens.</summary>
    /// <param name="data">The bytes of the decoded CMap.</param>
    /// <returns>The tokens, in the order the map states them.</returns>
    public static List<string> Split(byte[] data)
    {
        var tokens = new List<string>();
        var position = 0;

        while (position < data.Length)
        {
            var current = data[position];

            if (current <= 32)
            {
                position++;
                continue;
            }

            if (current == (byte)'%')
            {
                SkipComment(data, ref position);
                continue;
            }

            if (current == (byte)'<')
            {
                tokens.Add(ReadHexStringToken(data, ref position));
                continue;
            }

            if (current is (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}')
            {
                tokens.Add(((char)current).ToString());
                position++;
                continue;
            }

            if (current is (byte)'(' or (byte)')')
            {
                SkipParenthesisToken(data, ref position);
                continue;
            }

            tokens.Add(ReadWordToken(data, ref position));
        }

        return tokens;
    }

    private static void SkipComment(byte[] data, ref int position)
    {
        while (position < data.Length && data[position] is not ((byte)'\n' or (byte)'\r'))
        {
            position++;
        }
    }

    private static string ReadHexStringToken(byte[] data, ref int position)
    {
        var start = position++;

        while (position < data.Length && data[position] != (byte)'>')
        {
            position++;
        }

        position++;
        return Encoding.Latin1.GetString(data, start, Math.Min(position, data.Length) - start);
    }

    private static void SkipParenthesisToken(byte[] data, ref int position)
    {
        while (position < data.Length && data[position] is not ((byte)'(' or (byte)')'))
        {
            position++;
        }

        position++;
    }

    private static string ReadWordToken(byte[] data, ref int position)
    {
        var word = position;

        while (position < data.Length
            && data[position] > 32
            && data[position] is not ((byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'(' or (byte)')'))
        {
            position++;
        }

        return Encoding.Latin1.GetString(data, word, position - word);
    }
}
