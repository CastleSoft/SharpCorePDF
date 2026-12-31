using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure;

/// <summary>
/// The drawing surface of one page an authoring builder creates.
/// </summary>
/// <remarks>
/// <para>
/// The coordinate system has its origin in the top left corner of the page, with x growing to the right
/// and y growing downwards — the coordinates a layout is usually written in, not the bottom-left origin
/// PDF stores. <see cref="DrawText"/> places the baseline of the text at <c>y</c>;
/// <c>DrawImage</c> places the top-left corner of the image at <c>(x, y)</c>.
/// </para>
/// <para>
/// Every call is independent: the same page carries as many separate strings and images as the caller
/// draws, each at its own position, size and colour. There is no word wrap, table or flow layout: a line
/// break is a second call at a different <c>y</c>.
/// </para>
/// <para>
/// An instance is created by <see cref="PdfDocumentBuilder"/> and is only handed to the drawing callback
/// of one page. It is not thread safe.
/// </para>
/// </remarks>
public sealed partial class PdfPageCanvas
{
    private readonly List<IPageOperation> operations = [];
    private int stateDepth;

    internal PdfPageCanvas(PdfPageSize size)
    {
        if (size.WidthPoints <= 0d || size.HeightPoints <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(size),
                size,
                "A page needs a finite width and height greater than zero.");
        }

