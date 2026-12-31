namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The resolved visual style of a report block, row or cell.</summary>
/// <remarks>
/// A style is immutable and value-comparable. <see cref="Empty"/> paints no background or border, has no
/// padding, square corners and no text or image style. Layers inherit through
/// <see cref="PdfReportStyleOverride"/>: a non-null override replaces the base value, while a null
/// override keeps it. This is the precedence behind a document theme, table style, row style, column
/// style and cell style override.
/// </remarks>
public sealed record PdfReportStyle
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportStyle"/> record.</summary>
    /// <param name="background">The background fill; none when omitted.</param>
    /// <param name="border">The border; none when omitted.</param>
    /// <param name="padding">The per-side padding; zero when omitted.</param>
    /// <param name="cornerRadius">The corner radius; square corners when omitted.</param>
    /// <param name="text">The text style, or <see langword="null"/> for none.</param>
    /// <param name="image">The image style, or <see langword="null"/> for none.</param>
    public PdfReportStyle(
        PdfReportFill? background = null,
        PdfReportBorder? border = null,
        PdfReportThickness? padding = null,
        PdfReportCornerRadius? cornerRadius = null,
        PdfReportTextStyle? text = null,
        PdfReportImageStyle? image = null)
    {
        Background = background ?? PdfReportFill.None;
        Border = border ?? PdfReportBorder.None;
        Padding = padding ?? PdfReportThickness.Zero;
        CornerRadius = cornerRadius ?? PdfReportCornerRadius.Zero;
        Text = text;
        Image = image;
    }

    /// <summary>Gets the empty style.</summary>
    public static PdfReportStyle Empty { get; } = new();

    /// <summary>Gets the background fill.</summary>
    public PdfReportFill Background { get; }

    /// <summary>Gets the border.</summary>
    public PdfReportBorder Border { get; }

    /// <summary>Gets the per-side padding.</summary>
    public PdfReportThickness Padding { get; }

    /// <summary>Gets the corner radius.</summary>
    public PdfReportCornerRadius CornerRadius { get; }

    /// <summary>Gets the text style, or <see langword="null"/> for none.</summary>
    public PdfReportTextStyle? Text { get; }

    /// <summary>Gets the image style, or <see langword="null"/> for none.</summary>
    public PdfReportImageStyle? Image { get; }

    /// <summary>Applies an override layer to this style.</summary>
    /// <param name="overrides">The overrides; <see langword="null"/> means no change.</param>
    /// <returns>A new style with every non-null override applied.</returns>
    public PdfReportStyle Apply(PdfReportStyleOverride? overrides) =>
        overrides is null ? this : overrides.ApplyTo(this);
}

/// <summary>A partial style layer whose null values inherit from the style below it.</summary>
/// <remarks>
/// An explicit <see cref="PdfReportFill.None"/> or <see cref="PdfReportBorder.None"/> clears a value
/// inherited from a lower layer; a null property leaves it unchanged.
/// </remarks>
public sealed record PdfReportStyleOverride
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportStyleOverride"/> record.</summary>
    /// <param name="background">The background fill override, or <see langword="null"/> to inherit.</param>
    /// <param name="border">The border override, or <see langword="null"/> to inherit.</param>
    /// <param name="padding">The padding override, or <see langword="null"/> to inherit.</param>
    /// <param name="cornerRadius">The corner-radius override, or <see langword="null"/> to inherit.</param>
    /// <param name="text">The text-style override, or <see langword="null"/> to inherit.</param>
    /// <param name="image">The image-style override, or <see langword="null"/> to inherit.</param>
    public PdfReportStyleOverride(
        PdfReportFill? background = null,
        PdfReportBorder? border = null,
        PdfReportThickness? padding = null,
        PdfReportCornerRadius? cornerRadius = null,
        PdfReportTextStyle? text = null,
        PdfReportImageStyle? image = null)
    {
        Background = background;
        Border = border;
        Padding = padding;
        CornerRadius = cornerRadius;
        Text = text;
        Image = image;
    }

    /// <summary>Gets the empty override, which changes nothing.</summary>
    public static PdfReportStyleOverride Empty { get; } = new();

    /// <summary>Gets the background fill override, or <see langword="null"/> to inherit.</summary>
    public PdfReportFill? Background { get; }

    /// <summary>Gets the border override, or <see langword="null"/> to inherit.</summary>
    public PdfReportBorder? Border { get; }

    /// <summary>Gets the padding override, or <see langword="null"/> to inherit.</summary>
    public PdfReportThickness? Padding { get; }

    /// <summary>Gets the corner-radius override, or <see langword="null"/> to inherit.</summary>
    public PdfReportCornerRadius? CornerRadius { get; }

    /// <summary>Gets the text-style override, or <see langword="null"/> to inherit.</summary>
    public PdfReportTextStyle? Text { get; }

    /// <summary>Gets the image-style override, or <see langword="null"/> to inherit.</summary>
    public PdfReportImageStyle? Image { get; }

    /// <summary>Applies this override layer on top of a base style.</summary>
    /// <param name="baseStyle">The style below this layer.</param>
    /// <returns>The resolved style.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="baseStyle"/> is <see langword="null"/>.</exception>
    public PdfReportStyle ApplyTo(PdfReportStyle baseStyle)
    {
        ArgumentNullException.ThrowIfNull(baseStyle);
        return new PdfReportStyle(
            Background ?? baseStyle.Background,
            Border ?? baseStyle.Border,
            Padding ?? baseStyle.Padding,
            CornerRadius ?? baseStyle.CornerRadius,
            Text ?? baseStyle.Text,
            Image ?? baseStyle.Image);
    }
}
