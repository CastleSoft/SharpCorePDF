using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

/// <summary>
/// The drawing surface of one page of a <see cref="PdfStreamingDocumentWriter"/>.
/// </summary>
/// <remarks>
/// <para>
/// The page is forward-only: every call is serialized into the page's content stream immediately, so
/// the operations are not kept as objects between pages. The coordinate system is the same top-left
/// origin <see cref="PdfPageCanvas"/> uses. A page belongs to the writer that created it, is not thread
/// safe and must be completed with <see cref="PdfStreamingDocumentWriter.CompletePageAsync"/> before the
/// next page starts; drawing on it afterwards is refused.
/// </para>
/// </remarks>
public sealed partial class PdfStreamingPage
{
    private readonly PdfStreamingDocumentWriter owner;

    internal PdfStreamingPage(PdfStreamingDocumentWriter owner, PdfPageSize size)
    {
        this.owner = owner;
        Size = size;
    }

    /// <summary>Gets the size of the page.</summary>
    public PdfPageSize Size { get; }

    /// <summary>Gets the width of the page in points.</summary>
    public double Width => Size.WidthPoints;

    /// <summary>Gets the height of the page in points.</summary>
    public double Height => Size.HeightPoints;

    /// <summary>Gets a value indicating whether the page was completed.</summary>
    internal bool IsCompleted { get; private set; }

    /// <summary>Marks the page as completed and prevents further drawing.</summary>
    internal void MarkCompleted() => IsCompleted = true;

    /// <summary>Draws one line of text in black.</summary>
    /// <param name="text">The text to draw; it must not contain a line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the baseline, in points from the top edge.</param>
    /// <param name="typeface">The face to set the text in.</param>
    /// <param name="fontSize">The size of the font in points.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="typeface"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or the font size is not a finite number, or the size is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> contains a line break.</exception>
    public PdfStreamingPage DrawText(
        string text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize)
    {
        ArgumentNullException.ThrowIfNull(text);
        return DrawText(text.AsSpan(), x, y, typeface, fontSize, PdfColor.Black);
    }

    /// <summary>Draws one line of text.</summary>
    /// <param name="text">The text to draw; it must not contain a line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the baseline, in points from the top edge.</param>
    /// <param name="typeface">The face to set the text in.</param>
    /// <param name="fontSize">The size of the font in points.</param>
    /// <param name="color">The fill colour.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="typeface"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or the font size is not a finite number, or the size is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> contains a line break.</exception>
    public PdfStreamingPage DrawText(
        string text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize,
        PdfColor color)
    {
        ArgumentNullException.ThrowIfNull(text);
        return DrawText(text.AsSpan(), x, y, typeface, fontSize, color);
    }

    /// <summary>Draws one line of text without allocating a string for the line.</summary>
    /// <param name="text">The text to draw; it must not contain a line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the baseline, in points from the top edge.</param>
    /// <param name="typeface">The face to set the text in.</param>
    /// <param name="fontSize">The size of the font in points.</param>
    /// <param name="color">The fill colour.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeface"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or the font size is not a finite number, or the size is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> contains a line break.</exception>
    public PdfStreamingPage DrawText(
        ReadOnlySpan<char> text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize,
        PdfColor color)
    {
        ArgumentNullException.ThrowIfNull(typeface);
        owner.EnsurePageActive(this);
        PageDrawing.ValidateText(text, x, y, fontSize);
        TextLayoutWriter.Write(
            owner.ContentBuilder,
            Height,
            text,
            x,
            y,
            typeface,
            fontSize,
            color,
            0d,
            0d,
            100d,
            0d,
            owner.PageResources);
        return this;
    }

    /// <summary>Draws laid-out text, placing the top-left corner of its box at a point.</summary>
    /// <param name="layout">The layout to draw.</param>
    /// <param name="origin">The top-left corner of the box, in points from the top-left of the page.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The origin is not finite.</exception>
    public PdfStreamingPage DrawTextLayout(PdfTextLayout layout, PdfPoint origin)
    {
        ArgumentNullException.ThrowIfNull(layout);
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(origin.X, origin.Y, nameof(origin), nameof(origin));

        var style = layout.Style;

        foreach (var line in layout.Lines)
        {
            foreach (var run in line.Runs)
            {
                if (run.Text.Length == 0)
                {
                    continue;
                }

                TextLayoutWriter.Write(
                    owner.ContentBuilder,
                    Height,
                    run.Text,
                    origin.X + run.Start.X,
                    origin.Y + run.Start.Y,
                    style.Typeface,
                    style.FontSize,
                    style.Color,
                    style.CharacterSpacing,
                    style.WordSpacing,
                    style.HorizontalScale,
                    style.Rise,
                    owner.PageResources);
            }
        }

        return this;
    }

