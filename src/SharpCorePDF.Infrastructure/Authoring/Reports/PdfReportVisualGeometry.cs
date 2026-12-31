using System.Globalization;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Geometry and measurement helpers shared by the visual table planner and painter.</summary>
internal static class PdfReportVisualGeometry
{
    private const double Kappa = 0.5522847498307936d;

    /// <summary>Builds a rectangle path in authoring top-left coordinates.</summary>
    /// <param name="left">The left edge.</param>
    /// <param name="top">The visual top edge (the rectangle's <c>Bottom</c>).</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <returns>The closed path.</returns>
    public static PdfPath RectanglePath(double left, double top, double width, double height)
    {
        var bottom = top + height;
        var right = left + width;
        return new PdfPath(
            [
                new PdfPathSegment.MoveTo(new PdfPoint(left, top)),
                new PdfPathSegment.LineTo(new PdfPoint(right, top)),
                new PdfPathSegment.LineTo(new PdfPoint(right, bottom)),
                new PdfPathSegment.LineTo(new PdfPoint(left, bottom)),
            ],
            isClosed: true);
    }

    /// <summary>Builds a rounded rectangle path with fitted corner radii.</summary>
    /// <param name="left">The left edge.</param>
    /// <param name="top">The visual top edge.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="cornerRadius">The requested corner radii.</param>
    /// <returns>The closed path; a square rectangle path when every radius is zero.</returns>
    public static PdfPath RoundedRectanglePath(
        double left,
        double top,
        double width,
        double height,
        PdfReportCornerRadius cornerRadius)
    {
        if (cornerRadius.IsZero || width <= 0d || height <= 0d)
        {
            return RectanglePath(left, top, width, height);
        }

        var fit = cornerRadius.Fit(width, height);
        var right = left + width;
        var bottom = top + height;
        var segments = new List<PdfPathSegment>
        {
            new PdfPathSegment.MoveTo(new PdfPoint(left + fit.TopLeft, top)),
            new PdfPathSegment.LineTo(new PdfPoint(right - fit.TopRight, top)),
        };

        if (fit.TopRight > 0d)
        {
            var r = fit.TopRight;
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(right - r + (r * Kappa), top),
                new PdfPoint(right, top + r - (r * Kappa)),
                new PdfPoint(right, top + r)));
        }

        segments.Add(new PdfPathSegment.LineTo(new PdfPoint(right, bottom - fit.BottomRight)));

        if (fit.BottomRight > 0d)
        {
            var r = fit.BottomRight;
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(right, bottom - r + (r * Kappa)),
                new PdfPoint(right - r + (r * Kappa), bottom),
                new PdfPoint(right - r, bottom)));
        }

        segments.Add(new PdfPathSegment.LineTo(new PdfPoint(left + fit.BottomLeft, bottom)));

        if (fit.BottomLeft > 0d)
        {
            var r = fit.BottomLeft;
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(left + r - (r * Kappa), bottom),
                new PdfPoint(left, bottom - r + (r * Kappa)),
                new PdfPoint(left, bottom - r)));
        }

        segments.Add(new PdfPathSegment.LineTo(new PdfPoint(left, top + fit.TopLeft)));

        if (fit.TopLeft > 0d)
        {
            var r = fit.TopLeft;
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(left, top + r - (r * Kappa)),
                new PdfPoint(left + r - (r * Kappa), top),
                new PdfPoint(left + r, top)));
        }

        return new PdfPath(segments, isClosed: true);
    }

    /// <summary>Measures the widest line of a text as the writer draws it, without wrapping.</summary>
    /// <param name="text">The cell text.</param>
    /// <param name="style">The resolved text style.</param>
    /// <returns>The widest line in points.</returns>
    public static double MeasureIntrinsicText(string text, PdfTextStyle style)
    {
        var widest = 0d;
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');

        foreach (var rawLine in normalized.Split('\n'))
        {
            var words = rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (words.Length == 0)
            {
                continue;
            }

            var line = string.Join(' ', words);
            var measured = style.Typeface.Measure(
                line,
                style.FontSize,
                style.CharacterSpacing,
                style.WordSpacing) * style.HorizontalScale / 100d;

            if (measured > widest)
            {
                widest = measured;
            }
        }

        return widest;
    }

    /// <summary>Gets the line height used by a visual report text layout.</summary>
    /// <param name="style">The resolved text style.</param>
    /// <returns>The line height in points.</returns>
    public static double LineHeight(PdfTextStyle style) =>
        style.Leading > 0d ? style.Leading : style.Typeface.Metrics.LineHeight(style.FontSize);

    /// <summary>Gets the ascent used to place a baseline below the top of a line.</summary>
    /// <param name="style">The resolved text style.</param>
    /// <returns>The ascent in points.</returns>
    public static double Ascent(PdfTextStyle style) =>
        style.Typeface.Metrics.Ascent * style.FontSize / style.Typeface.Metrics.UnitsPerEm;

    /// <summary>Gets the descent below a baseline for a resolved text style.</summary>
    /// <param name="style">The resolved text style.</param>
    /// <returns>The descent distance in points.</returns>
    public static double Descent(PdfTextStyle style) =>
        style.Typeface.Metrics.Descent * style.FontSize / style.Typeface.Metrics.UnitsPerEm;

    /// <summary>Formats a length for deterministic diagnostics.</summary>
    /// <param name="value">The length.</param>
    /// <returns>The invariant formatted length.</returns>
    public static string Format(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
