using System.Globalization;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Checks the syntax bounds ISO 19005-2 adds to ISO 32000 (6.1.6 and 6.1.13).</summary>
internal static class PdfASyntaxChecks
{
    private const int MaxStringBytes = 32767;
    private const int MaxNameBytes = 127;
    private const double MaxReal = 3.403e38;
    private const double MinNonZeroReal = 1.175e-38;

    /// <summary>Checks the raw PDF syntax bounds and page boundaries of a document.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    public static void Check(PdfFileReader reader, PdfAProfile profile, List<string> unsatisfied)
    {
        if (profile != PdfAProfile.PdfA4)
        {
            var issues = new SortedSet<string>(StringComparer.Ordinal);
            Scan(reader.Data, issues);

            foreach (var issue in issues)
            {
                unsatisfied.Add(issue);
            }
        }

        CheckPageBoxes(reader, unsatisfied);
    }

    private static void Scan(byte[] data, SortedSet<string> issues)
    {
        var index = 0;

        while (index < data.Length)
        {
            var value = data[index];

            if (IsWhitespace(value))
            {
                index++;
                continue;
            }

            if (value == '%')
            {
                while (index < data.Length && data[index] is not ((byte)'\r' or (byte)'\n'))
                {
                    index++;
                }

                continue;
            }

            if (value == '(')
            {
                ScanLiteralString(data, ref index, issues);
                continue;
            }

            if (value == '<')
            {
                if (index + 1 < data.Length && data[index + 1] == '<')
                {
                    index += 2;
                    continue;
                }

                ScanHexString(data, ref index, issues);
                continue;
            }

            if (value is (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}')
            {
                index++;
                continue;
            }

            if (value == '/')
            {
                ScanName(data, ref index, issues);
                continue;
            }

            if (value is (byte)'+' or (byte)'-' or (byte)'.' or >= (byte)'0' and <= (byte)'9')
            {
                ScanNumber(data, ref index, issues);
                continue;
            }

            var start = index;
            SkipRegular(data, ref index);

            if (index > start && index - start == 6
                && data[start] == 's' && data[start + 1] == 't' && data[start + 2] == 'r'
                && data[start + 3] == 'e' && data[start + 4] == 'a' && data[start + 5] == 'm')
            {
                SkipStream(data, ref index);
            }
        }
    }

    private static void ScanLiteralString(byte[] data, ref int index, SortedSet<string> issues)
    {
        index++;
        var depth = 1;
        var bytes = 0;

        while (index < data.Length && depth > 0)
        {
            var value = data[index++];

            if (value == '\\')
            {
                if (index < data.Length)
                {
                    var escaped = data[index++];

                    if (escaped is (byte)'\r' or (byte)'\n')
                    {
                        if (escaped == '\r' && index < data.Length && data[index] == '\n')
                        {
                            index++;
                        }
                    }
                    else if (escaped is >= (byte)'0' and <= (byte)'7')
                    {
                        for (var digit = 0; digit < 2 && index < data.Length
                            && data[index] is >= (byte)'0' and <= (byte)'7'; digit++)
                        {
                            index++;
                        }

                        bytes++;
                    }
                    else
                    {
                        bytes++;
                    }
                }

                continue;
            }

            if (value == '(')
            {
                depth++;
                bytes++;
                continue;
            }

            if (value == ')')
            {
                depth--;
                continue;
            }

            bytes++;
        }

        if (bytes > MaxStringBytes)
        {
            issues.Add(
                "the PDF contains a string longer than 32767 bytes, which ISO 19005-2 6.1.13 forbids.");
        }
    }

    private static void ScanHexString(byte[] data, ref int index, SortedSet<string> issues)
    {
        index++;
        var digits = 0;
        var invalid = false;

        while (index < data.Length && data[index] != '>')
        {
            var value = data[index++];

            if (IsWhitespace(value))
            {
                continue;
            }

            if (IsHexDigit(value))
            {
                digits++;
            }
            else
            {
                invalid = true;
            }
        }

        if (index < data.Length)
        {
            index++;
        }

        if (invalid)
        {
            issues.Add(
                "the PDF contains a hexadecimal string with a character that is not a hexadecimal digit, which ISO 19005-2 6.1.6 forbids.");
        }
        else if ((digits & 1) != 0)
        {
            issues.Add(
                "the PDF contains a hexadecimal string with an odd number of digits, which ISO 19005-2 6.1.6 forbids.");
        }

        if ((digits + 1) / 2 > MaxStringBytes)
        {
            issues.Add(
                "the PDF contains a hexadecimal string longer than 32767 bytes, which ISO 19005-2 6.1.13 forbids.");
        }
    }

    private static void ScanName(byte[] data, ref int index, SortedSet<string> issues)
    {
        index++;
        var bytes = 0;

        while (index < data.Length && !IsDelimiter(data[index]) && !IsWhitespace(data[index]))
        {
            if (data[index] == '#' && index + 2 < data.Length
                && IsHexDigit(data[index + 1]) && IsHexDigit(data[index + 2]))
            {
                index += 3;
            }
            else
            {
                index++;
            }

            bytes++;
        }

        if (bytes > MaxNameBytes)
        {
            issues.Add(
                "the PDF contains a name longer than 127 bytes, which ISO 19005-2 6.1.13 forbids.");
        }
    }

    private static void ScanNumber(byte[] data, ref int index, SortedSet<string> issues)
    {
        var start = index;

        while (index < data.Length && !IsDelimiter(data[index]) && !IsWhitespace(data[index]))
        {
            index++;
        }

        var token = System.Text.Encoding.ASCII.GetString(data, start, index - start);

        if (!token.Contains('.', StringComparison.Ordinal))
        {
            if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
                && (integer > int.MaxValue || integer < int.MinValue))
            {
                issues.Add(
                    "the PDF contains an integer outside the signed 32-bit range, which ISO 19005-2 6.1.13 forbids.");
            }

            return;
        }

        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
        {
            if (double.IsInfinity(real) || Math.Abs(real) > MaxReal)
            {
                issues.Add(
                    "the PDF contains a real number outside +/-3.403 x 10^38, which ISO 19005-2 6.1.13 forbids.");
            }
            else if (real != 0 && Math.Abs(real) < MinNonZeroReal)
            {
                issues.Add(
                    "the PDF contains a non-zero real number closer to zero than 1.175 x 10^-38, which ISO 19005-2 6.1.13 forbids.");
            }
        }
    }

