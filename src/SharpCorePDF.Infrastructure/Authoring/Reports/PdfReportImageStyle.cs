namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How a report image is scaled inside the box it is given.</summary>
public enum PdfReportImageFit
{
    /// <summary>The image keeps its natural size, limited by the style's maximum dimensions, and is aligned inside the box.</summary>
    Natural = 0,

    /// <summary>The image is scaled uniformly to fit inside the box, preserving its aspect ratio.</summary>
    Contain = 1,

    /// <summary>The image is scaled uniformly to cover the box, preserving its aspect ratio; the caller clips it to the box.</summary>
    Cover = 2,

    /// <summary>The image fills the box without preserving its aspect ratio.</summary>
    Stretch = 3,
}

/// <summary>A positive width and height in points.</summary>
public readonly record struct PdfReportSize
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportSize"/> struct.</summary>
    /// <param name="width">The width in points; finite and greater than zero.</param>
    /// <param name="height">The height in points; finite and greater than zero.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not finite or not greater than zero.</exception>
    public PdfReportSize(double width, double height)
    {
        if (!double.IsFinite(width) || width <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A size width must be finite and greater than zero.");
        }

        if (!double.IsFinite(height) || height <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A size height must be finite and greater than zero.");
        }

        Width = width;
        Height = height;
    }

    /// <summary>Gets the width in points.</summary>
    public double Width { get; }

    /// <summary>Gets the height in points.</summary>
    public double Height { get; }
}

/// <summary>The placed size and offset of an image inside a box, in points.</summary>
/// <param name="OffsetX">The horizontal offset from the left edge of the box; negative when a cover image overflows.</param>
/// <param name="OffsetY">The vertical offset from the top edge of the box; negative when a cover image overflows.</param>
/// <param name="Width">The placed width in points.</param>
/// <param name="Height">The placed height in points.</param>
public readonly record struct PdfReportImagePlacement(double OffsetX, double OffsetY, double Width, double Height);

