using System.Globalization;
using System.Text;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Formats report-local page numbers in the styles a report states.</summary>
internal static class PdfReportPageNumberFormatter
{
    /// <summary>Formats a page number in a style; zero and negative values stay decimal.</summary>
    /// <param name="value">The page number.</param>
    /// <param name="style">The numbering style.</param>
    /// <returns>The formatted label.</returns>
    /// <exception cref="InvalidOperationException">Roman numbering was asked for a value above 3,999.</exception>
    public static string Format(int value, PdfReportPageNumberStyle style)
    {
        if (value <= 0)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        return style switch
        {
            PdfReportPageNumberStyle.LowerRoman => Roman(value).ToLowerInvariant(),
            PdfReportPageNumberStyle.UpperRoman => Roman(value),
            PdfReportPageNumberStyle.LowerAlphabetic => Alphabetic(value, 'a'),
            PdfReportPageNumberStyle.UpperAlphabetic => Alphabetic(value, 'A'),
            _ => value.ToString(CultureInfo.InvariantCulture),
        };
    }

    private static string Roman(int value)
    {
        if (value > 3999)
        {
            throw new InvalidOperationException(
                $"Roman page numbering supports values from 1 to 3999, but the report asked for {value}.");
        }

        (int Value, string Text)[] table =
        [
            (1000, "M"),
            (900, "CM"),
            (500, "D"),
            (400, "CD"),
            (100, "C"),
            (90, "XC"),
            (50, "L"),
            (40, "XL"),
            (10, "X"),
            (9, "IX"),
            (5, "V"),
            (4, "IV"),
            (1, "I"),
        ];

        var builder = new StringBuilder(16);

        foreach (var (unit, text) in table)
        {
            while (value >= unit)
            {
                builder.Append(text);
                value -= unit;
            }
        }

        return builder.ToString();
    }

    private static string Alphabetic(int value, char start)
    {
        var builder = new StringBuilder(8);
        var remaining = value;

        while (remaining > 0)
        {
            remaining--;
            builder.Insert(0, (char)(start + (remaining % 26)));
            remaining /= 26;
        }

        return builder.ToString();
    }
}
