using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Tests of the immutable report visual style primitives and theme inheritance tokens.</summary>
public sealed class PdfReportStyleTests
{
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
    private static readonly PdfColor Ink = PdfColor.FromRgb(0x1F, 0x3A, 0x5F);
    private static readonly PdfColor Paper = PdfColor.FromRgb(0xFA, 0xFB, 0xFC);

    private static PdfTextStyle BaseText(double size = 10) => new(Helvetica, size, leading: 14);

    private static PdfReportTextStyle TextStyle(double size = 10) => new(BaseText(size));

    /// <summary>Fills default to none, carry colour and opacity and convert to a paint.</summary>
    [Fact]
    public void Fills_have_explicit_none_and_solid_values()
    {
        var none = PdfReportFill.None;
        var solid = PdfReportFill.Solid(Ink, 0.25);

        Assert.True(none.IsNone);
        Assert.Null(none.ToPaint());
        Assert.Equal("none", none.ToString());
        Assert.False(solid.IsNone);
        Assert.Equal(Ink, solid.Color);
        Assert.Equal(0.25, solid.Opacity);
        Assert.Equal(solid, PdfReportFill.Solid(Ink, 0.25));
        Assert.NotEqual(solid, PdfReportFill.Solid(Paper, 0.25));
        var paint = Assert.IsType<PdfPaint>(solid.ToPaint());
        Assert.Equal(Ink, paint.Color);
        Assert.Equal(0.25, paint.Alpha);
        Assert.Equal("none", PdfReportFill.None.ToString());
        Assert.Contains("#", solid.ToString(), StringComparison.Ordinal);

        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportFill.Solid(Ink, -0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportFill.Solid(Ink, 1.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportFill.Solid(Ink, double.NaN));
    }

    /// <summary>Border edges validate their width, style, opacity and dash conversion.</summary>
    [Fact]
    public void Border_edges_validate_and_convert_to_strokes()
    {
        var none = PdfReportBorderSide.None;
        Assert.True(none.IsNone);
        Assert.Null(none.ToStroke());

        var solid = PdfReportBorderSide.Solid(1.5, Ink);
        Assert.False(solid.IsNone);
        Assert.Equal(PdfReportBorderStyle.Solid, solid.Style);
        Assert.Equal(1.5, solid.Width);
        Assert.Equal(Ink, solid.Color);
        Assert.Equal(1d, solid.Opacity);
        var solidStroke = Assert.IsType<PdfStroke>(solid.ToStroke());
        Assert.Equal(1.5, solidStroke.Width);
        Assert.Empty(solidStroke.DashArray);

        var dashed = PdfReportBorderSide.Dashed(2, Ink, 0.5);
        var dashedStroke = Assert.IsType<PdfStroke>(dashed.ToStroke());
        Assert.Equal([6d, 4d], dashedStroke.DashArray);
        Assert.Equal(0.5, dashedStroke.Paint.Alpha);

        var dotted = PdfReportBorderSide.Dotted(2, Ink);
        var dottedStroke = Assert.IsType<PdfStroke>(dotted.ToStroke());
        Assert.Equal([2d, 4d], dottedStroke.DashArray);

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(0, Ink));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(-1, Ink));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(double.NaN, Ink));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(double.PositiveInfinity, Ink));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(1, Ink, PdfReportBorderStyle.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(1, Ink, (PdfReportBorderStyle)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(1, Ink, opacity: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(1, Ink, opacity: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportBorderSide(1, Ink, opacity: 2));
    }

    /// <summary>Border collapse is deterministic: painted beats none, wider beats narrower, solid beats dashed beats dotted, first wins ties.</summary>
    [Fact]
    public void Border_collapse_follows_the_documented_order()
    {
        var thin = PdfReportBorderSide.Solid(1, Ink);
        var thick = PdfReportBorderSide.Solid(3, Paper);
        var dashed = PdfReportBorderSide.Dashed(2, Ink);
        var dotted = PdfReportBorderSide.Dotted(2, Ink);

        Assert.Equal(thin, PdfReportBorderSide.Collapse(PdfReportBorderSide.None, thin));
        Assert.Equal(thin, PdfReportBorderSide.Collapse(thin, PdfReportBorderSide.None));
        Assert.Equal(PdfReportBorderSide.None, PdfReportBorderSide.Collapse(PdfReportBorderSide.None, PdfReportBorderSide.None));
        Assert.Equal(thick, PdfReportBorderSide.Collapse(thin, thick));
        Assert.Equal(thick, PdfReportBorderSide.Collapse(thick, thin));
        Assert.Equal(dashed, PdfReportBorderSide.Collapse(dashed, dotted));
        Assert.Equal(dashed, PdfReportBorderSide.Collapse(dotted, dashed));
        Assert.Equal(thick, PdfReportBorderSide.Collapse(PdfReportBorderSide.Solid(3, Paper), thick));
        var solid = PdfReportBorderSide.Solid(2, Ink);
        Assert.Equal(solid, PdfReportBorderSide.Collapse(dashed, solid));
        Assert.Equal(thick, PdfReportBorderSide.Solid(3, Paper));
    }

    /// <summary>A border exposes its four edges in the fixed painting order and collapses edge by edge.</summary>
    [Fact]
    public void Borders_expose_edges_in_the_deterministic_paint_order()
    {
        Assert.Equal(
            [PdfReportBorderEdge.Top, PdfReportBorderEdge.Right, PdfReportBorderEdge.Bottom, PdfReportBorderEdge.Left],
            PdfReportBorder.PaintingOrder);

        var top = PdfReportBorderSide.Solid(1, Ink);
        var right = PdfReportBorderSide.Dashed(2, Paper);
        var bottom = PdfReportBorderSide.Dotted(3, Ink);
        var left = PdfReportBorderSide.Solid(4, Paper);
        var border = new PdfReportBorder(top, right, bottom, left);

        Assert.False(border.IsNone);
        Assert.Equal(top, border.Top);
        Assert.Equal(right, border.Right);
        Assert.Equal(bottom, border.Bottom);
        Assert.Equal(left, border.Left);
        Assert.Equal(top, border.Get(PdfReportBorderEdge.Top));
        Assert.Equal(right, border.Get(PdfReportBorderEdge.Right));
        Assert.Equal(bottom, border.Get(PdfReportBorderEdge.Bottom));
        Assert.Equal(left, border.Get(PdfReportBorderEdge.Left));
        Assert.Throws<ArgumentOutOfRangeException>(() => border.Get((PdfReportBorderEdge)99));

        var uniform = PdfReportBorder.Uniform(2, Ink);
        Assert.Equal(uniform, PdfReportBorder.All(PdfReportBorderSide.Solid(2, Ink)));
        Assert.Equal(uniform.Top, uniform.Right);
        Assert.True(PdfReportBorder.None.IsNone);
        Assert.True(PdfReportBorder.Uniform(1.5, Ink).Left.IsNone == false);

        var collapsed = PdfReportBorder.Collapse(
            new PdfReportBorder(PdfReportBorderSide.None, PdfReportBorderSide.Solid(1, Ink), PdfReportBorderSide.None, PdfReportBorderSide.Solid(4, Ink)),
            new PdfReportBorder(PdfReportBorderSide.Solid(2, Paper), PdfReportBorderSide.Solid(3, Paper), PdfReportBorderSide.None, PdfReportBorderSide.Solid(1, Paper)));
        Assert.Equal(PdfReportBorderSide.Solid(2, Paper), collapsed.Top);
        Assert.Equal(PdfReportBorderSide.Solid(3, Paper), collapsed.Right);
        Assert.True(collapsed.Bottom.IsNone);
        Assert.Equal(PdfReportBorderSide.Solid(4, Ink), collapsed.Left);
    }

    /// <summary>Thickness supports per-side, uniform and symmetric values and refuses negative lengths.</summary>
    [Fact]
    public void Thickness_validates_and_sums_its_sides()
    {
        var zero = PdfReportThickness.Zero;
        Assert.True(zero.IsZero);
        Assert.Equal(0d, zero.Horizontal);
        Assert.Equal(0d, zero.Vertical);

        var thickness = new PdfReportThickness(1, 2, 3, 4);
        Assert.Equal((1d, 2d, 3d, 4d), (thickness.Top, thickness.Right, thickness.Bottom, thickness.Left));
        Assert.Equal(6d, thickness.Horizontal);
        Assert.Equal(4d, thickness.Vertical);
        Assert.False(thickness.IsZero);
        Assert.Equal(new PdfReportThickness(5, 5, 5, 5), PdfReportThickness.Uniform(5));
        Assert.Equal(new PdfReportThickness(7, 3, 7, 3), PdfReportThickness.Symmetric(3, 7));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportThickness(-1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportThickness(0, double.NaN, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportThickness(0, 0, double.PositiveInfinity, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfReportThickness.Uniform(-1));
    }

    /// <summary>Corner radii validate, fit inside a box, and quantise to a deterministic step.</summary>
    [Fact]
    public void Corner_radius_validates_fits_and_quantises()
    {
        Assert.True(PdfReportCornerRadius.Zero.IsZero);
        var radius = new PdfReportCornerRadius(1, 2, 3, 4);
        Assert.Equal((1d, 2d, 3d, 4d), (radius.TopLeft, radius.TopRight, radius.BottomRight, radius.BottomLeft));
        Assert.False(radius.IsZero);
        Assert.Equal(new PdfReportCornerRadius(6, 6, 6, 6), PdfReportCornerRadius.Uniform(6));

        var fitted = new PdfReportCornerRadius(10, 20, 30, 40).Fit(100, 20);
        Assert.Equal(new PdfReportCornerRadius(10, 10, 10, 10), fitted);
        Assert.Equal(radius, radius.Fit(100, 100));

        var rounded = new PdfReportCornerRadius(2.4, 2.5, 2.6, 0.1).Quantize(0.5);
        Assert.Equal(new PdfReportCornerRadius(2.5, 2.5, 2.5, 0), rounded);

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportCornerRadius(-1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportCornerRadius(0, double.NaN, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => radius.Fit(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => radius.Fit(10, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => radius.Quantize(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => radius.Quantize(double.NaN));
    }

    /// <summary>Extended text styles inherit the base face and size and carry colour, background, decoration and alignment.</summary>
    [Fact]
    public void Text_styles_extend_the_base_style_and_are_immutable_values()
    {
        var baseStyle = new PdfTextStyle(Helvetica, 12, Paper, leading: 16, characterSpacing: 0.5, wordSpacing: 1, horizontalScale: 90, rise: 2);
        var style = new PdfReportTextStyle(
            baseStyle,
            foregroundColor: Ink,
            background: PdfReportFill.Solid(Paper, 0.5),
            underline: true,
            strikeThrough: true,
            horizontalAlignment: PdfTextAlignment.Center,
            verticalAlignment: PdfReportVerticalAlignment.Center);

        Assert.Equal(baseStyle, style.TextStyle);
        Assert.Equal(Ink, style.ForegroundColor);
        Assert.Equal(PdfReportFill.Solid(Paper, 0.5), style.Background);
        Assert.True(style.Underline);
        Assert.True(style.StrikeThrough);
        Assert.Equal(PdfTextAlignment.Center, style.HorizontalAlignment);
        Assert.Equal(PdfReportVerticalAlignment.Center, style.VerticalAlignment);
        Assert.Equal(style, new PdfReportTextStyle(baseStyle, Ink, PdfReportFill.Solid(Paper, 0.5), true, true, PdfTextAlignment.Center, PdfReportVerticalAlignment.Center));

        var resolved = style.ResolveTextStyle();
        Assert.Equal(Ink, resolved.Color);
        Assert.Equal(12, resolved.FontSize);
        Assert.Equal(16, resolved.Leading);
        Assert.Equal(0.5, resolved.CharacterSpacing);
        Assert.Equal(1, resolved.WordSpacing);
        Assert.Equal(90, resolved.HorizontalScale);
        Assert.Equal(2, resolved.Rise);

        var defaults = new PdfReportTextStyle(baseStyle);
        Assert.Equal(Paper, defaults.ForegroundColor);
        Assert.True(defaults.Background.IsNone);
        Assert.False(defaults.Underline);
        Assert.False(defaults.StrikeThrough);
        Assert.Equal(PdfTextAlignment.Left, defaults.HorizontalAlignment);
        Assert.Equal(PdfReportVerticalAlignment.Top, defaults.VerticalAlignment);

        var changed = defaults.WithForeground(Ink).WithBackground(PdfReportFill.Solid(Paper, 0.5)).WithDecoration(true, true);
        Assert.Equal(Ink, changed.ForegroundColor);
        Assert.Equal(PdfReportFill.Solid(Paper, 0.5), changed.Background);
        Assert.True(changed.Underline && changed.StrikeThrough);
        Assert.Equal(Paper, defaults.ForegroundColor);
        Assert.True(defaults.Background.IsNone);

        Assert.Throws<ArgumentNullException>(() => new PdfReportTextStyle(null!));
        Assert.Throws<ArgumentNullException>(() => defaults.WithBackground(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTextStyle(baseStyle, horizontalAlignment: (PdfTextAlignment)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportTextStyle(baseStyle, verticalAlignment: (PdfReportVerticalAlignment)99));
    }

    /// <summary>Image style converts pixels through DPI and fits natural, contain, cover and stretch with alignment.</summary>
    [Fact]
    public void Image_style_computes_fit_alignment_and_maximum_dimensions()
    {
        var defaults = PdfReportImageStyle.Default;
        Assert.Equal(PdfReportImageFit.Natural, defaults.Fit);
        Assert.Equal(PdfReportHorizontalAlignment.Left, defaults.HorizontalAlignment);
        Assert.Equal(PdfReportVerticalAlignment.Top, defaults.VerticalAlignment);
        Assert.Equal(72d, defaults.Dpi);
        Assert.Null(defaults.MaxWidth);
        Assert.Null(defaults.MaxHeight);

        var hiDpi = new PdfReportImageStyle(dpi: 144d);
        var natural = hiDpi.NaturalSize(288, 144);
        Assert.Equal(new PdfReportSize(144, 72), natural);

        var box = new PdfReportSize(100, 100);
        var naturalPlacement = new PdfReportImageStyle(
            PdfReportImageFit.Natural,
            PdfReportHorizontalAlignment.Center,
            PdfReportVerticalAlignment.Bottom).Place(40, 20, box);
        Assert.Equal(new PdfReportImagePlacement(30, 80, 40, 20), naturalPlacement);

        var contain = new PdfReportImageStyle(
            PdfReportImageFit.Contain,
            PdfReportHorizontalAlignment.Right,
            PdfReportVerticalAlignment.Center).Place(200, 100, box);
        Assert.Equal(100, contain.Width);
        Assert.Equal(50, contain.Height);
        Assert.Equal(0, contain.OffsetX);
        Assert.Equal(25, contain.OffsetY);

        var cover = new PdfReportImageStyle(PdfReportImageFit.Cover, PdfReportHorizontalAlignment.Center, PdfReportVerticalAlignment.Center)
            .Place(200, 100, box);
        Assert.Equal(200, cover.Width);
        Assert.Equal(100, cover.Height);
        Assert.Equal(-50, cover.OffsetX);
        Assert.Equal(0, cover.OffsetY);

        var stretch = new PdfReportImageStyle(PdfReportImageFit.Stretch, dpi: 144, maxWidth: 10, maxHeight: 10)
            .Place(200, 100, box);
        Assert.Equal(new PdfReportImagePlacement(0, 0, 100, 100), stretch);

        var capped = new PdfReportImageStyle(PdfReportImageFit.Natural, maxWidth: 50, maxHeight: 80).Place(200, 100, box);
        Assert.Equal(50, capped.Width);
        Assert.Equal(25, capped.Height);

        var containedCap = new PdfReportImageStyle(PdfReportImageFit.Contain, maxHeight: 20).Place(200, 100, box);
        Assert.Equal(40, containedCap.Width);
        Assert.Equal(20, containedCap.Height);

        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(fit: (PdfReportImageFit)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(horizontalAlignment: (PdfReportHorizontalAlignment)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(verticalAlignment: (PdfReportVerticalAlignment)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(dpi: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(dpi: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(maxWidth: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportImageStyle(maxHeight: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => hiDpi.NaturalSize(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => hiDpi.NaturalSize(10, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => defaults.Place(0, 10, box));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportSize(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportSize(10, double.PositiveInfinity));
    }

    /// <summary>Style overrides inherit unspecified fields, replace stated fields and can explicitly clear them.</summary>
    [Fact]
    public void Style_overrides_apply_in_layer_order()
    {
        Assert.Equal(PdfReportStyle.Empty, new PdfReportStyle());
        Assert.True(PdfReportStyle.Empty.Background.IsNone);
        Assert.True(PdfReportStyle.Empty.Border.IsNone);
        Assert.Equal(PdfReportThickness.Zero, PdfReportStyle.Empty.Padding);
        Assert.Equal(PdfReportCornerRadius.Zero, PdfReportStyle.Empty.CornerRadius);
        Assert.Null(PdfReportStyle.Empty.Text);
        Assert.Null(PdfReportStyle.Empty.Image);

        var document = new PdfReportStyle(
            background: PdfReportFill.Solid(Paper),
            border: PdfReportBorder.Uniform(1, Ink),
            padding: PdfReportThickness.Uniform(4));
        var table = new PdfReportStyleOverride(border: PdfReportBorder.Uniform(2, Ink));
        var row = new PdfReportStyleOverride(background: PdfReportFill.Solid(Ink, 0.1), text: TextStyle(11));
        var column = new PdfReportStyleOverride(padding: PdfReportThickness.Symmetric(2, 3));
        var cell = new PdfReportStyleOverride(cornerRadius: PdfReportCornerRadius.Uniform(2));

        var resolved = document
            .Apply(table)
            .Apply(row)
            .Apply(column)
            .Apply(cell)
            .Apply(PdfReportStyleOverride.Empty);

        Assert.Equal(PdfReportFill.Solid(Ink, 0.1), resolved.Background);
        Assert.Equal(PdfReportBorder.Uniform(2, Ink), resolved.Border);
        Assert.Equal(PdfReportThickness.Symmetric(2, 3), resolved.Padding);
        Assert.Equal(PdfReportCornerRadius.Uniform(2), resolved.CornerRadius);
        Assert.Equal(TextStyle(11), resolved.Text);
        Assert.Null(resolved.Image);

        var cleared = resolved.Apply(new PdfReportStyleOverride(background: PdfReportFill.None, border: PdfReportBorder.None, image: PdfReportImageStyle.Default));
        Assert.True(cleared.Background.IsNone);
        Assert.True(cleared.Border.IsNone);
        Assert.Equal(PdfReportImageStyle.Default, cleared.Image);
        Assert.Equal(resolved.Padding, cleared.Padding);
        Assert.Equal(PdfReportStyleOverride.Empty.ApplyTo(document), document);
        Assert.Throws<ArgumentNullException>(() => PdfReportStyleOverride.Empty.ApplyTo(null!));
    }

    /// <summary>A theme resolves token chains from the document style up, deterministically and without mutable state.</summary>
    [Fact]
    public void Theme_resolves_tokens_and_inheritance_in_deterministic_order()
    {
        var document = new PdfReportStyle(
            background: PdfReportFill.Solid(Paper),
            padding: PdfReportThickness.Uniform(4),
            text: TextStyle(10));
        var theme = new PdfReportTheme(
            document,
            [
                new PdfReportStyleToken(
                    "body",
                    new PdfReportStyleOverride(border: PdfReportBorder.Uniform(1, Ink))),
                new PdfReportStyleToken(
                    "table",
                    new PdfReportStyleOverride(padding: PdfReportThickness.Uniform(6)),
                    "body"),
                new PdfReportStyleToken(
                    "header",
                    new PdfReportStyleOverride(background: PdfReportFill.Solid(Ink), text: TextStyle(12)),
                    "table"),
            ]);

        var body = theme.Resolve("body");
        Assert.Equal(PdfReportFill.Solid(Paper), body.Background);
        Assert.Equal(PdfReportBorder.Uniform(1, Ink), body.Border);
        Assert.Equal(PdfReportThickness.Uniform(4), body.Padding);
        Assert.Equal(TextStyle(10), body.Text);

        var table = theme.Resolve("table");
        Assert.Equal(PdfReportBorder.Uniform(1, Ink), table.Border);
        Assert.Equal(PdfReportThickness.Uniform(6), table.Padding);

        var header = theme.Resolve("header");
        Assert.Equal(PdfReportFill.Solid(Ink), header.Background);
        Assert.Equal(PdfReportBorder.Uniform(1, Ink), header.Border);
        Assert.Equal(PdfReportThickness.Uniform(6), header.Padding);
        Assert.Equal(TextStyle(12), header.Text);

        var local = theme.Resolve("table", new PdfReportStyleOverride(
            background: PdfReportFill.Solid(Ink, 0.2),
            cornerRadius: PdfReportCornerRadius.Uniform(3)));
        Assert.Equal(PdfReportFill.Solid(Ink, 0.2), local.Background);
        Assert.Equal(PdfReportCornerRadius.Uniform(3), local.CornerRadius);
        Assert.Equal(PdfReportThickness.Uniform(6), local.Padding);

        var documentOnly = theme.Resolve(null, new PdfReportStyleOverride(padding: PdfReportThickness.Uniform(1)));
        Assert.Equal(PdfReportThickness.Uniform(1), documentOnly.Padding);
        Assert.Equal(PdfReportFill.Solid(Paper), documentOnly.Background);

        Assert.True(PdfReportTheme.Empty.DocumentStyle.Equals(PdfReportStyle.Empty));
        Assert.Empty(PdfReportTheme.Empty.Tokens);
        Assert.Equal(theme, theme);
        Assert.Equal(3, theme.Tokens.Count);
        Assert.Equal("body", theme.Tokens[0].Name);
        Assert.Equal("body", theme.Tokens[1].BaseToken);
        Assert.Throws<ArgumentNullException>(() => new PdfReportStyleToken("x", null!));
        Assert.Throws<ArgumentException>(() => new PdfReportStyleToken(" ", PdfReportStyleOverride.Empty));
        Assert.Throws<ArgumentException>(() => new PdfReportStyleToken("x", PdfReportStyleOverride.Empty, " "));
        Assert.Throws<ArgumentNullException>(() => theme.WithToken(null!));
        Assert.Throws<ArgumentNullException>(() => theme.WithDocumentStyle(null!));
    }

    /// <summary>A theme rejects duplicate names, missing bases and inheritance cycles when it is created.</summary>
    [Fact]
    public void Theme_validates_tokens_when_created()
    {
        var token = new PdfReportStyleToken("a", new PdfReportStyleOverride(padding: PdfReportThickness.Uniform(1)));
        var replacement = new PdfReportStyleToken("a", new PdfReportStyleOverride(padding: PdfReportThickness.Uniform(2)));

        Assert.Throws<ArgumentException>(() => new PdfReportTheme(null, [token, token]));
        Assert.Throws<ArgumentException>(() => new PdfReportTheme(null, [null!]));
        Assert.Throws<ArgumentException>(() => new PdfReportTheme(null, [new PdfReportStyleToken("a", PdfReportStyleOverride.Empty, "missing")]));
        Assert.Throws<ArgumentException>(() => new PdfReportTheme(
            null,
            [
                new PdfReportStyleToken("a", PdfReportStyleOverride.Empty, "b"),
                new PdfReportStyleToken("b", PdfReportStyleOverride.Empty, "a"),
            ]));
        Assert.Throws<ArgumentException>(() => new PdfReportTheme(null, [new PdfReportStyleToken("a", PdfReportStyleOverride.Empty, "a")]));

        var theme = new PdfReportTheme().WithToken(token);
        var updated = theme.WithToken(replacement);
        Assert.Equal(PdfReportThickness.Uniform(1), theme.Resolve("a").Padding);
        Assert.Equal(PdfReportThickness.Uniform(2), updated.Resolve("a").Padding);
        Assert.Single(theme.Tokens);
        Assert.Equal(PdfReportStyle.Empty, new PdfReportTheme().WithDocumentStyle(PdfReportStyle.Empty).DocumentStyle);

        Assert.Throws<ArgumentException>(() => theme.Resolve(" "));
        Assert.Throws<ArgumentException>(() => theme.Resolve("missing"));
        Assert.Throws<ArgumentException>(() => theme.Resolve(" "));
    }

    /// <summary>The visual style types do not depend on the builder, canvas or streaming writer.</summary>
    [Fact]
    public void Style_types_are_independent_of_document_backends()
    {
        var styleTypes = typeof(PdfReportStyle).Assembly
            .GetExportedTypes()
            .Where(type => type.Namespace == typeof(PdfReportStyle).Namespace)
            .Where(type => type.Name is "PdfReportFill" or "PdfReportBorderSide" or "PdfReportBorder" or "PdfReportBorderStyle" or "PdfReportBorderEdge" or "PdfReportThickness" or "PdfReportCornerRadius" or "PdfReportTextStyle" or "PdfReportImageStyle" or "PdfReportImageFit" or "PdfReportImagePlacement" or "PdfReportSize" or "PdfReportHorizontalAlignment" or "PdfReportVerticalAlignment" or "PdfReportStyle" or "PdfReportStyleOverride" or "PdfReportTheme" or "PdfReportStyleToken");

        Assert.NotEmpty(styleTypes);

        foreach (var type in styleTypes)
        {
            var references = type.GetProperties().Select(property => property.PropertyType)
                .Concat(type.GetMethods().SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType)));

            foreach (var reference in references)
            {
                var text = reference.ToString();
                Assert.DoesNotContain("PdfDocumentBuilder", text, StringComparison.Ordinal);
                Assert.DoesNotContain("PdfPageCanvas", text, StringComparison.Ordinal);
                Assert.DoesNotContain("PdfStreaming", text, StringComparison.Ordinal);
            }
        }
    }
}
