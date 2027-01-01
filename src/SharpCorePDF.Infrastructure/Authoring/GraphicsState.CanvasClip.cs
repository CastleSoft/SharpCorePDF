using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring;

internal sealed partial class GraphicsState
{
    /// <summary>Sets a clipping path stated in top-left canvas coordinates.</summary>
    /// <param name="path">The path in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    public void SetCanvasClip(PdfPath path, double pageHeight, PdfFillRule fillRule)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!Enum.IsDefined(fillRule))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule), fillRule, "The fill rule is not one the engine defines.");
        }

        builder.AppendCanvasPath(path, pageHeight);
        builder.WriteOperator(fillRule == PdfFillRule.EvenOdd ? "W*" : "W");
        builder.WriteOperator("n");
        current.Public = ReplaceClip(current.Public, path, fillRule);
    }
}
