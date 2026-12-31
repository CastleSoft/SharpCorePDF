namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The literal string scanner of <see cref="PdfLexer"/>.
/// </summary>
internal sealed partial class PdfLexer
{
    /// <summary>The capacity a string buffer starts with; the pool grows it when a string is longer.</summary>
    private const int InitialStringCapacity = 64;

    private PdfToken ReadLiteralString(int start)
    {
        Position++;

        // The decoded bytes are collected in a borrowed buffer: a document holds thousands of strings,
        // and a fresh list per string is the same amount of garbage as a fresh string per string.
        using var bytes = new PooledByteBuffer(InitialStringCapacity);
        var depth = 1;

        while (Position < source.Length)
        {
            var current = source.GetByte(Position++);

            if (current == (byte)'\\')
            {
                if (!TryReadEscape(bytes))
                {
                    break;
                }
            }
            else if (current == (byte)'(')
            {
                depth++;
                bytes.WriteByte(current);
            }
            else if (current == (byte)')')
            {
                depth--;

                if (depth == 0)
                {
                    break;
                }

                bytes.WriteByte(current);
            }
            else if (current == (byte)'\r')
            {
                // An unescaped end of line inside a string is a line feed per the specification.
                SkipLineFeed();
                bytes.WriteByte((byte)'\n');
            }
            else
            {
                bytes.WriteByte(current);
            }
        }

        return new PdfToken
        {
            Type = PdfTokenType.LiteralString,
            Bytes = bytes.ToExactArray(),
            Start = start,
            End = Position,
        };
    }

    /// <summary>Decodes the escape sequence whose backslash has just been read.</summary>
    /// <param name="bytes">The buffer the decoded bytes are written to.</param>
    /// <returns><see langword="false"/> when the backslash was the last byte of the source.</returns>
    private bool TryReadEscape(PooledByteBuffer bytes)
    {
        if (Position >= source.Length)
        {
            return false;
        }

        var escaped = source.GetByte(Position++);

        switch (escaped)
        {
            case (byte)'n':
                bytes.WriteByte((byte)'\n');
                break;

            case (byte)'r':
                bytes.WriteByte((byte)'\r');
                break;

            case (byte)'t':
                bytes.WriteByte((byte)'\t');
                break;

            case (byte)'b':
                bytes.WriteByte((byte)'\b');
                break;

            case (byte)'f':
                bytes.WriteByte((byte)'\f');
                break;

            case (byte)'\r':
                SkipLineFeed();
                break;

            case (byte)'\n':
                // A backslash directly before an end of line continues the string.
                break;

            case >= (byte)'0' and <= (byte)'7':
                bytes.WriteByte(ReadOctalEscape(escaped));
                break;

            default:
                bytes.WriteByte(escaped);
                break;
        }

        return true;
    }

    /// <summary>Reads the up to two digits that follow the first digit of an octal escape.</summary>
    /// <param name="first">The first digit of the escape.</param>
    /// <returns>The character the escape stands for.</returns>
    private byte ReadOctalEscape(byte first)
    {
        var value = first - (byte)'0';
        var digits = 1;

        while (digits < 3
            && Position < source.Length
            && source.GetByte(Position) >= (byte)'0'
            && source.GetByte(Position) <= (byte)'7')
        {
            value = (value * 8) + (source.GetByte(Position++) - (byte)'0');
            digits++;
        }

        return (byte)value;
    }

    /// <summary>Consumes the line feed of a carriage return/line feed pair when there is one.</summary>
    private void SkipLineFeed()
    {
        if (Position < source.Length && source.GetByte(Position) == (byte)'\n')
        {
            Position++;
        }
    }
}
