using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The font-descriptor and composite-font rules of ISO 19005 (6.2.10 and 6.2.11).
internal static partial class PdfARequirements
{
    private static readonly string[] RequiredDescriptorEntries =
    [
        "FontName", "Flags", "FontBBox", "ItalicAngle", "Ascent", "Descent", "CapHeight", "StemV",
    ];

    /// <summary>Checks the descriptor and composite-font entries a PDF/A profile requires of a font.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="font">The font dictionary.</param>
    /// <param name="name">The font's reported name.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    private static void CheckFont(
        PdfFileReader reader,
        PdfDictionary font,
        string name,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var profileName = PdfAProfileRules.Name(profile);
        var subtype = font.GetName("Subtype");

        if (!string.Equals(subtype, "Type3", StringComparison.Ordinal)
            && PdfFontDescriptorLookup.Find(reader, font) is { } descriptor)
        {
            foreach (var key in RequiredDescriptorEntries.Where(key => !descriptor.ContainsKey(key)))
            {
                unsatisfied.Add(
                    $"the font descriptor of '{name}' omits /{key}, which {profileName} requires.");
            }
        }

        if (!string.Equals(subtype, "Type0", StringComparison.Ordinal))
        {
            return;
        }

        if (font.Get("Encoding") is null)
        {
            unsatisfied.Add($"the composite font '{name}' omits /Encoding, which {profileName} requires.");
        }
        else if (reader.Resolve(font.Get("Encoding")) is not (PdfName or PdfStream))
        {
            unsatisfied.Add($"the composite font '{name}' states an /Encoding that is neither a name nor a CMap stream, which {profileName} requires.");
        }

        var descendants = reader.ResolveArray(font.Get("DescendantFonts"))?.Items ?? [];

        if (descendants.Count != 1)
        {
            unsatisfied.Add(
                $"the composite font '{name}' has {descendants.Count} descendant CID font(s); {profileName} requires one.");
        }

        foreach (var item in descendants)
        {
            if (reader.ResolveDictionary(item) is not { } cidFont)
            {
                unsatisfied.Add($"a descendant of the composite font '{name}' is not a CID font dictionary.");
                continue;
            }

            var cidSubtype = cidFont.GetName("Subtype");

            if (cidSubtype is not ("CIDFontType0" or "CIDFontType2"))
            {
                unsatisfied.Add(
                    $"a descendant of the composite font '{name}' has subtype '{cidSubtype ?? "(none)"}', which {profileName} does not allow.");
            }

            if (reader.ResolveDictionary(cidFont.Get("CIDSystemInfo")) is not { } systemInfo)
            {
                unsatisfied.Add($"a descendant of the composite font '{name}' omits /CIDSystemInfo, which {profileName} requires.");
            }
            else
            {
                if (string.IsNullOrEmpty(systemInfo.GetText("Registry")) || string.IsNullOrEmpty(systemInfo.GetText("Ordering")))
                {
                    unsatisfied.Add(
                        $"the /CIDSystemInfo of '{name}' must state both /Registry and /Ordering, which {profileName} requires.");
                }

                if (systemInfo.GetInteger("Supplement") is null)
                {
                    unsatisfied.Add(
                        $"the /CIDSystemInfo of '{name}' omits /Supplement, which {profileName} requires.");
                }
            }

            if (string.Equals(cidSubtype, "CIDFontType2", StringComparison.Ordinal))
            {
                var map = cidFont.Get("CIDToGIDMap");

                if (map is null)
                {
                    unsatisfied.Add(
                        $"the CIDFontType2 descendant of '{name}' omits /CIDToGIDMap, which {profileName} requires to be /Identity or a stream.");
                }
                else if (reader.Resolve(map) is PdfName mapName
                    ? !string.Equals(mapName.Value, "Identity", StringComparison.Ordinal)
                    : reader.Resolve(map) is not PdfStream)
                {
                    unsatisfied.Add(
                        $"the CIDFontType2 descendant of '{name}' states a /CIDToGIDMap that is neither /Identity nor a stream, which {profileName} requires.");
                }
            }
        }
    }
}