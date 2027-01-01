using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>One operator of a content stream, with the operands that preceded it.</summary>
internal sealed class PdfContentOperation
{
    /// <summary>Gets the operator, for example <c>Do</c>, <c>cm</c> or <c>BI</c>.</summary>
    public required string Operator { get; init; }

    /// <summary>Gets the numeric operands, in the order they were written.</summary>
    public List<double> Numbers { get; } = [];

    /// <summary>Gets the name operands, in the order they were written, without the leading slash.</summary>
    public List<string> Names { get; } = [];

    /// <summary>Gets the dictionary of an inline image, or <see langword="null"/>.</summary>
    public PdfDictionary? InlineImage { get; init; }

    /// <summary>Gets the bytes of an inline image, as the content stream holds them.</summary>
    public ReadOnlyMemory<byte> InlineData { get; init; }

    /// <summary>Gets the numeric operands that were written as reals, with a fractional part.</summary>
    /// <remarks>
    /// ISO 19005-1 6.1.12 bounds a real at ±32767 but leaves an integer its 32-bit range, so the two have to
    /// be told apart: the corpus carries a page that scales by <c>60000.0</c>, which a scan that reads every
    /// number as a double cannot see.
    /// </remarks>
    public List<double> Reals { get; } = [];

    /// <summary>Gets the length in bytes of the longest string operand the operator states.</summary>
    public int LongestString { get; set; }

    /// <summary>Gets or sets a value stating whether a hexadecimal string operand a profile forbids was stated.</summary>
    /// <remarks>
    /// ISO 19005-1 6.1.6-1/-2 and ISO 19005-2 6.1.6-1/-2 require a hexadecimal string to state an even number
    /// of hexadecimal digits. A content stream is read as bytes, so a string written with an odd count or with
    /// a character outside the range never reaches a scan of the file.
    /// </remarks>
    public bool HasMalformedHexString { get; set; }

    /// <summary>Gets the dictionaries an operator states, as the bytes of the content stream hold them.</summary>
    /// <remarks>
    /// A marked-content operator states its property list as a dictionary written in the stream, as in
    /// <c>/Span &lt;&lt; /ActualText &lt;FEFF0041&gt; &gt;&gt; BDC</c>. The scan does not interpret the
    /// dictionary — it is not needed to follow a page's painting — but it keeps its bytes so that a rule
    /// about one entry of it (PDF/A-4's 6.2.10.8-1 reads <c>/ActualText</c>) can parse it when there is one.
    /// </remarks>
    public List<ReadOnlyMemory<byte>> Dictionaries { get; } = [];
}

/// <summary>
/// Scans a content stream into operators, tracking nothing but what the scan itself needs.
/// </summary>
/// <remarks>
/// <para>
/// The scanner is deliberately small: it reports operators and their simple operands, and skips the
/// parts it does not need — strings, arrays, dictionaries — without interpreting them. That is enough
/// to follow a page's painting, and it means an operator this library has never heard of costs one
/// keyword read rather than a failure.
/// </para>
/// <para>
/// An inline image is the one place where the stream stops being text: after <c>ID</c> the bytes are
/// image data, which may contain anything, including the letters <c>EI</c>. The scan therefore takes
/// the same delimited-keyword reading every PDF reader takes, and treats the bytes in between as data.
/// </para>
/// </remarks>
internal static class PdfContentScanner
{
    /// <summary>Scans a content stream.</summary>
    /// <param name="data">The decoded bytes of the content stream.</param>
    /// <param name="sourceName">The name of the source, used in diagnostics.</param>
    /// <param name="pageNumber">The one-based page the stream belongs to, used in diagnostics.</param>
    /// <param name="warnings">The list that receives the remarks the scan makes, or <see langword="null"/>.</param>
    /// <returns>The operators, in the order the stream states them.</returns>
    public static IEnumerable<PdfContentOperation> Scan(
        byte[] data,
        string? sourceName = null,
        int pageNumber = 0,
        List<PdfWarning>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        return ScanCore(data, sourceName, pageNumber, warnings);
    }