    private static void SkipStream(byte[] data, ref int index)
    {
        if (index < data.Length && data[index] == '\r')
        {
            index++;
        }

        if (index < data.Length && data[index] == '\n')
        {
            index++;
        }

        for (var at = index; at + 9 <= data.Length; at++)
        {
            if (data[at] == 'e' && data[at + 1] == 'n' && data[at + 2] == 'd'
                && data[at + 3] == 's' && data[at + 4] == 't' && data[at + 5] == 'r'
                && data[at + 6] == 'e' && data[at + 7] == 'a' && data[at + 8] == 'm')
            {
                index = at + 9;
                return;
            }
        }

        index = data.Length;
    }

    private static void SkipRegular(byte[] data, ref int index)
    {
        while (index < data.Length && !IsDelimiter(data[index]) && !IsWhitespace(data[index]))
        {
            index++;
        }
    }

    private static bool IsWhitespace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    private static bool IsDelimiter(byte value) =>
        value is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
            or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    private static bool IsHexDigit(byte value) =>
        value is >= (byte)'0' and <= (byte)'9'
            or >= (byte)'A' and <= (byte)'F'
            or >= (byte)'a' and <= (byte)'f';

    private static void CheckPageBoxes(PdfFileReader reader, List<string> unsatisfied)
    {
        var boxes = new[] { "MediaBox", "CropBox", "BleedBox", "TrimBox", "ArtBox" };

        for (var index = 0; index < reader.Pages.Count; index++)
        {
            var page = reader.Pages[index];

            foreach (var box in boxes)
            {
                var value = page.Dictionary.Get(box) ?? page.Inherited.Get(box);

                if (reader.ResolveArray(value) is not { Items.Count: 4 } array
                    || array.Items.Select(item => ReadCoordinate(reader.Resolve(item))).Any(item => item is null))
                {
                    continue;
                }

                var coordinates = array.Items
                    .Select(item => ReadCoordinate(reader.Resolve(item))!.Value)
                    .ToArray();
                var width = Math.Abs(coordinates[2] - coordinates[0]);
                var height = Math.Abs(coordinates[3] - coordinates[1]);

                if (width is < 3 or > 14400 || height is < 3 or > 14400)
                {
                    unsatisfied.Add(
                        $"the {box} of page {index + 1} is {width}x{height} units; ISO 19005-2 6.1.13 requires each page boundary to be between 3 and 14400 units in either direction.");
                }
            }
        }
    }

    private static double? ReadCoordinate(PdfObject? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => null,
    };
}