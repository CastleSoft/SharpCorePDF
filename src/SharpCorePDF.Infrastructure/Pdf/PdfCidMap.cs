using System.Globalization;
using System.Text;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The character-identifier map an embedded CMap stream states: which CIDs a composite font's codes name,
/// and how many bytes one code takes.
/// </summary>
/// <remarks>
/// A <c>Type0</c> font states either the name of a predefined CMap (<c>Identity-H</c> and friends) or a CMap
/// stream of its own. The clauses that judge CIDs — the 65,535 limit, and whether a font's <c>/CIDSet</c>
/// names the CIDs a page paints — are stated over what the map says, so the map has to be read. Only the
/// three sections that state the mapping are read: <c>begincidchar</c>, <c>begincidrange</c> and
/// <c>begincodespacerange</c>. A <c>bfchar</c> or <c>bfrange</c> section belongs to a <c>ToUnicode</c> map and
/// is ignored here.
/// </remarks>
internal sealed class PdfCidMap
{
    private readonly List<(int Low, int High, int Cid)> ranges = [];
    private readonly Dictionary<int, int> single = [];

    private PdfCidMap()
    {
    }

    /// <summary>Gets how many bytes one code of the map takes: one, two, three or four.</summary>
    public int CodeLength { get; private set; } = 2;

    /// <summary>Gets the largest CID any entry of the map names.</summary>
    public int HighestCid { get; private set; }

    /// <summary>Reads the map an embedded CMap stream states.</summary>
    /// <param name="data">The bytes of the decoded CMap.</param>
    /// <returns>The map, or <see langword="null"/> when the bytes state no mapping at all.</returns>
    public static PdfCidMap? Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var map = new PdfCidMap();
        var section = 0;
        var operands = new List<string>(3);

        foreach (var token in PdfCMapTokens.Split(data))
        {
            ProcessToken(map, token, ref section, operands);
        }

        return map.ranges.Count > 0 || map.single.Count > 0 ? map : null;
    }

    private static void ProcessToken(PdfCidMap map, string token, ref int section, List<string> operands)
    {
        if (TryApplySectionKeyword(token, ref section, operands))
        {
            return;
        }

        if (token is "[" or "]" or "{" or "}" || section == 0)
        {
            return;
        }

        operands.Add(token);

        if (TryCompleteEntry(map, section, operands))
        {
            operands.Clear();
        }
    }

    private static bool TryApplySectionKeyword(string token, ref int section, List<string> operands)
    {
        switch (token)
        {
            case "begincidchar":
                section = 1;
                operands.Clear();
                return true;

            case "begincidrange":
                section = 2;
                operands.Clear();
                return true;

            case "begincodespacerange":
                section = 3;
                operands.Clear();
                return true;

            case "endcidchar" or "endcidrange" or "endcodespacerange":
                section = 0;
                operands.Clear();
                return true;

            default:
                return false;
        }
    }

    private static bool TryCompleteEntry(PdfCidMap map, int section, List<string> operands)
    {
        if (section == 1 && operands.Count == 2)
        {
            map.AddChar(operands[0], operands[1]);
            return true;
        }

        if (section == 2 && operands.Count == 3)
        {
            map.AddRange(operands[0], operands[1], operands[2]);
            return true;
        }

        if (section == 3 && operands.Count == 2)
        {
            map.AddCodespace(operands[0]);
            return true;
        }

        return false;
    }

    /// <summary>Finds the CID one code names.</summary>
    /// <param name="code">The code, read big-endian from the code's bytes.</param>
    /// <returns>The CID, or <see langword="null"/> when the map names none for that code.</returns>
    public int? Cid(int code)
    {
        if (single.TryGetValue(code, out var stated))
        {
            return stated;
        }

        foreach (var entry in ranges)
        {
            if (code >= entry.Low && code <= entry.High)
            {
                return entry.Cid + (code - entry.Low);
            }
        }

        return null;
    }

    /// <summary>Adds one <c>begincidchar</c> entry.</summary>
    /// <param name="code">The code, as a hexadecimal string token.</param>
    /// <param name="cid">The CID, as a decimal token.</param>
    private void AddChar(string code, string cid)
    {
        if (HexValue(code) is not { } value || !int.TryParse(cid, NumberStyles.Integer, CultureInfo.InvariantCulture, out var identifier))
        {
            return;
        }

        single[value] = identifier;
        HighestCid = Math.Max(HighestCid, identifier);
    }

    /// <summary>Adds one <c>begincidrange</c> entry.</summary>
    /// <param name="low">The first code of the range, as a hexadecimal string token.</param>
    /// <param name="high">The last code of the range, as a hexadecimal string token.</param>
    /// <param name="cid">The CID the first code names, as a decimal token.</param>
    private void AddRange(string low, string high, string cid)
    {
        if (HexValue(low) is not { } first || HexValue(high) is not { } last || last < first
            || !int.TryParse(cid, NumberStyles.Integer, CultureInfo.InvariantCulture, out var identifier))
        {
            return;
        }

        ranges.Add((first, last, identifier));
        HighestCid = Math.Max(HighestCid, identifier + (last - first));
    }

    /// <summary>Records how many bytes the first code of a code space range takes.</summary>
    /// <param name="low">The first code of the range, as a hexadecimal string token.</param>
    private void AddCodespace(string low)
    {
        if (HexDigits(low) is { } digits && digits > 0)
        {
            CodeLength = Math.Max(1, digits / 2);
        }
    }

    /// <summary>Reads the value of a hexadecimal string token.</summary>
    /// <param name="token">The token, such as <c>&lt;0102&gt;</c>.</param>
    /// <returns>The value, or <see langword="null"/> when the token is not a hexadecimal string.</returns>
    private static int? HexValue(string token) =>
        HexDigits(token) is <= 8
            ? int.Parse(token.AsSpan(1, token.Length - 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : null;

    /// <summary>Reads how many hexadecimal digits a token holds.</summary>
    /// <param name="token">The token.</param>
    /// <returns>The number of digits, or <see langword="null"/> when the token is not a hexadecimal string.</returns>
    private static int? HexDigits(string token)
    {
        if (token.Length < 2 || token[0] != '<' || token[^1] != '>')
        {
            return null;
        }

        foreach (var digit in token.AsSpan(1, token.Length - 2))
        {
            if (!Uri.IsHexDigit(digit))
            {
                return null;
            }
        }

        return token.Length - 2;
    }
}