    private static IEnumerable<PdfContentOperation> ScanCore(
        byte[] data,
        string? sourceName,
        int pageNumber,
        List<PdfWarning>? warnings)
    {
        var index = 0;
        var state = new OperandState();

        while (index < data.Length)
        {
            SkipWhitespaceAndComments(data, ref index);

            if (index >= data.Length)
            {
                yield break;
            }

            var current = data[index];

            if (TryConsumeDelimited(current, data, ref index, state))
            {
                continue;
            }

            if (TryConsumeNumber(current, data, ref index, state))
            {
                continue;
            }

            var keyword = ReadKeyword(data, ref index);

            if (keyword.Length == 0)
            {
                index++;
                continue;
            }

            if (keyword is "true" or "false" or "null")
            {
                continue;
            }

            if (keyword == "BI")
            {
                var inline = ReadInlineImage(data, ref index, sourceName, pageNumber, warnings);
                state.Clear();

                if (inline is not null)
                {
                    yield return inline;
                }

                continue;
            }

            var operation = state.BuildOperation(keyword);
            state.Clear();

            yield return operation;
        }
    }

    private static bool TryConsumeDelimited(byte current, byte[] data, ref int index, OperandState state)
    {
        switch (current)
        {
            case (byte)'/':
                state.Names.Add(ReadName(data, ref index));
                return true;

            case (byte)'(':
                state.LongestString = Math.Max(state.LongestString, SkipLiteralString(data, ref index));
                return true;

            case (byte)'<':
                state.ConsumeDictionaryOrHex(data, ref index);
                return true;

            case (byte)'[':
                SkipArray(data, ref index);
                return true;

            case (byte)']' or (byte)'>' or (byte)'{' or (byte)'}' or (byte)')':
                index++;
                return true;

            default:
                return false;
        }
    }

    private static bool TryConsumeNumber(byte current, byte[] data, ref int index, OperandState state)
    {
        if (!IsNumberStart(current))
        {
            return false;
        }

        if (TryReadNumber(data, ref index, out var number, out var real))
        {
            state.Numbers.Add(number);

            if (real)
            {
                state.Reals.Add(number);
            }
        }
        else
        {
            index++;
        }

        return true;
    }

    private sealed class OperandState
    {
        public List<double> Numbers { get; } = [];
        public List<string> Names { get; } = [];
        public List<double> Reals { get; } = [];
        public List<ReadOnlyMemory<byte>> Dictionaries { get; } = [];
        public int LongestString { get; set; }
        public bool MalformedHex { get; private set; }

        public void ConsumeDictionaryOrHex(byte[] data, ref int index)
        {
            if (index + 1 < data.Length && data[index + 1] == (byte)'<')
            {
                var dictionaryStart = index;
                SkipDictionary(data, ref index);
                Dictionaries.Add(new ReadOnlyMemory<byte>(data, dictionaryStart, index - dictionaryStart));
                return;
            }

            var (digits, valid) = SkipHexString(data, ref index);
            LongestString = Math.Max(LongestString, (digits + 1) / 2);
            MalformedHex |= !valid || digits % 2 == 1;
        }

        public PdfContentOperation BuildOperation(string keyword)
        {
            var operation = new PdfContentOperation { Operator = keyword };
            operation.Numbers.AddRange(Numbers);
            operation.Names.AddRange(Names);
            operation.Reals.AddRange(Reals);
            operation.Dictionaries.AddRange(Dictionaries);
            operation.LongestString = LongestString;
            operation.HasMalformedHexString = MalformedHex;
            return operation;
        }

        public void Clear()
        {
            Numbers.Clear();
            Names.Clear();
            Reals.Clear();
            Dictionaries.Clear();
            LongestString = 0;
            MalformedHex = false;
        }

