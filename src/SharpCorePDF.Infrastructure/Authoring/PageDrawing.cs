using SharpCorePDF.Domain.ValueObjects;
using PdfAffine = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// Shared validation and geometry for the canvas and the streaming page drawing surfaces.
/// </summary>
internal static class PageDrawing
{
    private const double EllipseControl = 0.5522847498307936;

    /// <summary>Refuses a path that would be constructed but never painted.</summary>
    /// <param name="fill">The fill, or null.</param>
    /// <param name="stroke">The stroke, or null.</param>
    /// <exception cref="ArgumentException">Neither a fill nor a stroke is supplied.</exception>
    public static void EnsurePaint(PdfPaint? fill, PdfStroke? stroke)
    {
        if (fill is null && stroke is null)
        {
            throw new ArgumentException("A path needs a fill, a stroke, or both before it can be drawn.");
        }
    }

    /// <summary>Checks that a position can be written to the page.</summary>
    /// <param name="x">The x coordinate.</param>
    /// <param name="y">The y coordinate.</param>
    /// <param name="xName">The parameter name of the x coordinate.</param>
    /// <param name="yName">The parameter name of the y coordinate.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not a finite number.</exception>
    public static void ValidatePosition(double x, double y, string xName, string yName)
    {
        if (!double.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(xName, x, "The x coordinate must be a finite number.");
        }

        if (!double.IsFinite(y))
        {
            throw new ArgumentOutOfRangeException(yName, y, "The y coordinate must be a finite number.");
        }
    }

    /// <summary>Validates the size an image is drawn at.</summary>
    /// <param name="width">The width in points.</param>
    /// <param name="height">The height in points.</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is not a finite number greater than zero.</exception>
    public static void ValidateSize(double width, double height)
    {
        if (!double.IsFinite(width) || width <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "The image width must be a finite number greater than zero.");
        }

