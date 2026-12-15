using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The stream and transparency checks: filters, masks, nested resources and transparency groups.
internal static partial class PdfARequirements
{
    /// <summary>Checks one or more streams: their filters, their masks and their resources.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The stream, an array of streams, or a reference to either.</param>
    /// <param name="where">The description of the stream, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="fonts">The fonts found so far, with whether each is embedded.</param>
    /// <param name="filterProblems">The list that receives the filters the profile forbids.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="visited">The objects already inspected.</param>
    /// <param name="depth">The depth of the form XObjects above this one.</param>
    private static void CheckStreams(
        PdfFileReader reader,
        PdfObject? value,
        string where,
        PdfAProfile profile,
        Dictionary<string, bool> fonts,
        HashSet<string> filterProblems,
        List<string> unsatisfied,
        HashSet<long> visited,
        int depth = 0)
    {
        switch (reader.Resolve(value))
        {
            case PdfArray array:
                foreach (var item in array.Items)
                {
                    CheckStreams(reader, item, where, profile, fonts, filterProblems, unsatisfied, visited, depth);
                }

                return;

            case PdfStream stream:
                CheckStream(reader, stream, where, profile, fonts, filterProblems, unsatisfied, visited, depth);
                return;

            default:
                return;
        }
    }

    /// <summary>Checks the dictionary and the resources of one stream.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="where">The description of the stream, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="fonts">The fonts found so far, with whether each is embedded.</param>
    /// <param name="filterProblems">The list that receives the filters the profile forbids.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="visited">The objects already inspected.</param>
    /// <param name="depth">The depth of the form XObjects above this one.</param>
    private static void CheckStream(
        PdfFileReader reader,
        PdfStream stream,
        string where,
        PdfAProfile profile,
        Dictionary<string, bool> fonts,
        HashSet<string> filterProblems,
        List<string> unsatisfied,
        HashSet<long> visited,
        int depth)
    {
        var dictionary = stream.Dictionary;
        var profileName = PdfAProfileRules.Name(profile);
        var subtype = dictionary.GetName("Subtype");

        if (dictionary.Get("Ref") is not null)
        {
            unsatisfied.Add($"'{where}' is a reference XObject, which {profileName} forbids.");
        }

        if (string.Equals(subtype, "PS", StringComparison.Ordinal))
        {
            unsatisfied.Add($"'{where}' is a PostScript XObject, which {profileName} forbids.");
        }

        if (string.Equals(subtype, "Image", StringComparison.Ordinal))
        {
            CheckImageDictionary(dictionary, where, profileName, unsatisfied);
        }

        if (string.Equals(subtype, "Form", StringComparison.Ordinal))
        {
            if (dictionary.Get("OPI") is not null)
            {
                unsatisfied.Add($"'{where}' is a form XObject with an /OPI entry, which {profileName} forbids.");
            }

            if (string.Equals(dictionary.GetName("Subtype2"), "PS", StringComparison.Ordinal)
                || dictionary.Get("PS") is not null)
            {
                unsatisfied.Add($"'{where}' is a PostScript form XObject, which {profileName} forbids.");
            }
        }

        if (dictionary.Get("F") is not null)
        {
            unsatisfied.Add($"'{where}' takes its bytes from an external file, which {profileName} forbids.");
        }

        if (PdfAProfileRules.ForbidsTransparency(profile))
        {
            foreach (var filter in ReadFilters(reader, dictionary.Get("Filter"))
                .Where(filter => filter is "LZWDecode" or "JPXDecode"))
            {
                filterProblems.Add($"'{where}' uses the {filter} filter, which {profileName} forbids.");
            }

            if (string.Equals(dictionary.GetName("Subtype"), "Image", StringComparison.Ordinal)
                && dictionary.Get("SMask") is not null)
            {
                unsatisfied.Add($"'{where}' carries a soft mask, which {profileName} forbids.");
            }

            CheckTransparencyGroup(reader, dictionary, $"'{where}'", unsatisfied);
        }

        if (depth <= MaxFormDepth && reader.ResolveDictionary(dictionary.Get("Resources")) is { } nested)
        {
            CheckResources(reader, nested, where, profile, fonts, filterProblems, unsatisfied, visited, depth);
        }
    }

    /// <summary>Checks whether a dictionary states a transparency group.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="dictionary">The page or form XObject dictionary.</param>
    /// <param name="where">The description of the object, used in the report.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    private static void CheckTransparencyGroup(
        PdfFileReader reader,
        PdfDictionary dictionary,
        string where,
        List<string> unsatisfied)
    {
        if (string.Equals(
            reader.ResolveDictionary(dictionary.Get("Group"))?.GetName("S"),
            "Transparency",
            StringComparison.Ordinal))
        {
            unsatisfied.Add($"{where} paints a transparency group, which PDF/A-1b forbids.");
        }
    }

    private static void CheckImageDictionary(
        PdfDictionary dictionary,
        string where,
        string profileName,
        List<string> unsatisfied)
    {
        if (dictionary.Get("Alternates") is not null)
        {
            unsatisfied.Add($"'{where}' is an image with an /Alternates entry, which {profileName} forbids.");
        }

        if (dictionary.Get("OPI") is not null)
        {
            unsatisfied.Add($"'{where}' is an image with an /OPI entry, which {profileName} forbids.");
        }

        if (dictionary.Get("Interpolate") is { } interpolate && interpolate is not PdfBoolean { Value: false })
        {
            unsatisfied.Add($"'{where}' sets /Interpolate to a value other than false, which {profileName} forbids.");
        }

        var bits = dictionary.GetInteger("BitsPerComponent");

        if (bits is { } count && count is not (1 or 2 or 4 or 8 or 16))
        {
            unsatisfied.Add($"'{where}' states /BitsPerComponent {count}, which {profileName} does not allow.");
        }

        if (dictionary.Get("ImageMask") == PdfBoolean.True && bits is { } maskBits && maskBits != 1)
        {
            unsatisfied.Add($"'{where}' is an image mask with /BitsPerComponent {maskBits}, which {profileName} requires to be 1.");
        }
    }

}
