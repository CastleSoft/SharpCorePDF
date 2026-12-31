using System.Collections.ObjectModel;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A set of composition blocks rendered once after the report's final content, such as totals, a
/// signature area or a thank-you note.
/// </summary>
/// <remarks>
/// The blocks are planned in order after the final flow element and flow onto a new page when they do
/// not fit, with the active page template and page numbering applied to any page they add. An empty
/// report still renders page one with the closing block on it.
/// </remarks>
public sealed class PdfReportClosingBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportClosingBlock"/> class.</summary>
    /// <param name="blocks">The blocks of the closing area, in drawing order; at least one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="blocks"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="blocks"/> is empty or contains a null block.</exception>
    public PdfReportClosingBlock(params PdfReportBlock[] blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);

        if (blocks.Length == 0)
        {
            throw new ArgumentException("A closing block needs at least one composition block.", nameof(blocks));
        }

        if (Array.IndexOf(blocks, null) >= 0)
        {
            throw new ArgumentException("A closing block cannot contain a null block.", nameof(blocks));
        }

        Blocks = new ReadOnlyCollection<PdfReportBlock>([.. blocks]);
    }

    /// <summary>Gets the blocks of the closing area, in drawing order.</summary>
    public IReadOnlyList<PdfReportBlock> Blocks { get; }
}
