using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Checks the syntax bounds ISO 19005-2 adds to ISO 32000 (6.1.6 and 6.1.13).</summary>
internal static class PdfASyntaxChecks
{
    private const int MaxNameBytes = 127;
    private const double MinNonZeroReal = 1.175e-38;

    /// <summary>The numeric and string bounds one profile states.</summary>
    /// <param name="StringBytes">The longest string the profile allows, in bytes.</param>
    /// <param name="MaxReal">The largest magnitude a real may state.</param>
    /// <param name="BoundsRealFloor">Whether a non-zero real closer to zero than 1.175e-38 is forbidden.</param>
    /// <param name="ChecksHexDigits">Whether a hexadecimal string with an odd digit count or a non-hex character is forbidden.</param>
    /// <param name="Clause">The clause the numeric bounds come from, for the sentence a reader sees.</param>
    /// <remarks>
    /// The parts do not agree on these numbers, and applying one part's to another is an over-refusal and an
    /// under-refusal at once. ISO 19005-1 6.1.12 fixes reals at ±32767 and strings at 65535 bytes; ISO 19005-2
    /// 6.1.13 fixes reals at ±3.403 x 10^38 and strings at 32767 bytes, and adds the floor on a non-zero real.
    /// Both parts forbid an odd hexadecimal string (part 1's 6.1.6-1 and part 2's 6.1.6-1). The veraPDF corpus
    /// carries both directions: a part 1 document with a 32768-byte string conforms and used to be refused, and a
    /// part 1 document with a real above 32767 was written and rejected by the validator.
    /// </remarks>
    private readonly record struct Limits(
        int StringBytes,
        double MaxReal,
        bool BoundsRealFloor,
        bool ChecksHexDigits,
        string Clause)
    {
        /// <summary>Gets the bounds one profile states.</summary>
        /// <param name="profile">The profile.</param>
        /// <returns>The bounds.</returns>
        public static Limits For(PdfAProfile profile) => profile == PdfAProfile.PdfA1B
            ? new(65535, 32767d, false, true, "ISO 19005-1 6.1.12")
            : new(32767, 3.403e38, true, true, "ISO 19005-2 6.1.13");
    }

    /// <summary>States the bounds a content stream's number is reported against.</summary>
    /// <param name="profile">The profile the number was judged by.</param>
    /// <returns>The sentence the refusal is reported with, without the subject it starts with.</returns>
    internal static string ContentNumberMessage(PdfAProfile profile) => profile == PdfAProfile.PdfA1B
        ? "states a number outside the bounds ISO 19005-1 6.1.12 sets for PDF numbers: integers in the signed 32-bit range and reals between -32767 and 32767"
        : "states a number outside the bounds ISO 19005-2 6.1.13 sets for PDF numbers: integers in the signed 32-bit range, and reals between 1.175 x 10^-38 and 3.403 x 10^38";

    /// <summary>Checks the raw PDF syntax bounds and page boundaries of a document.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    public static void Check(PdfFileReader reader, PdfAProfile profile, List<string> unsatisfied)
    {
        if (profile != PdfAProfile.PdfA4)
        {
            var limits = Limits.For(profile);
            var issues = new SortedSet<string>(StringComparer.Ordinal);
            Scan(reader.Data, issues, limits);
            ScanObjectStreams(reader, issues, limits);

            foreach (var issue in issues)
            {
                unsatisfied.Add(issue);
            }
        }

        CheckPageBoxes(reader, unsatisfied);
    }