        private static (int Digits, bool Valid) SkipHexString(byte[] data, ref int index)
        {
            index++;

            var digits = 0;
            var valid = true;

            while (index < data.Length && data[index] != (byte)'>')
            {
                var current = data[index++];

                if (current <= 32)
                {
                    continue;
                }

                digits++;

                if (!Uri.IsHexDigit((char)current))
                {
                    valid = false;
                }
            }

            if (index < data.Length)
            {
                index++;
            }

            return (digits, valid);
        }
    }

    private static void SkipWhitespaceAndComments(byte[] data, ref int index)
    {
        while (index < data.Length)
        {
            if (PdfLexer.IsWhitespace(data[index]))
            {
                index++;
                continue;
            }

            if (data[index] != (byte)'%')
            {
                return;
            }

            // A comment runs to the end of its line, and that line ending is whitespace the next
            // iteration skips.
            while (index < data.Length && data[index] is not ((byte)'\n' or (byte)'\r'))
            {
                index++;
            }
        }
    }

    private static string ReadName(byte[] data, ref int index)
    {
        index++;

        var start = index;

        while (index < data.Length && !PdfLexer.IsWhitespaceOrDelimiter(data[index]))
        {
            index++;
        }

        return PdfNameDecoder.Decode(data.AsSpan(start, index - start));
    }

    private static string ReadKeyword(byte[] data, ref int index)
    {
        var start = index;

        while (index < data.Length && !PdfLexer.IsWhitespaceOrDelimiter(data[index]))
        {
            index++;
        }

        return PdfKeywords.Read(data.AsSpan(start, index - start));
    }

    private static bool IsNumberStart(byte value) =>
        value is (byte)'+' or (byte)'-' or (byte)'.' || (value >= (byte)'0' && value <= (byte)'9');

    private static bool TryReadNumber(byte[] data, ref int index, out double value, out bool real)
    {
        var start = index;
        var sawDigit = false;
        var sawDot = false;

        if (data[index] is (byte)'+' or (byte)'-')
        {
            index++;
        }

        while (index < data.Length)
        {
            var current = data[index];

            if (current >= (byte)'0' && current <= (byte)'9')
            {
                sawDigit = true;
                index++;
                continue;
            }

            if (current == (byte)'.' && !sawDot)
            {
                sawDot = true;
                index++;
                continue;
            }

            break;
        }

        value = 0d;
        real = sawDot;

        // Parsed over the bytes the scan already bounded: see the note in PdfTextScanner, which reads
        // numbers the same way for the same reason, including the full-consumption check.
        return sawDigit
            && System.Buffers.Text.Utf8Parser.TryParse(data.AsSpan(start, index - start), out value, out var consumed)
            && consumed == index - start;
    }

    private static int SkipLiteralString(byte[] data, ref int index)
    {
        var depth = 0;
        var start = index;
        index++;

        while (index < data.Length)
        {
            var current = data[index];

            if (current == (byte)'\\')
            {
                index += 2;
                continue;
            }

            if (current == (byte)'(')
            {
                depth++;
            }
            else if (current == (byte)')')
            {
                if (depth == 0)
                {
                    index++;

                    return Math.Min(index, data.Length) - start - 2;
                }

                depth--;
            }

            index++;
        }

        return Math.Min(index, data.Length) - start - 1;
    }

    private static void SkipArray(byte[] data, ref int index)
    {
        index++;

        while (index < data.Length && data[index] != (byte)']')
        {
            if (data[index] == (byte)'(')
            {
                SkipLiteralString(data, ref index);
                continue;
            }

            if (data[index] == (byte)'<' && index + 1 < data.Length && data[index + 1] == (byte)'<')
            {
                SkipDictionary(data, ref index);
                continue;
            }

            if (data[index] == (byte)'[')
            {
                SkipArray(data, ref index);
                continue;
            }

            index++;
        }

        if (index < data.Length)
        {
            index++;
        }
    }

