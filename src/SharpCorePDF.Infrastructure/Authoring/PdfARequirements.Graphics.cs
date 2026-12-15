using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The extended graphics state checks: the blend modes the profiles forbid and the keys of a state dictionary.
internal static partial class PdfARequirements
{
    /// <summary>The blend modes ISO 32000-1 names; any other value of <c>/BM</c> is forbidden.</summary>
    private static readonly HashSet<string> BlendModes = new(StringComparer.Ordinal)
    {
        "Normal", "Compatible", "Multiply", "Screen", "Overlay", "Darken", "Lighten", "ColorDodge", "ColorBurn",
        "HardLight", "SoftLight", "Difference", "Exclusion",
    };

    /// <summary>Checks the keys of an extended graphics state that the profiles forbid: halftone phase, transfer functions, halftones, odd blend modes.</summary>
    private static readonly HashSet<string> RenderingIntents = new(StringComparer.Ordinal)
    {
        "RelativeColorimetric", "AbsoluteColorimetric", "Perceptual", "Saturation",
    };

    /// <summary>Checks the rendering intent of an extended graphics state dictionary.</summary>
    /// <param name="state">The graphics state dictionary.</param>
    /// <param name="where">The description of the state, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    internal static void CheckRenderingIntent(
        PdfDictionary state,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        if (state.GetName("RI") is { } intent && !RenderingIntents.Contains(intent))
        {
            unsatisfied.Add(
                $"{where} states the rendering intent '{intent}', which {PdfAProfileRules.Name(profile)} does not allow; ISO 19005 allows RelativeColorimetric, AbsoluteColorimetric, Perceptual and Saturation.");
        }
    }

    private static void CheckGraphicsState(
        PdfFileReader reader,
        PdfDictionary state,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var profileName = PdfAProfileRules.Name(profile);
        CheckRenderingIntent(state, where, profile, unsatisfied);

        if (state.ContainsKey("HTP"))
        {
            unsatisfied.Add($"{where} states a halftone phase (/HTP), which {profileName} forbids.");
        }

        if (state.ContainsKey("TR"))
        {
            unsatisfied.Add($"{where} states a transfer function (/TR), which {profileName} forbids.");
        }

        if (state.Get("TR2") is { } transfer && transfer is not PdfName { Value: "Default" })
        {
            unsatisfied.Add($"{where} states a transfer function (/TR2) other than Default, which {profileName} forbids.");
        }

        if (reader.ResolveDictionary(state.Get("HT")) is { } halftone)
        {
            if (halftone.GetInteger("HalftoneType") is not (1 or 5) || halftone.ContainsKey("HalftoneName"))
            {
                unsatisfied.Add($"{where} states a halftone of a kind, or with a name, that {profileName} forbids: only types 1 and 5, without /HalftoneName, are allowed.");
            }

            CheckHalftoneTransferFunction(reader, halftone, null, where, profileName, unsatisfied, depth: 0);
        }

        var modes = reader.Resolve(state.Get("BM")) switch
        {
            PdfName name => new[] { name.Value },
            PdfArray array => array.Items.Select(item => (reader.Resolve(item) as PdfName)?.Value ?? string.Empty).ToArray(),
            _ => [],
        };

        if (modes.Any(mode => !BlendModes.Contains(mode)))
        {
            unsatisfied.Add($"{where} states a blend mode ISO 32000-1 does not define, which {profileName} forbids.");
        }
    }

    private static void CheckHalftoneTransferFunction(
        PdfFileReader reader,
        PdfDictionary halftone,
        string? colorantName,
        string where,
        string profileName,
        List<string> unsatisfied,
        int depth)
    {
        if (depth > 4)
        {
            return;
        }

        var name = halftone.GetName("ColorantName") ?? colorantName;
        var transfer = halftone.Get("TransferFunction");

        if (name == "Default")
        {
            // Explicitly permitted.
        }
        else if (name is null or "Cyan" or "Magenta" or "Yellow" or "Black")
        {
            if (transfer is not null)
            {
                unsatisfied.Add(
                    $"{where} states a /TransferFunction in a halftone for the primary colorant '{name ?? "(default)"}', which {profileName} forbids.");
            }
        }
        else if (transfer is null)
        {
            unsatisfied.Add(
                $"{where} states a halftone for the custom colorant '{name}' without the /TransferFunction ISO 32000-1 requires, which {profileName} forbids.");
        }

        foreach (var entry in halftone.Entries)
        {
            if (entry.Key is "TransferFunction" or "ColorantName")
            {
                continue;
            }

            if (reader.ResolveDictionary(entry.Value) is { } nested)
            {
                CheckHalftoneTransferFunction(reader, nested, entry.Key, where, profileName, unsatisfied, depth + 1);
            }
        }
    }

}