    /// <summary>
    /// Scans the object streams, whose payload no scan of the file's bytes can see.
    /// </summary>
    /// <remarks>
    /// The byte scan skips every stream, and an object stream is one: the objects inside it are compressed,
    /// or at least behind a <c>stream</c> keyword, so a number it holds is invisible there. What it holds is
    /// ordinary PDF syntax and the same bounds apply. The writer flattens the objects of an object stream into
    /// ordinary objects, so a number outside the bounds is written into the result as a plain number and an
    /// independent validator sees it there — which is why the source has to be refused before anything is
    /// written rather than after.
    /// </remarks>
    /// <param name="reader">The source document.</param>
    /// <param name="issues">The set that receives what the scan finds.</param>
    /// <param name="limits">The bounds the profile states.</param>
    private static void ScanObjectStreams(PdfFileReader reader, SortedSet<string> issues, Limits limits)
    {
        var containers = new SortedSet<long>();

        foreach (var entry in reader.CrossReferenceTable.Entries.Values)
        {
            if (entry.Type == XrefEntryType.Compressed)
            {
                containers.Add(entry.Offset);
            }
        }

        foreach (var container in containers)
        {
            if (reader.Resolve(container) is not PdfStream stream)
            {
                continue;
            }

            byte[] decoded;

            try
            {
                decoded = PdfFilters.Decode(stream, reader.SourceName, reader.Options.MaxDecodedStreamBytes);
            }
            catch (Exception exception) when (exception is PdfSourceFormatException or PdfUnsupportedFeatureException)
            {
                // A stream the engine cannot decode is a requirement of its own, reported by the read; a
                // number inside it is not a second finding this scan can make.
                continue;
            }

            Scan(decoded, issues, limits);
        }
    }

    /// <summary>Gets the longest string one profile allows, in bytes.</summary>
    /// <param name="profile">The profile.</param>
    /// <returns>The length in bytes.</returns>
    internal static int MaxStringBytes(PdfAProfile profile) => Limits.For(profile).StringBytes;

    /// <summary>Determines whether a real number is outside the bounds the profile sets for reals.</summary>
    /// <param name="value">The value.</param>
    /// <param name="profile">The profile the value is judged by.</param>
    /// <returns><see langword="true"/> when the value is outside them.</returns>
    /// <remarks>
    /// A content stream states an integer and a real in the same way to a scan that reads every number as a
    /// double. Part 1 bounds a real at ±32767 but leaves an integer its 32-bit range, and its corpus carries a
    /// page that scales by <c>60000.0</c>; the parts 2 to 4 bound a real at ±3.403 x 10^38, which no double a
    /// stream states reaches, so only the floor on a non-zero real is judged for them.
    /// </remarks>
    internal static bool IsOutsideRealBounds(double value, PdfAProfile profile) =>
        profile == PdfAProfile.PdfA1B && Math.Abs(value) > 32767d;

