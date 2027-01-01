using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// A Compact Font Format program as far as the font rules need it: the glyphs it carries, the name or the
/// CID of each, and the advance each states.
/// </summary>
/// <remarks>
/// <para>
/// A Type 1C or CIDFontType0C program carries its glyphs as PostScript charstrings, so the advance of a glyph
/// is not in a table the way TrueType's <c>hmtx</c> is: it is the first operand of the first stack-clearing
/// operator of the charstring, stated or defaulted through the Private DICT. Reading it means reading that
/// one operator, which is all <see cref="GetAdvanceWidth"/> does.
/// </para>
/// <para>
/// Nothing here interprets outlines: a glyph is present when the program states a charstring for it, which is
/// what the coverage clause asks and what a renderer needs to draw something other than <c>.notdef</c>.
/// </para>
/// </remarks>
internal sealed class CffFont
{
    /// <summary>The names the format gives a fixed number, in string-id order, up to the custom strings.</summary>
    private static readonly string[] StandardStrings = (
        ".notdef space exclam quotedbl numbersign dollar percent ampersand quoteright parenleft parenright"
        + " asterisk plus comma hyphen period slash zero one two three four five six seven eight nine colon"
        + " semicolon less equal greater question at A B C D E F G H I J K L M N O P Q R S T U V W X Y Z"
        + " bracketleft backslash bracketright asciicircum underscore quoteleft a b c d e f g h i j k l m n o"
        + " p q r s t u v w x y z braceleft bar braceright asciitilde exclamdown cent sterling fraction yen"
        + " florin section currency quotesingle quotedblleft guillemotleft guilsinglleft guilsinglright fi fl"
        + " endash dagger daggerdbl periodcentered paragraph bullet quotesinglbase quotedblbase quotedblright"
        + " guillemotright ellipsis perthousand questiondown grave acute circumflex tilde macron breve"
        + " dotaccent dieresis ring cedilla hungarumlaut ogonek caron emdash AE ordfeminine Lslash Oslash OE"
        + " ordmasculine ae dotlessi lslash oslash oe germandbls onesuperior logicalnot mu trademark Eth"
        + " onehalf plusminus Thorn onequarter divide brokenbar degree thorn threequarters twosuperior"
        + " registered minus eth multiply threesuperior copyright Aacute Acircumflex Adieresis Agrave Aring"
        + " Atilde Ccedilla Eacute Ecircumflex Edieresis Egrave Iacute Icircumflex Idieresis Igrave Ntilde"
        + " Oacute Ocircumflex Odieresis Ograve Otilde Scaron Uacute Ucircumflex Udieresis Ugrave Yacute"
        + " Ydieresis Zcaron aacute acircumflex adieresis agrave aring atilde ccedilla eacute ecircumflex"
        + " edieresis egrave iacute icircumflex idieresis igrave ntilde oacute ocircumflex odieresis ograve"
        + " otilde scaron uacute ucircumflex udieresis ugrave yacute ydieresis zcaron exclamsmall"
        + " Hungarumlautsmall dollaroldstyle dollarsuperior ampersandsmall Acutesmall parenleftsuperior"
        + " parenrightsuperior twodotenleader onedotenleader zerooldstyle oneoldstyle twooldstyle"
        + " threeoldstyle fouroldstyle fiveoldstyle sixoldstyle sevenoldstyle eightoldstyle nineoldstyle"
        + " commasuperior threequartersemdash periodsuperior questionsmall asuperior bsuperior centsuperior"
        + " dsuperior esuperior isuperior lsuperior msuperior nsuperior osuperior rsuperior ssuperior"
        + " tsuperior ff ffi ffl parenleftinferior parenrightinferior Circumflexsmall hyphensuperior"
        + " Gravesmall Asmall Bsmall Csmall Dsmall Esmall Fsmall Gsmall Hsmall Ismall Jsmall Ksmall Lsmall"
        + " Msmall Nsmall Osmall Psmall Qsmall Rsmall Ssmall Tsmall Usmall Vsmall Wsmall Xsmall Ysmall"
        + " Zsmall colonmonetary onefitted rupiah Tildesmall exclamdownsmall centoldstyle Lslashsmall"
        + " Scaronsmall Zcaronsmall Dieresissmall Brevesmall Caronsmall Dotaccentsmall Macronsmall figuredash"
        + " hypheninferior Ogoneksmall Ringsmall Cedillasmall questiondownsmall oneeighth threeeighths"
        + " fiveeighths seveneighths onethird twothirds zerosuperior foursuperior fivesuperior sixsuperior"
        + " sevensuperior eightsuperior ninesuperior zeroinferior oneinferior twoinferior threeinferior"
        + " fourinferior fiveinferior sixinferior seveninferior eightinferior nineinferior centinferior"
        + " dollarinferior periodinferior commainferior Agravesmall Aacutesmall Acircumflexsmall Atildesmall"
        + " Adieresissmall Aringsmall AEsmall Ccedillasmall Egravesmall Eacutesmall Ecircumflexsmall"
        + " Edieresissmall Igravesmall Iacutesmall Icircumflexsmall Idieresissmall Ethsmall Ntildesmall"
        + " Ogravesmall Oacutesmall Ocircumflexsmall Otildesmall Odieresissmall OEsmall Oslashsmall"
        + " Ugravesmall Uacutesmall Ucircumflexsmall Udieresissmall Yacutesmall Thornsmall Ydieresissmall"
        + " 001.000 001.001 001.002 001.003 Black Bold Book Light Medium Regular Roman Semibold")
        .Split(' ');