        if (!double.IsFinite(height) || height <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "The image height must be a finite number greater than zero.");
        }
    }

    /// <summary>Validates the arguments of one text line.</summary>
    /// <param name="text">The text to draw.</param>
    /// <param name="x">The x coordinate of the baseline start.</param>
    /// <param name="y">The y coordinate of the baseline.</param>
    /// <param name="fontSize">The font size in points.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or the font size is not a finite number, or the font size is not positive.</exception>
    /// <exception cref="ArgumentException">The text contains a line break.</exception>
    public static void ValidateText(ReadOnlySpan<char> text, double x, double y, double fontSize)
    {
        ValidatePosition(x, y, nameof(x), nameof(y));

        if (!double.IsFinite(fontSize) || fontSize <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "The font size must be a finite number greater than zero.");
        }

        if (text.Contains('\n') || text.Contains('\r'))
        {
            throw new ArgumentException(
                "A text operation draws one line. Draw every line with its own call, at its own y coordinate.",
                nameof(text));
        }
    }

    /// <summary>Builds a straight line path in canvas coordinates.</summary>
    /// <param name="from">The start point.</param>
    /// <param name="to">The end point.</param>
    /// <returns>The path.</returns>
    public static PdfPath LinePath(PdfPoint from, PdfPoint to) =>
        new([new PdfPathSegment.MoveTo(from), new PdfPathSegment.LineTo(to)]);

    /// <summary>Builds a closed rectangle path in canvas coordinates.</summary>
    /// <param name="rectangle">The rectangle.</param>
    /// <returns>The path.</returns>
    public static PdfPath RectanglePath(PdfRectangle rectangle) =>
        new(
            [
                new PdfPathSegment.MoveTo(new PdfPoint(rectangle.Left, rectangle.Bottom)),
                new PdfPathSegment.LineTo(new PdfPoint(rectangle.Right, rectangle.Bottom)),
                new PdfPathSegment.LineTo(new PdfPoint(rectangle.Right, rectangle.Top)),
                new PdfPathSegment.LineTo(new PdfPoint(rectangle.Left, rectangle.Top)),
            ],
            isClosed: true);

    /// <summary>Builds the four cubic curves that fill an ellipse.</summary>
    /// <param name="bounds">The box the ellipse fills.</param>
    /// <returns>The path.</returns>
    public static PdfPath EllipsePath(PdfRectangle bounds)
    {
        var centerX = bounds.Left + (bounds.Width / 2.0);
        var centerY = bounds.Bottom + (bounds.Height / 2.0);
        var radiusX = bounds.Width / 2.0;
        var radiusY = bounds.Height / 2.0;
        var controlX = radiusX * EllipseControl;
        var controlY = radiusY * EllipseControl;

        return new PdfPath(
            [
                new PdfPathSegment.MoveTo(new PdfPoint(centerX + radiusX, centerY)),
                new PdfPathSegment.CubicTo(
                    new PdfPoint(centerX + radiusX, centerY + controlY),
                    new PdfPoint(centerX + controlX, centerY + radiusY),
                    new PdfPoint(centerX, centerY + radiusY)),
                new PdfPathSegment.CubicTo(
                    new PdfPoint(centerX - controlX, centerY + radiusY),
                    new PdfPoint(centerX - radiusX, centerY + controlY),
                    new PdfPoint(centerX - radiusX, centerY)),
                new PdfPathSegment.CubicTo(
                    new PdfPoint(centerX - radiusX, centerY - controlY),
                    new PdfPoint(centerX - controlX, centerY - radiusY),
                    new PdfPoint(centerX, centerY - radiusY)),
                new PdfPathSegment.CubicTo(
                    new PdfPoint(centerX + controlX, centerY - radiusY),
                    new PdfPoint(centerX + radiusX, centerY - controlY),
                    new PdfPoint(centerX + radiusX, centerY)),
            ],
            isClosed: true);
    }

    /// <summary>Converts a path from top-left canvas coordinates to PDF user space.</summary>
    /// <param name="path">The path.</param>
    /// <param name="height">The height of the page.</param>
    /// <returns>The path in PDF user space.</returns>
    public static PdfPath ToPdfPath(PdfPath path, double height)
    {
        var segments = new PdfPathSegment[path.Segments.Count];

        for (var index = 0; index < segments.Length; index++)
        {
            segments[index] = path.Segments[index] switch
            {
                PdfPathSegment.MoveTo move => new PdfPathSegment.MoveTo(ToPdfPoint(move.Point, height)),
                PdfPathSegment.LineTo line => new PdfPathSegment.LineTo(ToPdfPoint(line.Point, height)),
                PdfPathSegment.CubicTo cubic => new PdfPathSegment.CubicTo(
                    ToPdfPoint(cubic.Control1, height),
                    ToPdfPoint(cubic.Control2, height),
                    ToPdfPoint(cubic.End, height)),
                PdfPathSegment.QuadraticTo quadratic => new PdfPathSegment.QuadraticTo(
                    ToPdfPoint(quadratic.Control, height),
                    ToPdfPoint(quadratic.End, height)),
                PdfPathSegment.Close close => close,
                var unknown => throw new ArgumentException(
                    $"The path segment {unknown.GetType().Name} is not one the engine writes.",
                    nameof(path)),
            };
        }

        return new PdfPath(segments, path.IsClosed);
    }

    /// <summary>Converts a point from top-left canvas coordinates to PDF user space.</summary>
    /// <param name="point">The point.</param>
    /// <param name="height">The height of the page.</param>
    /// <returns>The point in PDF user space.</returns>
    private static PdfPoint ToPdfPoint(PdfPoint point, double height) => new(point.X, height - point.Y);

    /// <summary>
    /// Converts a transform stated in top-left coordinates to the equivalent transform in PDF user space.
    /// </summary>
    /// <param name="matrix">The transform.</param>
    /// <param name="height">The height of the page.</param>
    /// <returns>The transform to concatenate with <c>cm</c>.</returns>
    public static PdfAffine ToPdfMatrix(PdfAffine matrix, double height) =>
        new(
            matrix.A,
            -matrix.B,
            -matrix.C,
            matrix.D,
            (matrix.C * height) + matrix.E,
            height - (matrix.D * height) - matrix.F);
}