        Size = size;
    }

    /// <summary>Gets the size of the page.</summary>
    public PdfPageSize Size { get; }

    /// <summary>Gets the width of the page in points.</summary>
    public double Width => Size.WidthPoints;

    /// <summary>Gets the height of the page in points.</summary>
    public double Height => Size.HeightPoints;

    /// <summary>Gets the drawing operations, in the order they were added.</summary>
    internal IReadOnlyList<IPageOperation> Operations => operations;

    /// <summary>Draws one line of text.</summary>
    /// <param name="text">The text to draw; it must not contain a line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the baseline, in points from the top edge.</param>
    /// <param name="typeface">The face to set the text in.</param>
    /// <param name="fontSize">The size of the font in points.</param>
    /// <param name="color">The fill colour; black when omitted.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="typeface"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or the font size is not a finite number, or the size is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> contains a line break.</exception>
    public PdfPageCanvas DrawText(
        string text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize,
        PdfColor? color = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(typeface);
        PageDrawing.ValidateText(text, x, y, fontSize);

        if (text.Length > 0)
        {
            operations.Add(new TextOperation(text, x, y, typeface, fontSize, color ?? PdfColor.Black));
        }

        return this;
    }

    /// <summary>Draws laid-out text, placing the top-left corner of its box at a point.</summary>
    /// <param name="layout">The layout to draw.</param>
    /// <param name="origin">The top-left corner of the box, in points from the top-left of the page.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <remarks>
    /// <para>
    /// Every run of every line is one text operation, so the characters can be extracted again. The
    /// style's character spacing, word spacing, horizontal scale and rise are written as PDF text state.
    /// </para>
    /// <para>
    /// A run sits at its own start point added to <paramref name="origin"/>. Those start points are in the
    /// layout's own space, whose origin is the top-left corner of its box and whose y grows downwards, so
    /// the first baseline lands one ascent below the point and each later one a line height below that.
    /// <see cref="PdfTextLayout.Bounds"/> states the size of the box, not a second coordinate space, so no
    /// offset is taken from the run positions.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The origin is not finite.</exception>
    public PdfPageCanvas DrawTextLayout(PdfTextLayout layout, PdfPoint origin)
    {
        ArgumentNullException.ThrowIfNull(layout);
        PageDrawing.ValidatePosition(origin.X, origin.Y, nameof(origin), nameof(origin));

        foreach (var line in layout.Lines)
        {
            DrawTextLine(layout.Style, line, origin);
        }

        return this;
    }

    /// <summary>Draws one laid-out line of a layout at an origin, without revalidating the origin.</summary>
    /// <param name="style">The style the line was laid out with.</param>
    /// <param name="line">The line whose runs are drawn.</param>
    /// <param name="origin">The top-left corner of the layout box, added to every run start.</param>
    internal void DrawTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin)
    {
        foreach (var run in line.Runs)
        {
            if (run.Text.Length == 0)
            {
                continue;
            }

            operations.Add(new TextOperation(
                run.Text,
                origin.X + run.Start.X,
                origin.Y + run.Start.Y,
                style.Typeface,
                style.FontSize,
                style.Color,
                style.CharacterSpacing,
                style.WordSpacing,
                style.HorizontalScale,
                style.Rise));
        }
    }

    /// <summary>Draws one straight line.</summary>
    /// <param name="from">The start point, in points from the top-left corner.</param>
    /// <param name="to">The end point, in points from the top-left corner.</param>
    /// <param name="stroke">The line width, colour and dash pattern.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stroke"/> is <see langword="null"/>.</exception>
    public PdfPageCanvas DrawLine(PdfPoint from, PdfPoint to, PdfStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);

        return AddPath(PageDrawing.LinePath(from, to), fill: null, stroke);
    }

    /// <summary>Draws a rectangle, filled, stroked, or both.</summary>
    /// <param name="rectangle">The rectangle, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rectangle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The rectangle encloses no area, or neither a fill nor a stroke is supplied.</exception>
    public PdfPageCanvas DrawRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke)
    {
        ArgumentNullException.ThrowIfNull(rectangle);
        PageDrawing.EnsurePaint(fill, stroke);

        if (rectangle.IsEmpty)
        {
            throw new ArgumentException(
                "A rectangle drawn on a page needs a width and a height greater than zero.",
                nameof(rectangle));
        }

        return AddPath(PageDrawing.RectanglePath(rectangle), fill, stroke);
    }

    /// <summary>Draws an ellipse that fills a rectangle.</summary>
    /// <param name="bounds">The box the ellipse fills, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <remarks>The ellipse is four cubic Bézier curves, the approximation PDF viewers themselves use.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="bounds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The box encloses no area, or neither a fill nor a stroke is supplied.</exception>
    public PdfPageCanvas DrawEllipse(PdfRectangle bounds, PdfPaint? fill, PdfStroke? stroke)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        PageDrawing.EnsurePaint(fill, stroke);

        if (bounds.IsEmpty)
        {
            throw new ArgumentException(
                "An ellipse drawn on a page needs a width and a height greater than zero.",
                nameof(bounds));
        }

        return AddPath(PageDrawing.EllipsePath(bounds), fill, stroke);
    }

    /// <summary>Draws a path, filled, stroked, or both.</summary>
    /// <param name="path">The path, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Neither a fill nor a stroke is supplied.</exception>
    public PdfPageCanvas DrawPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke)
    {
        ArgumentNullException.ThrowIfNull(path);
        PageDrawing.EnsurePaint(fill, stroke);

        return AddPath(path, fill, stroke);
    }

    /// <summary>Saves the graphics state so a transform, clip or paint can be undone.</summary>
    /// <returns>This canvas, so calls can be chained.</returns>
    public PdfPageCanvas SaveState()
    {
        operations.Add(new SaveStateOperation());
        stateDepth++;
        return this;
    }

    /// <summary>Restores the graphics state saved by the matching <see cref="SaveState"/>.</summary>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="InvalidOperationException">No save is waiting to be restored.</exception>
    public PdfPageCanvas RestoreState()
    {
        if (stateDepth == 0)
        {
            throw new InvalidOperationException(
                "The graphics state cannot be restored because no matching SaveState was made.");
        }

        operations.Add(new RestoreStateOperation());
        stateDepth--;
        return this;
    }

    /// <summary>
    /// Sets the opacity and blend mode of the painting that follows, until the next call or a matching
    /// <see cref="RestoreState"/>.
    /// </summary>
    /// <param name="alpha">The opacity of both fills and strokes, from 0 (invisible) to 1 (opaque).</param>
    /// <param name="blendMode">How a painted pixel is combined with what is already on the page.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <remarks>
    /// <para>
    /// The page states the pair as one <c>/ExtGState</c> dictionary and selects it with <c>gs</c>, so the
    /// drawing calls that follow carry no opacity of their own. Two identical calls share one dictionary
    /// rather than writing a second: a hundred translucent shapes select one state.
    /// </para>
    /// <para>
    /// A paint that states an alpha of its own still wins, exactly as an explicit paint wins over a colour
    /// selection: <c>new PdfPaint(color, alpha: 0.4)</c> paints at 0.4 whatever the state says, and the
    /// state is what makes text, images and a blend mode reachable, because none of those states an
    /// opacity. A selection followed by a paint of another alpha is two selections, and the writer says so.
    /// </para>
    /// <para>
    /// PDF/A-1b forbids transparency, so a document written for that profile with an alpha below 1 or a
    /// blend mode other than <see cref="PdfBlendMode.Normal"/> is refused by the archival pre-flight
    /// rather than written with a label it does not deserve. PDF/A-2b and -3b keep it.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="alpha"/> is not a finite number between 0 and 1, or <paramref name="blendMode"/> is
    /// not one the engine writes.
    /// </exception>
    public PdfPageCanvas SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal)
    {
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

        operations.Add(new AlphaOperation(alpha, blendMode));
        return this;
    }

    /// <summary>Restricts subsequent drawing to the inside of a path.</summary>
    /// <param name="path">The clipping path, in points from the top-left corner.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fillRule"/> is not defined.</exception>
    public PdfPageCanvas SetClip(PdfPath path, PdfFillRule fillRule = PdfFillRule.NonZero)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!Enum.IsDefined(fillRule))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule), fillRule, "The fill rule is not one the engine defines.");
        }

        operations.Add(new ClipOperation(path, fillRule));
        return this;
    }

    /// <summary>Concatenates a transform onto the current one for subsequent drawing.</summary>
    /// <param name="matrix">The transform, in the canvas's top-left coordinate system.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    public PdfPageCanvas SetTransform(SharpCorePDF.Domain.ValueObjects.PdfMatrix matrix)
    {
        operations.Add(new TransformOperation(matrix));
        return this;
    }

    /// <summary>Fills a path with the colour the current selection states.</summary>
    /// <param name="path">The path, in the canvas's top-left coordinate system.</param>
    /// <returns>This canvas, so calls chain.</returns>
    /// <remarks>
    /// This is the partner of <see cref="SetFillColor"/>: the colour operator is not written here, so the fill
    /// takes the colour and the space the previous selection stated. Every other drawing call states its own
    /// paint and therefore wins over a selection, which is why a caller that painted in a named space uses
    /// this method rather than <see cref="DrawRectangle"/>.
    /// </remarks>
    public PdfPageCanvas FillPath(PdfPath path)
    {
        operations.Add(new SelectedColourPathOperation(path, Stroke: false));

        return this;
    }

    /// <summary>Strokes a path with the colour the current selection states.</summary>
    /// <param name="path">The path, in the canvas's top-left coordinate system.</param>
    /// <returns>This canvas, so calls chain.</returns>
    /// <remarks>The partner of <see cref="SetStrokeColor"/>; see <see cref="FillPath"/> for why it exists.</remarks>
    public PdfPageCanvas StrokePath(PdfPath path)
    {
        operations.Add(new SelectedColourPathOperation(path, Stroke: true));

        return this;
    }

    /// <summary>Selects a colour space by name and sets the colour a fill paints with.</summary>
    /// <param name="colorSpaceName">
    /// The name of the space, with or without its leading slash: a device space such as <c>DeviceCMYK</c>, or
    /// a resource name the page's resources define.
    /// </param>
    /// <param name="components">The components the space states, at least one, all finite.</param>
    /// <returns>This canvas, so calls chain.</returns>
    /// <remarks>
    /// The call writes the selection set: <c>cs</c> selects the non-stroking space and <c>scn</c> sets the
    /// colour in it. It exists for a space a paint cannot state — a separation, a device-N space, a pattern —
    /// because a <see cref="SharpCorePDF.Domain.ValueObjects.PdfPaint"/> carries a device colour only.
    /// </remarks>
    /// <exception cref="ArgumentException">The name is not a legal PDF name or a component is not finite.</exception>
    public PdfPageCanvas SetFillColor(string colorSpaceName, IReadOnlyList<double> components)
    {
        GraphicsState.LegalColorSpaceName(colorSpaceName);
        GraphicsState.ValidateColorComponents(components);

        operations.Add(new ColorSpaceOperation(colorSpaceName, [.. components], Stroke: false));

        return this;
    }

    /// <summary>Selects a colour space by name and sets the colour a stroke paints with.</summary>
    /// <param name="colorSpaceName">The name of the space, with or without its leading slash.</param>
    /// <param name="components">The components the space states, at least one, all finite.</param>
    /// <returns>This canvas, so calls chain.</returns>
    /// <remarks>The stroking counterpart of <see cref="SetFillColor"/>: <c>CS</c> then <c>SCN</c>.</remarks>
    /// <exception cref="ArgumentException">The name is not a legal PDF name or a component is not finite.</exception>
    public PdfPageCanvas SetStrokeColor(string colorSpaceName, IReadOnlyList<double> components)
    {
        GraphicsState.LegalColorSpaceName(colorSpaceName);
        GraphicsState.ValidateColorComponents(components);

        operations.Add(new ColorSpaceOperation(colorSpaceName, [.. components], Stroke: true));

        return this;
    }

    /// <summary>Draws an image at an explicit size, detecting the format from its bytes.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF file.</param>
    /// <param name="x">The x coordinate of the top-left corner, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the top-left corner, in points from the top edge.</param>
    /// <param name="width">The width the image occupies on the page, in points.</param>
    /// <param name="height">The height the image occupies on the page, in points.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="image"/> is empty, or its signature is not one of the four formats read.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate, the width or the height is not a finite number, or a size is not positive.</exception>
    /// <exception cref="NotSupportedException">The format is recognised but the variant is not embedded.</exception>
    /// <exception cref="PdfUnsupportedFeatureException">The file names a feature the engine refuses by name.</exception>
    public PdfPageCanvas DrawImage(ReadOnlyMemory<byte> image, double x, double y, double width, double height)
    {
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageDrawing.ValidateSize(width, height);

        return AddImage(EmbeddedImage.Parse(image), x, y, width, height);
    }

    /// <summary>Draws a PNG, JPEG, BMP or GIF image at its natural size.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF file.</param>
    /// <param name="x">The x coordinate of the top-left corner, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the top-left corner, in points from the top edge.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <remarks>
    /// The natural size comes from the metadata of the file that states one: the <c>pHYs</c> chunk of a
    /// PNG, the JFIF density of a JPEG, or the pixels-per-metre field of a BMP. A file without that
    /// metadata, which every GIF is, is drawn at one point per pixel.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="image"/> is empty, or its signature is not one of the four formats read.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not a finite number.</exception>
    /// <exception cref="NotSupportedException">The format is recognised but the variant is not embedded.</exception>
    /// <exception cref="PdfUnsupportedFeatureException">The file names a feature the engine refuses by name.</exception>
    public PdfPageCanvas DrawImage(ReadOnlyMemory<byte> image, double x, double y)
    {
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));

        // The image is parsed once: the natural size is a property of the parsed file, and parsing it a
        // second time would copy its IDAT, DCT or deflated samples again.
        var parsed = EmbeddedImage.Parse(image);

        return AddImage(
            parsed,
            x,
            y,
            parsed.NaturalWidthPoints ?? parsed.Width,
            parsed.NaturalHeightPoints ?? parsed.Height);
    }

    /// <summary>Draws a prepared image at an explicit size.</summary>
    /// <param name="image">The image, opened once and reusable across pages.</param>
    /// <param name="x">The x coordinate of the top-left corner, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the top-left corner, in points from the top edge.</param>
    /// <param name="width">The width the image occupies on the page, in points.</param>
    /// <param name="height">The height the image occupies on the page, in points.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate, the width or the height is not a finite number, or a size is not positive.</exception>
    public PdfPageCanvas DrawImage(PdfImage image, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(image);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageDrawing.ValidateSize(width, height);

        return AddImage(image.Content, x, y, width, height);
    }

    /// <summary>Draws a prepared image at the size the file's own metadata states.</summary>
    /// <param name="image">The image, opened once and reusable across pages.</param>
    /// <param name="x">The x coordinate of the top-left corner, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the top-left corner, in points from the top edge.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not a finite number.</exception>
    public PdfPageCanvas DrawImage(PdfImage image, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(image);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));

        return AddImage(image.Content, x, y, image.NaturalWidth, image.NaturalHeight);
    }

    /// <summary>Records a path and the paint that finishes it.</summary>
    /// <param name="path">The path.</param>
    /// <param name="fill">The fill, or null.</param>
    /// <param name="stroke">The stroke, or null.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    private PdfPageCanvas AddPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke)
    {
        operations.Add(new PathOperation(path, fill, stroke));
        return this;
    }

    /// <summary>Records an image operation.</summary>
    /// <param name="image">The parsed image.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <param name="width">The width in points.</param>
    /// <param name="height">The height in points.</param>
    /// <returns>This canvas, so calls can be chained.</returns>
    private PdfPageCanvas AddImage(IEmbeddedImage image, double x, double y, double width, double height)
    {
        operations.Add(new ImageOperation(image, x, y, width, height));
        return this;
    }

}

