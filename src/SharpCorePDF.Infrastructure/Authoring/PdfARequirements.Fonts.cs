using System.Buffers.Binary;
using SharpCorePDF.Domain.Exceptions;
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

    private static readonly HashSet<string> ValidFontSubtypes = new(StringComparer.Ordinal)
    {
        "Type1", "MMType1", "TrueType", "Type3", "Type0", "CIDFontType0", "CIDFontType2",
    };

    private static readonly HashSet<string> Standard14Fonts = new(StringComparer.Ordinal)
    {
        "Courier", "Courier-Bold", "Courier-Oblique", "Courier-BoldOblique",
        "Helvetica", "Helvetica-Bold", "Helvetica-Oblique", "Helvetica-BoldOblique",
        "Times-Roman", "Times-Bold", "Times-Italic", "Times-BoldItalic",
        "Symbol", "ZapfDingbats",
    };

    private static readonly HashSet<string> PredefinedCMaps = new(StringComparer.Ordinal)
    {
        "Identity-H", "Identity-V", "GB-EUC-H", "GB-EUC-V", "GBpc-EUC-H", "GBpc-EUC-V",
        "GBK-EUC-H", "GBK-EUC-V", "GBKp-EUC-H", "GBKp-EUC-V", "GBK2K-H", "GBK2K-V",
        "UniGB-UCS2-H", "UniGB-UCS2-V", "UniGB-UTF16-H", "UniGB-UTF16-V",
        "B5pc-H", "B5pc-V", "HKscs-B5-H", "HKscs-B5-V", "ETen-B5-H", "ETen-B5-V",
        "ETenms-B5-H", "ETenms-B5-V", "CNS-EUC-H", "CNS-EUC-V",
        "UniCNS-UCS2-H", "UniCNS-UCS2-V", "UniCNS-UTF16-H", "UniCNS-UTF16-V",
        "83pv-RKSJ-H", "90ms-RKSJ-H", "90ms-RKSJ-V", "90msp-RKSJ-H", "90msp-RKSJ-V",
        "90pv-RKSJ-H", "Add-RKSJ-H", "Add-RKSJ-V", "EUC-H", "EUC-V", "Ext-RKSJ-H", "Ext-RKSJ-V",
        "H", "V", "UniJIS-UCS2-H", "UniJIS-UCS2-V", "UniJIS-UCS2-HW-H", "UniJIS-UCS2-HW-V",
        "UniJIS-UTF16-H", "UniJIS-UTF16-V", "KSC-EUC-H", "KSC-EUC-V", "KSCms-UHC-H",
        "KSCms-UHC-V", "KSCms-UHC-HW-H", "KSCms-UHC-HW-V", "KSCpc-EUC-H",
        "UniKS-UCS2-H", "UniKS-UCS2-V", "UniKS-UTF16-H", "UniKS-UTF16-V",
    };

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
        var descriptor = PdfFontDescriptorLookup.Find(reader, font);

        if (font.GetName("Type") is not "Font")
        {
            unsatisfied.Add($"the font '{name}' does not state /Type /Font, which {profileName} requires.");
        }

        if (subtype is null || !ValidFontSubtypes.Contains(subtype))
        {
            unsatisfied.Add(
                $"the font '{name}' has subtype '{subtype ?? "(none)"}', which {profileName} does not allow.");
        }

        if (!string.Equals(subtype, "Type3", StringComparison.Ordinal) && font.GetName("BaseFont") is null)
        {
            unsatisfied.Add($"the font '{name}' omits /BaseFont, which {profileName} requires.");
        }

        if (!string.Equals(subtype, "Type3", StringComparison.Ordinal) && descriptor is not null)
        {
            foreach (var key in RequiredDescriptorEntries.Where(key => !descriptor.ContainsKey(key)))
            {
                unsatisfied.Add(
                    $"the font descriptor of '{name}' omits /{key}, which {profileName} requires.");
            }

            if (reader.Resolve(descriptor.Get("FontFile3")) is PdfStream fontFile3
                && fontFile3.Dictionary.GetName("Subtype") is { } fileSubtype
                && fileSubtype is not ("Type1C" or "CIDFontType0C" or "OpenType"))
            {
                unsatisfied.Add(
                    $"the FontFile3 program of '{name}' states subtype '{fileSubtype}', which {profileName} does not allow.");
            }
        }

        CheckSimpleFontMetrics(reader, font, subtype, name, profileName, unsatisfied);
        CheckTrueTypeRules(reader, font, subtype, descriptor, name, profileName, unsatisfied);

        if (!string.Equals(subtype, "Type0", StringComparison.Ordinal))
        {
            return;
        }

        var encoding = reader.Resolve(font.Get("Encoding"));

        if (font.Get("Encoding") is null)
        {
            unsatisfied.Add($"the composite font '{name}' omits /Encoding, which {profileName} requires.");
        }
        else if (encoding is PdfName encodingName)
        {
            if (!PredefinedCMaps.Contains(encodingName.Value))
            {
                unsatisfied.Add(
                    $"the composite font '{name}' uses the CMap '{encodingName.Value}', which is neither predefined nor embedded; {profileName} requires the CMap to be embedded.");
            }
        }
        else if (encoding is PdfStream cmapStream)
        {
            CheckEmbeddedCMap(reader, cmapStream, name, profileName, unsatisfied);
        }
        else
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

            if (cidFont.GetName("BaseFont") is null)
            {
                unsatisfied.Add($"a descendant of the composite font '{name}' omits /BaseFont, which {profileName} requires.");
            }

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

            if (encoding is PdfStream cmapStream
                && reader.ResolveDictionary(cidFont.Get("CIDSystemInfo")) is { } fontInfo
                && reader.ResolveDictionary(cmapStream.Dictionary.Get("CIDSystemInfo")) is { } cmapInfo
                && (fontInfo.GetText("Registry") != cmapInfo.GetText("Registry")
                    || fontInfo.GetText("Ordering") != cmapInfo.GetText("Ordering")
                    || fontInfo.GetInteger("Supplement") is not { } fontSupplement
                    || cmapInfo.GetInteger("Supplement") is not { } cmapSupplement
                    || fontSupplement > cmapSupplement))
            {
                unsatisfied.Add(
                    $"the embedded CMap of '{name}' and its CIDFont /CIDSystemInfo disagree in Registry, Ordering or Supplement order, which {profileName} forbids.");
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

    private static void CheckSimpleFontMetrics(
        PdfFileReader reader,
        PdfDictionary font,
        string? subtype,
        string name,
        string profileName,
        List<string> unsatisfied)
    {
        if (subtype is not ("Type1" or "MMType1" or "TrueType" or "Type3"))
        {
            return;
        }

        if (subtype == "Type1" && Standard14Fonts.Contains(font.GetName("BaseFont") ?? string.Empty))
        {
            return;
        }

        var first = font.GetInteger("FirstChar");
        var last = font.GetInteger("LastChar");
        var widths = reader.ResolveArray(font.Get("Widths"))?.Items;

        if (first is null)
        {
            unsatisfied.Add($"the font '{name}' omits /FirstChar, which {profileName} requires.");
        }

        if (last is null)
        {
            unsatisfied.Add($"the font '{name}' omits /LastChar, which {profileName} requires.");
        }

        if (widths is null)
        {
            unsatisfied.Add($"the font '{name}' omits /Widths, which {profileName} requires.");
        }
        else if (first is { } firstCode && last is { } lastCode && widths.Count != lastCode - firstCode + 1)
        {
            unsatisfied.Add(
                $"the font '{name}' states {widths.Count} widths for /FirstChar {firstCode} to /LastChar {lastCode}, which {profileName} requires to cover LastChar - FirstChar + 1.");
        }
    }

    private static void CheckTrueTypeRules(
        PdfFileReader reader,
        PdfDictionary font,
        string? subtype,
        PdfDictionary? descriptor,
        string name,
        string profileName,
        List<string> unsatisfied)
    {
        if (!string.Equals(subtype, "TrueType", StringComparison.Ordinal))
        {
            return;
        }

        var flags = descriptor?.GetInteger("Flags") ?? 0;
        var symbolic = (flags & 4) != 0;
        var encoding = reader.Resolve(font.Get("Encoding"));

        if (symbolic)
        {
            if (font.Get("Encoding") is not null)
            {
                unsatisfied.Add(
                    $"the symbolic TrueType font '{name}' states /Encoding, which {profileName} forbids.");
            }
        }
        else
        {
            var baseEncoding = encoding switch
            {
                PdfName encodingName => encodingName.Value,
                PdfDictionary encodingDictionary => encodingDictionary.GetName("BaseEncoding"),
                _ => null,
            };

            if (baseEncoding is not ("MacRomanEncoding" or "WinAnsiEncoding"))
            {
                unsatisfied.Add(
                    $"the non-symbolic TrueType font '{name}' states encoding '{baseEncoding ?? "(none)"}', which {profileName} requires to be MacRomanEncoding or WinAnsiEncoding.");
            }
        }

        if (descriptor is not null
            && reader.Resolve(descriptor.Get("FontFile2")) is PdfStream program)
        {
            CheckTrueTypeCmapTables(reader, program, symbolic, name, profileName, unsatisfied);
        }
    }

    private static void CheckTrueTypeCmapTables(
        PdfFileReader reader,
        PdfStream program,
        bool symbolic,
        string name,
        string profileName,
        List<string> unsatisfied)
    {
        byte[] data;

        try
        {
            data = PdfFilters.Decode(program, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
        {
            return;
        }

        if (data.Length < 12)
        {
            return;
        }

        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));

        if (tableCount == 0)
        {
            return;
        }

        var cmapOffset = -1;

        for (var index = 0; index < tableCount; index++)
        {
            var record = 12 + (16 * index);

            if (record + 16 > data.Length)
            {
                break;
            }

            if (data[record] == 'c' && data[record + 1] == 'm'
                && data[record + 2] == 'a' && data[record + 3] == 'p')
            {
                cmapOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(record + 8));
                break;
            }
        }

        if (cmapOffset < 0 || cmapOffset + 4 > data.Length)
        {
            return;
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(cmapOffset + 2));
        var entries = new List<(int Platform, int Encoding)>();

        for (var index = 0; index < count; index++)
        {
            var record = cmapOffset + 4 + (8 * index);

            if (record + 4 > data.Length)
            {
                break;
            }

            entries.Add((
                BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record)),
                BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(record + 2))));
        }

        if (entries.Count == 0)
        {
            return;
        }

        if (symbolic)
        {
            if (entries.Count != 1 && !entries.Any(entry => entry.Platform == 3 && entry.Encoding == 0))
            {
                unsatisfied.Add(
                    $"the symbolic TrueType font '{name}' has no single cmap encoding and no Microsoft Symbol (3,0) encoding, which {profileName} requires.");
            }
        }
        else if (!entries.Any(entry => entry.Platform is 0 or 1
            || (entry.Platform == 3 && entry.Encoding is 1 or 10)))
        {
            unsatisfied.Add(
                $"the non-symbolic TrueType font '{name}' has no Unicode or MacRoman cmap encoding, which {profileName} requires.");
        }
    }

    private static void CheckEmbeddedCMap(
        PdfFileReader reader,
        PdfStream stream,
        string name,
        string profileName,
        List<string> unsatisfied)
    {
        var dictionary = stream.Dictionary;
        var useCmap = reader.Resolve(dictionary.Get("UseCMap"));

        if (useCmap is PdfName useName)
        {
            if (!PredefinedCMaps.Contains(useName.Value))
            {
                unsatisfied.Add(
                    $"the embedded CMap of '{name}' uses the non-predefined CMap '{useName.Value}', which {profileName} forbids.");
            }
        }
        else if (useCmap is not null)
        {
            unsatisfied.Add(
                $"the embedded CMap of '{name}' references another CMap stream through /UseCMap, which {profileName} forbids.");
        }

        try
        {
            var data = PdfFilters.Decode(stream, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
            var contentWMode = ReadCMapWMode(data);

            if (contentWMode is { } fromContent
                && (int)(dictionary.GetInteger("WMode") ?? 0) != fromContent)
            {
                unsatisfied.Add(
                    $"the embedded CMap of '{name}' states /WMode {(dictionary.GetInteger("WMode") ?? 0)} in its dictionary but {fromContent} in its stream, which {profileName} forbids.");
            }
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
        {
            // A CMap this reader cannot inflate is left to the font program checks; an undecodable
            // stream is not a wording difference of 6.2.11.3.3.
        }
    }

    private static int? ReadCMapWMode(byte[] data)
    {
        var text = System.Text.Encoding.Latin1.GetString(data);
        var at = text.IndexOf("/WMode", StringComparison.Ordinal);

        if (at < 0)
        {
            return null;
        }

        var index = at + "/WMode".Length;

        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        var start = index;

        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
        }

        if (index == start)
        {
            return null;
        }

        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return text.AsSpan(index).StartsWith("def", StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(start, index - start).Trim(), out var mode)
            ? mode
            : null;
    }
}