    /// <summary>The operator that states the matrix from glyph space to text space.</summary>
    private const int FontMatrixOperator = 0x0C07;

    /// <summary>The operator that states the font is CID-keyed, and the registry and ordering it names.</summary>
    private const int RegistryOrderingSupplementOperator = 0x0C1E;

    /// <summary>The operator that states where the per-CID private dictionaries are.</summary>
    private const int FontDictionaryArrayOperator = 0x0C24;

    /// <summary>The operator that states which private dictionary each glyph belongs to.</summary>
    private const int FontDictionarySelectOperator = 0x0C25;

    /// <summary>The operator that blends two values, which a multiple-master Top DICT states.</summary>
    private const int BlendOperator = 0x0C10;

    /// <summary>How deep a charstring may call subroutines before the walk stops following it.</summary>
    private const int MaxSubroutineDepth = 10;

    private readonly byte[] data;
    private readonly int[] charStrings;
    private readonly PrivateDictionary[] privates;
    private readonly int[]? selectors;
    private readonly List<Range> globalSubrs;
    private readonly Dictionary<string, int> names = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> identifiers = [];
    private readonly double scale;

    /// <summary>The parsed values one CFF program's constructor works from.</summary>
    private sealed class CffSource
    {
        /// <summary>Gets the bytes of the program.</summary>
        public required byte[] Data { get; init; }

        /// <summary>Gets the custom strings.</summary>
        public required string[] Strings { get; init; }

        /// <summary>Gets the charstring offsets.</summary>
        public required int[] CharStrings { get; init; }

        /// <summary>Gets the string id or CID of each glyph.</summary>
        public required int[] GlyphIds { get; init; }

        /// <summary>Gets a value stating whether the program is CID-keyed.</summary>
        public required bool CidKeyed { get; init; }

        /// <summary>Gets the scale of the glyph space.</summary>
        public required double Scale { get; init; }

        /// <summary>Gets the private dictionaries.</summary>
        public required PrivateDictionary[] Privates { get; init; }

        /// <summary>Gets the per-glyph private dictionary selectors.</summary>
        public int[]? Selectors { get; init; }

        /// <summary>Gets the global subroutines.</summary>
        public required List<Range> GlobalSubrs { get; init; }
    }

    private CffFont(CffSource source)
    {
        data = source.Data;
        charStrings = source.CharStrings;
        scale = source.Scale;
        privates = source.Privates;
        selectors = source.Selectors;
        globalSubrs = source.GlobalSubrs;

        for (var glyph = 1; glyph < source.GlyphIds.Length; glyph++)
        {
            if (source.CidKeyed)
            {
                identifiers.TryAdd(source.GlyphIds[glyph], glyph);
                continue;
            }

            if (NameOf(source.GlyphIds[glyph], source.Strings) is { } name)
            {
                names.TryAdd(name, glyph);
            }
        }
    }

    /// <summary>Gets the number of glyphs the program defines.</summary>
    public int GlyphCount => charStrings.Length - 1;

