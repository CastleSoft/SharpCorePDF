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
    /// <summary>The action types ISO 19005 forbids, as the reference validator applies them to each part.</summary>
    /// <remarks>
    /// Part 1 forbids Launch, Sound, Movie, ResetForm, ImportData, JavaScript and Hide; parts 2 and 3 add Rendition,
    /// SetOCGState, Trans and GoTo3DView, which part 1 has no such action for; the deprecated SetState and NoOp are
    /// forbidden throughout. SubmitForm is permitted by every part.
    /// </remarks>
    private static readonly HashSet<string> ForbiddenActions = new(StringComparer.Ordinal)
    {
        "JavaScript", "Launch", "Sound", "Movie", "Rendition", "ImportData", "ResetForm", "Hide", "SetOCGState",
        "Trans", "GoTo3DView", "SetState", "NoOp",
    };

    /// <summary>The named actions every part permits; any other named action is forbidden.</summary>
    private static readonly HashSet<string> StandardNamedActions = new(StringComparer.Ordinal)
    {
        "NextPage", "PrevPage", "FirstPage", "LastPage",
    };

    /// <summary>The longest chain of <c>/Next</c> actions the analysis follows.</summary>
    private const int MaxActionChain = 64;

    /// <summary>The deepest chain of form XObjects the analysis follows.</summary>
    private const int MaxFormDepth = 32;

    /// <summary>Analyses a document for a profile.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile it would be written for.</param>
    /// <returns>The requirements that are not met, and the features that will be removed.</returns>
    /// <param name="outputIntentComponents">The number of colour components of the output intent the result will state: three for the built-in sRGB.</param>
    public static PdfARequirementReport Analyze(PdfFileReader reader, PdfAProfile profile, int outputIntentComponents = 3)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var unsatisfied = new List<string>();
        var removable = new List<string>();
        var repairable = new List<string>();
        var fonts = new Dictionary<string, bool>(StringComparer.Ordinal);
        var filterProblems = new HashSet<string>(StringComparer.Ordinal);

        var catalog = reader.Catalog;

        CheckCatalog(reader, catalog, profile, unsatisfied, removable);
        CheckPages(reader, profile, fonts, filterProblems, unsatisfied, removable, repairable);
        PdfAContentChecks.Check(reader, profile, outputIntentComponents, unsatisfied);
        PdfASyntaxChecks.Check(reader, profile, unsatisfied);

        foreach (var entry in fonts.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (!entry.Value)
            {
                unsatisfied.Add(
                    $"the font '{entry.Key}' is not embedded; a PDF/A document must carry the program of every font it uses.");
            }
        }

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
    private static void CheckCatalog(
        PdfFileReader reader,
        PdfDictionary? catalog,
        PdfAProfile profile,
        List<string> unsatisfied,
        List<string> removable)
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

        CheckActionDictionary(
            reader,
            reader.ResolveDictionary(catalog.Get("AA")),
            "the catalog",
            profile,
            unsatisfied);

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
        var visited = new HashSet<long>();

        for (var index = 0; index < reader.Pages.Count; index++)
        {
            var page = reader.Pages[index];
            var where = $"page {index + 1}";

            CheckStreams(reader, page.Dictionary.Get("Contents"), $"the content stream of {where}", profile, fonts, filterProblems, unsatisfied, visited);

            var resources = reader.ResolveDictionary(page.Dictionary.Get("Resources"))
                ?? reader.ResolveDictionary(page.Inherited.Get("Resources"));

            CheckResources(reader, resources, where, profile, fonts, filterProblems, unsatisfied, visited, depth: 0);

            CheckActionDictionary(reader, reader.ResolveDictionary(page.Dictionary.Get("AA")), where, profile, unsatisfied);

            if (PdfAProfileRules.ForbidsTransparency(profile))
            {
                CheckTransparencyGroup(reader, page.Dictionary, where, unsatisfied);
            }

            foreach (var annotation in ReadArray(reader, page.Dictionary.Get("Annots")))
            {
                CheckAnnotation(reader, annotation, where, profile, fonts, filterProblems, unsatisfied, removable, repairable, visited);
            }
        }
    }

    /// <summary>Checks the resources of a page or of a form XObject.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="resources">The resource dictionary, or <see langword="null"/> when there is none.</param>
    /// <param name="where">The description of what the resources belong to, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="fonts">The fonts found so far, with whether each is embedded.</param>
    /// <param name="filterProblems">The list that receives the filters the profile forbids.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="visited">The objects already inspected.</param>
    /// <param name="depth">The depth of the form XObjects above this one.</param>
    private static void CheckResources(
        PdfFileReader reader,
        PdfDictionary? resources,
        string where,
        PdfAProfile profile,
        Dictionary<string, bool> fonts,
        HashSet<string> filterProblems,
        List<string> unsatisfied,
        HashSet<long> visited,
        int depth)
    {
        if (resources is null || depth > MaxFormDepth)
        {
            return;
        }

        if (reader.ResolveDictionary(resources.Get("Font")) is { } fontDictionary)
        {
            foreach (var entry in fontDictionary.Entries)
            {
                if (reader.ResolveDictionary(entry.Value) is not { } font)
                {
                    continue;
                }

                var name = PdfFontDescriptorLookup.BaseFont(reader, font, entry.Key);
                var embedded = IsEmbedded(reader, font);

                fonts[name] = fonts.TryGetValue(name, out var alreadyEmbedded) ? alreadyEmbedded && embedded : embedded;
                CheckFont(reader, font, name, profile, unsatisfied);

                if (embedded
                    && profile == PdfAProfile.PdfA1B
                    && IsCidSubsetWithoutSet(reader, font))
                {
                    unsatisfied.Add(
                        $"the CID font subset '{name}' states no /CIDSet, which PDF/A-1b requires of a subset; the writer cannot invent one for a program it did not subset.");
                }
            }
        }

        foreach (var entry in reader.ResolveDictionary(resources.Get("ExtGState"))?.Entries ?? [])
        {
            if (reader.ResolveDictionary(entry.Value) is { } state)
            {
                CheckGraphicsState(reader, state, $"the graphics state '{entry.Key}' used by {where}", profile, unsatisfied);
            }
        }

        if (reader.ResolveDictionary(resources.Get("ExtGState")) is { } states
            && PdfAProfileRules.ForbidsTransparency(profile))
        {
            foreach (var entry in states.Entries)
            {
                if (reader.ResolveDictionary(entry.Value) is { } state && UsesTransparency(reader, state))
                {
                    unsatisfied.Add(
                        $"the graphics state '{entry.Key}' used by {where} blends or fades, which {PdfAProfileRules.Name(profile)} forbids.");
                }
            }
        }

        if (reader.ResolveDictionary(resources.Get("XObject")) is { } xobjects)
        {
            foreach (var entry in xobjects.Entries)
            {
                if (entry.Value is PdfReference reference && !visited.Add(reference.ObjectNumber))
                {
                    continue;
                }

                CheckStreams(
                    reader,
                    entry.Value,
                    $"the object '{entry.Key}' of {where}",
                    profile,
                    fonts,
                    filterProblems,
                    unsatisfied,
                    visited,
                    depth + 1);
            }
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
    private static bool IsEmbedded(PdfFileReader reader, PdfDictionary font)
    {
        if (string.Equals(font.GetName("Subtype"), "Type3", StringComparison.Ordinal))
        {
            return font.Get("CharProcs") is not null;
        }

        var descriptor = PdfFontDescriptorLookup.Find(reader, font);

        return PdfFontDescriptorLookup.Program(descriptor) != PdfEmbeddedFontProgramKind.None;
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
        if (!string.Equals(font.GetName("Subtype"), "Type0", StringComparison.Ordinal))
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

    /// <summary>Determines whether a graphics state fades or blends.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="state">The graphics state dictionary.</param>
    /// <returns><see langword="true"/> when the state uses transparency.</returns>
    private static bool UsesTransparency(PdfFileReader reader, PdfDictionary state)
    {
        foreach (var key in (string[])["ca", "CA"])
        {
            if (ReadNumber(reader.Resolve(state.Get(key))) is { } alpha && alpha < 1)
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
