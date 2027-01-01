using System.Buffers.Text;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Turns PDF bytes into <see cref="PdfToken"/> values.
/// </summary>
/// <remarks>
/// The lexer is deliberately tolerant. Real world PDF files are written by hundreds of different
/// producers and contain stray whitespace, unbalanced strings and out of spec escapes; rejecting
/// them would make the library useless on the documents people actually have. Anything the lexer
/// cannot make sense of surfaces as a best effort token rather than an exception.
/// </remarks>
internal sealed partial class PdfLexer
{
    /// <summary>The largest whitespace gap a seek-based dictionary may have before <c>stream</c>.</summary>
    internal const int StreamKeywordLookahead = 64 * 1024;

    private readonly PdfDocumentBuffer source;

    /// <summary>Initializes a new instance of the <see cref="PdfLexer"/> class.</summary>
    /// <param name="data">The bytes of the document.</param>
    /// <param name="position">The offset to start reading at.</param>
    public PdfLexer(byte[] data, int position = 0)
        : this(new PdfDocumentBuffer(data ?? throw new ArgumentNullException(nameof(data))), position)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PdfLexer"/> class over a document buffer.</summary>
    /// <param name="source">The bytes of the document, contiguous or read through positioned reads.</param>
    /// <param name="position">The offset to start reading at.</param>
    private PdfLexer(PdfDocumentBuffer source, int position)
    {
        this.source = source;
        Position = Math.Clamp(position, 0, source.Length);
    }

    /// <summary>Creates a lexer over a document buffer.</summary>
    /// <param name="source">The bytes of the document, contiguous or read through positioned reads.</param>
    /// <param name="position">The offset to start reading at.</param>
    /// <returns>The lexer.</returns>
    public static PdfLexer FromBuffer(PdfDocumentBuffer source, int position = 0) =>
        new(source ?? throw new ArgumentNullException(nameof(source)), position);

    /// <summary>Gets the bytes being read when they are one contiguous array.</summary>
    /// <exception cref="NotSupportedException">The lexer reads a seek-based buffer.</exception>
    public byte[] Data => source.OwnedArray
        ?? throw new NotSupportedException("The seek-based buffer does not expose one contiguous array.");

    /// <summary>Gets the bytes being read as a memory, so a stream body can be a view of it.</summary>
    /// <exception cref="NotSupportedException">The lexer reads a seek-based buffer.</exception>
    public ReadOnlyMemory<byte> Memory => source.OwnedArray
        ?? throw new NotSupportedException("The seek-based buffer does not expose one contiguous array.");

    /// <summary>Gets the buffer being read.</summary>
    internal PdfDocumentBuffer Source => source;

    /// <summary>Reads one byte at an offset.</summary>
    /// <param name="index">The zero-based offset.</param>
    /// <returns>The byte at the offset.</returns>
    internal byte GetByte(int index) => source.GetByte(index);

    /// <summary>Gets a contiguous view of a range.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>The bytes of the range.</returns>
    internal ReadOnlySpan<byte> GetSpan(int start, int count) => source.GetSpan(start, count);

    /// <summary>Gets a memory view of a range, materialising it in seek mode.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>The bytes of the range.</returns>
    internal ReadOnlyMemory<byte> GetMemory(int start, int count) => source.GetMemory(start, count);

    /// <summary>Defers materialising a range until the callback is called.</summary>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>A callback that reads the range.</returns>
    internal Func<ReadOnlyMemory<byte>> DeferMemory(int start, int count) => source.DeferMemory(start, count);

    /// <summary>Finds a byte pattern in a range.</summary>
    /// <param name="pattern">The pattern to find.</param>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes to search.</param>
    /// <returns>The offset of the first match, or -1.</returns>
    internal int IndexOf(ReadOnlySpan<byte> pattern, int start, int count) => source.IndexOf(pattern, start, count);

    /// <summary>Finds the last occurrence of a byte pattern in a range.</summary>
    /// <param name="pattern">The pattern to find.</param>
    /// <param name="start">The zero-based start offset.</param>
    /// <param name="count">The number of bytes to search.</param>
    /// <returns>The offset of the last match, or -1.</returns>
    internal int LastIndexOf(ReadOnlySpan<byte> pattern, int start, int count) => source.LastIndexOf(pattern, start, count);

    /// <summary>Gets or sets the current offset.</summary>
    public int Position { get; set; }

    /// <summary>Gets the total length of the data.</summary>
    public int Length => source.Length;

    /// <summary>Gets a value indicating whether the end of the data has been reached.</summary>
    public bool AtEnd => Position >= source.Length;

    /// <summary>Determines whether a byte is PDF whitespace.</summary>
    /// <param name="value">The byte to test.</param>
    /// <returns><see langword="true"/> for the six whitespace characters of the PDF specification.</returns>
    public static bool IsWhitespace(byte value) =>
        value is 0x00 or 0x09 or 0x0A or 0x0C or 0x0D or 0x20;