/// <summary>One drawing operation of a page.</summary>
internal interface IPageOperation;

/// <summary>One line of text at a position.</summary>
/// <param name="Text">The text.</param>
/// <param name="X">The x coordinate of the baseline.</param>
/// <param name="Y">The y coordinate of the baseline.</param>
/// <param name="Typeface">The face the text is set in.</param>
/// <param name="Size">The font size in points.</param>
/// <param name="Color">The fill colour.</param>
/// <param name="CharacterSpacing">Extra space after every glyph, in points.</param>
/// <param name="WordSpacing">Extra space after every space character, in points.</param>
/// <param name="HorizontalScale">The horizontal scale as a percentage.</param>
/// <param name="Rise">The baseline offset, in points.</param>
internal sealed record TextOperation(
    string Text,
    double X,
    double Y,
    PdfTypeface Typeface,
    double Size,
    PdfColor Color,
    double CharacterSpacing = 0d,
    double WordSpacing = 0d,
    double HorizontalScale = 100d,
    double Rise = 0d) : IPageOperation;

/// <summary>One image at a position and size.</summary>
/// <param name="Image">The parsed image.</param>
/// <param name="X">The x coordinate of the top-left corner.</param>
/// <param name="Y">The y coordinate of the top-left corner.</param>
/// <param name="Width">The width in points.</param>
/// <param name="Height">The height in points.</param>
internal sealed record ImageOperation(
    IEmbeddedImage Image,
    double X,
    double Y,
    double Width,
    double Height) : IPageOperation;