    private static void SkipDictionary(byte[] data, ref int index)
    {
        var depth = 0;
        index += 2;

        while (index < data.Length)
        {
            if (data[index] == (byte)'(')
            {
                SkipLiteralString(data, ref index);
                continue;
            }

            if (data[index] == (byte)'<' && index + 1 < data.Length && data[index + 1] == (byte)'<')
            {
                depth++;
                index += 2;
                continue;
            }

            if (data[index] == (byte)'>' && index + 1 < data.Length && data[index + 1] == (byte)'>')
            {
                if (depth == 0)
                {
                    index += 2;
                    return;
                }

                depth--;
                index += 2;
                continue;
            }

            index++;
        }
    }

    private static PdfContentOperation? ReadInlineImage(
        byte[] data,
        ref int index,
        string? sourceName,
        int pageNumber,
        List<PdfWarning>? warnings)
    {
        var dictionary = new PdfDictionary();

        if (!ReadInlineHeader(data, ref index, dictionary))
        {
            return null;
        }

        SkipInlineIdSeparator(data, ref index);

        var start = index;
        var normalized = NormalizeInlineDictionary(dictionary);

        if (!TryFindEndOfInlineData(data, start, ExpectedInlineLength(normalized), out var end, out var next))
        {
            warnings?.Add(new PdfWarning(
                PdfWarningKind.ImageDataUnreadable,
                $"'{sourceName}': the inline image on page {pageNumber} is not terminated by EI, so its bytes were read to the end of the content stream."));

            index = data.Length;

            return new PdfContentOperation
            {
                Operator = "BI",
                InlineImage = normalized,
                InlineData = new ReadOnlyMemory<byte>(data, start, data.Length - start),
            };
        }

        index = next;

        return new PdfContentOperation
        {
            Operator = "BI",
            InlineImage = normalized,
            InlineData = new ReadOnlyMemory<byte>(data, start, end - start),
        };
    }

    private static bool ReadInlineHeader(byte[] data, ref int index, PdfDictionary dictionary)
    {
        string? key = null;

        while (true)
        {
            SkipWhitespaceAndComments(data, ref index);

            if (index >= data.Length)
            {
                return false;
            }

            var current = data[index];

            if (TryReadInlineName(current, data, ref index, dictionary, ref key))
            {
                continue;
            }

            if (current is (byte)'[' or (byte)'<' or (byte)'(')
            {
                ReadInlineCompositeValue(data, ref index, dictionary, ref key);
                continue;
            }

            if (IsNumberStart(current))
            {
                ReadInlineNumber(data, ref index, dictionary, ref key);
                continue;
            }

            var keyword = ReadKeyword(data, ref index);

            if (keyword == "ID")
            {
                return true;
            }

            if (keyword.Length == 0)
            {
                index++;
                continue;
            }

            if (keyword is "true" or "false" && key is not null)
            {
                dictionary.Set(key, PdfBoolean.From(keyword == "true"));
                key = null;
            }
        }
    }

    private static bool TryReadInlineName(
        byte current,
        byte[] data,
        ref int index,
        PdfDictionary dictionary,
        ref string? key)
    {
        if (current != (byte)'/')
        {
            return false;
        }

        var name = ReadName(data, ref index);

        // A name that follows a name is the value of the entry, not a new key: "/CS /RGB" states
        // a colour space, and reading the second name as a key loses it.
        if (key is not null)
        {
            dictionary.Set(key, new PdfName(name));
            key = null;
            return true;
        }

        key = name;
        return true;
    }

    private static void ReadInlineCompositeValue(
        byte[] data,
        ref int index,
        PdfDictionary dictionary,
        ref string? key)
    {
        var value = ReadInlineValue(data, ref index);

        if (key is not null && value is not null)
        {
            dictionary.Set(key, value);
        }

        key = null;
    }