    /// <summary>Determines whether a byte is a PDF delimiter.</summary>
    /// <param name="value">The byte to test.</param>
    /// <returns><see langword="true"/> for the PDF delimiter characters.</returns>
    public static bool IsDelimiter(byte value) =>
        value is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>'
            or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    /// <summary>Determines whether a byte ends a token.</summary>
    /// <param name="value">The byte to test.</param>
    /// <returns><see langword="true"/> when the byte is whitespace or a delimiter.</returns>
    public static bool IsWhitespaceOrDelimiter(byte value) => IsWhitespace(value) || IsDelimiter(value);

    /// <summary>Skips whitespace and comments.</summary>
    public void SkipWhitespaceAndComments()
    {
        while (Position < source.Length)
        {
            var current = source.GetByte(Position);

            if (IsWhitespace(current))
            {
                Position++;
                continue;
            }

            if (current == (byte)'%')
            {
                Position++;

                while (Position < source.Length && source.GetByte(Position) is not ((byte)'\n' or (byte)'\r'))
                {
                    Position++;
                }

                continue;
            }

            return;
        }
    }

    /// <summary>Reads a keyword when it is next, for example <c>obj</c> or <c>stream</c>.</summary>
    /// <param name="keyword">The keyword to match, without whitespace.</param>
    /// <returns><see langword="true"/> when the keyword was read and consumed.</returns>
    public bool TryReadKeyword(string keyword)
    {
        ArgumentException.ThrowIfNullOrEmpty(keyword);

        SkipWhitespaceAndComments();

        if (Position + keyword.Length > source.Length)
        {
            return false;
        }

        for (var index = 0; index < keyword.Length; index++)
        {
            if (source.GetByte(Position + index) != (byte)keyword[index])
            {
                return false;
            }
        }

        var end = Position + keyword.Length;

        if (end < source.Length && !IsWhitespaceOrDelimiter(source.GetByte(end)))
        {
            return false;
        }

        Position = end;
        return true;
    }

    /// <summary>
    /// Reads a keyword when it is next, giving up when whitespace or comments push the keyword further
    /// away than <paramref name="maxLookahead"/> bytes.
    /// </summary>
    /// <param name="keyword">The keyword to match, without whitespace.</param>
    /// <param name="maxLookahead">The largest number of bytes may be skipped before the keyword.</param>
    /// <returns><see langword="true"/> when the keyword was read and consumed.</returns>
    /// <remarks>
    /// A trailer dictionary sits right in front of the padding of a large raw file, and an unbounded
    /// whitespace scan there would read the whole padding just to learn that no <c>stream</c> follows the
    /// dictionary. The seek-based path uses this bounded probe; the contiguous path keeps the exact scan
    /// it has always done.
    /// </remarks>
    internal bool TryReadKeywordBounded(string keyword, int maxLookahead)
    {
        ArgumentException.ThrowIfNullOrEmpty(keyword);

        var start = Position;
        var limit = (int)Math.Min((long)source.Length, (long)start + maxLookahead);

        if (!TrySkipBoundedWhitespaceAndComments(limit) || !MatchesKeywordAtPosition(keyword))
        {
            Position = start;
            return false;
        }

        Position += keyword.Length;
        return true;
    }

    private bool TrySkipBoundedWhitespaceAndComments(int limit)
    {
        while (true)
        {
            if (Position >= limit)
            {
                return false;
            }

            var current = GetByte(Position);

            if (IsWhitespace(current))
            {
                Position++;
                continue;
            }

            if (current == (byte)'%')
            {
                Position++;

                while (Position < limit && GetByte(Position) is not ((byte)'\n' or (byte)'\r'))
                {
                    Position++;
                }

                continue;
            }

            return true;
        }
    }

    private bool MatchesKeywordAtPosition(string keyword)
    {
        if (Position + keyword.Length > source.Length)
        {
            return false;
        }

        for (var index = 0; index < keyword.Length; index++)
        {
            if (GetByte(Position + index) != (byte)keyword[index])
            {
                return false;
            }
        }

        var end = Position + keyword.Length;

        return end >= source.Length || IsWhitespaceOrDelimiter(GetByte(end));
    }

    /// <summary>Determines whether a keyword is next without consuming it.</summary>
    /// <param name="keyword">The keyword to match.</param>
    /// <returns><see langword="true"/> when the keyword is next.</returns>
    public bool PeekKeyword(string keyword)
    {
        var position = Position;
        var found = TryReadKeyword(keyword);
        Position = position;
        return found;
    }

