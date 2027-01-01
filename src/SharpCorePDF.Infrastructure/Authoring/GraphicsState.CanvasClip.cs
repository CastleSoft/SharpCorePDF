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
        clipPath = path;
        clipRectangle = null;
        clipFillRule = fillRule;
    }

    /// <summary>Sets a rectangular clipping path in top-left canvas coordinates without building a path.</summary>
    /// <param name="left">The left edge.</param>
    /// <param name="upper">The upper edge in canvas coordinates.</param>
    /// <param name="right">The right edge.</param>
    /// <param name="lower">The lower edge in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    public void SetCanvasClipRectangle(
        double left,
        double upper,
        double right,
        double lower,
        double pageHeight,
        PdfFillRule fillRule)
    {
        if (!Enum.IsDefined(fillRule))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule), fillRule, "The fill rule is not one the engine defines.");
        }

        builder.AppendCanvasRectangle(left, upper, right, lower, pageHeight);
        builder.WriteOperator(fillRule == PdfFillRule.EvenOdd ? "W*" : "W");
        builder.WriteOperator("n");
        clipPath = null;
        clipRectangle = new ClipRectangle(left, upper, right, lower);
        clipFillRule = fillRule;
    }

    private readonly record struct ClipRectangle(double Left, double Upper, double Right, double Lower)
    {
        public PdfPath ToPath() =>
            new(
                [
                    new PdfPathSegment.MoveTo(new PdfPoint(Left, Upper)),
                    new PdfPathSegment.LineTo(new PdfPoint(Right, Upper)),
                    new PdfPathSegment.LineTo(new PdfPoint(Right, Lower)),
                    new PdfPathSegment.LineTo(new PdfPoint(Left, Lower)),
                ],
                isClosed: true);
    }
}