    private static void ReadInlineNumber(
        byte[] data,
        ref int index,
        PdfDictionary dictionary,
        ref string? key)
    {
        if (TryReadNumber(data, ref index, out var number, out _) && key is not null)
        {
            dictionary.Set(
                key,
                PdfNumberFormat.IsWholeNumber(number)
                    ? new PdfInteger((long)number)
                    : new PdfReal(number));

            key = null;
        }
        else
        {
            index++;
        }
    }

    private static void SkipInlineIdSeparator(byte[] data, ref int index)
    {
        // Exactly one separator follows ID — a single whitespace byte, with a CR LF pair counting as
        // one — and the separator is not part of the data.
        if (index >= data.Length || !PdfLexer.IsWhitespace(data[index]))
        {
            return;
        }

        index += data[index] == (byte)'\r'
            && index + 1 < data.Length
            && data[index + 1] == (byte)'\n'
                ? 2
                : 1;
    }

    // The bytes of an inline image may contain the letters "EI", so the end is the length its header
    // states when it states one — a sample stream may hold a space followed by "EI" — and otherwise the
    // first "EI" that is a keyword of its own: preceded by whitespace and followed by whitespace, a
    // delimiter or the end of the stream.
    private static bool TryFindEndOfInlineData(
        byte[] data,
        int start,
        int expectedLength,
        out int end,
        out int next)
    {
        if (expectedLength > 0 && start + expectedLength < data.Length)
        {
            var separator = start + expectedLength;
            var terminator = separator;

            if (data[terminator] == (byte)'\r'
                && terminator + 1 < data.Length
                && data[terminator + 1] == (byte)'\n')
            {
                terminator += 2;
            }
            else if (PdfLexer.IsWhitespace(data[terminator]))
            {
                terminator++;
            }

            if (terminator + 1 < data.Length
                && data[terminator] == (byte)'E'
                && data[terminator + 1] == (byte)'I'
                && IsInlineDelimiter(data, terminator + 2))
            {
                end = separator;
                next = terminator + 2;
                return true;
            }
        }

        // The data between the header and the terminator can be hundreds of kilobytes, so the search for
        // the E of EI is a vector one: a byte loop over image data spends a branch per byte on a run
        // that is almost never a terminator, which is exactly the shape this kernel is for.
        var scan = start + 1;

        while (scan + 1 < data.Length)
        {
            var found = SimdByteScan.IndexOf(data.AsSpan(scan), (byte)'E');

            if (found < 0)
            {
                break;
            }

            scan += found;

            if (scan + 1 < data.Length
                && data[scan + 1] == (byte)'I'
                && PdfLexer.IsWhitespace(data[scan - 1])
                && IsInlineDelimiter(data, scan + 2))
            {
                end = scan - 1;
                next = scan + 2;
                return true;
            }

            scan++;
        }

        end = start;
        next = start;
        return false;
    }

    // The keyword after ID may be followed immediately by a delimiter, as in "EI/Im1 Do": a delimiter
    // ends a keyword just as whitespace does.
    private static bool IsInlineDelimiter(byte[] data, int position) =>
        position >= data.Length
        || PdfLexer.IsWhitespace(data[position])
        || PdfLexer.IsDelimiter(data[position]);

    // An inline image states the size of its samples, so the bytes it stores can be counted instead of
    // searched for. A filtered stream stores compressed bytes, whose length the header does not state,
    // so it falls back to the search.
    private static int ExpectedInlineLength(PdfDictionary dictionary)
    {
        if (dictionary.Get("Filter") is not null)
        {
            return 0;
        }

        var width = dictionary.GetInteger("Width");
        var height = dictionary.GetInteger("Height");
        var bits = dictionary.Get("ImageMask") is PdfBoolean { Value: true }
            ? 1
            : dictionary.GetInteger("BitsPerComponent");

        if (width is not > 0 || height is not > 0 || bits is not > 0)
        {
            return 0;
        }

        var components = ColorComponents(dictionary.Get("ColorSpace"));

        if (components <= 0)
        {
            return 0;
        }

        var total = width.Value * height.Value * components * bits.Value;

        return total is > 0 and <= int.MaxValue ? (int)((total + 7) / 8) : 0;
    }

