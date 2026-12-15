using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Checks the colour-space rules of ISO 19005-2 6.2.4.4 and 6.1.13-9.</summary>
/// <remarks>
/// The check follows the colour space arrays a document uses: a Separation or DeviceN space is painted
/// through its alternate when the colorant is unavailable, and the standard also requires that spot
/// colorants in a DeviceN space name their separation in the Colorants dictionary and that two
/// Separation arrays with the same name state the same tint transform and alternate space. Object
/// identity is ignored — direct and indirect values, and compressed and uncompressed streams, compare
/// by their resolved content.
/// </remarks>
internal sealed class PdfAColorSpaceChecks
{
    private static readonly HashSet<string> BaseColourSpaces = new(StringComparer.Ordinal)
    {
        "DeviceGray", "DeviceRGB", "DeviceCMYK", "G", "RGB", "CMYK", "Pattern",
    };

    private static readonly HashSet<string> ProcessColorants = new(StringComparer.Ordinal)
    {
        "Cyan", "Magenta", "Yellow", "Black", "None",
    };

    private readonly PdfFileReader reader;
    private readonly PdfAProfile profile;
    private readonly List<string> unsatisfied;
    private readonly Dictionary<string, (PdfObject Alternate, PdfObject Tint, string Where)> separations =
        new(StringComparer.Ordinal);

    /// <summary>Initializes the colour-space check for one analysis.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    public PdfAColorSpaceChecks(PdfFileReader reader, PdfAProfile profile, List<string> unsatisfied)
    {
        this.reader = reader;
        this.profile = profile;
        this.unsatisfied = unsatisfied;
    }

    /// <summary>Checks one colour space value.</summary>
    /// <param name="value">The colour space value.</param>
    /// <param name="resources">The resources that may hold a named colour space.</param>
    /// <param name="where">The description of what states the space, used in the report.</param>
    public void Check(PdfObject? value, PdfDictionary? resources, string where)
    {
        if (value is null)
        {
            return;
        }

        switch (reader.Resolve(value))
        {
            case PdfName name:
                if (!BaseColourSpaces.Contains(name.Value)
                    && reader.ResolveDictionary(resources?.Get("ColorSpace")) is { } colourSpaces
                    && colourSpaces.Get(name.Value) is { } entry)
                {
                    Check(entry, resources, where);
                }

                break;

            case PdfArray array:
                CheckArray(array, resources, where);
                break;
        }
    }

    private void CheckArray(PdfArray array, PdfDictionary? resources, string where)
    {
        if (array.Items.Count == 0 || reader.Resolve(array.Items[0]) is not PdfName family)
        {
            return;
        }

        switch (family.Value)
        {
            case "Indexed" or "I":
                if (array.Items.Count > 1)
                {
                    Check(array.Items[1], resources, where);
                }

                break;

            case "Separation":
                CheckSeparation(array, resources, where);
                break;

            case "DeviceN" or "NChannel":
                CheckDeviceN(array, resources, where);
                break;
        }
    }

    private void CheckSeparation(PdfArray array, PdfDictionary? resources, string where)
    {
        if (array.Items.Count < 4)
        {
            unsatisfied.Add(
                $"{where} states a Separation colour space with fewer than four elements, which {PdfAProfileRules.Name(profile)} does not allow.");
            return;
        }

        Check(array.Items[2], resources, where);

        if (reader.Resolve(array.Items[1]) is not PdfName colorant)
        {
            return;
        }

        if (separations.TryGetValue(colorant.Value, out var earlier))
        {
            if (!Equivalent(earlier.Alternate, array.Items[2]) || !Equivalent(earlier.Tint, array.Items[3]))
            {
                unsatisfied.Add(
                    $"{where} defines the Separation colorant '{colorant.Value}' with a different tint transform or alternate space than {earlier.Where}, which {PdfAProfileRules.Name(profile)} forbids.");
            }
        }
        else
        {
            separations[colorant.Value] = (array.Items[2], array.Items[3], where);
        }
    }

    private void CheckDeviceN(PdfArray array, PdfDictionary? resources, string where)
    {
        if (array.Items.Count < 4)
        {
            unsatisfied.Add(
                $"{where} states a DeviceN colour space with fewer than four elements, which {PdfAProfileRules.Name(profile)} does not allow.");
            return;
        }

        Check(array.Items[2], resources, where);

        if (reader.Resolve(array.Items[1]) is not PdfArray names)
        {
            return;
        }

        if (names.Items.Count > 32)
        {
            unsatisfied.Add(
                $"{where} states a DeviceN colour space with {names.Items.Count} colorants; ISO 19005 allows at most 32.");
        }

        var colorants = array.Items.Count > 4
            ? reader.ResolveDictionary(reader.ResolveDictionary(array.Items[4])?.Get("Colorants"))
            : null;

        foreach (var item in names.Items)
        {
            if (reader.Resolve(item) is not PdfName colorant)
            {
                continue;
            }

            if (ProcessColorants.Contains(colorant.Value))
            {
                continue;
            }

            if (colorants?.ContainsKey(colorant.Value) != true)
            {
                unsatisfied.Add(
                    $"{where} uses the spot colorant '{colorant.Value}' in a DeviceN space without an entry of that name in its Colorants dictionary, which {PdfAProfileRules.Name(profile)} requires.");
            }
            else
            {
                Check(colorants.Get(colorant.Value), resources, where);
            }
        }
    }

    private bool Equivalent(PdfObject first, PdfObject second)
    {
        var left = reader.Resolve(first);
        var right = reader.Resolve(second);

        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left.GetType() != right.GetType())
        {
            return false;
        }

        return (left, right) switch
        {
            (PdfName a, PdfName b) => string.Equals(a.Value, b.Value, StringComparison.Ordinal),
            (PdfString a, PdfString b) => a.Bytes.AsSpan().SequenceEqual(b.Bytes),
            (PdfInteger a, PdfInteger b) => a.Value == b.Value,
            (PdfReal a, PdfReal b) => BitConverter.DoubleToInt64Bits(a.Value) == BitConverter.DoubleToInt64Bits(b.Value),
            (PdfBoolean a, PdfBoolean b) => a.Value == b.Value,
            (PdfArray a, PdfArray b) => a.Items.Count == b.Items.Count
                && a.Items.Zip(b.Items).All(pair => Equivalent(pair.First, pair.Second)),
            (PdfDictionary a, PdfDictionary b) => EquivalentDictionaries(a, b),
            (PdfStream a, PdfStream b) => EquivalentStreams(a, b),
            _ => false,
        };
    }

    private bool EquivalentDictionaries(PdfDictionary first, PdfDictionary second)
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        foreach (var entry in first.Entries)
        {
            if (second.Get(entry.Key) is not { } other || !Equivalent(entry.Value, other))
            {
                return false;
            }
        }

        return true;
    }

    private bool EquivalentStreams(PdfStream first, PdfStream second)
    {
        byte[]? left = null;
        byte[]? right = null;

        try
        {
            left = PdfFilters.Decode(first, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
            right = PdfFilters.Decode(second, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
        }
        catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
        {
            // A function stream that cannot be inflated still compares by its dictionary below.
        }

        return (left is not null && right is not null && left.AsSpan().SequenceEqual(right))
            || (left is null && right is null && EquivalentDictionaries(first.Dictionary, second.Dictionary));
    }
}