using System.Buffers;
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
        var remaining = text.AsSpan();
        var start = 0;

        while (true)
        {
            var end = start;

            while (end < remaining.Length && remaining[end] is not ('\r' or '\n'))
            {
                end++;
            }

            var measured = MeasureIntrinsicLine(remaining[start..end], style);

            if (measured > widest)
            {
                widest = measured;
            }

            if (end >= remaining.Length)
            {
                break;
            }

            start = end + (remaining[end] == '\r' && end + 1 < remaining.Length && remaining[end + 1] == '\n' ? 2 : 1);
        }

        return widest;
    }

    private static double MeasureIntrinsicLine(ReadOnlySpan<char> rawLine, PdfTextStyle style)
    {
        if (rawLine.IsEmpty)
        {
            return 0d;
        }

        if (rawLine.Length <= 256)
        {
            Span<char> buffer = stackalloc char[256];
            var length = CollapseIntrinsicLine(rawLine, buffer);
            return MeasureNormalizedLine(buffer[..length], style);
        }

        var rented = ArrayPool<char>.Shared.Rent(rawLine.Length);

        try
        {
            var length = CollapseIntrinsicLine(rawLine, rented);
            return MeasureNormalizedLine(rented.AsSpan(0, length), style);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented);
        }
    }

    private static int CollapseIntrinsicLine(ReadOnlySpan<char> rawLine, Span<char> destination)
    {
        var write = 0;
        var hasWord = false;
        var pendingSpace = false;

        for (var index = 0; index < rawLine.Length; index++)
        {
            var character = rawLine[index];

            if (character == ' ')
            {
                pendingSpace = hasWord;
                continue;
            }

            if (pendingSpace)
            {
                destination[write++] = ' ';
                pendingSpace = false;
            }

            destination[write++] = character;
            hasWord = true;
        }

        return write;
    }

    private static double MeasureNormalizedLine(ReadOnlySpan<char> line, PdfTextStyle style)
    {
        if (line.IsEmpty)
        {
            return 0d;
        }

        return style.Typeface.Measure(
            line,
            style.FontSize,
            style.CharacterSpacing,
            style.WordSpacing) * style.HorizontalScale / 100d;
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
