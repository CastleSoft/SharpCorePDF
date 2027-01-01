using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The font-program rules: the glyphs a document paints, judged against the embedded program.
internal static partial class PdfARequirements
{
    /// <summary>The codes one font dictionary is asked to paint, and which of them are visible.</summary>
    private sealed class FontUse
    {
        /// <summary>Gets the codes any text-showing operator states for the font.</summary>
        public HashSet<int> Any { get; } = [];

        /// <summary>Gets the codes a text-showing operator states outside rendering mode 3.</summary>
        public HashSet<int> Rendered { get; } = [];

        /// <summary>Gets or sets the reader's model of the font, which carries the widths and the encoding.</summary>
        public PdfFont? Font { get; set; }

        /// <summary>Gets or sets a value stating whether a text-showing operator painted with the font.</summary>
        /// <remarks>
        /// A text-showing operator in rendering mode 3 paints nothing, so it does not make the font one the
        /// document is judged to use: part 4's corpus carries a conforming file that shows its text with
        /// <c>3 Tr</c> and an unembedded font beside a failing one that shows the same text visibly.
        /// </remarks>
        public bool Painted { get; set; }
    }

    /// <summary>What a code reaches in the embedded program, which is what the three clauses judge.</summary>
    private enum GlyphReach
    {
        /// <summary>The code cannot be mapped, so no clause is judged on it.</summary>
        Unknown,

        /// <summary>The code paints a glyph the program carries.</summary>
        Glyph,

        /// <summary>The code paints <c>.notdef</c>, or its encoding names no glyph at all.</summary>
        NotDef,

        /// <summary>The code names a glyph the program does not carry.</summary>
        Missing,
    }

    /// <summary>The context a glyph lookup needs for one font and its embedded program.</summary>
    private sealed class GlyphLookup
    {
        /// <summary>Gets the source document.</summary>
        public required PdfFileReader Reader { get; init; }

        /// <summary>Gets the font dictionary.</summary>
        public required PdfDictionary Font { get; init; }

        /// <summary>Gets the codes collected for the font.</summary>
        public required FontUse Use { get; init; }

        /// <summary>Gets the embedded program.</summary>
        public required FontProgram EmbeddedProgram { get; init; }

        /// <summary>Gets a value stating whether the font is a composite one.</summary>
        public required bool Composite { get; init; }

        /// <summary>Gets the CID map of an embedded CMap stream, or <see langword="null"/>.</summary>
        public PdfCidMap? CidMap { get; init; }
    }

    /// <summary>The program a font embeds, either a TrueType one or a Compact Font Format one.</summary>
    private sealed class FontProgram
    {
        /// <summary>Gets the TrueType program, or <see langword="null"/> when the font embeds another kind.</summary>
        public TrueTypeFont? TrueType { get; init; }

        /// <summary>Gets the Compact Font Format program, or <see langword="null"/>.</summary>
        public CffFont? Compact { get; init; }

        /// <summary>Gets the number of glyphs the program defines.</summary>
        public int GlyphCount => TrueType?.GlyphCount ?? Compact!.GlyphCount;

        /// <summary>Gets the advance of one glyph in thousandths of an em.</summary>
        /// <param name="glyph">The glyph number.</param>
        /// <returns>The advance.</returns>
        public double AdvanceWidth(int glyph)
        {
            if (Compact is { } compact)
            {
                return compact.GetAdvanceWidth(glyph);
            }

            return TrueType is { UnitsPerEm: > 0 } truetype
                ? truetype.GetAdvanceWidth((ushort)glyph) * 1000d / truetype.UnitsPerEm
                : 0d;
        }
    }

    /// <summary>Checks the glyphs a document paints through an embedded program against that program.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <remarks>
    /// Three clauses share one walk of the text-showing operators. Part 2's 6.2.11.5-1 asks the widths the font
    /// dictionary states and the widths of the embedded program to agree within one thousandth of an em;
    /// 6.2.11.8-1 forbids a text-showing operator to reach <c>.notdef</c>; and 6.2.11.4.1-2 asks the program to
    /// carry every glyph that is painted. A glyph painted in text rendering mode 3 is invisible, and the two
    /// clauses about the glyph itself exempt it — the <c>.notdef</c> clause does not. Parts 1 and 4 state the
    /// same three rules as 6.3.6-1, 6.2.10.5-1 and 6.2.10.4.1-2.
    /// </remarks>
    public static void CheckGlyphs(PdfFileReader reader, PdfAProfile profile, List<string> unsatisfied)
    {
        var used = new Dictionary<PdfDictionary, FontUse>(ReferenceEqualityComparer.Instance);
        var pages = reader.Pages;

        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            var resources = reader.ResolveDictionary(page.Dictionary.Get("Resources"))
                ?? reader.ResolveDictionary(page.Inherited.Get("Resources"));

            CollectGlyphs(reader, page.Dictionary.Get("Contents"), resources, used, depth: 0, visited: []);
        }

        foreach (var entry in used)
        {
            CheckUsedFont(reader, entry.Key, entry.Value, profile, unsatisfied);
        }

        // 6.2.11.4.1-1 and part 1's 6.3.4-1: every font a document paints with carries its program. A font
        // whose text is shown in rendering mode 3 paints nothing, and the corpus carries exactly that shape:
        // part 4's 6-2-10-4-1-t01-pass-a states the font and shows its text with 3 Tr, where -fail-a shows
        // the same text visibly.
        // 6.2.11.7.2-2 (part 4's 6.2.10.7-2): a code a page paints may not map to the Unicode value zero or to
        // one of the two byte order marks, which name no character.
        if (profile is PdfAProfile.PdfA2U or PdfAProfile.PdfA4)
        {
            CheckUnicodeValues(reader, used, profile, unsatisfied);
        }

