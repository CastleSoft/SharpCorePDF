using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>What one analysis of a source found: what must be refused, what may be removed, and what is set right.</summary>
/// <param name="Unsatisfied">The requirements the profile states that the document does not meet.</param>
/// <param name="Removable">The features the writer removes, each with the reason it is allowed to.</param>
/// <param name="Repairable">The entries the writer sets right, each stated as the sentence the caller is told.</param>
internal sealed record PdfARequirementReport(
    IReadOnlyList<string> Unsatisfied,
    IReadOnlyList<string> Removable,
    IReadOnlyList<string>? Repairable = null);

/// <summary>
/// Decides whether a source document can be written for a PDF/A profile, before a single byte of the
/// result is produced.
/// </summary>
/// <remarks>
/// <para>
/// The analysis is deliberately conservative. Everything it refuses is a rule of the profile that
/// cannot be repaired without rewriting content — an unembedded font has no program to embed, a form
/// XObject that blends cannot be made opaque without changing what the page looks like, an attachment
/// is data the caller did not agree to lose. Everything it accepts as removable is metadata or a
/// catalog entry whose removal changes no page: a JavaScript name tree, a catalog open action that
/// runs script, a form that asks the reader to build appearances it was supposed to carry.
/// </para>
/// <para>
/// The analysis is not a validator. It looks for the features this writer cannot repair, not at every
/// rule of ISO 19005; veraPDF remains the authority on whether the result conforms.
/// </para>
/// </remarks>
internal static partial class PdfARequirements
{
    private const string BaseFontEntry = "BaseFont";
    private const string SubtypeEntry = "Subtype";
    private const string EncodingEntry = "Encoding";
    private const string UnnamedFontName = "(unnamed)";
    private const string Type3FontSubtype = "Type3";

    /// <summary>The state one requirements walk carries across the pages and nested objects it inspects.</summary>
    private sealed class RequirementCheck
    {
        /// <summary>Gets the source document.</summary>
        public required PdfFileReader Reader { get; init; }

        /// <summary>Gets the profile the document would be written for.</summary>
        public required PdfAProfile Profile { get; init; }

        /// <summary>Gets the fonts found so far, with whether each is embedded.</summary>
        public required Dictionary<string, bool> Fonts { get; init; }

        /// <summary>Gets the filters the profile forbids.</summary>
        public required HashSet<string> FilterProblems { get; init; }

        /// <summary>Gets the requirements that are not met.</summary>
        public required List<string> Unsatisfied { get; init; }

        /// <summary>Gets the features the writer removes.</summary>
        public required List<string> Removable { get; init; }

        /// <summary>Gets the entries the writer sets right.</summary>
        public required List<string> Repairable { get; init; }

        /// <summary>Gets the objects already inspected.</summary>
        public required HashSet<long> Visited { get; init; }

        /// <summary>Gets the profile, as its name is written.</summary>
        public string ProfileName => PdfAProfileRules.Name(Profile);
    }

    /// <summary>The named actions every part permits; any other named action is forbidden.</summary>
    private static readonly HashSet<string> StandardNamedActions = new(StringComparer.Ordinal)
    {
        "NextPage", "PrevPage", "FirstPage", "LastPage",
    };

    /// <summary>The action types part 1 permits, as its clause 6.6.1-1 states them.</summary>
    private static readonly HashSet<string> Part1Actions = new(StringComparer.Ordinal)
    {
        "GoTo", "GoToR", "Thread", "URI", "Named", "SubmitForm",
    };

    /// <summary>The action types parts 2 and 3 permit, as their clause 6.5.1-1 states them: part 1's list plus GoToE.</summary>
    private static readonly HashSet<string> Part2And3Actions = new(StringComparer.Ordinal)
    {
        "GoTo", "GoToR", "GoToE", "Thread", "URI", "Named", "SubmitForm",
    };

    /// <summary>The action types part 4 permits, as its clause 6.6.1-1 states them.</summary>
    private static readonly HashSet<string> Part4Actions = new(StringComparer.Ordinal)
    {
        "GoTo", "GoToR", "GoToE", "Thread", "URI", "Named", "SubmitForm", "JavaScript", "RichMediaExecute",
        "GoToDp",
    };

    /// <summary>Determines whether a profile permits an action type.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="kind">The <c>/S</c> of the action.</param>
    /// <returns><see langword="true"/> when the profile's clause lists the type.</returns>
    /// <remarks>
    /// The reference validator states the rule as a whitelist rather than as the blacklist the clause text
    /// suggests: an action whose type is none of the listed ones fails the profile even though no forbidden list
    /// names it. The corpus carries the case as <c>/NOP</c>, which is not an action ISO 32000 defines at all.
    /// </remarks>
    public static bool PermitsAction(PdfAProfile profile, string kind) => profile switch
    {
        PdfAProfile.PdfA1B => Part1Actions.Contains(kind),
        PdfAProfile.PdfA4 => Part4Actions.Contains(kind),
        _ => Part2And3Actions.Contains(kind),
    };

