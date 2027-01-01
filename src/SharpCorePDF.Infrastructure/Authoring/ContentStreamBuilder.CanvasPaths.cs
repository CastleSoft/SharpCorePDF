using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring;

internal sealed partial class ContentStreamBuilder
{
    /// <summary>Appends a path stated in top-left canvas coordinates without allocating a converted path.</summary>
    /// <param name="path">The path in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder AppendCanvasPath(PdfPath path, double pageHeight)
    {
        ArgumentNullException.ThrowIfNull(path);

        var segments = path.Segments;
        var currentX = 0d;
        var currentY = 0d;
        var startX = 0d;
        var startY = 0d;

        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];

            switch (segment)
            {
                case PdfPathSegment.MoveTo move:
                    currentX = move.Point.X;
                    currentY = pageHeight - move.Point.Y;
                    startX = currentX;
                    startY = currentY;
                    WriteCanvasPointOperator("m", currentX, currentY);
                    break;

                case PdfPathSegment.LineTo line:
                    currentX = line.Point.X;
                    currentY = pageHeight - line.Point.Y;
                    WriteCanvasPointOperator("l", currentX, currentY);
                    break;

                case PdfPathSegment.CubicTo cubic:
                    WriteCanvasCubic(
                        cubic.Control1.X,
                        pageHeight - cubic.Control1.Y,
                        cubic.Control2.X,
                        pageHeight - cubic.Control2.Y,
                        cubic.End.X,
                        pageHeight - cubic.End.Y);
                    currentX = cubic.End.X;
                    currentY = pageHeight - cubic.End.Y;
                    break;

                case PdfPathSegment.QuadraticTo quadratic:
                    var endX = quadratic.End.X;
                    var endY = pageHeight - quadratic.End.Y;
                    var controlX = quadratic.Control.X;
                    var controlY = pageHeight - quadratic.Control.Y;
                    var control1X = currentX + (2.0 / 3.0 * (controlX - currentX));
                    var control1Y = currentY + (2.0 / 3.0 * (controlY - currentY));
                    var control2X = endX + (2.0 / 3.0 * (controlX - endX));
                    var control2Y = endY + (2.0 / 3.0 * (controlY - endY));
                    WriteCanvasCubic(control1X, control1Y, control2X, control2Y, endX, endY);
                    currentX = endX;
                    currentY = endY;
                    break;

                case PdfPathSegment.Close:
                    WriteOperator("h");
                    currentX = startX;
                    currentY = startY;
                    break;

                default:
                    throw new ArgumentException(
                        $"The path segment {segment.GetType().Name} is not one the engine writes.",
                        nameof(path));
            }
        }

        if (path.IsClosed && segments[^1] is not PdfPathSegment.Close)
        {
            WriteOperator("h");
        }

        return this;
    }

    /// <summary>Paints a path stated in top-left canvas coordinates without allocating a converted path.</summary>
    /// <param name="path">The path in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The stroke, or <see langword="null"/> for no stroke.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder DrawCanvasPath(PdfPath path, double pageHeight, PdfPaint? fill, PdfStroke? stroke)
    {
        AppendCanvasPath(path, pageHeight);
        PaintCanvasPath(fill, stroke);
        return this;
    }

    /// <summary>Sets a clipping path stated in top-left canvas coordinates.</summary>
    /// <param name="path">The path in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder SetCanvasClip(PdfPath path, double pageHeight, PdfFillRule fillRule)
    {
        GraphicsState.SetCanvasClip(path, pageHeight, fillRule);
        return this;
    }

    /// <summary>Sets a rectangular clipping path stated in top-left canvas coordinates.</summary>
    /// <param name="left">The left edge.</param>
    /// <param name="upper">The upper edge in canvas coordinates.</param>
    /// <param name="right">The right edge.</param>
    /// <param name="lower">The lower edge in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder SetCanvasClipRectangle(
        double left,
        double upper,
        double right,
        double lower,
        double pageHeight,
        PdfFillRule fillRule)
    {
        GraphicsState.SetCanvasClipRectangle(left, upper, right, lower, pageHeight, fillRule);
        return this;
    }

    /// <summary>Appends a rectangle stated in top-left canvas coordinates.</summary>
    /// <param name="left">The left edge.</param>
    /// <param name="upper">The upper edge in canvas coordinates.</param>
    /// <param name="right">The right edge.</param>
    /// <param name="lower">The lower edge in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder AppendCanvasRectangle(
        double left,
        double upper,
        double right,
        double lower,
        double pageHeight)
    {
        WriteCanvasPointOperator("m", left, pageHeight - upper);
        WriteCanvasPointOperator("l", right, pageHeight - upper);
        WriteCanvasPointOperator("l", right, pageHeight - lower);
        WriteCanvasPointOperator("l", left, pageHeight - lower);
        WriteOperator("h");
        return this;
    }

    /// <summary>Draws a straight line stated in top-left canvas coordinates.</summary>
    /// <param name="from">The start point.</param>
    /// <param name="to">The end point.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="stroke">The stroke.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder DrawCanvasLine(PdfPoint from, PdfPoint to, double pageHeight, PdfStroke stroke)
    {
        WriteCanvasPointOperator("m", from.X, pageHeight - from.Y);
        WriteCanvasPointOperator("l", to.X, pageHeight - to.Y);
        GraphicsState.SetStroke(stroke);
        WriteOperator("S");
        return this;
    }

    /// <summary>Draws a rectangle stated in top-left canvas coordinates.</summary>
    /// <param name="rectangle">The rectangle in canvas coordinates.</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The stroke, or <see langword="null"/> for no stroke.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder DrawCanvasRectangle(
        PdfRectangle rectangle,
        double pageHeight,
        PdfPaint? fill,
        PdfStroke? stroke) =>
        DrawCanvasRectangle(rectangle.Left, rectangle.Bottom, rectangle.Right, rectangle.Top, pageHeight, fill, stroke);

    /// <summary>Draws a rectangle stated in top-left canvas coordinates without allocating a rectangle.</summary>
    /// <param name="left">The left edge.</param>
    /// <param name="upper">The upper edge in canvas coordinates (the rectangle's smaller y).</param>
    /// <param name="right">The right edge.</param>
    /// <param name="lower">The lower edge in canvas coordinates (the rectangle's larger y).</param>
    /// <param name="pageHeight">The page height that converts y coordinates to PDF user space.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The stroke, or <see langword="null"/> for no stroke.</param>
    /// <returns>This builder.</returns>
    internal ContentStreamBuilder DrawCanvasRectangle(
        double left,
        double upper,
        double right,
        double lower,
        double pageHeight,
        PdfPaint? fill,
        PdfStroke? stroke)
    {
        AppendCanvasRectangle(left, upper, right, lower, pageHeight);
        PaintCanvasPath(fill, stroke);
        return this;
    }

    private void PaintCanvasPath(PdfPaint? fill, PdfStroke? stroke)
    {
        if (fill is null && stroke is null)
        {
            throw new ArgumentException("A path needs a fill, a stroke, or both before it can be painted.");
        }

        if (fill is not null)
        {
            GraphicsState.SetFill(fill);
        }

        if (stroke is not null)
        {
            GraphicsState.SetStroke(stroke);
        }

        var evenOdd = fill?.FillRule == PdfFillRule.EvenOdd;
        var operatorName = (fill, stroke) switch
        {
            (not null, not null) => evenOdd ? "B*" : "B",
            (not null, null) => evenOdd ? "f*" : "f",
            (null, not null) => "S",
            _ => throw new InvalidOperationException("Unreachable paint combination."),
        };
        WriteOperator(operatorName);
    }

    private void WriteCanvasPointOperator(string operatorName, double x, double y)
    {
        WriteNumber(x);
        WriteByte((byte)' ');
        WriteNumber(y);
        WriteByte((byte)' ');
        WriteOperator(operatorName);
    }

    private void WriteCanvasCubic(
        double control1X,
        double control1Y,
        double control2X,
        double control2Y,
        double endX,
        double endY)
    {
        WriteNumber(control1X);
        WriteByte((byte)' ');
        WriteNumber(control1Y);
        WriteByte((byte)' ');
        WriteNumber(control2X);
        WriteByte((byte)' ');
        WriteNumber(control2Y);
        WriteByte((byte)' ');
        WriteNumber(endX);
        WriteByte((byte)' ');
        WriteNumber(endY);
        WriteByte((byte)' ');
        WriteOperator("c");
    }
}
