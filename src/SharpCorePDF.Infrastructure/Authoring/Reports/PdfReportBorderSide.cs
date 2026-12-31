using System.Collections.ObjectModel;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One edge of a report border: its width, colour, line style and opacity.</summary>
/// <remarks>
/// The default value and <see cref="None"/> paint nothing. A painted edge needs a finite width greater
/// than zero, a defined line style and an opacity from zero to one. Dash patterns scale with the width:
/// <see cref="PdfReportBorderStyle.Dashed"/> is three widths on and two off, and
/// <see cref="PdfReportBorderStyle.Dotted"/> is one width on and two off.
/// </remarks>
public readonly record struct PdfReportBorderSide
{
    /// <summary>Gets an edge that is not painted.</summary>
    public static PdfReportBorderSide None => default;

    /// <summary>Gets the line style of the edge.</summary>
    public PdfReportBorderStyle Style { get; }

    /// <summary>Gets the width of the edge in points; zero for <see cref="None"/>.</summary>
    public double Width { get; }

    /// <summary>Gets the colour of the edge; black for <see cref="None"/>.</summary>
    public PdfColor Color { get; }

    /// <summary>Gets the opacity from zero to one; zero for <see cref="None"/>.</summary>
    public double Opacity { get; }

    /// <summary>Gets a value indicating whether the edge is not painted.</summary>
    public bool IsNone => Style == PdfReportBorderStyle.None;

    /// <summary>Creates a painted border edge.</summary>
    /// <param name="width">The width in points; finite and greater than zero.</param>
    /// <param name="color">The colour of the edge.</param>
    /// <param name="style">The line style; must not be <see cref="PdfReportBorderStyle.None"/>.</param>
    /// <param name="opacity">The opacity from zero to one.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="width"/> is not finite or not greater than zero, <paramref name="style"/> is not a
    /// defined painted style, or <paramref name="opacity"/> is not finite or is outside zero to one.
    /// </exception>
    public PdfReportBorderSide(
        double width,
        PdfColor color,
        PdfReportBorderStyle style = PdfReportBorderStyle.Solid,
        double opacity = 1d)
    {
        Validate(width, style, opacity);
        Style = style;
        Width = width;
        Color = color;
        Opacity = opacity;
    }

    /// <summary>Creates a solid edge.</summary>
    /// <param name="width">The width in points; finite and greater than zero.</param>
    /// <param name="color">The colour of the edge.</param>
    /// <param name="opacity">The opacity from zero to one.</param>
    /// <returns>The solid edge.</returns>
    public static PdfReportBorderSide Solid(double width, PdfColor color, double opacity = 1d) =>
        new(width, color, PdfReportBorderStyle.Solid, opacity);

    /// <summary>Creates a dashed edge.</summary>
    /// <param name="width">The width in points; finite and greater than zero.</param>
    /// <param name="color">The colour of the edge.</param>
    /// <param name="opacity">The opacity from zero to one.</param>
    /// <returns>The dashed edge.</returns>
    public static PdfReportBorderSide Dashed(double width, PdfColor color, double opacity = 1d) =>
        new(width, color, PdfReportBorderStyle.Dashed, opacity);

    /// <summary>Creates a dotted edge.</summary>
    /// <param name="width">The width in points; finite and greater than zero.</param>
    /// <param name="color">The colour of the edge.</param>
    /// <param name="opacity">The opacity from zero to one.</param>
    /// <returns>The dotted edge.</returns>
    public static PdfReportBorderSide Dotted(double width, PdfColor color, double opacity = 1d) =>
        new(width, color, PdfReportBorderStyle.Dotted, opacity);

    /// <summary>Creates the stroke that paints this edge.</summary>
    /// <returns>The stroke, or <see langword="null"/> when the edge is <see cref="None"/>.</returns>
    public PdfStroke? ToStroke()
    {
        if (IsNone)
        {
            return null;
        }

        double[]? dash = Style switch
        {
            PdfReportBorderStyle.Dashed => [3d * Width, 2d * Width],
            PdfReportBorderStyle.Dotted => [Width, 2d * Width],
            _ => null,
        };

        return new PdfStroke(new PdfPaint(Color, Opacity), Width, dashArray: dash);
    }

    /// <summary>
    /// Resolves two edges that meet on the same table cell boundary with the deterministic border
    /// collapse rule.
    /// </summary>
    /// <param name="first">The first edge, normally the earlier cell's edge.</param>
    /// <param name="second">The second edge, normally the later cell's edge.</param>
    /// <returns>The edge that wins.</returns>
    /// <remarks>
    /// <para><see cref="None"/> loses to a painted edge. A wider edge wins.</para>
    /// <para>
    /// When two painted edges have the same width, the style precedence is
    /// <see cref="PdfReportBorderStyle.Solid"/> over <see cref="PdfReportBorderStyle.Dashed"/> over
    /// <see cref="PdfReportBorderStyle.Dotted"/>. When width and style are equal, <paramref name="first"/>
    /// wins, so the earlier edge in paint order is kept.
    /// </para>
    /// </remarks>
    public static PdfReportBorderSide Collapse(PdfReportBorderSide first, PdfReportBorderSide second)
    {
        if (first.IsNone)
        {
            return second;
        }

        if (second.IsNone)
        {
            return first;
        }

        if (first.Width > second.Width)
        {
            return first;
        }

        if (second.Width > first.Width)
        {
            return second;
        }

        var firstRank = StyleRank(first.Style);
        var secondRank = StyleRank(second.Style);

        return firstRank >= secondRank ? first : second;
    }

    private static void Validate(double width, PdfReportBorderStyle style, double opacity)
    {
        if (!double.IsFinite(width) || width <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A border width must be finite and greater than zero.");
        }

        if (style == PdfReportBorderStyle.None)
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "A painted border edge cannot have the None style; use PdfReportBorderSide.None.");
        }

        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "The border style is not one the report layout defines.");
        }

        if (!double.IsFinite(opacity) || opacity is < 0d or > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(opacity), opacity, "A border opacity must be finite and between zero and one.");
        }
    }

    private static int StyleRank(PdfReportBorderStyle style) => style switch
    {
        PdfReportBorderStyle.Solid => 3,
        PdfReportBorderStyle.Dashed => 2,
        PdfReportBorderStyle.Dotted => 1,
        _ => 0,
    };
}