    /// <summary>The longest chain of <c>/Next</c> actions the analysis follows.</summary>
    private const int MaxActionChain = 64;

    /// <summary>The stream filters part 4 permits, as its clause 6.1.6.2-1 lists them.</summary>
    /// <remarks>
    /// The list is PDF 2.0's filters less <c>LZWDecode</c>, which that part deprecates: the corpus carries a
    /// stream that uses it as a failing file.
    /// </remarks>
    private static readonly HashSet<string> Part4Filters = new(StringComparer.Ordinal)
    {
        "ASCIIHexDecode", "ASCII85Decode", "FlateDecode", "RunLengthDecode", "CCITTFaxDecode", "JBIG2Decode",
        "DCTDecode", "JPXDecode", "Crypt",
    };

    /// <summary>A decoder that refuses the byte sequences UTF-8 does not allow.</summary>
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>The keys part 4 lets an additional-actions dictionary state, as its clause 6.6.3-1 lists them.</summary>
    private static readonly HashSet<string> Part4AdditionalActionKeys = new(StringComparer.Ordinal)
    {
        "E", "X", "D", "U", "Fo", "Bl",
    };

    /// <summary>The deepest chain of form XObjects the analysis follows.</summary>
    private const int MaxFormDepth = 32;

    /// <summary>The distance from 1.0 within which an alpha counts as opaque, as the reference validator applies it.</summary>
    private const double AlphaTolerance = 1e-6;

    /// <summary>Analyses a document for a profile.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile it would be written for.</param>
    /// <returns>The requirements that are not met, and the features that will be removed.</returns>
    /// <param name="outputIntentComponents">The number of colour components of the output intent the result will state: three for the built-in sRGB.</param>
    public static PdfARequirementReport Analyze(PdfFileReader reader, PdfAProfile profile, int outputIntentComponents = 3) =>
        Analyze(reader, profile, outputIntentComponents, checkEmbedded: true);

    /// <summary>Analyses a document for a profile, with or without judging the files it embeds.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile it would be written for.</param>
    /// <param name="outputIntentComponents">The number of colour components of the output intent the result will state.</param>
    /// <param name="checkEmbedded">Whether part 4's 6.9-3 - that an embedded file conforms to ISO 19005 itself - is read.</param>
    /// <returns>The requirements that are not met, and the features that will be removed.</returns>
    /// <remarks>
    /// The analysis of an embedded file runs this one on the bytes that file holds, once: a document inside
    /// a document inside a document is not followed, because the rule is about the file a reader opens.
    /// </remarks>
    private static PdfARequirementReport Analyze(PdfFileReader reader, PdfAProfile profile, int outputIntentComponents, bool checkEmbedded)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var unsatisfied = new List<string>();
        var removable = new List<string>();
        var repairable = new List<string>();
        var fonts = new Dictionary<string, bool>(StringComparer.Ordinal);
        var filterProblems = new HashSet<string>(StringComparer.Ordinal);

        var catalog = reader.Catalog;

        CheckCatalog(reader, catalog, profile, unsatisfied, removable, checkEmbedded);

        if (profile != PdfAProfile.PdfA1B
            && reader.ResolveDictionary(catalog?.Get("AcroForm")) is { } acroForm
            && HasSignature(reader, acroForm.Get("Fields"), depth: 0, visited: []))
        {
            // ISO 19005-2 6.4.3-1 requires a signature's digest to be computed over the entire file. A rewrite
            // changes those bytes, so a signed document cannot be written for the part without leaving a
            // signature that no longer verifies; the caller decides whether the signature or the profile wins.
            unsatisfied.Add(
                $"the document carries a digital signature, and {PdfAProfileRules.Name(profile)} requires its digest to cover the whole file: the rewrite changes the bytes the signature was made over, so the signature would no longer verify.");
        }
        CheckPages(reader, profile, fonts, filterProblems, unsatisfied, removable, repairable);
        CheckOutputIntents(reader, unsatisfied);
        CheckGlyphs(reader, profile, unsatisfied);
        PdfAContentChecks.Check(reader, profile, outputIntentComponents, unsatisfied);
        PdfASyntaxChecks.Check(reader, profile, unsatisfied);

        foreach (var problem in filterProblems.OrderBy(problem => problem, StringComparer.Ordinal))
        {
            unsatisfied.Add(problem);
        }

