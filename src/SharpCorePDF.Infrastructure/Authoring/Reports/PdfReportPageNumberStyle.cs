namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a page number is written into a report band or page context.</summary>
/// <remarks>
/// Numbering is report-local: the first page of a report starts at <see cref="PdfReportLayoutOptions.PageNumberStart"/>
/// and a section may restart it. Roman styles cover one to three thousand nine hundred ninety-nine;
/// alphabetic styles follow the spreadsheet convention (a to z, aa, ab, ...).
/// </remarks>
public enum PdfReportPageNumberStyle
{
    /// <summary>Decimal digits: 1, 2, 3.</summary>
    Decimal = 0,

    /// <summary>Lower-case Roman numerals: i, ii, iii.</summary>
    LowerRoman = 1,

    /// <summary>Upper-case Roman numerals: I, II, III.</summary>
    UpperRoman = 2,

    /// <summary>Lower-case alphabetic labels: a, b, ..., z, aa.</summary>
    LowerAlphabetic = 3,

    /// <summary>Upper-case alphabetic labels: A, B, ..., Z, AA.</summary>
    UpperAlphabetic = 4,
}