/// <summary>One path and the fill and stroke that finish it.</summary>
/// <param name="Path">The path.</param>
/// <param name="Fill">The fill, or null for no fill.</param>
/// <param name="Stroke">The stroke, or null for no outline.</param>
internal sealed record PathOperation(
    PdfPath Path,
    PdfPaint? Fill,
    PdfStroke? Stroke) : IPageOperation;

/// <summary>A saved graphics state (<c>q</c>).</summary>
internal sealed record SaveStateOperation : IPageOperation;

/// <summary>A restored graphics state (<c>Q</c>).</summary>
internal sealed record RestoreStateOperation : IPageOperation;

/// <summary>An opacity and blend mode selected for the calls that follow (<c>gs</c>).</summary>
/// <param name="Alpha">The opacity of both fills and strokes, from 0 to 1.</param>
/// <param name="BlendMode">How a painted pixel is combined with what is already on the page.</param>
internal sealed record AlphaOperation(double Alpha, PdfBlendMode BlendMode) : IPageOperation;

/// <summary>A clipping path (<c>W</c> or <c>W*</c> followed by <c>n</c>).</summary>
/// <param name="Path">The clipping path.</param>
/// <param name="FillRule">The rule that decides what is inside.</param>
internal sealed record ClipOperation(
    PdfPath Path,
    PdfFillRule FillRule) : IPageOperation;

/// <summary>A transform concatenated onto the current one (<c>cm</c>).</summary>
/// <param name="Matrix">The transform, in the canvas's top-left coordinate system.</param>
internal sealed record TransformOperation(SharpCorePDF.Domain.ValueObjects.PdfMatrix Matrix) : IPageOperation;

/// <summary>A colour space selected by name.</summary>
/// <param name="Name">The name, with or without its leading slash.</param>
/// <param name="Components">The components the space states.</param>
/// <param name="Stroke">Whether the stroking (<c>CS</c>/<c>SCN</c>) or non-stroking (<c>cs</c>/<c>scn</c>) space is selected.</param>
internal sealed record ColorSpaceOperation(string Name, IReadOnlyList<double> Components, bool Stroke) : IPageOperation;

/// <summary>A path painted with the colour the current selection states.</summary>
/// <param name="Path">The path.</param>
/// <param name="Stroke">Whether it is stroked (<c>S</c>) or filled (<c>f</c>).</param>
internal sealed record SelectedColourPathOperation(PdfPath Path, bool Stroke) : IPageOperation;
