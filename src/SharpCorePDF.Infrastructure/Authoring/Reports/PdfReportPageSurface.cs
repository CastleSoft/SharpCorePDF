using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A backend-neutral drawing surface for one report page.
/// </summary>
/// <remarks>
/// <para>
/// The surface carries the drawing vocabulary reports need without naming an in-memory builder canvas or
/// a streaming page. Its coordinate system is the authoring top-left system used by
/// <see cref="PdfPageCanvas"/>: x grows to the right, y grows downwards, and text baselines are stated
/// from the top edge of the page.
/// </para>
/// <para>
/// Two adapters exist in the assembly: one over <see cref="PdfPageCanvas"/> for
/// <see cref="PdfDocumentBuilder"/> and one over a streaming page for
/// <see cref="PdfStreamingDocumentWriter"/>. Custom report callbacks receive this contract so the same
/// callback can paint through either backend. Calling <see cref="AddAnnotation"/> is part of the contract
/// for links and annotations; a backend that cannot write annotations yet refuses the call with
/// <see cref="NotSupportedException"/> rather than silently dropping it.
/// </para>
/// </remarks>
public abstract class PdfReportPageSurface
{
    /// <summary>Gets the size of the page.</summary>
    public abstract PdfPageSize Size { get; }

    /// <summary>Gets the width of the page in points.</summary>
    public double Width => Size.WidthPoints;

    /// <summary>Gets the height of the page in points.</summary>
    public double Height => Size.HeightPoints;

    /// <summary>Draws one line of text.</summary>
    /// <param name="text">The text to draw; it must not contain a line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the baseline, in points from the top edge.</param>
    /// <param name="typeface">The face to set the text in.</param>
    /// <param name="fontSize">The size of the font in points.</param>
    /// <param name="color">The fill colour; black when omitted.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="typeface"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or the font size is not finite, or the size is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> contains a line break.</exception>
    public abstract PdfReportPageSurface DrawText(
        string text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize,
        PdfColor? color = null);