    /// <summary>Reports whether one number a content stream states is outside the bounds the profile sets.</summary>
    /// <param name="value">The number, as the content scanner read it.</param>
    /// <param name="profile">The profile the number is judged by.</param>
    /// <returns><see langword="true"/> when the number is outside the bounds.</returns>
    /// <remarks>
    /// The content scanner reads every operand as a double, so the form of its token is gone: a magnitude above
    /// the signed 32-bit range fails whichever token stated it, and part 1's stricter real bound of ±32767 is
    /// applied to a value that carries a fraction. An integral value above 32767 is an integer part 1 permits,
    /// which is why the fraction is what tells the two apart here.
    /// </remarks>
    internal static bool IsOutsideNumberBounds(double value, PdfAProfile profile)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) > int.MaxValue)
        {
            return true;
        }

        if (profile == PdfAProfile.PdfA1B)
        {
            return Math.Abs(value) > 32767d && Math.Abs(value - Math.Truncate(value)) > 0d;
        }

        return value != 0d && Math.Abs(value) < MinNonZeroReal;
    }

    private static void Scan(byte[] data, SortedSet<string> issues, Limits limits)
    {
        var index = 0;

        while (index < data.Length)
        {
            var value = data[index];

            if (IsWhitespace(value) || value is (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}')
            {
                index++;
                continue;
            }

            ScanToken(data, ref index, issues, limits, value);
        }
    }

    private static void ScanToken(byte[] data, ref int index, SortedSet<string> issues, Limits limits, byte value)
    {
        switch (value)
        {
            case (byte)'%':
                SkipComment(data, ref index);
                break;

            case (byte)'(':
                ScanLiteralString(data, ref index, issues, limits);
                break;

            case (byte)'<':
                ScanAngle(data, ref index, issues, limits);
                break;

            case (byte)'/':
                ScanName(data, ref index, issues, limits);
                break;

            case (byte)'+' or (byte)'-' or (byte)'.' or >= (byte)'0' and <= (byte)'9':
                ScanNumber(data, ref index, issues, limits);
                break;

            default:
                ScanRegular(data, ref index);
                break;
        }
    }

    private static void SkipComment(byte[] data, ref int index)
    {
        while (index < data.Length && data[index] is not ((byte)'\r' or (byte)'\n'))
        {
            index++;
        }
    }

    private static void ScanAngle(byte[] data, ref int index, SortedSet<string> issues, Limits limits)
    {
        if (index + 1 < data.Length && data[index + 1] == '<')
        {
            index += 2;
            return;
        }

        ScanHexString(data, ref index, issues, limits);
    }

    private static void ScanRegular(byte[] data, ref int index)
    {
        var start = index;
        SkipRegular(data, ref index);

        if (index - start == 6 && data.AsSpan(start, 6).SequenceEqual("stream"u8))
        {
            SkipStream(data, ref index);
        }
    }

    private static void ScanLiteralString(byte[] data, ref int index, SortedSet<string> issues, Limits limits)
    {
        index++;
        var depth = 1;
        var bytes = 0;

        while (index < data.Length && depth > 0)
        {
            var value = data[index++];

            if (value == '\\')
            {
                bytes += SkipLiteralEscape(data, ref index);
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

        if (bytes > limits.StringBytes)
        {
            issues.Add(StringLengthMessage(limits));
        }
    }

    private static int SkipLiteralEscape(byte[] data, ref int index)
    {
        if (index >= data.Length)
        {
            return 0;
        }

        var escaped = data[index++];

        if (escaped is (byte)'\r' or (byte)'\n')
        {
            if (escaped == '\r' && index < data.Length && data[index] == '\n')
            {
                index++;
            }

            return 0;
        }

        if (escaped is >= (byte)'0' and <= (byte)'7')
        {
            for (var digit = 0; digit < 2 && index < data.Length
                && data[index] is >= (byte)'0' and <= (byte)'7'; digit++)
            {
                index++;
            }
        }

        return 1;
    }

    /// <summary>States the string-length requirement of one profile.</summary>
    /// <param name="limits">The bounds the profile states.</param>
    /// <returns>The sentence the refusal is reported with.</returns>
    private static string StringLengthMessage(Limits limits) =>
        $"the PDF contains a string longer than {limits.StringBytes} bytes, which {limits.Clause} forbids.";

    private static void ScanHexString(byte[] data, ref int index, SortedSet<string> issues, Limits limits)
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

        if (limits.ChecksHexDigits && invalid)
        {
            issues.Add(
                "the PDF contains a hexadecimal string with a character that is not a hexadecimal digit, which ISO 19005-2 6.1.6 forbids.");
        }
        else if (limits.ChecksHexDigits && (digits & 1) != 0)
        {
            issues.Add(
                "the PDF contains a hexadecimal string with an odd number of digits, which ISO 19005-2 6.1.6 forbids.");
        }

        if ((digits + 1) / 2 > limits.StringBytes)
        {
            issues.Add(
                $"the PDF contains a hexadecimal string longer than {limits.StringBytes} bytes, which {limits.Clause} forbids.");
        }
    }

    private static void ScanName(byte[] data, ref int index, SortedSet<string> issues, Limits limits)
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
                $"the PDF contains a name longer than 127 bytes, which {limits.Clause} forbids.");
        }
    }

    private static void ScanNumber(byte[] data, ref int index, SortedSet<string> issues, Limits limits)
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
                    $"the PDF contains an integer outside the signed 32-bit range, which {limits.Clause} forbids.");
            }

            return;
        }

        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
        {
            if (double.IsInfinity(real) || Math.Abs(real) > limits.MaxReal)
            {
                issues.Add(
                    $"the PDF contains a real number outside +/-{limits.MaxReal.ToString("G", CultureInfo.InvariantCulture)}, which {limits.Clause} forbids.");
            }
            else if (limits.BoundsRealFloor && real != 0 && Math.Abs(real) < MinNonZeroReal)
            {
                issues.Add(
                    $"the PDF contains a non-zero real number closer to zero than 1.175 x 10^-38, which {limits.Clause} forbids.");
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