    /// <summary>Reads an integer when one is next.</summary>
    /// <param name="value">The integer that was read.</param>
    /// <returns><see langword="true"/> when an integer was read.</returns>
    public bool TryReadInteger(out long value)
    {
        var position = Position;
        var token = ReadToken();

        if (token.Type == PdfTokenType.Number && token.IsInteger)
        {
            value = token.IntegerValue;
            return true;
        }

        Position = position;
        value = 0;
        return false;
    }

    /// <summary>Reads the next token.</summary>
    /// <returns>The token, or a <see cref="PdfTokenType.None"/> token at the end of the data.</returns>
    public PdfToken ReadToken()
    {
        SkipWhitespaceAndComments();

        var start = Position;

        if (Position >= source.Length)
        {
            return new PdfToken { Type = PdfTokenType.None, Start = start, End = start };
        }

        var current = source.GetByte(Position);

        switch (current)
        {
            case (byte)'[':
                Position++;
                return new PdfToken { Type = PdfTokenType.ArrayOpen, Start = start, End = Position };

            case (byte)']':
                Position++;
                return new PdfToken { Type = PdfTokenType.ArrayClose, Start = start, End = Position };

            case (byte)'/':
                return ReadName(start);

            case (byte)'(':
                return ReadLiteralString(start);

            case (byte)'<':
                if (Position + 1 < source.Length && source.GetByte(Position + 1) == (byte)'<')
                {
                    Position += 2;
                    return new PdfToken { Type = PdfTokenType.DictionaryOpen, Start = start, End = Position };
                }

                return ReadHexString(start);

            case (byte)'>':
                if (Position + 1 < source.Length && source.GetByte(Position + 1) == (byte)'>')
                {
                    Position += 2;
                    return new PdfToken { Type = PdfTokenType.DictionaryClose, Start = start, End = Position };
                }

                Position++;
                return new PdfToken { Type = PdfTokenType.Keyword, Text = ">", Start = start, End = Position };

            default:
                return current is (byte)'+' or (byte)'-' or (byte)'.'
                    || (current >= (byte)'0' && current <= (byte)'9')
                        ? ReadNumber(start)
                        : ReadKeyword(start);
        }
    }

    private PdfToken ReadNumber(int start)
    {
        ConsumeSignIfPresent();

        var sawDigit = false;
        var sawDot = false;
        var sawExponent = false;

        // A number is one run of digits with at most one point and at most one exponent, which is the shape
        // the specification gives it: a second point or a second exponent therefore ends this number and
        // starts the next token.
        while (Position < source.Length)
        {
            var current = source.GetByte(Position);

            if (current >= (byte)'0' && current <= (byte)'9')
            {
                sawDigit = true;
                Position++;
                continue;
            }

            if (current == (byte)'.' && !sawDot)
            {
                sawDot = true;
                Position++;
                continue;
            }

            if ((current is (byte)'e' or (byte)'E') && !sawExponent && sawDigit)
            {
                sawExponent = true;
                Position++;
                ConsumeSignIfPresent();
                continue;
            }

            break;
        }

        return CreateNumberToken(start, sawExponent);
    }

    // A sign is optional in front of a number and in front of its exponent, so consuming one is a no-op
    // when the byte that follows is not a sign.
    private void ConsumeSignIfPresent()
    {
        if (Position < source.Length && source.GetByte(Position) is (byte)'+' or (byte)'-')
        {
            Position++;
        }
    }

    /// <summary>Builds the token of the number that was scanned.</summary>
    /// <param name="start">The offset the number starts at.</param>
    /// <param name="sawExponent">Whether the number carries an exponent.</param>
    /// <returns>The number token.</returns>
    private PdfToken CreateNumberToken(int start, bool sawExponent)
    {
        var span = source.GetSpan(start, Position - start);

        // The digits are parsed in place: a document's cross-reference table, its dictionaries and its
        // content streams are mostly numbers, and copying each one into a string first is a garbage
        // cost the parse never needed. The parser is a prefix parser, so a form that is not consumed to
        // the last byte is not this token's number: "3.25" is a real, not the integer 3.
        if (!sawExponent
            && Utf8Parser.TryParse(span, out long integer, out var integerConsumed)
            && integerConsumed == span.Length)
        {
            return new PdfToken
            {
                Type = PdfTokenType.Number,
                IsInteger = true,
                IntegerValue = integer,
                RealValue = integer,
                Start = start,
                End = Position,
            };
        }

        // PDF has no exponent form, so a number that carries one is a real here, and text that does not
        // parse at all is read as zero rather than as a broken token.
        _ = Utf8Parser.TryParse(span, out double real, out var realConsumed);

        if (realConsumed != span.Length)
        {
            real = 0d;
        }

        return new PdfToken
        {
            Type = PdfTokenType.Number,
            IsInteger = false,
            RealValue = real,
            Start = start,
            End = Position,
        };
    }
}
