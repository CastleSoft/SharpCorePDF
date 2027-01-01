using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>An image figure with fit/aspect-ratio handling and an optional wrapped caption.</summary>
/// <remarks>
/// <para>
/// The image is measured at <see cref="PdfReportImageStyle.Dpi"/> from its pixel size. When
/// <see cref="Width"/> is omitted the figure box is the content width capped to the image's natural
/// width and maximum width; when <see cref="Height"/> is omitted the box keeps the image's aspect
/// ratio. <see cref="PdfReportImageStyle.Fit"/> then places the image inside that box, with
/// <see cref="PdfReportImageFit.Cover"/> clipped to the box.
/// </para>
/// <para>
/// A figure is kept whole on one page together with its caption. A figure taller than a full content
/// area is refused with an <see cref="InvalidOperationException"/> rather than clipped.
/// </para>
/// </remarks>
public sealed class PdfReportFigure : PdfReportBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportFigure"/> class.</summary>
    /// <param name="image">The prepared image to draw.</param>
    /// <param name="style">The image fit, alignment, DPI and maximum dimensions; the defaults when omitted.</param>
    /// <param name="width">The figure box width in points, or <see langword="null"/> to derive it.</param>
    /// <param name="height">The figure box height in points, or <see langword="null"/> to keep the aspect ratio.</param>
    /// <param name="caption">The caption text, or <see langword="null"/> for none.</param>
    /// <param name="captionStyle">The caption text style; required when <paramref name="caption"/> is set.</param>
    /// <param name="captionAlignment">How the caption lines are aligned within the content width.</param>
    /// <param name="captionSpacing">The space between the image box and the caption, in points.</param>
    /// <param name="options">The block spacing, break and keep options; the defaults when omitted.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="image"/> is <see langword="null"/>, or a caption is set without a caption style.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A width, height or caption spacing is not finite or is outside its allowed range, or
    /// <paramref name="captionAlignment"/> is not defined.
    /// </exception>
    public PdfReportFigure( // NOSONAR S107: published composition block constructor with optional defaults; changing it would break PublicAPI.
        Infrastructure.Authoring.PdfImage image,
        PdfReportImageStyle? style = null,
        double? width = null,
        double? height = null,
        string? caption = null,
        PdfTextStyle? captionStyle = null,
        PdfTextAlignment captionAlignment = PdfTextAlignment.Center,
        double captionSpacing = 2d,
        PdfReportBlockOptions? options = null)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(image);

        ValidateOptionalPositive(width, nameof(width));
        ValidateOptionalPositive(height, nameof(height));

        if (!double.IsFinite(captionSpacing) || captionSpacing < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(captionSpacing), captionSpacing, "A caption spacing must be finite and zero or greater.");
        }

        if (!Enum.IsDefined(captionAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(captionAlignment), captionAlignment, "The caption alignment is not one the engine defines.");
        }

        if (caption is not null && captionStyle is null)
        {
            throw new ArgumentNullException(nameof(captionStyle), "A figure caption needs a caption text style.");
        }

        Image = image;
        Style = style ?? PdfReportImageStyle.Default;
        Width = width;
        Height = height;
        Caption = caption;
        CaptionStyle = captionStyle;
        CaptionAlignment = captionAlignment;
        CaptionSpacing = captionSpacing;
    }

    /// <summary>Gets the image to draw.</summary>
    public Infrastructure.Authoring.PdfImage Image { get; }

    /// <summary>Gets the image fit, alignment, DPI and maximum dimensions.</summary>
    public PdfReportImageStyle Style { get; }

    /// <summary>Gets the figure box width in points, or <see langword="null"/> to derive it.</summary>
    public double? Width { get; }

    /// <summary>Gets the figure box height in points, or <see langword="null"/> to keep the aspect ratio.</summary>
    public double? Height { get; }

    /// <summary>Gets the caption text, or <see langword="null"/> for none.</summary>
    public string? Caption { get; }

    /// <summary>Gets the caption style, or <see langword="null"/> when there is no caption.</summary>
    public PdfTextStyle? CaptionStyle { get; }

    /// <summary>Gets the horizontal alignment of the caption lines.</summary>
    public PdfTextAlignment CaptionAlignment { get; }

    /// <summary>Gets the space between the image box and the caption, in points.</summary>
    public double CaptionSpacing { get; }

    private static void ValidateOptionalPositive(double? value, string name)
    {
        if (value is { } actual && (!double.IsFinite(actual) || actual <= 0d))
        {
            throw new ArgumentOutOfRangeException(name, actual, "A figure dimension must be finite and greater than zero when it is set.");
        }
    }
}