        foreach (var entry in used.Where(entry => entry.Value.Painted && !IsEmbedded(reader, entry.Key)))
        {
            var name = entry.Key.GetName(BaseFontEntry) ?? UnnamedFontName;

            unsatisfied.Add(
                $"the font '{name}' is not embedded; {PdfAProfileRules.Name(profile)} requires the program of every font a text-showing operator paints with.");
        }
    }

    /// <summary>Walks one content stream and the forms it paints, collecting the codes each font is asked for.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="contents">The content stream, or the array of streams.</param>
    /// <param name="resources">The resources that apply to that content.</param>
    /// <param name="used">The codes collected so far, by font dictionary.</param>
    /// <param name="depth">How deep the walk is into form XObjects.</param>
    /// <param name="visited">The form XObjects already walked.</param>
    private static void CollectGlyphs(
        PdfFileReader reader,
        PdfObject? contents,
        PdfDictionary? resources,
        Dictionary<PdfDictionary, FontUse> used,
        int depth,
        HashSet<long> visited)
    {
        if (depth > MaxFormDepth || !TryReadContent(reader, contents, out var data))
        {
            return;
        }

        var fonts = PdfFontDecoder.Load(reader, resources);
        var dictionaries = reader.ResolveDictionary(resources?.Get("Font"));
        var currentFont = (PdfFont?)null;
        var currentDictionary = (PdfDictionary?)null;
        var renderMode = 0;
        var saved = new Stack<(PdfFont? Font, PdfDictionary? Dictionary, int Mode)>();

        foreach (var operation in PdfTextScanner.Scan(data))
        {
            switch (operation.Operator)
            {
                case "q":
                    saved.Push((currentFont, currentDictionary, renderMode));
                    break;

                case "Q" when saved.Count > 0:
                    (currentFont, currentDictionary, renderMode) = saved.Pop();
                    break;

                case "Tf" when operation.Names.Count > 0:
                    currentFont = fonts.GetValueOrDefault(operation.Names[0]);
                    currentDictionary = reader.ResolveDictionary(dictionaries?.Get(operation.Names[0]));
                    break;

                case "Tr" when operation.Numbers.Count > 0:
                    renderMode = (int)Math.Round(operation.Numbers[0]);
                    break;

                case "Tj" or "'" or "\"" when operation.Strings.Count > 0:
                    AddUsed(used, currentFont, currentDictionary, operation.Strings[0], renderMode);
                    break;

                case "TJ" when operation.Items is not null:
                    foreach (var item in operation.Items.Where(item => item.Kind == TjItemKind.String))
                    {
                        AddUsed(used, currentFont, currentDictionary, item.Bytes, renderMode);
                    }

                    break;

                case "Do" when operation.Names.Count > 0:
                    CollectForm(reader, resources, operation.Names[0], used, depth, visited);
                    break;
            }
        }
    }

    /// <summary>Walks a form XObject a content stream paints.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="resources">The resources of the content that paints it.</param>
    /// <param name="name">The name the content paints.</param>
    /// <param name="used">The codes collected so far.</param>
    /// <param name="depth">How deep the walk is.</param>
    /// <param name="visited">The form XObjects already walked.</param>
    private static void CollectForm(
        PdfFileReader reader,
        PdfDictionary? resources,
        string name,
        Dictionary<PdfDictionary, FontUse> used,
        int depth,
        HashSet<long> visited)
    {
        if (reader.ResolveDictionary(resources?.Get("XObject"))?.Get(name) is not { } value
            || reader.Resolve(value) is not PdfStream form
            || !string.Equals(form.Dictionary.GetName(SubtypeEntry), "Form", StringComparison.Ordinal)
            || (value is PdfReference reference && !visited.Add(reference.ObjectNumber)))
        {
            return;
        }

        CollectGlyphs(
            reader,
            form,
            reader.ResolveDictionary(form.Dictionary.Get("Resources")) ?? resources,
            used,
            depth + 1,
            visited);
    }

    /// <summary>Records the codes one shown string states for the font in force.</summary>
    /// <param name="used">The codes collected so far.</param>
    /// <param name="font">The reader's model of the font, or <see langword="null"/> when the name resolved to none.</param>
    /// <param name="dictionary">The font dictionary, or <see langword="null"/>.</param>
    /// <param name="bytes">The string operand.</param>
    /// <param name="renderMode">The text rendering mode in force.</param>
    private static void AddUsed(
        Dictionary<PdfDictionary, FontUse> used,
        PdfFont? font,
        PdfDictionary? dictionary,
        ReadOnlyMemory<byte> bytes,
        int renderMode)
    {
        if (dictionary is null)
        {
            return;
        }

        if (!used.TryGetValue(dictionary, out var use))
        {
            use = new FontUse();
            used[dictionary] = use;
        }

        use.Font ??= font;

        if (renderMode != 3)
        {
            use.Painted = true;
        }

        if (font is null)
        {
            return;
        }

        var span = bytes.Span;
        var offset = 0;

        while (offset < span.Length)
        {
            font.TryDecodeGlyph(span, offset, out _, out var consumed, out _);

            if (consumed <= 0)
            {
                return;
            }

            var code = 0;

            for (var index = 0; index < consumed; index++)
            {
                code = (code << 8) | span[offset + index];
            }

            // A string that stops inside a code — one byte of a two-byte CMap — reads as the reference
            // validator reads it: the bytes the string does not state are 0xFF. The corpus carries the
            // shape as "(#)" under Identity-H, which is the code 0x23FF to veraPDF (6-2-11-4-1-t02-fail-e
            // and its part 4 twin) and the code 0x23 to a reader that drops the byte.
            for (var index = consumed; index < font.CodeLength; index++)
            {
                code = (code << 8) | 0xFF;
            }

            use.Any.Add(code);

            if (renderMode != 3)
            {
                use.Rendered.Add(code);
            }

            offset += consumed;
        }
    }

    /// <summary>Judges the codes one font dictionary is asked to paint against its embedded program.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="use">The codes collected for it.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    private static void CheckUsedFont(
        PdfFileReader reader,
        PdfDictionary font,
        FontUse use,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var name = font.GetName(BaseFontEntry) ?? UnnamedFontName;
        var profileName = PdfAProfileRules.Name(profile);
        var subtype = font.GetName(SubtypeEntry);
        var composite = string.Equals(subtype, "Type0", StringComparison.Ordinal);

        if (!composite && subtype is not ("TrueType" or "Type1" or "MMType1" or "Type3"))
        {
            return;
        }

        // A Type 3 font embeds no glyph program: its glyphs are the procedures of /CharProcs, and the width
        // a procedure states is the one clause 6.2.11.5-1 judges it by.
        if (string.Equals(subtype, "Type3", StringComparison.Ordinal))
        {
            Report(
                unsatisfied,
                Type3Widths(reader, font, use),
                "states a glyph width its glyph procedure does not agree with",
                name,
                profileName);

            return;
        }

        CheckGlyphNameLists(reader, font, use, profile, unsatisfied);

        var notdef = new SortedSet<int>();
        var missing = new SortedSet<int>();
        var widths = new SortedSet<int>();

        // 6.2.11.8-1 states its clause over the glyph name, which a simple font's encoding states without
        // the program: a code the encoding names ".notdef" is the reference the clause forbids whatever the
        // program's character map would have made of the name.
        CollectNamedNotDefs(reader, font, use, composite, notdef);

        var program = Program(reader, font);
        var cidMap = composite ? CidMapOf(reader, font) : null;

        if (program is not null)
        {
            var lookup = new GlyphLookup
            {
                Reader = reader,
                Font = font,
                Use = use,
                EmbeddedProgram = program,
                Composite = composite,
                CidMap = cidMap,
            };
            CollectProgramProblems(lookup, notdef, missing, widths);
        }

        Report(unsatisfied, notdef, "a text-showing operator reaches the .notdef glyph", name, profileName);
        Report(unsatisfied, missing, "states a code the embedded program carries no glyph for", name, profileName);
        Report(unsatisfied, widths, "states a glyph width the embedded program does not agree with", name, profileName);

        // 6.3.5-3 and 6.2.11.4.2-2: a CIDSet that states which CIDs a subset carries has to name the CIDs a
        // text-showing operator reaches. Only the identity encodings are read, where a code is its CID.
        if (composite && CidSet(reader, font) is { } bits)
        {
            var omitted = new SortedSet<int>();
            CollectOmittedCids(reader, font, use, cidMap, bits, omitted);
            Report(unsatisfied, omitted, "states a CID its /CIDSet omits", name, profileName);
        }
    }

    private static void CollectNamedNotDefs(
        PdfFileReader reader,
        PdfDictionary font,
        FontUse use,
        bool composite,
        SortedSet<int> notdef)
    {
        if (composite || GlyphNames(reader, font) is not { } glyphNames)
        {
            return;
        }

        foreach (var code in use.Any.Where(code => code >= 0 && code < glyphNames.Length
            && string.Equals(glyphNames[code], ".notdef", StringComparison.Ordinal)))
        {
            notdef.Add(code);
        }
    }

    private static void CollectProgramProblems(
        GlyphLookup lookup,
        SortedSet<int> notdef,
        SortedSet<int> missing,
        SortedSet<int> widths)
    {
        foreach (var code in lookup.Use.Any)
        {
            if (GlyphOf(lookup, code, out _) == GlyphReach.NotDef)
            {
                notdef.Add(code);
            }
        }

        foreach (var code in lookup.Use.Rendered)
        {
            var reach = GlyphOf(lookup, code, out var glyph);

            if (reach == GlyphReach.Missing)
            {
                missing.Add(code);
                continue;
            }

            if (reach != GlyphReach.Glyph)
            {
                continue;
            }

            if (glyph >= lookup.EmbeddedProgram.GlyphCount)
            {
                missing.Add(code);
                continue;
            }

            if (DictionaryWidth(lookup.Reader, lookup.Font, code, lookup.Composite) is { } stated
                && Math.Abs(lookup.EmbeddedProgram.AdvanceWidth(glyph) - stated) > 1d)
            {
                widths.Add(code);
            }
        }
    }

    private static void CollectOmittedCids(
        PdfFileReader reader,
        PdfDictionary font,
        FontUse use,
        PdfCidMap? cidMap,
        byte[] bits,
        SortedSet<int> omitted)
    {
        foreach (var code in use.Rendered.Where(code => CidOf(reader, font, cidMap, code) is not null))
        {
            if (code / 8 >= bits.Length || (bits[code / 8] & (0x80 >> (code % 8))) == 0)
            {
                omitted.Add(code);
            }
        }
    }

    /// <summary>Judges the glyph names a font's /Differences array and its /CharSet string state.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="use">The codes collected for the font.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <remarks>
    /// <para>
    /// ISO 19005-2 6.2.11.6-2 and part 4's 6.2.10.6-2: a non-symbolic TrueType font may state a
    /// <c>/Differences</c> array only when every name in it is one the Adobe Glyph List holds; the corpus
    /// carries a font whose single entry is <c>/grav</c>.
    /// </para>
    /// <para>
    /// ISO 19005-1 6.3.5-2 and ISO 19005-2 6.2.11.4.2-1: the <c>/CharSet</c> of a Type 1 subset lists the
    /// character names of the glyphs its page paints. The reference validator reads the glyphs the content
    /// uses rather than every glyph of the program: the corpus carries a conforming subset whose entry omits
    /// a glyph the program has and the page does not paint (6-3-5-t02-pass-b), beside a failing one whose
    /// entry lists only <c>/space</c> while the page paints fourteen glyphs (6-3-5-t02-fail-c).
    /// </para>
    /// </remarks>
    private static void CheckGlyphNameLists(
        PdfFileReader reader,
        PdfDictionary font,
        FontUse use,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var subtype = font.GetName(SubtypeEntry);
        var name = font.GetName(BaseFontEntry) ?? UnnamedFontName;
        var profileName = PdfAProfileRules.Name(profile);

        if (string.Equals(subtype, "TrueType", StringComparison.Ordinal)
            && !IsSymbolic(reader, font)
            && DifferencesNames(reader, font) is { } differences)
        {
            foreach (var unlisted in differences.Where(glyph => !PdfGlyphEncodings.IsListedGlyphName(glyph)))
            {
                unsatisfied.Add(
                    $"the TrueType font '{name}' names the glyph '{unlisted}' in its /Differences array, which the Adobe Glyph List does not hold, and {profileName} requires every name there to be one it lists.");
            }
        }

        if (profile != PdfAProfile.PdfA4
            && subtype is "Type1" or "MMType1"
            && PdfFontDescriptorLookup.IsSubset(name)
            && CharSetNames(reader, font) is { } listed
            && SimpleGlyphNameTable(reader, font) is { } painted)
        {
            var omitted = use.Rendered
                .Where(code => code >= 0 && code < painted.Length && painted[code] is { } glyph && !listed.Contains(glyph))
                .Select(code => painted[code]!)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();

            if (omitted.Count > 0)
            {
                unsatisfied.Add(
                    $"the Type 1 font subset '{name}' states a /CharSet that omits the glyph '{omitted[0]}' its page paints ({omitted.Count} name(s) in all), and {profileName} requires the entry to list the character names of the glyphs the subset is used for.");
            }
        }
    }

    /// <summary>Reads the glyph names a font's <c>/Differences</c> array states.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The names, or <see langword="null"/> when the font states no differences.</returns>
    private static List<string>? DifferencesNames(PdfFileReader reader, PdfDictionary font) =>
        reader.ResolveDictionary(font.Get(EncodingEntry)) is { } encoding
        && reader.ResolveArray(encoding.Get("Differences")) is { } differences
            ? [.. differences.Items.Select(reader.Resolve).OfType<PdfName>().Select(glyph => glyph.Value)]
            : null;

    /// <summary>Reads the glyph names a <c>/CharSet</c> string states.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The names, or <see langword="null"/> when the descriptor states no character set of its own.</returns>
    private static HashSet<string>? CharSetNames(PdfFileReader reader, PdfDictionary font) =>
        PdfFontDescriptorLookup.Find(reader, font)?.Get("CharSet") is PdfString { Bytes.Length: > 0 } listed
            ? [.. System.Text.Encoding.Latin1.GetString(listed.Bytes).Split('/', StringSplitOptions.RemoveEmptyEntries)]
            : null;

    /// <summary>Judges the Unicode values the <c>ToUnicode</c> maps of the fonts state, and the fonts without one.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="used">The codes collected for each font.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <remarks>
    /// ISO 19005-2 6.2.11.7.2-2 requires every Unicode value a <c>ToUnicode</c> map states for a code a page
    /// paints to be greater than zero and neither <c>U+FEFF</c> nor <c>U+FFFE</c>; part 4 states the same
    /// clause as 6.2.10.7-2, and the corpus carries three files with a map that names zero for the code its
    /// page paints. Clause 6.2.11.7.2-1 asks the other half: a font that states no map at all still has to
    /// define the Unicode value of every code its page paints, through the glyph names its encoding gives
    /// them, which the Adobe Glyph List reads.
    /// </remarks>
    private static void CheckUnicodeValues(
        PdfFileReader reader,
        Dictionary<PdfDictionary, FontUse> used,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var profileName = PdfAProfileRules.Name(profile);

        foreach (var entry in used)
        {
            var name = entry.Key.GetName(BaseFontEntry) ?? UnnamedFontName;

            if (ToUnicodeMap(reader, entry.Key) is not { } map)
            {
                // Only part 2's level U asks every code to reach Unicode: part 4's 6.2.10.7-1 judges the
                // values a map states and asks for none, and its corpus carries Type 3 fonts whose glyph
                // names are their own.
                if (profile == PdfAProfile.PdfA2U)
                {
                    Report(
                        unsatisfied,
                        CodesWithoutUnicode(reader, entry.Key, entry.Value),
                        "states a code that no mechanism maps to a Unicode value: the font states no /ToUnicode map and its encoding names no character of the Adobe Glyph List",
                        name,
                        profileName);
                }

                continue;
            }

            var composite = string.Equals(entry.Key.GetName(SubtypeEntry), "Type0", StringComparison.Ordinal);
            var length = composite ? entry.Value.Font?.CodeLength ?? 2 : 1;
            var invalid = new SortedSet<int>(
                entry.Value.Rendered.Where(code => map.UnicodeOf(code, length) is 0 or 0xFEFF or 0xFFFE));

            Report(
                unsatisfied,
                invalid,
                "maps a code to the Unicode value zero or to a byte order mark",
                name,
                profileName);
        }
    }

    /// <summary>Finds the codes a font paints that no mechanism maps to a Unicode value (6.2.11.7.2-1).</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="use">The codes collected for the font.</param>
    /// <returns>The codes that state no character.</returns>
    /// <remarks>
    /// <para>
    /// A font without a <c>/ToUnicode</c> map reaches Unicode through its glyph names: its encoding states a
    /// name for each code, the clear-text header of a Type 1 program does, and the Adobe Glyph List reads the
    /// name as the characters it stands for. The corpus's five failing files have no mechanism left: Type 1
    /// subsets whose names come from the header, one of them naming a glyph no list holds, a Type 3 font
    /// whose glyph names are its own, an <c>Identity-H</c> font with no map, and a symbolic TrueType
    /// program, whose codes its own character map names by glyph and not by character.
    /// </para>
    /// <para>
    /// What cannot be read is not refused. A named encoding this library does not carry — the corpus states
    /// <c>MacExpertEncoding</c> in a conforming file —, a code its program leaves unnamed, and a composite
    /// font whose CMap names a character collection, whose CID-to-Unicode table this library does not carry,
    /// all state nothing this analysis can call a missing character.
    /// </para>
    /// </remarks>
    private static SortedSet<int> CodesWithoutUnicode(PdfFileReader reader, PdfDictionary font, FontUse use)
    {
        var unmapped = new SortedSet<int>();

        if (string.Equals(font.GetName(SubtypeEntry), "Type0", StringComparison.Ordinal))
        {
            // An identity CMap names a CID and nothing else, whatever character collection the descendant
            // states, so a code it paints has no Unicode value at all.
            if (reader.Resolve(font.Get(EncodingEntry)) is PdfName { Value: "Identity-H" or "Identity-V" })
            {
                unmapped.UnionWith(use.Rendered);
            }

            return unmapped;
        }

        // A symbolic TrueType program states its glyphs by code in its own character map, which names no
        // character; the corpus carries such a font both without a map (6-2-11-7-2-t01-fail-e) and with one.
        if (string.Equals(font.GetName(SubtypeEntry), "TrueType", StringComparison.Ordinal)
            && reader.Resolve(font.Get(EncodingEntry)) is null
            && IsSymbolic(reader, font))
        {
            unmapped.UnionWith(use.Rendered);
            return unmapped;
        }

        if (SimpleGlyphNameTable(reader, font) is not { } names)
        {
            return unmapped;
        }

        foreach (var code in use.Rendered)
        {
            if (code >= 0 && code < names.Length
                && names[code] is { } glyph
                && !PdfGlyphEncodings.IsListedGlyphName(glyph))
            {
                unmapped.Add(code);
            }
        }

        return unmapped;
    }

    /// <summary>Reads the glyph names a simple font's codes state, which is what the Unicode rule reads.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The table of names, or <see langword="null"/> when the font's encoding is one this library does not read.</returns>
    /// <remarks>
    /// The font's own <c>/Encoding</c> comes first, with its <c>/Differences</c>; a font that states none is
    /// read through the clear-text header of the Type 1 program it embeds, which is the only place the names
    /// of a pdfTeX subset are written.
    /// </remarks>
    private static string?[]? SimpleGlyphNameTable(PdfFileReader reader, PdfDictionary font)
    {
        if (reader.Resolve(font.Get(EncodingEntry)) is not null)
        {
            return GlyphNames(reader, font);
        }

        return PdfType1Encoding.TryReadNames(reader, font)
            ?? (PdfGlyphEncodings.TryGetBaseGlyphNames(null, out var fallback) ? fallback : null);
    }

    /// <summary>Reads the <c>ToUnicode</c> map of a font.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The map, or <see langword="null"/> when the font states none this library reads.</returns>
    private static PdfToUnicodeMap? ToUnicodeMap(PdfFileReader reader, PdfDictionary font) =>
        reader.Resolve(font.Get("ToUnicode")) is PdfStream stream && TryDecode(reader, stream, out var bytes)
            ? PdfToUnicodeMap.Read(bytes)
            : null;

    /// <summary>Reads the CID map an embedded CMap stream states.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The Type 0 font dictionary.</param>
    /// <returns>The map, or <see langword="null"/> for a predefined CMap, which the caller reads by name.</returns>
    private static PdfCidMap? CidMapOf(PdfFileReader reader, PdfDictionary font) =>
        reader.Resolve(font.Get(EncodingEntry)) is PdfStream stream && TryDecode(reader, stream, out var bytes)
            ? PdfCidMap.Read(bytes)
            : null;

    /// <summary>Reads the bits of the CID set a CID font's descriptor states.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The Type 0 font dictionary.</param>
    /// <returns>The bytes of the set, or <see langword="null"/> when the font states none.</returns>
    private static byte[]? CidSet(PdfFileReader reader, PdfDictionary font) =>
        PdfFontDescriptorLookup.Find(reader, font)?.Get("CIDSet") is { } value
        && reader.Resolve(value) is PdfStream stream
        && TryDecode(reader, stream, out var bits)
            ? bits
            : null;

    /// <summary>Reports the first offending code of one kind, and how many follow it.</summary>
    /// <param name="unsatisfied">The list that receives the requirement.</param>
    /// <param name="codes">The offending codes.</param>
    /// <param name="condition">The clause, as a phrase.</param>
    /// <param name="name">The name of the font.</param>
    /// <param name="profileName">The profile, as its name is written.</param>
    private static void Report(List<string> unsatisfied, SortedSet<int> codes, string condition, string name, string profileName)
    {
        if (codes.Count > 0)
        {
            unsatisfied.Add(
                $"the font '{name}' {condition} at code {codes.Min} ({codes.Count} code(s) in all), which {profileName} forbids.");
        }
    }

    /// <summary>Reads the glyph names a simple font's encoding gives its codes, <c>/Differences</c> included.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The table of names, or <see langword="null"/> when the encoding is not one this library reads.</returns>
    /// <remarks>
    /// The reader's own model of a font keeps the character each code writes, which is what text placement
    /// needs and what the <c>.notdef</c> clause cannot be asked of: the name is the thing the clause names.
    /// </remarks>
    private static string?[]? GlyphNames(PdfFileReader reader, PdfDictionary font)
    {
        switch (reader.Resolve(font.Get(EncodingEntry)))
        {
            case null:
                return PdfGlyphEncodings.TryGetBaseGlyphNames(null, out var fallback) ? fallback : null;

            case PdfName name:
                return PdfGlyphEncodings.TryGetBaseGlyphNames(name.Value, out var stated) ? stated : null;

            case PdfDictionary dictionary:
                if (!PdfGlyphEncodings.TryGetBaseGlyphNames(dictionary.GetName("BaseEncoding"), out var baseTable))
                {
                    return null;
                }

                var table = baseTable.ToArray();
                ApplyGlyphNames(reader, reader.ResolveArray(dictionary.Get("Differences")), table);
                return table;

            default:
                return null;
        }
    }

    /// <summary>Applies a <c>/Differences</c> array to a table of glyph names.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="differences">The array, which alternates code numbers and glyph names.</param>
    /// <param name="table">The table the names replace entries in.</param>
    private static void ApplyGlyphNames(PdfFileReader reader, PdfArray? differences, string?[] table)
    {
        if (differences is null)
        {
            return;
        }

        var code = 0;

        foreach (var item in differences.Items)
        {
            switch (reader.Resolve(item))
            {
                case PdfInteger number:
                    code = (int)number.Value;
                    break;

                case PdfName name:
                    if (code >= 0 && code < table.Length)
                    {
                        table[code] = name.Value;
                    }

                    code++;
                    break;
            }
        }
    }

    /// <summary>Reads the program a font embeds, or <see langword="null"/> when it embeds none this library reads.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The program, or <see langword="null"/>.</returns>
    /// <remarks>
    /// Two kinds of program are read: the TrueType outlines of <c>/FontFile2</c>, and the Compact Font Format
    /// outlines a <c>/FontFile3</c> states as <c>Type1C</c> or <c>CIDFontType0C</c>. A Type 1 program of the
    /// older <c>/FontFile</c> form, and an <c>OpenType</c> wrapper, are left out.
    /// </remarks>
    private static FontProgram? Program(PdfFileReader reader, PdfDictionary font)
    {
        if (PdfFontDescriptorLookup.Find(reader, font) is not { } descriptor)
        {
            return null;
        }

        if (reader.Resolve(descriptor.Get("FontFile2")) is PdfStream outlines && TryDecode(reader, outlines, out var bytes))
        {
            try
            {
                return new FontProgram { TrueType = TrueTypeFont.Parse(bytes) };
            }
            catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException or NotSupportedException or ArgumentException)
            {
                return null;
            }
        }

        if (reader.Resolve(descriptor.Get("FontFile3")) is not PdfStream compact
            || compact.Dictionary.GetName(SubtypeEntry) is not ("Type1C" or "CIDFontType0C")
            || !TryDecode(reader, compact, out var program))
        {
            return null;
        }

        try
        {
            return new FontProgram { Compact = CffFont.Parse(program) };
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Finds the glyph one code paints, or what the code reaches when it reaches none.</summary>
    /// <param name="lookup">The context of the font and its embedded program.</param>
    /// <param name="code">The code.</param>
    /// <param name="glyph">The glyph the code maps to.</param>
    /// <returns>What the code reaches.</returns>
    private static GlyphReach GlyphOf(GlyphLookup lookup, int code, out int glyph) =>
        lookup.Composite
            ? CompositeReach(lookup.Reader, lookup.Font, lookup.EmbeddedProgram, code, lookup.CidMap, out glyph)
            : SimpleReach(lookup.Reader, lookup.Font, lookup.Use, lookup.EmbeddedProgram, code, out glyph);

    /// <summary>Maps a code of a simple font to a glyph of the program, through the font's encoding.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="use">The codes collected for the font.</param>
    /// <param name="program">The embedded program.</param>
    /// <param name="code">The code.</param>
    /// <param name="glyph">The glyph the code maps to.</param>
    /// <returns>What the code reaches.</returns>
    private static GlyphReach SimpleReach(
        PdfFileReader reader,
        PdfDictionary font,
        FontUse use,
        FontProgram program,
        int code,
        out int glyph)
    {
        glyph = 0;

        return program.Compact is { } compact
            ? CompactSimpleReach(reader, font, compact, code, out glyph)
            : TrueTypeSimpleReach(reader, font, use, program, code, out glyph);
    }

    private static GlyphReach CompactSimpleReach(
        PdfFileReader reader,
        PdfDictionary font,
        CffFont compact,
        int code,
        out int glyph)
    {
        glyph = 0;

        // A CFF names its glyphs, so the name the encoding gives the code is what the program is asked for.
        if (GlyphNames(reader, font) is not { } names || code < 0 || code >= names.Length)
        {
            return GlyphReach.Unknown;
        }

        if (names[code] is not { } name)
        {
            return GlyphReach.NotDef;
        }

        if (compact.GlyphForName(name) is not { } found)
        {
            return GlyphReach.Missing;
        }

        glyph = found;

        return glyph == 0 ? GlyphReach.NotDef : GlyphReach.Glyph;
    }

    private static GlyphReach TrueTypeSimpleReach(
        PdfFileReader reader,
        PdfDictionary font,
        FontUse use,
        FontProgram program,
        int code,
        out int glyph)
    {
        glyph = 0;

        // A TrueType program is asked for the character the name stands for, which is what its character map
        // is keyed by. A code the encoding leaves unmapped has no glyph name, and ISO 32000-1 9.6.6.4 gives
        // it the .notdef glyph: the corpus carries 6-2-11-8-t01-fail-b and 6-2-10-9-t01-fail-b, a WinAnsi
        // TrueType font whose page paints the code 0. A symbolic font maps its codes through the program's
        // own character map instead, so an unmapped encoding says nothing about what the code paints.
        if (use.Font?.Encoding is not { } encoding || code < 0 || code >= encoding.Length)
        {
            return GlyphReach.Unknown;
        }

        if (encoding[code] is not { } named)
        {
            return IsSymbolic(reader, font) ? GlyphReach.Unknown : GlyphReach.NotDef;
        }

        if (PdfGlyphEncodings.FromGlyphName(named) is not { } character
            || !program.TrueType!.TryGetMappedGlyph(character, out var mapped))
        {
            return GlyphReach.Unknown;
        }

        glyph = mapped;

        return glyph == 0 ? GlyphReach.NotDef : GlyphReach.Glyph;
    }

    /// <summary>Determines whether a font states the symbolic flag of its descriptor (ISO 32000-1, Table 123).</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns><see langword="true"/> when the descriptor sets bit 3, the symbolic flag.</returns>
    /// <remarks>
    /// A symbolic font maps its codes through the character map of its program, so its encoding is not what
    /// decides which glyph a code paints. The part 4 corpus carries symbolic TrueType subsets whose pages paint
    /// the code 1, which their named encoding does not define, and the reference validator accepts them.
    /// </remarks>
    private static bool IsSymbolic(PdfFileReader reader, PdfDictionary font)
    {
        const long Symbolic = 4;

        var descriptor = reader.ResolveDictionary(font.Get("FontDescriptor"));

        return ((descriptor?.GetInteger("Flags") ?? 0L) & Symbolic) != 0;
    }

    /// <summary>Maps a code of a composite font to a glyph of the program.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The Type 0 font dictionary.</param>
    /// <param name="program">The embedded program.</param>
    /// <param name="code">The code.</param>
    /// <param name="cidMap">The CID map of an embedded CMap stream, or <see langword="null"/>.</param>
    /// <param name="glyph">The glyph the code maps to.</param>
    /// <returns>What the code reaches.</returns>
    private static GlyphReach CompositeReach(
        PdfFileReader reader,
        PdfDictionary font,
        FontProgram program,
        int code,
        PdfCidMap? cidMap,
        out int glyph)
    {
        glyph = 0;

        // A CID-keyed program answers a CID with a glyph through its charset, in place of a CIDToGIDMap.
        if (program.Compact is { } compact)
        {
            if (CidOf(reader, font, cidMap, code) is not { } cid)
            {
                return GlyphReach.Unknown;
            }

            if (compact.GlyphForCid(cid) is not { } found)
            {
                return GlyphReach.Missing;
            }

            glyph = found;

            return glyph == 0 ? GlyphReach.NotDef : GlyphReach.Glyph;
        }

        if (!CompositeGlyph(reader, font, code, out var mapped))
        {
            return GlyphReach.Unknown;
        }

        glyph = mapped;

        return glyph == 0 ? GlyphReach.NotDef : GlyphReach.Glyph;
    }

    /// <summary>Reads the CID a composite font's code names.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The Type 0 font dictionary.</param>
    /// <param name="cidMap">The map of an embedded CMap stream, or <see langword="null"/>.</param>
    /// <param name="code">The code.</param>
    /// <returns>The CID, or <see langword="null"/> when the code names none this library reads.</returns>
    /// <remarks>
    /// A predefined <c>Identity-H</c> or <c>Identity-V</c> encoding names a CID by the code itself; an
    /// embedded CMap stream names it through the map it states. Under any other CMap a code is neither, and
    /// guessing one would judge a code the font never meant.
    /// </remarks>
    private static int? CidOf(PdfFileReader reader, PdfDictionary font, PdfCidMap? cidMap, int code)
    {
        if (code is < 0 or > ushort.MaxValue
            || reader.ResolveArray(font.Get("DescendantFonts"))?.Items is not [var descendant, ..]
            || reader.ResolveDictionary(descendant) is null)
        {
            return null;
        }

        return reader.Resolve(font.Get(EncodingEntry)) switch
        {
            PdfName { Value: "Identity-H" or "Identity-V" } => code,
            PdfStream => cidMap?.Cid(code),
            _ => null,
        };
    }

    /// <summary>Finds the glyph a composite font's code paints.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The Type0 font dictionary.</param>
    /// <param name="code">The code, which is a CID under the identity encodings this reads.</param>
    /// <param name="glyph">The glyph.</param>
    /// <returns><see langword="true"/> when a glyph was found.</returns>
    private static bool CompositeGlyph(PdfFileReader reader, PdfDictionary font, int code, out ushort glyph)
    {
        glyph = 0;

        // The map is absent (identity by default), the name Identity, or a stream of two-byte glyph numbers.
        // Only the identity encodings are read: under any other CMap a code is not a CID, and guessing one
        // would judge a code the font never meant.
        if (code > ushort.MaxValue
            || reader.Resolve(font.Get(EncodingEntry)) is not PdfName { Value: "Identity-H" or "Identity-V" }
            || reader.ResolveArray(font.Get("DescendantFonts"))?.Items is not [var descendant, ..]
            || reader.ResolveDictionary(descendant) is not { } cidFont)
        {
            return false;
        }

        switch (cidFont.Get("CIDToGIDMap") is { } map ? reader.Resolve(map) : null)
        {
            case null or PdfName { Value: "Identity" }:
                glyph = (ushort)code;
                return true;

            case PdfStream stream:
                byte[] data;

                try
                {
                    data = PdfFilters.Decode(stream, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
                }
                catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException or NotSupportedException or ArgumentException)
                {
                    return false;
                }

                if ((code * 2) + 2 > data.Length)
                {
                    return false;
                }

                glyph = (ushort)((data[code * 2] << 8) | data[(code * 2) + 1]);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Reads the width the font dictionary states for one code, in thousandths of an em.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="code">The code.</param>
    /// <param name="composite">Whether the font is a composite one.</param>
    /// <returns>The width, or <see langword="null"/> when the dictionary states none for that code.</returns>
    private static double? DictionaryWidth(PdfFileReader reader, PdfDictionary font, int code, bool composite) =>
        composite
            ? CompositeDictionaryWidth(reader, font, code)
            : SimpleDictionaryWidth(reader, font, code);

    private static double? SimpleDictionaryWidth(PdfFileReader reader, PdfDictionary font, int code) =>
        font.GetInteger("FirstChar") is { } first && reader.ResolveArray(font.Get("Widths")) is { } widths
        && code - first is >= 0 and var offset && offset < widths.Items.Count
            ? ReadNumber(reader.Resolve(widths.Items[(int)offset]))
            : null;

    private static double? CompositeDictionaryWidth(PdfFileReader reader, PdfDictionary font, int code)
    {
        if (reader.ResolveArray(font.Get("DescendantFonts"))?.Items is not [var descendant, ..]
            || reader.ResolveDictionary(descendant) is not { } cidFont
            || reader.ResolveArray(cidFont.Get("W")) is not { } entries)
        {
            return null;
        }

        for (var index = 0; index + 1 < entries.Items.Count;)
        {
            if (ReadNumber(reader.Resolve(entries.Items[index])) is not { } first)
            {
                return null;
            }

            if (reader.Resolve(entries.Items[index + 1]) is PdfArray list)
            {
                var offset = code - (int)first;

                if (offset >= 0 && offset < list.Items.Count)
                {
                    return ReadNumber(reader.Resolve(list.Items[offset]));
                }

                index += 2;
                continue;
            }

            if (index + 2 < entries.Items.Count
                && ReadNumber(reader.Resolve(entries.Items[index + 1])) is { } last
                && code >= (int)first && code <= (int)last)
            {
                return ReadNumber(reader.Resolve(entries.Items[index + 2]));
            }

            index += 3;
        }

        return null;
    }

    /// <summary>Judges the widths a Type 3 font's glyph procedures state against the font dictionary.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="use">The codes collected for the font.</param>
    /// <returns>The codes whose stated width the procedure does not agree with.</returns>
    /// <remarks>
    /// A Type 3 glyph is a content stream, and the width it states is the first operand of the <c>d0</c> or
    /// <c>d1</c> it opens with, in the glyph space its <c>/FontMatrix</c> maps to text space.
    /// </remarks>
    private static SortedSet<int> Type3Widths(PdfFileReader reader, PdfDictionary font, FontUse use)
    {
        var wrong = new SortedSet<int>();

        if (reader.ResolveDictionary(font.Get("CharProcs")) is not { } procedures
            || GlyphNames(reader, font) is not { } names)
        {
            return wrong;
        }

        foreach (var code in use.Rendered)
        {
            if (code < 0 || code >= names.Length || names[code] is not { } name
                || reader.Resolve(procedures.Get(name)) is not PdfStream procedure
                || !TryReadContent(reader, procedure, out var data)
                || DictionaryWidth(reader, font, code, composite: false) is not { } stated
                || ProcedureWidth(data, Type3Scale(reader, font)) is not { } inProcedure)
            {
                continue;
            }

            if (Math.Abs(inProcedure - stated) > 1d)
            {
                wrong.Add(code);
            }
        }

        return wrong;
    }

    /// <summary>Reads the width a Type 3 glyph procedure opens with, in thousandths of an em.</summary>
    /// <param name="data">The bytes of the procedure.</param>
    /// <param name="scale">What one unit of the font's glyph space amounts to in thousandths of an em.</param>
    /// <returns>The width, or <see langword="null"/> when the procedure states none.</returns>
    private static double? ProcedureWidth(byte[] data, double scale)
    {
        var opening = PdfTextScanner.Scan(data).FirstOrDefault(operation => operation.Operator is "d0" or "d1");

        return opening is { Numbers.Count: > 0 } ? opening.Numbers[0] * scale : null;
    }

    /// <summary>Reads what one unit of a Type 3 font's glyph space amounts to in thousandths of an em.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns>The scale, which is one when the matrix is the usual thousandth of an em.</returns>
    private static double Type3Scale(PdfFileReader reader, PdfDictionary font) =>
        reader.ResolveArray(font.Get("FontMatrix")) is { Items.Count: > 0 } matrix
        && ReadNumber(reader.Resolve(matrix.Items[0])) is { } first and > 0
            ? first * 1000d
            : 1d;

    /// <summary>Decodes the bytes of one stream, or returns <see langword="false"/> when they cannot be read.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="data">The bytes.</param>
    /// <returns><see langword="true"/> when the stream was decoded.</returns>
    private static bool TryDecode(PdfFileReader reader, PdfStream stream, out byte[] data)
    {
        try
        {
            data = PdfFilters.Decode(stream, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
            return true;
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException or NotSupportedException or ArgumentException)
        {
            data = [];
            return false;
        }
    }

    /// <summary>Reads the bytes of a content stream, or of an array of them joined.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="contents">The content stream, or the array of streams.</param>
    /// <param name="data">The bytes.</param>
    /// <returns><see langword="true"/> when bytes were read.</returns>
    private static bool TryReadContent(PdfFileReader reader, PdfObject? contents, out byte[] data)
    {
        data = [];

        try
        {
            switch (reader.Resolve(contents))
            {
                case PdfStream stream:
                    data = PdfFilters.Decode(stream, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
                    return true;

                case PdfArray array:
                    using (var joined = new MemoryStream())
                    {
                        foreach (var item in array.Items)
                        {
                            if (reader.Resolve(item) is PdfStream part)
                            {
                                joined.Write(PdfFilters.Decode(part, reader.SourceName, reader.Options.MaxDecodedStreamBytes));
                                joined.WriteByte((byte)' ');
                            }
                        }

                        data = joined.ToArray();
                        return data.Length > 0;
                    }

                default:
                    return false;
            }
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}