    /// <summary>Parses a CFF program.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <returns>The parsed program.</returns>
    /// <exception cref="ArgumentException">The bytes are not a CFF program this library reads.</exception>
    /// <exception cref="NotSupportedException">The program uses a predefined charset this library does not read.</exception>
    public static CffFont Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length < 4 || data[0] != 1)
        {
            throw new ArgumentException("The font program is not a CFF program: it does not state version 1.", nameof(data));
        }

        var headerSize = data[2];

        if (headerSize < 4 || headerSize > data.Length)
        {
            throw new ArgumentException("The font program states a header outside the file.", nameof(data));
        }

        var position = (int)headerSize;

        ReadIndex(data, ref position, out _);
        ReadIndex(data, ref position, out var topDicts);

        if (topDicts.Count == 0)
        {
            throw new ArgumentException("The font program states no Top DICT.", nameof(data));
        }

        var top = ParseDictionary(data, topDicts[0]);
        ReadIndex(data, ref position, out var stringRanges);
        ReadIndex(data, ref position, out var globalSubrs);

        var strings = ReadStrings(data, stringRanges);
        var charStrings = ReadCharStrings(data, top);
        var cidKeyed = top.ContainsKey(RegistryOrderingSupplementOperator);
        var glyphIds = ReadCharset(data, top, charStrings.Length - 1);
        var privates = cidKeyed ? ReadPrivateDictionaries(data, top) : [PrivateDictionary.Read(data, top)];
        var selectors = cidKeyed ? ReadSelectors(data, top, charStrings.Length - 1) : null;

        return new CffFont(new CffSource
        {
            Data = data,
            Strings = strings,
            CharStrings = charStrings,
            GlyphIds = glyphIds,
            CidKeyed = cidKeyed,
            Scale = ScaleOf(top),
            Privates = privates,
            Selectors = selectors,
            GlobalSubrs = globalSubrs,
        });
    }

    /// <summary>Finds the glyph a glyph name paints.</summary>
    /// <param name="name">The glyph name.</param>
    /// <returns>The glyph number, or <see langword="null"/> when the program carries no glyph of that name.</returns>
    public int? GlyphForName(string name)
    {
        if (string.Equals(name, ".notdef", StringComparison.Ordinal))
        {
            return 0;
        }

        return names.TryGetValue(name, out var glyph) ? glyph : null;
    }

    /// <summary>Finds the glyph a CID paints.</summary>
    /// <param name="cid">The character identifier.</param>
    /// <returns>The glyph number, or <see langword="null"/> when the program carries no glyph for that CID.</returns>
    public int? GlyphForCid(int cid)
    {
        if (cid == 0)
        {
            return 0;
        }

        return identifiers.TryGetValue(cid, out var glyph) ? glyph : null;
    }

    /// <summary>Gets the advance of one glyph in thousandths of an em.</summary>
    /// <param name="glyph">The glyph number.</param>
    /// <returns>The advance.</returns>
    public double GetAdvanceWidth(int glyph)
    {
        if (glyph < 0 || glyph >= GlyphCount)
        {
            return 0d;
        }

        var own = PrivateFor(glyph);
        var reader = new WidthReader();
        Interpret(new Range(charStrings[glyph], charStrings[glyph + 1] - charStrings[glyph]), reader, own, 0);

        var advance = reader.Decided && reader.Stated ? own.NominalWidth + reader.Width : own.DefaultWidth;

        return advance * scale;
    }

    /// <summary>Reads one INDEX, which is how the format states every list it holds.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">The position of the INDEX, which moves past it.</param>
    /// <param name="items">The slices of the INDEX, in order.</param>
    /// <exception cref="ArgumentException">The INDEX runs past the end of the program.</exception>
    private static void ReadIndex(byte[] data, ref int position, out List<Range> items)
    {
        items = [];

        if (position + 2 > data.Length)
        {
            throw new ArgumentException("The font program has a truncated INDEX.", nameof(data));
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position));
        position += 2;

        if (count == 0)
        {
            return;
        }

        if (position >= data.Length || data[position] is < 1 or > 4)
        {
            throw new ArgumentException("The font program states an INDEX without a usable offset size.", nameof(data));
        }

        var offsetSize = data[position++];
        var offsets = new int[count + 1];
        var table = position;
        position += (count + 1) * offsetSize;

        if (position > data.Length)
        {
            throw new ArgumentException("The font program has a truncated INDEX offset table.", nameof(data));
        }

        for (var index = 0; index <= count; index++)
        {
            offsets[index] = (int)ReadUnsigned(data, table + (index * offsetSize), offsetSize);
        }

        // The offsets are counted from the byte before the first item, which is why one is taken off.
        var start = position - 1;

        for (var index = 0; index < count; index++)
        {
            var from = start + offsets[index];
            var to = start + offsets[index + 1];

            if (from < 0 || to < from || to > data.Length)
            {
                throw new ArgumentException("The font program states an INDEX item outside the file.", nameof(data));
            }

            items.Add(new Range(from, to - from));
        }

        position = start + offsets[count];
    }

    /// <summary>Reads an unsigned integer of one to four bytes.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the integer starts.</param>
    /// <param name="size">How many bytes it takes.</param>
    /// <returns>The value.</returns>
    private static long ReadUnsigned(byte[] data, int position, int size)
    {
        var value = 0L;

        for (var index = 0; index < size; index++)
        {
            value = (value << 8) | data[position + index];
        }

        return value;
    }

    /// <summary>Reads one DICT, which states its entries as operators over a stack of operands.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="range">The slice the DICT occupies.</param>
    /// <returns>The operands of each operator the DICT states, by operator number.</returns>
    /// <exception cref="ArgumentException">The DICT states an operand this library does not read.</exception>
    private static Dictionary<int, double[]> ParseDictionary(byte[] data, Range range)
    {
        var entries = new Dictionary<int, double[]>();
        var operands = new List<double>();
        var position = range.Offset;
        var end = range.Offset + range.Length;

        while (position < end)
        {
            var first = (int)data[position];

            if (first > 21)
            {
                operands.Add(ReadNumber(data, ref position));
                continue;
            }

            position++;

            if (first == 12)
            {
                first = 0x0C00 | data[position++];
            }

            if (first == BlendOperator)
            {
                Blend(operands);
                continue;
            }

            entries[first] = [.. operands];
            operands.Clear();
        }

        return entries;
    }

    /// <summary>Applies a blend, which replaces the deltas of a multiple-master DICT with their default values.</summary>
    /// <param name="operands">The operand stack the operator works on.</param>
    private static void Blend(List<double> operands)
    {
        if (operands.Count < 2 || (int)operands[^1] is not (> 0 and var regions))
        {
            return;
        }

        var count = (operands.Count - 1) / (regions + 1);

        if (count > 0)
        {
            operands.RemoveRange(count, operands.Count - count);
        }
    }

    /// <summary>Reads one number of a DICT or a charstring.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the number starts, which moves past it.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">The bytes state a number this library does not read.</exception>
    private static double ReadNumber(byte[] data, ref int position)
    {
        var first = data[position++];

        return first switch
        {
            >= 32 and <= 246 => first - 139,
            >= 247 and <= 250 => ((first - 247) * 256) + Next(data, ref position) + 108,
            >= 251 and <= 254 => -((first - 251) * 256) - Next(data, ref position) - 108,
            28 => ReadSigned(data, ref position, 2),
            29 => ReadSigned(data, ref position, 4),
            255 => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(position)) / 65536d,
            30 => ReadReal(data, ref position),
            _ => throw new ArgumentException(
                "The font program states a number in an encoding this library does not read.", nameof(data)),
        };
    }

    /// <summary>Reads the byte that follows a number's first byte.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the byte is, which moves past it.</param>
    /// <returns>The byte.</returns>
    /// <exception cref="ArgumentException">The number runs past the end of the program.</exception>
    private static int Next(byte[] data, ref int position)
    {
        if (position >= data.Length)
        {
            throw new ArgumentException("The font program has a truncated number.", nameof(data));
        }

        return data[position++];
    }

    /// <summary>Reads a signed integer of two or four bytes.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the integer starts, which moves past it.</param>
    /// <param name="size">How many bytes it takes.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">The integer runs past the end of the program.</exception>
    private static double ReadSigned(byte[] data, ref int position, int size)
    {
        if (position + size > data.Length)
        {
            throw new ArgumentException("The font program has a truncated number.", nameof(data));
        }

        var value = size == 2
            ? BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(position))
            : BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(position));

        position += size;

        return value;
    }

    /// <summary>Reads a real number, which the format states as pairs of nibbles.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the number starts, which moves past it.</param>
    /// <returns>The value.</returns>
    private static double ReadReal(byte[] data, ref int position)
    {
        var text = new StringBuilder(12);

        while (position < data.Length)
        {
            var pair = data[position++];

            for (var half = 0; half < 2; half++)
            {
                var nibble = half == 0 ? pair >> 4 : pair & 0x0F;

                if (nibble == 0x0F)
                {
                    return double.Parse(text.ToString(), CultureInfo.InvariantCulture);
                }

                text.Append(nibble switch
                {
                    <= 9 => (char)('0' + nibble),
                    0x0A => '.',
                    0x0B => 'e',
                    0x0C => "e-",
                    0x0E => '-',
                    _ => string.Empty,
                });
            }
        }

        return double.Parse(text.ToString(), CultureInfo.InvariantCulture);
    }

    /// <summary>Reads the custom strings a program states, which carry the string ids from 391 upwards.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="ranges">The slices of the string INDEX.</param>
    /// <returns>The strings, in string-id order.</returns>
    private static string[] ReadStrings(byte[] data, List<Range> ranges)
    {
        var strings = new string[ranges.Count];

        for (var index = 0; index < ranges.Count; index++)
        {
            strings[index] = Encoding.Latin1.GetString(data, ranges[index].Offset, ranges[index].Length);
        }

        return strings;
    }

    /// <summary>Reads the charstrings INDEX, which is the list of the glyphs a program carries.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="top">The Top DICT.</param>
    /// <returns>The offsets of the charstrings, one more than the number of glyphs.</returns>
    /// <exception cref="ArgumentException">The program states no charstrings, or an empty list of them.</exception>
    private static int[] ReadCharStrings(byte[] data, Dictionary<int, double[]> top)
    {
        if (!top.TryGetValue(17, out var offset) || offset[0] < 0 || offset[0] >= data.Length)
        {
            throw new ArgumentException("The font program states no charstrings.", nameof(data));
        }

        var position = (int)offset[0];
        ReadIndex(data, ref position, out var ranges);

        if (ranges.Count == 0)
        {
            throw new ArgumentException("The font program defines no glyphs.", nameof(data));
        }

        var offsets = new int[ranges.Count + 1];

        for (var index = 0; index < ranges.Count; index++)
        {
            offsets[index] = ranges[index].Offset;
        }

        offsets[ranges.Count] = ranges[^1].Offset + ranges[^1].Length;

        return offsets;
    }

    /// <summary>Reads the charset, which states what each glyph is called or which CID it answers to.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="top">The Top DICT.</param>
    /// <param name="glyphCount">How many glyphs the program defines.</param>
    /// <returns>The string id or CID of each glyph, by glyph number.</returns>
    /// <exception cref="ArgumentException">The charset states a format this library does not read.</exception>
    /// <exception cref="NotSupportedException">The program names a predefined Expert charset.</exception>
    private static int[] ReadCharset(byte[] data, Dictionary<int, double[]> top, int glyphCount)
    {
        var ids = new int[glyphCount];
        var start = top.TryGetValue(15, out var entry) ? (int)entry[0] : 0;

        if (start is 1 or 2)
        {
            throw new NotSupportedException("The font program names a predefined Expert charset, which this library does not read.");
        }

        if (start == 0)
        {
            // The predefined ISOAdobe charset gives glyph n the string id n, up to the custom strings.
            for (var glyph = 1; glyph < Math.Min(glyphCount, StandardStrings.Length); glyph++)
            {
                ids[glyph] = glyph;
            }

            return ids;
        }

        if (start < 0 || start >= data.Length)
        {
            throw new ArgumentException("The font program states a charset outside the file.", nameof(data));
        }

        var position = start;
        var format = data[position++];

        if (format is not (0 or 1 or 2))
        {
            throw new ArgumentException("The font program states a charset format this library does not read.", nameof(data));
        }

        return ReadCharsetRanges(data, position, format, ids);
    }

    /// <summary>Reads the ranges of a charset, which state either string ids or CIDs.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the ranges start.</param>
    /// <param name="format">The format of the charset, 0, 1 or 2.</param>
    /// <param name="ids">The ids to fill, by glyph number.</param>
    /// <returns>The ids.</returns>
    private static int[] ReadCharsetRanges(byte[] data, int position, int format, int[] ids)
    {
        var glyph = 1;

        while (glyph < ids.Length)
        {
            if (format == 0)
            {
                if (!TryReadFormat0Id(data, ref position, out var id))
                {
                    return ids;
                }

                ids[glyph++] = id;
                continue;
            }

            if (!TryReadRange(data, ref position, format, out var first, out var left))
            {
                return ids;
            }

            for (var index = 0; index <= left && glyph < ids.Length; index++)
            {
                ids[glyph++] = first + index;
            }
        }

        return ids;
    }

    private static bool TryReadFormat0Id(byte[] data, ref int position, out int id)
    {
        if (position + 1 >= data.Length)
        {
            id = 0;
            return false;
        }

        id = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position));
        position += 2;
        return true;
    }

    private static bool TryReadRange(byte[] data, ref int position, int format, out int first, out int left)
    {
        if (position + (format == 1 ? 2 : 3) >= data.Length)
        {
            first = 0;
            left = 0;
            return false;
        }

        first = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position));
        left = format == 1 ? data[position + 2] : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position + 2));
        position += format == 1 ? 3 : 4;
        return true;
    }

    /// <summary>Reads the private dictionaries of a CID-keyed program, one per font dictionary the array states.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="top">The Top DICT.</param>
    /// <returns>The private dictionaries, in the order the array states them.</returns>
    private static PrivateDictionary[] ReadPrivateDictionaries(byte[] data, Dictionary<int, double[]> top)
    {
        if (!top.TryGetValue(FontDictionaryArrayOperator, out var entry) || entry[0] < 0 || entry[0] >= data.Length)
        {
            return [new PrivateDictionary()];
        }

        var position = (int)entry[0];
        ReadIndex(data, ref position, out var ranges);

        if (ranges.Count == 0)
        {
            return [new PrivateDictionary()];
        }

        var privates = new PrivateDictionary[ranges.Count];

        for (var index = 0; index < ranges.Count; index++)
        {
            privates[index] = PrivateDictionary.Read(data, ParseDictionary(data, ranges[index]));
        }

        return privates;
    }

    /// <summary>Reads which private dictionary each glyph of a CID-keyed program belongs to.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="top">The Top DICT.</param>
    /// <param name="glyphCount">How many glyphs the program defines.</param>
    /// <returns>The index of the private dictionary of each glyph, by glyph number.</returns>
    private static int[] ReadSelectors(byte[] data, Dictionary<int, double[]> top, int glyphCount)
    {
        var selectors = new int[glyphCount];

        if (!top.TryGetValue(FontDictionarySelectOperator, out var entry) || entry[0] < 0 || entry[0] >= data.Length)
        {
            return selectors;
        }

        var position = (int)entry[0];
        var format = data[position++];

        if (format == 0)
        {
            for (var glyph = 0; glyph < glyphCount && position < data.Length; glyph++)
            {
                selectors[glyph] = data[position++];
            }

            return selectors;
        }

        // The plain form states one dictionary per glyph; the ranged form names the first glyph of each run.
        return format == 3 ? ReadSelectorRanges(data, position, selectors) : selectors;
    }

    /// <summary>Reads the ranges of a font dictionary selection, which name the first glyph of each run.</summary>
    /// <param name="data">The bytes of the program.</param>
    /// <param name="position">Where the count of runs starts.</param>
    /// <param name="selectors">The selectors to fill, by glyph number.</param>
    /// <returns>The selectors.</returns>
    private static int[] ReadSelectorRanges(byte[] data, int position, int[] selectors)
    {
        if (position + 2 > data.Length)
        {
            return selectors;
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position));
        var table = position + 2;

        if (table + (count * 3) + 2 > data.Length)
        {
            return selectors;
        }

        var sentinel = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(table + (count * 3)));

        for (var index = 0; index < count; index++)
        {
            var first = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(table + (index * 3)));
            var selected = data[table + (index * 3) + 2];
            var to = index + 1 < count
                ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(table + ((index + 1) * 3)))
                : sentinel;

            for (var glyph = first; glyph < to && glyph < selectors.Length; glyph++)
            {
                selectors[glyph] = selected;
            }
        }

        return selectors;
    }

    /// <summary>Reads how many thousandths of an em one unit of the program's glyph space amounts to.</summary>
    /// <param name="top">The Top DICT.</param>
    /// <returns>The scale, which is one when the matrix is the usual thousandth of an em.</returns>
    private static double ScaleOf(Dictionary<int, double[]> top) =>
        top.TryGetValue(FontMatrixOperator, out var matrix) && matrix.Length > 0 && matrix[0] > 0
            ? matrix[0] * 1000d
            : 1d;

    /// <summary>Reads the name of a string id, which is predefined below the custom strings.</summary>
    /// <param name="sid">The string id.</param>
    /// <param name="strings">The custom strings the program states.</param>
    /// <returns>The name, or <see langword="null"/> when the id names none.</returns>
    private static string? NameOf(int sid, string[] strings) => sid switch
    {
        < 0 => null,
        < 391 => sid < StandardStrings.Length ? StandardStrings[sid] : null,
        _ => sid - 391 < strings.Length ? strings[sid - 391] : null,
    };

    /// <summary>Finds the private dictionary that governs one glyph.</summary>
    /// <param name="glyph">The glyph number.</param>
    /// <returns>The private dictionary.</returns>
    private PrivateDictionary PrivateFor(int glyph) =>
        selectors is { } selected && glyph < selected.Length && selected[glyph] is var index && index < privates.Length
            ? privates[index]
            : privates[0];

    /// <summary>The advance a charstring reaches before it draws, which is the first thing one states.</summary>
    /// <param name="range">The charstring.</param>
    /// <param name="reader">The state the walk carries.</param>
    /// <param name="own">The private dictionary of the glyph, which holds the default advance.</param>
    /// <param name="depth">How deep the walk is into subroutines.</param>
    /// <exception cref="ArgumentException">The charstring states a number this library does not read.</exception>
    private void Interpret(Range range, WidthReader reader, PrivateDictionary own, int depth)
    {
        if (depth > MaxSubroutineDepth)
        {
            return;
        }

        var position = range.Offset;
        var end = range.Offset + range.Length;

        while (position < end && !reader.Decided)
        {
            if (--reader.Budget < 0)
            {
                return;
            }

            var first = data[position];

            if (first >= 32 || first == 28)
            {
                reader.Push(ReadNumber(data, ref position));
                continue;
            }

            position++;

            if (!ApplyOperator(first, ref position, reader, own, depth))
            {
                return;
            }
        }
    }

    private bool ApplyOperator(int first, ref int position, WidthReader reader, PrivateDictionary own, int depth)
    {
        switch (first)
        {
            case 4 or 22:
                reader.Conclude(1);
                break;

            case 21:
                reader.Conclude(2);
                break;

            case 1 or 3 or 18 or 19 or 20 or 23:
                reader.ConcludeFromStems();
                break;

            case 14:
                reader.Conclude(reader.Count == 5 ? 4 : 0);
                break;

            case 10 or 29:
                // A subroutine may state the stems, so the walk follows it before deciding anything.
                Call(first, reader, own, depth);
                break;

            case 11:
                return false;

            case 5 or 6 or 7 or 8 or 24 or 25 or 26 or 27 or 30 or 31:
                reader.ConcludeWithoutWidth();
                break;

            case 12:
                position++;
                break;

            default:
                break;
        }

        return true;
    }

    /// <summary>Calls the subroutine one operand names, local or global.</summary>
    /// <param name="call">The operator, which states which of the two lists it calls.</param>
    /// <param name="reader">The state the walk carries.</param>
    /// <param name="own">The private dictionary that holds the local subroutines.</param>
    /// <param name="depth">How deep the walk is into subroutines.</param>
    private void Call(int call, WidthReader reader, PrivateDictionary own, int depth)
    {
        if (reader.Count == 0)
        {
            return;
        }

        var subrs = call == 10 ? own.Subrs : globalSubrs;
        var index = (int)reader.Pop() + Bias(subrs.Count);

        if (index >= 0 && index < subrs.Count)
        {
            Interpret(subrs[index], reader, own, depth + 1);
        }
    }

    /// <summary>Gets the number a subroutine index of a list is stored with.</summary>
    /// <param name="count">How many subroutines the list holds.</param>
    /// <returns>The bias.</returns>
    private static int Bias(int count) => count switch
    {
        < 1240 => 107,
        < 33900 => 1131,
        _ => 32768,
    };

    /// <summary>The state the walk of one charstring carries: its operands and what it has decided.</summary>
    private sealed class WidthReader
    {
        private readonly double[] stack = new double[48];

        /// <summary>Gets how many operands the stack holds.</summary>
        public int Count { get; private set; }

        /// <summary>Gets a value stating whether the charstring has reached its first stack-clearing operator.</summary>
        public bool Decided { get; private set; }

        /// <summary>Gets a value stating whether that operator stated a width.</summary>
        public bool Stated { get; private set; }

        /// <summary>Gets the width it stated, in glyph space.</summary>
        public double Width { get; private set; }

        /// <summary>Gets or sets how many tokens the walk may still read before it gives up.</summary>
        public int Budget { get; set; } = 4000;

        /// <summary>Adds one operand, dropping it when the stack is full.</summary>
        /// <param name="value">The operand.</param>
        public void Push(double value)
        {
            if (Count < stack.Length)
            {
                stack[Count++] = value;
            }
        }

        /// <summary>Removes the last operand.</summary>
        /// <returns>The operand.</returns>
        public double Pop() => Count > 0 ? stack[--Count] : 0d;

        /// <summary>Concludes the width from an operator that takes a stated number of arguments without one.</summary>
        /// <param name="arguments">How many arguments the operator takes when it states no width.</param>
        public void Conclude(int arguments)
        {
            Decided = true;
            Stated = Count == arguments + 1;
            Width = Stated ? stack[0] : 0d;
        }

        /// <summary>Concludes the width from a stem operator, whose arguments pair up unless the first is a width.</summary>
        public void ConcludeFromStems()
        {
            Decided = true;
            Stated = Count % 2 == 1;
            Width = Stated ? stack[0] : 0d;
        }

        /// <summary>Concludes that the operator that came first states no width at all.</summary>
        public void ConcludeWithoutWidth() => Decided = true;
    }

    /// <summary>The private dictionary of one font dictionary: the default advance and the local subroutines.</summary>
    private sealed class PrivateDictionary
    {
        /// <summary>Gets the advance a glyph states when its charstring states none.</summary>
        public double DefaultWidth { get; private init; }

        /// <summary>Gets the value a stated advance is counted from.</summary>
        public double NominalWidth { get; private init; }

        /// <summary>Gets the local subroutines, in the order the program states them.</summary>
        public List<Range> Subrs { get; private init; } = [];

        /// <summary>Reads the private dictionary one DICT names.</summary>
        /// <param name="data">The bytes of the program.</param>
        /// <param name="top">The DICT that states where the private dictionary is.</param>
        /// <returns>The private dictionary, or an empty one when the DICT names none.</returns>
        public static PrivateDictionary Read(byte[] data, Dictionary<int, double[]> top)
        {
            if (!top.TryGetValue(18, out var entry) || entry.Length < 2)
            {
                return new PrivateDictionary();
            }

            var size = (int)entry[0];
            var offset = (int)entry[1];

            if (size <= 0 || offset < 0 || offset + size > data.Length)
            {
                return new PrivateDictionary();
            }

            var dict = ParseDictionary(data, new Range(offset, size));
            var subrs = new List<Range>();

            if (dict.TryGetValue(19, out var subrsEntry) && subrsEntry.Length > 0)
            {
                var position = offset + (int)subrsEntry[0];

                if (position > 0 && position < data.Length)
                {
                    ReadIndex(data, ref position, out subrs);
                }
            }

            return new PrivateDictionary
            {
                DefaultWidth = dict.TryGetValue(20, out var defaultWidth) && defaultWidth.Length > 0 ? defaultWidth[0] : 0d,
                NominalWidth = dict.TryGetValue(21, out var nominalWidth) && nominalWidth.Length > 0 ? nominalWidth[0] : 0d,
                Subrs = subrs,
            };
        }
    }

    /// <summary>The slice of the program one item occupies.</summary>
    /// <param name="Offset">Where the item starts.</param>
    /// <param name="Length">How many bytes it takes.</param>
    private readonly record struct Range(int Offset, int Length);
}
