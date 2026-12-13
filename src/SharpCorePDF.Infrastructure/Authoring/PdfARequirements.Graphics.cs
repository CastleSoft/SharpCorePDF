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
    private static void CheckGraphicsState(
        PdfFileReader reader,
        PdfDictionary state,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var profileName = PdfAProfileRules.Name(profile);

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

        if (reader.ResolveDictionary(state.Get("HT")) is { } halftone
            && (halftone.GetInteger("HalftoneType") is not (1 or 5) || halftone.ContainsKey("HalftoneName")))
        {
            unsatisfied.Add($"{where} states a halftone of a kind, or with a name, that {profileName} forbids: only types 1 and 5, without /HalftoneName, are allowed.");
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

}
