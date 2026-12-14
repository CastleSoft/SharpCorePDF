using ClosedXML.Excel;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.XlsxFontAdapter;

/// <summary>The caller-supplied TrueType faces the adapter measures with, one per style.</summary>
/// <remarks>
/// SharpCorePDF parses the bytes into an immutable <see cref="PdfTypeface"/> once. A style without its own
/// bytes falls back to the regular face, which is the declared fallback chain of this spike; the font name
/// in the workbook is not used to discover anything on the machine.
/// </remarks>
internal sealed class FontSet
{
    private readonly PdfTypeface regular;
    private readonly PdfTypeface bold;
    private readonly PdfTypeface italic;
    private readonly PdfTypeface boldItalic;

    /// <summary>Initializes a set from the regular face and the optional style faces.</summary>
    /// <param name="regular">The regular font program.</param>
    /// <param name="bold">The bold face, or <see langword="null"/> to reuse regular.</param>
    /// <param name="italic">The italic face, or <see langword="null"/> to reuse regular.</param>
    /// <param name="boldItalic">The bold-italic face, or <see langword="null"/> to reuse regular.</param>
    public FontSet(
        ReadOnlyMemory<byte> regular,
        ReadOnlyMemory<byte>? bold = null,
        ReadOnlyMemory<byte>? italic = null,
        ReadOnlyMemory<byte>? boldItalic = null)
    {
        this.regular = PdfTypeface.FromTrueType(regular);
        this.bold = Face(bold) ?? this.regular;
        this.italic = Face(italic) ?? this.regular;
        this.boldItalic = Face(boldItalic) ?? this.regular;
    }

    /// <summary>Gets the family name of the regular face, as the font program states it.</summary>
    public string Name => regular.Name;

    /// <summary>Selects the face for a workbook font style.</summary>
    /// <param name="font">The ClosedXML font.</param>
    /// <returns>The face to measure with.</returns>
    public PdfTypeface For(IXLFontBase font) => font switch
    {
        { Bold: true, Italic: true } => boldItalic,
        { Bold: true } => bold,
        { Italic: true } => italic,
        _ => regular,
    };

    private static PdfTypeface? Face(ReadOnlyMemory<byte>? bytes) =>
        bytes is { IsEmpty: false } program ? PdfTypeface.FromTrueType(program) : null;
}