        // The same font, form or annotation can be reachable from several pages; the caller is told
        // once per condition, not once per page that repeats it.
        return new PdfARequirementReport(
            [.. unsatisfied.Distinct(StringComparer.Ordinal)],
            [.. removable.Distinct(StringComparer.Ordinal)],
            [.. repairable.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>Checks the catalog: its name trees, its open action and its optional content.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="catalog">The catalog of the source.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="removable">The list that receives the features the writer removes.</param>
    /// <param name="checkEmbedded">Whether part 4's 6.9-3, that an embedded file conforms to one of the parts, is read.</param>
    private static void CheckCatalog(
        PdfFileReader reader,
        PdfDictionary? catalog,
        PdfAProfile profile,
        List<string> unsatisfied,
        List<string> removable,
        bool checkEmbedded)
    {
        if (catalog is null)
        {
            return;
        }

        var names = reader.ResolveDictionary(catalog.Get("Names"));

        if (names?.Get("JavaScript") is not null)
        {
            removable.Add("the JavaScript name tree of the catalog");
        }

        if (names?.Get("EmbeddedFiles") is not null && !PdfAProfileRules.AllowsEmbeddedFiles(profile))
        {
            unsatisfied.Add(
                $"the document carries embedded files, which {PdfAProfileRules.Name(profile)} does not allow.");
        }
        else if (names?.Get("EmbeddedFiles") is not null)
        {
            // Part 4 allows an embedded file, and states what one has to say about itself: its file
            // specification states /F and /UF (6.9-2), its stream states a MIME type (6.9-1), and the
            // file itself conforms to one of the archival parts (6.9-3).
            CheckEmbeddedFiles(reader, names.Get("EmbeddedFiles"), unsatisfied, profile, checkEmbedded);
        }

        if (catalog.Get("OCProperties") is not null && PdfAProfileRules.ForbidsTransparency(profile))
        {
            unsatisfied.Add($"the document carries optional content, which {PdfAProfileRules.Name(profile)} forbids.");
        }

        if (reader.ResolveDictionary(catalog.Get("OpenAction")) is { } openAction)
        {
            var kind = openAction.GetName("S");

            if (string.Equals(kind, "JavaScript", StringComparison.Ordinal))
            {
                removable.Add("the catalog open action, which runs JavaScript");
            }
            else
            {
                // The open action names the one that runs after it, and a forbidden action is as often the
                // second link as the first.
                CheckAction(reader, catalog.Get("OpenAction"), "the catalog open action", profile, unsatisfied);
            }
        }

        CheckOutlineActions(reader, reader.ResolveDictionary(catalog.Get("Outlines")), profile, unsatisfied);

        CheckAdditionalActions(reader, catalog.Get("AA"), "the catalog", profile, unsatisfied);

        var form = reader.ResolveDictionary(catalog.Get("AcroForm"));

        if (form?.Get("NeedAppearances") == PdfBoolean.True)
        {
            removable.Add("the /NeedAppearances flag of the form, which asks the reader to build appearances");
        }

        if (form?.ContainsKey("XFA") == true)
        {
            removable.Add("the XFA form of the document, which a reader of the archival copy cannot be asked to run");
        }

        if (form is not null)
        {
            CheckFieldActions(reader, form.Get("Fields"), removable, depth: 0, visited: []);
        }
    }

    /// <summary>Checks the action of every bookmark, which is a place the profile's action rules reach.</summary>
    private static void CheckOutlineActions(
        PdfFileReader reader,
        PdfDictionary? outlines,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        // A bookmark names its first child and its next sibling; the walk is by identity so that an outline
        // that leads back to itself ends, and it stops at a count no real document reaches.
        const int MaxBookmarks = 100_000;

        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfDictionary>();

        if (reader.ResolveDictionary(outlines?.Get("First")) is { } first)
        {
            pending.Push(first);
        }

        while (pending.Count > 0 && seen.Count < MaxBookmarks)
        {
            var node = pending.Pop();

            if (!seen.Add(node))
            {
                continue;
            }

            CheckAction(reader, node.Get("A"), "a bookmark", profile, unsatisfied);

            if (reader.ResolveDictionary(node.Get("Next")) is { } next)
            {
                pending.Push(next);
            }

            if (reader.ResolveDictionary(node.Get("First")) is { } child)
            {
                pending.Push(child);
            }
        }
    }

    /// <summary>Finds the fields of a form that carry an action, which the profile does not allow a field to hold.</summary>
    private static void CheckFieldActions(
        PdfFileReader reader,
        PdfObject? fields,
        List<string> removable,
        int depth,
        HashSet<PdfDictionary> visited)
    {
        if (depth > MaxFormDepth)
        {
            return;
        }

        foreach (var item in ReadArray(reader, fields))
        {
            if (reader.ResolveDictionary(item) is not { } field || !visited.Add(field))
            {
                continue;
            }

            if (field.ContainsKey("A") || field.ContainsKey("AA"))
            {
                removable.Add($"the action of the form field '{field.GetText("T") ?? "(unnamed)"}', which an archival document does not let a field carry");
            }

            CheckFieldActions(reader, field.Get("Kids"), removable, depth + 1, visited);
        }
    }

    /// <summary>Checks every page, its resources, its content and its annotations.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="fonts">The fonts found so far, with whether each is embedded.</param>
    /// <param name="filterProblems">The list that receives the filters the profile forbids.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="removable">The list that receives the features the writer removes.</param>
    /// <param name="repairable">The list that receives the entries the writer sets right.</param>
    private static void CheckPages(
        PdfFileReader reader,
        PdfAProfile profile,
        Dictionary<string, bool> fonts,
        HashSet<string> filterProblems,
        List<string> unsatisfied,
        List<string> removable,
        List<string> repairable)
    {
        // A form XObject can be painted by several pages; its resources and its content are checked
        // once, because an object number is what a reference to it names.
        var check = new RequirementCheck
        {
            Reader = reader,
            Profile = profile,
            Fonts = fonts,
            FilterProblems = filterProblems,
            Unsatisfied = unsatisfied,
            Removable = removable,
            Repairable = repairable,
            Visited = new HashSet<long>(),
        };

        for (var index = 0; index < reader.Pages.Count; index++)
        {
            var page = reader.Pages[index];
            var where = $"page {index + 1}";

            CheckStreams(check, page.Dictionary.Get("Contents"), $"the content stream of {where}");

            var resources = reader.ResolveDictionary(page.Dictionary.Get("Resources"))
                ?? reader.ResolveDictionary(page.Inherited.Get("Resources"));

            CheckResources(check, resources, where, depth: 0);

            if (page.Dictionary.Get("AA") is not null)
            {
                CheckAdditionalActions(reader, page.Dictionary.Get("AA"), where, profile, unsatisfied);
            }

            if (profile == PdfAProfile.PdfA4 && page.Dictionary.Get("PresSteps") is not null)
            {
                // Part 4's 6.11-2: the entry drives a presentation step list, which an archival page has none of.
                unsatisfied.Add($"{where} carries a /PresSteps entry, which PDF/A-4 forbids.");
            }

            if (PdfAProfileRules.ForbidsTransparency(profile))
            {
                CheckTransparencyGroup(reader, page.Dictionary, where, unsatisfied);
            }

            foreach (var annotation in ReadArray(reader, page.Dictionary.Get("Annots")))
            {
                CheckAnnotation(check, annotation, where);
            }
        }
    }

    /// <summary>Checks the resources of a page or of a form XObject.</summary>
    /// <param name="check">The state of the requirements walk.</param>
    /// <param name="resources">The resource dictionary, or <see langword="null"/> when there is none.</param>
    /// <param name="where">The description of what the resources belong to, used in the report.</param>
    /// <param name="depth">The depth of the form XObjects above this one.</param>
    private static void CheckResources(
        RequirementCheck check,
        PdfDictionary? resources,
        string where,
        int depth)
    {
        if (resources is null || depth > MaxFormDepth)
        {
            return;
        }

        CheckResourceFonts(check, resources);
        CheckResourceGraphicsStates(check, resources, where);
        CheckResourceTransparency(check, resources, where);
        CheckResourceXObjects(check, resources, where, depth);
    }

    private static void CheckResourceFonts(RequirementCheck check, PdfDictionary resources)
    {
        if (check.Reader.ResolveDictionary(resources.Get("Font")) is not { } fontDictionary)
        {
            return;
        }

        foreach (var entry in fontDictionary.Entries)
        {
            if (check.Reader.ResolveDictionary(entry.Value) is not { } font)
            {
                continue;
            }

            var name = PdfFontDescriptorLookup.BaseFont(check.Reader, font, entry.Key);
            var embedded = IsEmbedded(check.Reader, font);

            check.Fonts[name] = check.Fonts.TryGetValue(name, out var alreadyEmbedded)
                ? alreadyEmbedded && embedded
                : embedded;
            CheckFont(check.Reader, font, name, check.Profile, check.Unsatisfied);

            if (embedded && check.Profile == PdfAProfile.PdfA1B && IsCidSubsetWithoutSet(check.Reader, font))
            {
                check.Unsatisfied.Add(
                    $"the CID font subset '{name}' states no /CIDSet, which PDF/A-1b requires of a subset; the writer cannot invent one for a program it did not subset.");
            }

            if (embedded && check.Profile == PdfAProfile.PdfA1B && IsType1SubsetWithoutCharSet(check.Reader, font))
            {
                check.Unsatisfied.Add(
                    $"the Type 1 font subset '{name}' states no /CharSet, which PDF/A-1b requires of a subset: its clause 6.3.5-2 asks the descriptor to list the character names the subset carries.");
            }
        }
    }

    private static void CheckResourceGraphicsStates(RequirementCheck check, PdfDictionary resources, string where)
    {
        foreach (var entry in check.Reader.ResolveDictionary(resources.Get("ExtGState"))?.Entries ?? [])
        {
            if (check.Reader.ResolveDictionary(entry.Value) is { } state)
            {
                CheckGraphicsState(
                    check.Reader,
                    state,
                    $"the graphics state '{entry.Key}' used by {where}",
                    check.Profile,
                    check.Unsatisfied);
            }
        }
    }

    private static void CheckResourceTransparency(RequirementCheck check, PdfDictionary resources, string where)
    {
        if (check.Reader.ResolveDictionary(resources.Get("ExtGState")) is not { } states
            || !PdfAProfileRules.ForbidsTransparency(check.Profile))
        {
            return;
        }

        foreach (var entry in states.Entries)
        {
            if (check.Reader.ResolveDictionary(entry.Value) is { } state && UsesTransparency(check.Reader, state))
            {
                check.Unsatisfied.Add(
                    $"the graphics state '{entry.Key}' used by {where} blends or fades, which {check.ProfileName} forbids.");
            }
        }
    }

    private static void CheckResourceXObjects(RequirementCheck check, PdfDictionary resources, string where, int depth)
    {
        if (check.Reader.ResolveDictionary(resources.Get("XObject")) is not { } xobjects)
        {
            return;
        }

        foreach (var entry in xobjects.Entries)
        {
            if (entry.Value is PdfReference reference && !check.Visited.Add(reference.ObjectNumber))
            {
                continue;
            }

            CheckStreams(check, entry.Value, $"the object '{entry.Key}' of {where}", depth + 1);
        }
    }

    /// <summary>Reads an array of values, tolerating a reference and a missing entry.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The array or the reference to one.</param>
    /// <returns>The items, or an empty list.</returns>
    private static List<PdfObject> ReadArray(PdfFileReader reader, PdfObject? value) =>
        reader.ResolveArray(value)?.Items ?? [];

    /// <summary>Reads the names of the filters of a stream.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The filter entry: a name, an array of names, or a reference to either.</param>
    /// <returns>The filter names.</returns>
    private static IEnumerable<string> ReadFilters(PdfFileReader reader, PdfObject? value) => reader.Resolve(value) switch
    {
        PdfName name => [name.Value],
        PdfArray array => array.Items.Select(item => (item as PdfName)?.Value).OfType<string>(),
        _ => [],
    };

    /// <summary>Determines whether the program of a font is carried by the document.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns><see langword="true"/> when the font is embedded.</returns>
    internal static bool IsEmbedded(PdfFileReader reader, PdfDictionary font)
    {
        if (string.Equals(font.GetName(SubtypeEntry), "Type3", StringComparison.Ordinal))
        {
            return font.Get("CharProcs") is not null;
        }

        // The entry has to reach a stream: a descriptor that names /FontFile3 and an object that states
        // null carries no program at all, and the corpus states exactly that shape (6-2-11-4-1-t01-fail-a).
        return PdfFontDescriptorLookup.Find(reader, font) is { } descriptor
            && (reader.Resolve(descriptor.Get("FontFile")) is PdfStream
                || reader.Resolve(descriptor.Get("FontFile2")) is PdfStream
                || reader.Resolve(descriptor.Get("FontFile3")) is PdfStream);
    }

    /// <summary>Checks the file specifications an embedded-file name tree states (part 4's 6.9-1, 6.9-2 and 6.9-3).</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="tree">The name tree, or one of its nodes.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="checkEmbedded">Whether part 4's 6.9-3, that an embedded file conforms to one of the parts, is read.</param>
    /// <remarks>
    /// A part 4 embedded file states its name twice, as <c>/F</c> and as <c>/UF</c>, and its stream states the
    /// MIME type it is written in. Part 4's 6.9-3 asks an embedded file to conform to ISO 19005 itself: the
    /// corpus carries a document whose attachment is a text file (6-9-t03-fail-a) and one whose attachment is a
    /// PDF whose header states no binary comment (6-9-t03-fail-b).
    /// </remarks>
    private static void CheckEmbeddedFiles(PdfFileReader reader, PdfObject? tree, List<string> unsatisfied, PdfAProfile profile, bool checkEmbedded)
    {
        if (reader.ResolveDictionary(tree) is not { } node)
        {
            return;
        }

        foreach (var item in reader.ResolveArray(node.Get("Names"))?.Items ?? [])
        {
            if (reader.ResolveDictionary(item) is { } specification
                && specification.Get("EF") is not null
                && (specification.Get("Type") is null || specification.GetName("Type") == "Filespec"))
            {
                CheckEmbeddedSpecification(reader, specification, unsatisfied, profile, checkEmbedded);
            }
        }

        foreach (var kid in reader.ResolveArray(node.Get("Kids"))?.Items ?? [])
        {
            CheckEmbeddedFiles(reader, kid, unsatisfied, profile, checkEmbedded);
        }
    }

    private static void CheckEmbeddedSpecification(
        PdfFileReader reader,
        PdfDictionary specification,
        List<string> unsatisfied,
        PdfAProfile profile,
        bool checkEmbedded)
    {
        var name = specification.GetText("UF") ?? specification.GetText("F") ?? "(unnamed)";

        if (specification.Get("F") is null || specification.Get("UF") is null)
        {
            unsatisfied.Add(
                $"the embedded file '{name}' states no /F or no /UF entry, which PDF/A-4 requires of a file specification.");
        }

        foreach (var entry in reader.ResolveDictionary(specification.Get("EF"))?.Entries ?? [])
        {
            CheckEmbeddedFile(reader, entry.Value, name, unsatisfied, profile, checkEmbedded);
        }
    }

    private static void CheckEmbeddedFile(
        PdfFileReader reader,
        PdfObject? value,
        string name,
        List<string> unsatisfied,
        PdfAProfile profile,
        bool checkEmbedded)
    {
        if (reader.Resolve(value) is not PdfStream embedded)
        {
            return;
        }

        if (embedded.Dictionary.GetName(SubtypeEntry) is not { } mime || !IsMimeType(mime))
        {
            unsatisfied.Add(
                $"the embedded file '{name}' states no MIME type in its /Subtype, or one that is not a type and a subtype, which PDF/A-4 requires.");
        }

        if (profile == PdfAProfile.PdfA4 && checkEmbedded)
        {
            CheckEmbeddedConformance(reader, name, embedded, unsatisfied);
        }
    }

    /// <summary>The parts an embedded file may conform to, as part 4's clause 6.9-3 names them.</summary>
    private static readonly PdfAProfile[] EmbeddedFileProfiles =
        [PdfAProfile.PdfA1B, PdfAProfile.PdfA2B, PdfAProfile.PdfA4];

    /// <summary>Checks that an embedded file conforms to one of the archival parts, as part 4's 6.9-3 requires.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="name">The name of the embedded file, used in the report.</param>
    /// <param name="embedded">The embedded file stream.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    private static void CheckEmbeddedConformance(PdfFileReader reader, string name, PdfStream embedded, List<string> unsatisfied)
    {
        byte[] bytes;

        try
        {
            bytes = PdfFilters.Decode(embedded, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
        {
            return;
        }

        if (!ConformsToArchivalPart(bytes, reader.Options))
        {
            unsatisfied.Add(
                $"the embedded file '{name}' is not itself a document that conforms to ISO 19005-1, ISO 19005-2 or ISO 19005-4, which PDF/A-4 requires of every embedded file.");
        }
    }

    /// <summary>Determines whether the bytes of an embedded file are a document of one of the archival parts.</summary>
    /// <param name="bytes">The bytes of the embedded file.</param>
    /// <param name="options">The engine options the embedded document is read with.</param>
    /// <returns><see langword="true"/> when the bytes state an archival header and the analysis finds nothing unsatisfied for one of the parts.</returns>
    /// <remarks>
    /// The top-level document is rewritten, so its header is the writer's own; an embedded file is copied as
    /// it stands, and is read by the header it states.
    /// </remarks>
    private static bool ConformsToArchivalPart(byte[] bytes, PdfEngineOptions options)
    {
        if (!HasArchivalHeader(bytes))
        {
            return false;
        }

        PdfFileReader nested;

        try
        {
            nested = new PdfFileReader(bytes, string.Empty, options);
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException or NotSupportedException or ArgumentException)
        {
            return false;
        }

        return EmbeddedFileProfiles.Any(
            profile => Analyze(nested, profile, outputIntentComponents: 3, checkEmbedded: false).Unsatisfied.Count == 0);
    }

    /// <summary>Determines whether the bytes begin with the header and the binary comment the parts require.</summary>
    /// <param name="bytes">The bytes of a document.</param>
    /// <returns><see langword="true"/> when the header is <c>%PDF-1.n</c> or <c>%PDF-2.n</c> at offset zero, followed by an EOL and a comment of four bytes above 127.</returns>
    /// <remarks>
    /// ISO 19005-1 6.1.2-1/-2, ISO 19005-2 6.1.2-1/-2 and ISO 19005-4 6.1.2-1/-2 state the same pair. The
    /// corpus carries the second rule broken by an embedded file (6-9-t03-fail-b), whose header is followed
    /// by <c>%qqqq</c> rather than by four bytes a text-only transfer would change.
    /// </remarks>
    private static bool HasArchivalHeader(byte[] bytes)
    {
        if (bytes.Length < 18
            || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)
            || bytes[5] is not ((byte)'1' or (byte)'2')
            || bytes[6] != (byte)'.'
            || bytes[7] is < (byte)'0' or > (byte)'9')
        {
            return false;
        }

        var index = 8;

        if (bytes[index] == (byte)'\r' && bytes[index + 1] == (byte)'\n')
        {
            index += 2;
        }
        else if (bytes[index] is (byte)'\n' or (byte)'\r')
        {
            index++;
        }
        else
        {
            return false;
        }

        return index + 5 <= bytes.Length
            && bytes[index] == (byte)'%'
            && bytes[index + 1] > 127
            && bytes[index + 2] > 127
            && bytes[index + 3] > 127
            && bytes[index + 4] > 127;
    }

    /// <summary>Determines whether a name is written as a MIME type.</summary>
    /// <param name="value">The name, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when it is a type and a subtype, or the octet stream.</returns>
    private static bool IsMimeType(string? value) =>
        string.Equals(value, "application/octet-stream", StringComparison.OrdinalIgnoreCase)
        || (value is { Length: > 2 } && value.Contains('/', StringComparison.Ordinal)
            && !value.StartsWith('/') && !value.EndsWith('/') && !value.Contains(' ', StringComparison.Ordinal));

    /// <summary>Checks an additional-actions dictionary, which parts 1 to 3 forbid and part 4 limits.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The dictionary, or <see langword="null"/>.</param>
    /// <param name="where">The description of what carries it, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <remarks>
    /// ISO 19005-1 6.6.2-1/-2 and ISO 19005-2 6.5.2-1/-2 forbid the entry itself, whatever actions it holds.
    /// Part 4 allows one whose keys are among the six its 6.6.3-1 lists, and its corpus carries an annotation
    /// whose dictionary states /PV, which is not one of them.
    /// </remarks>
    private static void CheckAdditionalActions(
        PdfFileReader reader,
        PdfObject? value,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        if (value is null)
        {
            return;
        }

        var profileName = PdfAProfileRules.Name(profile);

        if (profile != PdfAProfile.PdfA4)
        {
            unsatisfied.Add($"{where} carries an additional-actions dictionary (/AA), which {profileName} forbids.");
            return;
        }

        if (reader.ResolveDictionary(value) is not { } dictionary)
        {
            return;
        }

        foreach (var key in dictionary.Entries
            .Select(entry => entry.Key)
            .Where(key => !Part4AdditionalActionKeys.Contains(key)))
        {
            unsatisfied.Add(
                $"{where} carries an additional-actions dictionary (/AA) with the key '{key}', which PDF/A-4 forbids: it allows E, X, D, U, Fo and Bl.");
        }
    }

    /// <summary>Checks the ICC profile every output intent states.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <remarks>
    /// A PDF/A output intent states a profile its reader may use: a printer or a monitor profile, in one of
    /// the three device colour spaces, of a version the reference validator reads. The writer carries a
    /// profile it finds over into its result, so a source whose profile is none of those would be written as
    /// a file that fails validation while the conversion reported success.
    /// </remarks>
    private static void CheckOutputIntents(PdfFileReader reader, List<string> unsatisfied)
    {
        foreach (var item in ReadArray(reader, reader.Catalog?.Get("OutputIntents")))
        {
            if (reader.ResolveDictionary(item) is not { } intent
                || reader.Resolve(intent.Get("DestOutputProfile")) is not PdfStream stream
                || !TryDecode(reader, stream, out var bytes))
            {
                continue;
            }

            var header = IccProfileHeader.Read(bytes);

            if (header is null)
            {
                unsatisfied.Add(
                    "the /DestOutputProfile stream of an output intent is not an ICC profile: it carries no 'acsp' signature.");
                continue;
            }

            if (!header.IsArchival)
            {
                unsatisfied.Add(
                    $"the ICC profile of an output intent has the device class '{header.DeviceClass}', the data colour space '{header.ColourSpace}' and version {header.MajorVersion}, and PDF/A takes a printer or monitor profile in DeviceGray, DeviceRGB or DeviceCMYK, version 4 or earlier.");
            }
        }
    }

    /// <summary>Determines whether the bytes a name stands for are a valid UTF-8 sequence.</summary>
    /// <param name="name">The decoded name, which the reader keeps one Latin-1 character per byte.</param>
    /// <returns><see langword="true"/> when the name's bytes are valid UTF-8.</returns>
    /// <remarks>
    /// ISO 19005-1 6.1.7-1 and ISO 19005-2 6.1.8-1 require the names of fonts, of the colorants of a
    /// Separation or DeviceN space and of structure types, after their escapes are expanded, to be valid
    /// UTF-8. The corpus carries a colorant whose last byte is not, and a font name in a resource dictionary
    /// whose last byte is not.
    /// </remarks>
    internal static bool IsValidNameText(string name)
    {
        try
        {
            StrictUtf8.GetString(System.Text.Encoding.Latin1.GetBytes(name));
            return true;
        }
        catch (System.Text.DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Determines whether a font is a subset of a CID font that states no CID set.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns><see langword="true"/> when PDF/A-1b would refuse the font.</returns>
    /// <remarks>
    /// ISO 19005-1 requires a subset of a CID font to carry a <c>/CIDSet</c> stream that says which CIDs
    /// the embedded program describes. A program this library subsetted states one; one it copied from
    /// a source cannot be given an accurate set without reading the program, so the document is refused
    /// for PDF/A-1b rather than written with a set that may be wrong.
    /// </remarks>
    private static bool IsCidSubsetWithoutSet(PdfFileReader reader, PdfDictionary font)
    {
        if (!string.Equals(font.GetName(SubtypeEntry), "Type0", StringComparison.Ordinal))
        {
            return false;
        }

        var baseFont = font.GetName("BaseFont") ?? string.Empty;

        // The subset tag is six capital letters and a plus sign, as the specification defines it.
        if (!PdfFontDescriptorLookup.IsSubset(baseFont))
        {
            return false;
        }

        return PdfFontDescriptorLookup.Find(reader, font)?.Get("CIDSet") is null;
    }

    /// <summary>Determines whether a font is a Type 1 subset that states no character set.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <returns><see langword="true"/> when PDF/A-1b would refuse the font.</returns>
    /// <remarks>
    /// ISO 19005-1 6.3.5-2 asks the descriptor of a Type 1 subset to list the character names the subset
    /// carries, in a <c>/CharSet</c> string. A descriptor that states none is refused: what a program copied
    /// from a source carries is read by the same walk that judges its glyphs, and the writer does not guess
    /// at a list it has not read.
    /// </remarks>
    private static bool IsType1SubsetWithoutCharSet(PdfFileReader reader, PdfDictionary font)
    {
        var subtype = font.GetName(SubtypeEntry);

        if (subtype is not ("Type1" or "MMType1"))
        {
            return false;
        }

        var baseFont = font.GetName("BaseFont") ?? string.Empty;

        if (!PdfFontDescriptorLookup.IsSubset(baseFont))
        {
            return false;
        }

        // An entry that states no name at all is no list: the corpus carries the empty string as a failing
        // file (6-3-5-t02-fail-b) beside one with no entry (fail-a).
        return PdfFontDescriptorLookup.Find(reader, font)?.Get("CharSet") is null or PdfString { Bytes.Length: 0 };
    }

    /// <summary>Finds a signature the document has already been signed with.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The list of fields, or a field's kids.</param>
    /// <param name="depth">The depth of the walk.</param>
    /// <param name="visited">The fields already visited.</param>
    /// <returns><see langword="true"/> when a signature field carries a value.</returns>
    private static bool HasSignature(PdfFileReader reader, PdfObject? value, int depth, HashSet<PdfDictionary> visited)
    {
        if (depth > MaxFormDepth || reader.ResolveArray(value) is not { } fields)
        {
            return false;
        }

        foreach (var item in fields.Items)
        {
            if (reader.ResolveDictionary(item) is not { } field || !visited.Add(field))
            {
                continue;
            }

            if (string.Equals(field.GetName("FT"), "Sig", StringComparison.Ordinal) && field.Get("V") is not null)
            {
                return true;
            }

            if (HasSignature(reader, field.Get("Kids"), depth + 1, visited))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether a graphics state fades or blends.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="state">The graphics state dictionary.</param>
    /// <returns><see langword="true"/> when the state uses transparency.</returns>
    /// <remarks>
    /// An alpha counts as opaque within one part in a million, which is the tolerance the reference validator
    /// applies to part 1's 6.4-5 and 6.4-6 (<c>CA - 1.0 &lt; 0.000001</c>): the corpus carries a passing file
    /// whose graphics state states 0.9999999, and an exact comparison refused it.
    /// </remarks>
    private static bool UsesTransparency(PdfFileReader reader, PdfDictionary state)
    {
        foreach (var key in (string[])["ca", "CA"])
        {
            if (ReadNumber(reader.Resolve(state.Get(key))) is { } alpha && alpha < 1 - AlphaTolerance)
            {
                return true;
            }
        }

        if (state.GetName("BM") is { } blend && blend is not ("Normal" or "Compatible"))
        {
            return true;
        }

        // An /SMask of /None is the way a producer states that there is no soft mask.
        return state.Get("SMask") is { } mask
            && reader.Resolve(mask) is not PdfName { Value: "None" };
    }

    /// <summary>Reads a number, or nothing when the value is not one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The number, or <see langword="null"/>.</returns>
    private static double? ReadNumber(PdfObject? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => null,
    };
}