/// <summary>The fit, alignment, resolution and maximum size of a report image.</summary>
/// <remarks>
/// <para>
/// <see cref="Dpi"/> converts pixel dimensions to natural points: one point is one seventy-second of an
/// inch, so a natural size is pixels multiplied by 72 and divided by <see cref="Dpi"/>. The default is
/// 72 DPI, where one pixel is one point.
/// </para>
/// <para>
/// <see cref="MaxWidth"/> and <see cref="MaxHeight"/> limit the natural size and any contained or covered
/// image, preserving its aspect ratio. <see cref="PdfReportImageFit.Stretch"/> fills the box and ignores
/// the maximum dimensions. A <see cref="PdfReportImageFit.Cover"/> image can be larger than its box; the
/// placement's offsets are negative when it overflows and the caller clips the drawing to the box.
/// </para>
/// </remarks>
public sealed record PdfReportImageStyle
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportImageStyle"/> record.</summary>
    /// <param name="fit">How the image is scaled inside its box.</param>
    /// <param name="horizontalAlignment">How the image is aligned horizontally inside its box.</param>
    /// <param name="verticalAlignment">How the image is aligned vertically inside its box.</param>
    /// <param name="dpi">The resolution used to convert pixels to points; finite and greater than zero.</param>
    /// <param name="maxWidth">The maximum width in points, or <see langword="null"/> for no limit.</param>
    /// <param name="maxHeight">The maximum height in points, or <see langword="null"/> for no limit.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An enum is not defined, <paramref name="dpi"/> is not finite or not greater than zero, or a maximum
    /// dimension is not finite or not greater than zero.
    /// </exception>
    public PdfReportImageStyle(
        PdfReportImageFit fit = PdfReportImageFit.Natural,
        PdfReportHorizontalAlignment horizontalAlignment = PdfReportHorizontalAlignment.Left,
        PdfReportVerticalAlignment verticalAlignment = PdfReportVerticalAlignment.Top,
        double dpi = 72d,
        double? maxWidth = null,
        double? maxHeight = null)
    {
        if (!Enum.IsDefined(fit))
        {
            throw new ArgumentOutOfRangeException(nameof(fit), fit, "The image fit mode is not one the report layout defines.");
        }

        if (!Enum.IsDefined(horizontalAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(horizontalAlignment), horizontalAlignment, "The horizontal alignment is not one the report layout defines.");
        }

        if (!Enum.IsDefined(verticalAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(verticalAlignment), verticalAlignment, "The vertical alignment is not one the report layout defines.");
        }

        ValidatePositive(dpi, nameof(dpi), "An image DPI must be finite and greater than zero.");
        ValidateOptionalPositive(maxWidth, nameof(maxWidth), "An image maximum width must be finite and greater than zero when it is set.");
        ValidateOptionalPositive(maxHeight, nameof(maxHeight), "An image maximum height must be finite and greater than zero when it is set.");

        Fit = fit;
        HorizontalAlignment = horizontalAlignment;
        VerticalAlignment = verticalAlignment;
        Dpi = dpi;
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
    }

    /// <summary>Gets the default style: natural size, aligned top-left, 72 DPI and no maximum size.</summary>
    public static PdfReportImageStyle Default { get; } = new();

    /// <summary>Gets how the image is scaled inside its box.</summary>
    public PdfReportImageFit Fit { get; }

    /// <summary>Gets how the image is aligned horizontally inside its box.</summary>
    public PdfReportHorizontalAlignment HorizontalAlignment { get; }

    /// <summary>Gets how the image is aligned vertically inside its box.</summary>
    public PdfReportVerticalAlignment VerticalAlignment { get; }

    /// <summary>Gets the resolution used to convert pixels to points.</summary>
    public double Dpi { get; }

    /// <summary>Gets the maximum width in points, or <see langword="null"/> for no limit.</summary>
    public double? MaxWidth { get; }

    /// <summary>Gets the maximum height in points, or <see langword="null"/> for no limit.</summary>
    public double? MaxHeight { get; }

    /// <summary>Converts a pixel size into its natural size in points at <see cref="Dpi"/>.</summary>
    /// <param name="pixelWidth">The width in pixels; finite and greater than zero.</param>
    /// <param name="pixelHeight">The height in pixels; finite and greater than zero.</param>
    /// <returns>The natural size in points.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A pixel dimension is not finite or not greater than zero.</exception>
    public PdfReportSize NaturalSize(double pixelWidth, double pixelHeight)
    {
        ValidatePositive(pixelWidth, nameof(pixelWidth), "An image pixel width must be finite and greater than zero.");
        ValidatePositive(pixelHeight, nameof(pixelHeight), "An image pixel height must be finite and greater than zero.");
        return new PdfReportSize(pixelWidth * 72d / Dpi, pixelHeight * 72d / Dpi);
    }

    /// <summary>Computes where an image of a natural size is placed inside a box.</summary>
    /// <param name="naturalWidth">The natural width in points; finite and greater than zero.</param>
    /// <param name="naturalHeight">The natural height in points; finite and greater than zero.</param>
    /// <param name="box">The box width and height in points.</param>
    /// <returns>The placed width, height and offset inside the box.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A natural dimension is not finite or not greater than zero.</exception>
    public PdfReportImagePlacement Place(double naturalWidth, double naturalHeight, PdfReportSize box)
    {
        ValidatePositive(naturalWidth, nameof(naturalWidth), "An image natural width must be finite and greater than zero.");
        ValidatePositive(naturalHeight, nameof(naturalHeight), "An image natural height must be finite and greater than zero.");

        double width;
        double height;

        switch (Fit)
        {
            case PdfReportImageFit.Stretch:
                width = box.Width;
                height = box.Height;
                break;

            case PdfReportImageFit.Contain:
                var containScale = Math.Min(box.Width / naturalWidth, box.Height / naturalHeight);
                width = naturalWidth * containScale;
                height = naturalHeight * containScale;
                break;

            case PdfReportImageFit.Cover:
                var coverScale = Math.Max(box.Width / naturalWidth, box.Height / naturalHeight);
                width = naturalWidth * coverScale;
                height = naturalHeight * coverScale;
                break;

            default:
                width = naturalWidth;
                height = naturalHeight;
                break;
        }

        if (Fit != PdfReportImageFit.Stretch && (MaxWidth is not null || MaxHeight is not null))
        {
            var limit = double.PositiveInfinity;

            if (MaxWidth is { } maxWidth)
            {
                limit = Math.Min(limit, maxWidth / width);
            }

            if (MaxHeight is { } maxHeight)
            {
                limit = Math.Min(limit, maxHeight / height);
            }

            if (limit < 1d)
            {
                width *= limit;
                height *= limit;
            }
        }

        var offsetX = (box.Width - width) * HorizontalFraction();
        var offsetY = (box.Height - height) * VerticalFraction();
        return new PdfReportImagePlacement(offsetX, offsetY, width, height);
    }

    private double HorizontalFraction() => HorizontalAlignment switch
    {
        PdfReportHorizontalAlignment.Center => 0.5d,
        PdfReportHorizontalAlignment.Right => 1d,
        _ => 0d,
    };

    private double VerticalFraction() => VerticalAlignment switch
    {
        PdfReportVerticalAlignment.Center => 0.5d,
        PdfReportVerticalAlignment.Bottom => 1d,
        _ => 0d,
    };

    private static void ValidatePositive(double value, string name, string message)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, message);
        }
    }

    private static void ValidateOptionalPositive(double? value, string name, string message)
    {
        if (value is { } actual && (!double.IsFinite(actual) || actual <= 0d))
        {
            throw new ArgumentOutOfRangeException(name, actual, message);
        }
    }
}