    private static int ColorComponents(PdfObject? colorSpace) => colorSpace switch
    {
        PdfName name => name.Value switch
        {
            "DeviceGray" or "G" or "Indexed" or "I" => 1,
            "DeviceRGB" or "RGB" or "CalRGB" => 3,
            "DeviceCMYK" or "CMYK" => 4,
            _ => 0,
        },
        PdfArray { Count: > 0 } array => array.Items[0] is PdfName { Value: "Indexed" or "I" } ? 1 : 0,
        _ => 0,
    };

    private static PdfObject? ReadInlineValue(byte[] data, ref int index)
    {
        if (data[index] == (byte)'[')
        {
            return ReadInlineArray(data, ref index);
        }

        if (data[index] == (byte)'<')
        {
            return ReadInlineHexString(data, ref index);
        }

        return ReadInlineLiteralString(data, ref index);
    }

    private static PdfArray ReadInlineArray(byte[] data, ref int index)
    {
        index++;

        var array = new PdfArray();

        while (index < data.Length && data[index] != (byte)']')
        {
            SkipWhitespaceAndComments(data, ref index);

            if (index >= data.Length || data[index] == (byte)']')
            {
                break;
            }

            if (!TryAddInlineArrayItem(data, ref index, array))
            {
                index++;
            }
        }

        if (index < data.Length)
        {
            index++;
        }

        return array;
    }

    private static bool TryAddInlineArrayItem(byte[] data, ref int index, PdfArray array)
    {
        if (data[index] == (byte)'/')
        {
            array.Add(new PdfName(ReadName(data, ref index)));
            return true;
        }

        if (IsNumberStart(data[index]) && TryReadNumber(data, ref index, out var number, out _))
        {
            array.Add(PdfNumberFormat.IsWholeNumber(number)
                ? new PdfInteger((long)number)
                : new PdfReal(number));
            return true;
        }

        if (data[index] == (byte)'[')
        {
            array.Add(ReadInlineArray(data, ref index));
            return true;
        }

        return false;
    }

    private static PdfString ReadInlineHexString(byte[] data, ref int index)
    {
        var start = index + 1;
        var end = start;

        while (end < data.Length && data[end] != (byte)'>')
        {
            end++;
        }

        index = Math.Min(data.Length, end + 1);

        return new PdfString(
            System.Text.Encoding.Latin1.GetBytes(System.Text.Encoding.Latin1.GetString(data, start, end - start)),
            isHexadecimal: true);
    }

    private static PdfString ReadInlineLiteralString(byte[] data, ref int index)
    {
        var textStart = index + 1;
        var textEnd = textStart;

        while (textEnd < data.Length && data[textEnd] != (byte)')')
        {
            textEnd++;
        }

        index = Math.Min(data.Length, textEnd + 1);

        return new PdfString(data[textStart..textEnd], isHexadecimal: false);
    }

    // An inline image names its entries with two-letter abbreviations, which is fine for the scanner
    // but not for the code that decodes a stream, so the dictionary is normalised once, here.
    private static PdfDictionary NormalizeInlineDictionary(PdfDictionary source)
    {
        var result = new PdfDictionary();

        foreach (var entry in source.Entries)
        {
            result.Set(
                entry.Key switch
                {
                    "W" => "Width",
                    "H" => "Height",
                    "BPC" => "BitsPerComponent",
                    "CS" => "ColorSpace",
                    "F" => "Filter",
                    "DP" => "DecodeParms",
                    "IM" => "ImageMask",
                    "D" => "Decode",
                    "I" => "Interpolate",
                    _ => entry.Key,
                },
                entry.Value);
        }

        result.Set("Subtype", new PdfName("Image"));

        return result;
    }
}