    /// <summary>Draws one line of text with the full text state of a style.</summary>
    /// <param name="text">The text to draw; it must not contain a line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline.</param>
    /// <param name="y">The y coordinate of the baseline.</param>
    /// <param name="style">The style that states the face, size, colour, spacing, scale and rise.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    public PdfReportPageSurface DrawText(string text, double x, double y, PdfTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        PageDrawing.ValidateText(text, x, y, style.FontSize);
        var line = new PdfTextLine(text, new PdfPoint(0d, 0d), 0d, 0d);
        return DrawTextLine(style, line, new PdfPoint(x, y));
    }

    /// <summary>Draws one laid-out line of a layout at an origin.</summary>
    /// <param name="style">The style the line was laid out with.</param>
    /// <param name="line">The line whose runs are drawn.</param>
    /// <param name="origin">The top-left corner of the layout box, added to every run start.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="style"/> or <paramref name="line"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="origin"/> is not finite.</exception>
    public abstract PdfReportPageSurface DrawTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin);

    /// <summary>Draws laid-out text, placing the top-left corner of its box at a point.</summary>
    /// <param name="layout">The layout to draw.</param>
    /// <param name="origin">The top-left corner of the box, in points from the top-left of the page.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="origin"/> is not finite.</exception>
    public abstract PdfReportPageSurface DrawTextLayout(PdfTextLayout layout, PdfPoint origin);

    /// <summary>Draws one straight line.</summary>
    /// <param name="from">The start point, in points from the top-left corner.</param>
    /// <param name="toPoint">The end point, in points from the top-left corner.</param>
    /// <param name="stroke">The line width, colour and dash pattern.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stroke"/> is <see langword="null"/>.</exception>
    public abstract PdfReportPageSurface DrawLine(PdfPoint from, PdfPoint toPoint, PdfStroke stroke);

    /// <summary>Draws a rectangle, filled, stroked, or both.</summary>
    /// <param name="rectangle">The rectangle, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rectangle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The rectangle encloses no area, or neither a fill nor a stroke is supplied.</exception>
    public abstract PdfReportPageSurface DrawRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke);

    /// <summary>Draws an ellipse that fills a rectangle.</summary>
    /// <param name="bounds">The box the ellipse fills, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bounds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The box encloses no area, or neither a fill nor a stroke is supplied.</exception>
    public abstract PdfReportPageSurface DrawEllipse(PdfRectangle bounds, PdfPaint? fill, PdfStroke? stroke);

    /// <summary>Draws a path, filled, stroked, or both.</summary>
    /// <param name="path">The path, in points from the top-left corner.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for no fill.</param>
    /// <param name="stroke">The outline, or <see langword="null"/> for no outline.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Neither a fill nor a stroke is supplied.</exception>
    public abstract PdfReportPageSurface DrawPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke);

    /// <summary>Saves the graphics state so a transform, clip or paint can be undone.</summary>
    /// <returns>This surface, so calls can be chained.</returns>
    public abstract PdfReportPageSurface SaveState();

    /// <summary>Restores the graphics state saved by the matching <see cref="SaveState"/>.</summary>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="InvalidOperationException">No save is waiting to be restored.</exception>
    public abstract PdfReportPageSurface RestoreState();

    /// <summary>Sets the opacity and blend mode of the painting that follows.</summary>
    /// <param name="alpha">The opacity of both fills and strokes, from 0 to 1.</param>
    /// <param name="blendMode">How a painted pixel is combined with what is already on the page.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The alpha or blend mode is not one the engine writes.</exception>
    public abstract PdfReportPageSurface SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal);

    /// <summary>Restricts subsequent drawing to the inside of a path.</summary>
    /// <param name="path">The clipping path, in points from the top-left corner.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fillRule"/> is not defined.</exception>
    public abstract PdfReportPageSurface SetClip(PdfPath path, PdfFillRule fillRule = PdfFillRule.NonZero);

    /// <summary>Concatenates a transform onto the current one for subsequent drawing.</summary>
    /// <param name="matrix">The transform, in the canvas's top-left coordinate system.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    public abstract PdfReportPageSurface SetTransform(SharpCorePDF.Domain.ValueObjects.PdfMatrix matrix);

    /// <summary>Fills a path with the colour the current selection states.</summary>
    /// <param name="path">The path, in the canvas's top-left coordinate system.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public abstract PdfReportPageSurface FillPath(PdfPath path);

    /// <summary>Strokes a path with the colour the current selection states.</summary>
    /// <param name="path">The path, in the canvas's top-left coordinate system.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public abstract PdfReportPageSurface StrokePath(PdfPath path);

    /// <summary>Selects a colour space by name and sets the colour a fill paints with.</summary>
    /// <param name="colorSpaceName">The name of the space, with or without its leading slash.</param>
    /// <param name="components">The components the space states, at least one, all finite.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The name is not a legal PDF name or a component is not finite.</exception>
    public abstract PdfReportPageSurface SetFillColor(string colorSpaceName, IReadOnlyList<double> components);

    /// <summary>Selects a colour space by name and sets the colour a stroke paints with.</summary>
    /// <param name="colorSpaceName">The name of the space, with or without its leading slash.</param>
    /// <param name="components">The components the space states, at least one, all finite.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The name is not a legal PDF name or a component is not finite.</exception>
    public abstract PdfReportPageSurface SetStrokeColor(string colorSpaceName, IReadOnlyList<double> components);

    /// <summary>Draws an image at an explicit size, detecting the format from its bytes.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF file.</param>
    /// <param name="x">The x coordinate of the top-left corner, in points from the left edge.</param>
    /// <param name="y">The y coordinate of the top-left corner, in points from the top edge.</param>
    /// <param name="width">The width the image occupies on the page, in points.</param>
    /// <param name="height">The height the image occupies on the page, in points.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The bytes are empty or are not a supported image.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or size is not finite, or a size is not positive.</exception>
    public abstract PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y, double width, double height);

    /// <summary>Draws a PNG, JPEG, BMP or GIF image at its natural size.</summary>
    /// <param name="image">The bytes of an image file.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The bytes are empty or are not a supported image.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    public abstract PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y);

    /// <summary>Draws a prepared image at an explicit size.</summary>
    /// <param name="image">The image, opened once and reusable across pages.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <param name="width">The width the image occupies on the page, in points.</param>
    /// <param name="height">The height the image occupies on the page, in points.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate or size is not finite, or a size is not positive.</exception>
    public abstract PdfReportPageSurface DrawImage(PdfImage image, double x, double y, double width, double height);

    /// <summary>Draws a prepared image at the size the file's own metadata states.</summary>
    /// <param name="image">The image, opened once and reusable across pages.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    public abstract PdfReportPageSurface DrawImage(PdfImage image, double x, double y);

    /// <summary>Registers a face as a resource of the page without drawing with it.</summary>
    /// <param name="typeface">The face to register.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeface"/> is <see langword="null"/>.</exception>
    public abstract PdfReportPageSurface RegisterFont(PdfTypeface typeface);

    /// <summary>Registers an image as a resource of the page without drawing it.</summary>
    /// <param name="image">The image to register.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    public abstract PdfReportPageSurface RegisterImage(PdfImage image);

    /// <summary>Adds an annotation to the page.</summary>
    /// <param name="annotation">The annotation; its rectangle uses PDF page space as <see cref="PdfAnnotation"/> defines.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="annotation"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The backend cannot write annotations yet.</exception>
    public abstract PdfReportPageSurface AddAnnotation(PdfAnnotation annotation);

    /// <summary>Adds a link annotation over a rectangle.</summary>
    /// <param name="bounds">The clickable rectangle in PDF page space.</param>
    /// <param name="uri">The absolute URL the link opens.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is blank.</exception>
    public PdfReportPageSurface AddLink(PdfRectangle bounds, string uri) =>
        AddAnnotation(PdfAnnotations.Link(bounds, uri));

    /// <summary>Adds a link annotation to a destination.</summary>
    /// <param name="bounds">The clickable rectangle in PDF page space.</param>
    /// <param name="destination">The destination; it must name exactly one of a page, a URL or a file.</param>
    /// <returns>This surface, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bounds"/> or <paramref name="destination"/> is <see langword="null"/>.</exception>
    public PdfReportPageSurface AddLink(PdfRectangle bounds, PdfDestination destination) =>
        AddAnnotation(PdfAnnotations.Link(bounds, destination));
}

/// <summary>Internal fast path for painting one non-justified line without building a layout.</summary>
internal interface IPdfReportDirectTextSurface
{
    /// <summary>Draws one line directly at a baseline.</summary>
    /// <param name="style">The style the line is drawn with.</param>
    /// <param name="text">The text to draw; it contains no line break.</param>
    /// <param name="x">The x coordinate of the start of the baseline.</param>
    /// <param name="y">The y coordinate of the baseline.</param>
    void DrawSpanText(PdfTextStyle style, ReadOnlySpan<char> text, double x, double y);
}

/// <summary>Internal operation-level drawing hooks used by the legacy canvas callback bridge.</summary>
internal interface IPdfReportPageSurfaceOperations
{
    /// <summary>Draws one full text operation, including spacing, scale and rise.</summary>
    /// <param name="operation">The text operation.</param>
    void DrawTextOperation(TextOperation operation);

    /// <summary>Draws a prepared embedded image at an explicit size.</summary>
    /// <param name="image">The prepared image.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <param name="width">The width in points.</param>
    /// <param name="height">The height in points.</param>
    void DrawEmbeddedImage(IEmbeddedImage image, double x, double y, double width, double height);
}