/// <summary>The four edges of a report box or table cell.</summary>
public readonly record struct PdfReportBorder
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportBorder"/> struct.</summary>
    /// <param name="top">The top edge.</param>
    /// <param name="right">The right edge.</param>
    /// <param name="bottom">The bottom edge.</param>
    /// <param name="left">The left edge.</param>
    public PdfReportBorder(
        PdfReportBorderSide top,
        PdfReportBorderSide right,
        PdfReportBorderSide bottom,
        PdfReportBorderSide left)
    {
        Top = top;
        Right = right;
        Bottom = bottom;
        Left = left;
    }

    /// <summary>Gets a border with no painted edge.</summary>
    public static PdfReportBorder None => default;

    /// <summary>Gets the deterministic edge painting order: top, right, bottom, left.</summary>
    public static IReadOnlyList<PdfReportBorderEdge> PaintingOrder { get; } =
        new ReadOnlyCollection<PdfReportBorderEdge>(
            [
                PdfReportBorderEdge.Top,
                PdfReportBorderEdge.Right,
                PdfReportBorderEdge.Bottom,
                PdfReportBorderEdge.Left,
            ]);

    /// <summary>Gets the top edge.</summary>
    public PdfReportBorderSide Top { get; }

    /// <summary>Gets the right edge.</summary>
    public PdfReportBorderSide Right { get; }

    /// <summary>Gets the bottom edge.</summary>
    public PdfReportBorderSide Bottom { get; }

    /// <summary>Gets the left edge.</summary>
    public PdfReportBorderSide Left { get; }

    /// <summary>Gets a value indicating whether no edge is painted.</summary>
    public bool IsNone => Top.IsNone && Right.IsNone && Bottom.IsNone && Left.IsNone;

    /// <summary>Creates a border with the same edge on all four sides.</summary>
    /// <param name="side">The edge to repeat.</param>
    /// <returns>The border.</returns>
    public static PdfReportBorder All(PdfReportBorderSide side) => new(side, side, side, side);

    /// <summary>Creates a uniform painted border on all four sides.</summary>
    /// <param name="width">The width in points; finite and greater than zero.</param>
    /// <param name="color">The colour of the border.</param>
    /// <param name="style">The line style.</param>
    /// <param name="opacity">The opacity from zero to one.</param>
    /// <returns>The border.</returns>
    public static PdfReportBorder Uniform(
        double width,
        PdfColor color,
        PdfReportBorderStyle style = PdfReportBorderStyle.Solid,
        double opacity = 1d) =>
        All(new PdfReportBorderSide(width, color, style, opacity));

    /// <summary>Gets one edge by its position.</summary>
    /// <param name="edge">The edge to read.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="edge"/> is not defined.</exception>
    public PdfReportBorderSide Get(PdfReportBorderEdge edge) => edge switch
    {
        PdfReportBorderEdge.Top => Top,
        PdfReportBorderEdge.Right => Right,
        PdfReportBorderEdge.Bottom => Bottom,
        PdfReportBorderEdge.Left => Left,
        _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, "The border edge is not one the report layout defines."),
    };

    /// <summary>Collapses two borders edge by edge using <see cref="PdfReportBorderSide.Collapse"/>.</summary>
    /// <param name="first">The first border.</param>
    /// <param name="second">The second border.</param>
    /// <returns>The collapsed border.</returns>
    public static PdfReportBorder Collapse(PdfReportBorder first, PdfReportBorder second) =>
        new(
            PdfReportBorderSide.Collapse(first.Top, second.Top),
            PdfReportBorderSide.Collapse(first.Right, second.Right),
            PdfReportBorderSide.Collapse(first.Bottom, second.Bottom),
            PdfReportBorderSide.Collapse(first.Left, second.Left));
}