    /// <summary>Draws one straight line.</summary>
    /// <param name="from">The start point, in points from the top-left corner.</param>
    /// <param name="to">The end point, in points from the top-left corner.</param>
    /// <param name="stroke">The line width, colour and dash pattern.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stroke"/> is <see langword="null"/>.</exception>
    public PdfStreamingPage DrawLine(PdfPoint from, PdfPoint to, PdfStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        owner.EnsurePageActive(this);
        PageContentWriter.WritePath(owner.ContentBuilder, Height, PageDrawing.LinePath(from, to), fill: null, stroke);
        return this;
    }

    /// <summary>Draws a rectangle, filled, stroked, or both.</summary>
    /// <param name="rectangle">The rectangle, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rectangle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The rectangle encloses no area, or neither a fill nor a stroke is supplied.</exception>
    public PdfStreamingPage DrawRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke)
    {
        ArgumentNullException.ThrowIfNull(rectangle);
        owner.EnsurePageActive(this);
        PageDrawing.EnsurePaint(fill, stroke);

        if (rectangle.IsEmpty)
        {
            throw new ArgumentException(
                "A rectangle drawn on a page needs a width and a height greater than zero.",
                nameof(rectangle));
        }

        PageContentWriter.WritePath(owner.ContentBuilder, Height, PageDrawing.RectanglePath(rectangle), fill, stroke);
        return this;
    }

    /// <summary>Draws an ellipse that fills a rectangle.</summary>
    /// <param name="bounds">The box the ellipse fills, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bounds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The box encloses no area, or neither a fill nor a stroke is supplied.</exception>
    public PdfStreamingPage DrawEllipse(PdfRectangle bounds, PdfPaint? fill, PdfStroke? stroke)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        owner.EnsurePageActive(this);
        PageDrawing.EnsurePaint(fill, stroke);

        if (bounds.IsEmpty)
        {
            throw new ArgumentException(
                "An ellipse drawn on a page needs a width and a height greater than zero.",
                nameof(bounds));
        }

        PageContentWriter.WritePath(owner.ContentBuilder, Height, PageDrawing.EllipsePath(bounds), fill, stroke);
        return this;
    }

    /// <summary>Draws a path, filled, stroked, or both.</summary>
    /// <param name="path">The path, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Neither a fill nor a stroke is supplied.</exception>
    public PdfStreamingPage DrawPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke)
    {
        ArgumentNullException.ThrowIfNull(path);
        owner.EnsurePageActive(this);
        PageDrawing.EnsurePaint(fill, stroke);
        PageContentWriter.WritePath(owner.ContentBuilder, Height, path, fill, stroke);
        return this;
    }

    /// <summary>Saves the graphics state so a transform, clip or paint can be undone.</summary>
    /// <returns>This page, so calls can be chained.</returns>
    public PdfStreamingPage SaveState()
    {
        owner.EnsurePageActive(this);
        owner.ContentBuilder.SaveState();
        return this;
    }

    /// <summary>Restores the graphics state saved by the matching <see cref="SaveState"/>.</summary>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="InvalidOperationException">No save is waiting to be restored.</exception>
    public PdfStreamingPage RestoreState()
    {
        owner.EnsurePageActive(this);
        owner.ContentBuilder.RestoreState();
        return this;
    }

    /// <summary>Sets the opacity and blend mode of the painting that follows.</summary>
    /// <param name="alpha">The opacity of both fills and strokes, from 0 to 1.</param>
    /// <param name="blendMode">How a painted pixel is combined with what is already on the page.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The alpha or blend mode is not one the engine writes.</exception>
    public PdfStreamingPage SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal)
    {
        owner.EnsurePageActive(this);

        if (!double.IsFinite(alpha) || alpha is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(alpha), alpha, "An alpha must be finite and between 0 and 1.");
        }

        if (!Enum.IsDefined(blendMode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(blendMode),
                blendMode,
                "The blend mode is not one the engine writes.");
        }

        owner.ContentBuilder.SetAlpha(alpha, blendMode);
        return this;
    }

    /// <summary>Restricts subsequent drawing to the inside of a path.</summary>
    /// <param name="path">The clipping path, in points from the top-left corner.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fillRule"/> is not defined.</exception>
    public PdfStreamingPage SetClip(PdfPath path, PdfFillRule fillRule = PdfFillRule.NonZero)
    {
        ArgumentNullException.ThrowIfNull(path);
        owner.EnsurePageActive(this);

        if (!Enum.IsDefined(fillRule))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule), fillRule, "The fill rule is not one the engine defines.");
        }

        owner.ContentBuilder.SetClip(PageDrawing.ToPdfPath(path, Height), fillRule);
        return this;
    }

    /// <summary>Concatenates a transform onto the current one for subsequent drawing.</summary>
    /// <param name="matrix">The transform, in the canvas's top-left coordinate system.</param>
    /// <returns>This page, so calls can be chained.</returns>
    public PdfStreamingPage SetTransform(SharpCorePDF.Domain.ValueObjects.PdfMatrix matrix)
    {
        owner.EnsurePageActive(this);
        owner.ContentBuilder.Transform(PageDrawing.ToPdfMatrix(matrix, Height));
        return this;
    }

    /// <summary>Fills a path with the colour the current selection states.</summary>
    /// <param name="path">The path, in the canvas's top-left coordinate system.</param>
    /// <returns>This page, so calls can chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public PdfStreamingPage FillPath(PdfPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        owner.EnsurePageActive(this);
        owner.ContentBuilder.Append(PageDrawing.ToPdfPath(path, Height));
        owner.ContentBuilder.WriteOperator("f");
        return this;
    }

    /// <summary>Strokes a path with the colour the current selection states.</summary>
    /// <param name="path">The path, in the canvas's top-left coordinate system.</param>
    /// <returns>This page, so calls chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public PdfStreamingPage StrokePath(PdfPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        owner.EnsurePageActive(this);
        owner.ContentBuilder.Append(PageDrawing.ToPdfPath(path, Height));
        owner.ContentBuilder.WriteOperator("S");
        return this;
    }

    /// <summary>Selects a colour space by name and sets the colour a fill paints with.</summary>
    /// <param name="colorSpaceName">The name of the space, with or without its leading slash.</param>
    /// <param name="components">The components the space states, at least one, all finite.</param>
    /// <returns>This page, so calls chain.</returns>
    /// <exception cref="ArgumentException">The name is not a legal PDF name or a component is not finite.</exception>
    public PdfStreamingPage SetFillColor(string colorSpaceName, IReadOnlyList<double> components) =>
        SetColorSpace(colorSpaceName, components, stroke: false);

    /// <summary>Selects a colour space by name and sets the colour a stroke paints with.</summary>
    /// <param name="colorSpaceName">The name of the space, with or without its leading slash.</param>
    /// <param name="components">The components the space states, at least one, all finite.</param>
    /// <returns>This page, so calls chain.</returns>
    /// <exception cref="ArgumentException">The name is not a legal PDF name or a component is not finite.</exception>
    public PdfStreamingPage SetStrokeColor(string colorSpaceName, IReadOnlyList<double> components) =>
        SetColorSpace(colorSpaceName, components, stroke: true);

    /// <summary>Draws an image at an explicit size, detecting the format from its bytes.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF file.</param>
    /// <param name="x">The x coordinate of the top-left corner, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the top-left corner, in points from the top edge.</param>
    /// <param name="width">The width the image occupies on the page, in points.</param>
    /// <param name="height">The height the image occupies on the page, in points.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The bytes are empty or are not a supported image.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or size is not finite, or a size is not positive.</exception>
    public PdfStreamingPage DrawImage(ReadOnlyMemory<byte> image, double x, double y, double width, double height)
    {
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageDrawing.ValidateSize(width, height);
        PageContentWriter.WriteImage(owner.ContentBuilder, Height, EmbeddedImage.Parse(image), x, y, width, height, owner.PageResources);
        return this;
    }

    /// <summary>Draws a PNG, JPEG, BMP or GIF image at its natural size.</summary>
    /// <param name="image">The bytes of an image file.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The bytes are empty or are not a supported image.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    public PdfStreamingPage DrawImage(ReadOnlyMemory<byte> image, double x, double y)
    {
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        var parsed = EmbeddedImage.Parse(image);
        PageContentWriter.WriteImage(
            owner.ContentBuilder,
            Height,
            parsed,
            x,
            y,
            parsed.NaturalWidthPoints ?? parsed.Width,
            parsed.NaturalHeightPoints ?? parsed.Height,
            owner.PageResources);
        return this;
    }

    /// <summary>Draws a prepared image at an explicit size.</summary>
    /// <param name="image">The image, opened once and reusable across pages.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <param name="width">The width the image occupies on the page, in points.</param>
    /// <param name="height">The height the image occupies on the page, in points.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or size is not finite, or a size is not positive.</exception>
    public PdfStreamingPage DrawImage(PdfImage image, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(image);
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageDrawing.ValidateSize(width, height);
        PageContentWriter.WriteImage(owner.ContentBuilder, Height, image.Content, x, y, width, height, owner.PageResources);
        return this;
    }

    /// <summary>Draws a prepared image at the size the file's own metadata states.</summary>
    /// <param name="image">The image, opened once and reusable across pages.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    public PdfStreamingPage DrawImage(PdfImage image, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(image);
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageContentWriter.WriteImage(
            owner.ContentBuilder,
            Height,
            image.Content,
            x,
            y,
            image.NaturalWidth,
            image.NaturalHeight,
            owner.PageResources);
        return this;
    }

    private PdfStreamingPage SetColorSpace(string colorSpaceName, IReadOnlyList<double> components, bool stroke)
    {
        owner.EnsurePageActive(this);
        GraphicsState.LegalColorSpaceName(colorSpaceName);
        GraphicsState.ValidateColorComponents(components);
        var state = new GraphicsState(owner.ContentBuilder);
        state.SetColorSpaceName(colorSpaceName, fill: !stroke);
        state.SetColorComponents(components, fill: !stroke);
        return this;
    }
}
