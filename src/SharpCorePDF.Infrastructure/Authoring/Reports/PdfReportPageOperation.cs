using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The kind of drawing operation stored on a planned report page.</summary>
internal enum PdfReportPageOperationKind
{
    Text = 0,
    Line = 1,
    Rectangle = 2,
    Path = 3,
    Image = 4,
}

/// <summary>One drawing operation of a planned page, kept in drawing order.</summary>
internal readonly struct PdfReportPageOperation : IPdfReportPageItem
{
    private readonly PdfReportTextOperation text;
    private readonly PdfPoint from;
    private readonly PdfPoint to;
    private readonly PdfStroke? stroke;
    private readonly PdfRectangle? rectangle;
    private readonly PdfPaint? fill;
    private readonly PdfPath? path;
    private readonly PdfImage? image;
    private readonly double x;
    private readonly double y;
    private readonly double width;
    private readonly double height;
    private readonly PdfRectangle? clip;
    private readonly PdfReportPageOperationKind kind;

    private PdfReportPageOperation(
        PdfReportPageOperationKind kind,
        PdfReportTextOperation text = default,
        PdfPoint from = default,
        PdfPoint to = default,
        PdfStroke? stroke = null,
        PdfRectangle? rectangle = null,
        PdfPaint? fill = null,
        PdfPath? path = null,
        PdfImage? image = null,
        double x = 0d,
        double y = 0d,
        double width = 0d,
        double height = 0d,
        PdfRectangle? clip = null)
    {
        this.kind = kind;
        this.text = text;
        this.from = from;
        this.to = to;
        this.stroke = stroke;
        this.rectangle = rectangle;
        this.fill = fill;
        this.path = path;
        this.image = image;
        this.x = x;
        this.y = y;
        this.width = width;
        this.height = height;
        this.clip = clip;
    }

    /// <summary>Gets the operation kind.</summary>
    public PdfReportPageOperationKind Kind => kind;

    internal PdfReportTextOperation TextOperation => text;

    internal PdfPoint FromPoint => from;

    internal PdfPoint ToPoint => to;

    internal PdfStroke? StrokeData => stroke;

    internal PdfRectangle? RectangleBounds => rectangle;

    internal PdfPaint? FillPaint => fill;

    internal PdfPath? PathData => path;

    internal PdfImage? ImageData => image;

    internal double ImageX => x;

    internal double ImageY => y;

    internal double ImageWidth => width;

    internal double ImageHeight => height;

    internal PdfRectangle? ClipBounds => clip;

    /// <summary>Creates a text line operation.</summary>
    /// <param name="operation">The placed text line.</param>
    /// <returns>The operation.</returns>
    public static PdfReportPageOperation FromText(PdfReportTextOperation operation) =>
        new(PdfReportPageOperationKind.Text, text: operation);

    /// <summary>Creates a straight line operation.</summary>
    /// <param name="from">The start point in top-left page coordinates.</param>
    /// <param name="to">The end point in top-left page coordinates.</param>
    /// <param name="stroke">The stroke.</param>
    /// <returns>The operation.</returns>
    public static PdfReportPageOperation FromLine(PdfPoint from, PdfPoint to, PdfStroke stroke) =>
        new(PdfReportPageOperationKind.Line, from: from, to: to, stroke: stroke);

    /// <summary>Creates a rectangle operation.</summary>
    /// <param name="rectangle">The rectangle in top-left page coordinates.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for none.</param>
    /// <param name="stroke">The stroke, or <see langword="null"/> for none.</param>
    /// <returns>The operation.</returns>
    public static PdfReportPageOperation FromRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke) =>
        new(PdfReportPageOperationKind.Rectangle, rectangle: rectangle, fill: fill, stroke: stroke);

    /// <summary>Creates a path operation.</summary>
    /// <param name="path">The path in top-left page coordinates.</param>
    /// <param name="fill">The fill, or <see langword="null"/> for none.</param>
    /// <param name="stroke">The stroke, or <see langword="null"/> for none.</param>
    /// <returns>The operation.</returns>
    public static PdfReportPageOperation FromPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke) =>
        new(PdfReportPageOperationKind.Path, path: path, fill: fill, stroke: stroke);

    /// <summary>Creates an image operation.</summary>
    /// <param name="image">The prepared image.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <param name="width">The width in points.</param>
    /// <param name="height">The height in points.</param>
    /// <param name="clip">The clipping box, or <see langword="null"/> for none.</param>
    /// <returns>The operation.</returns>
    public static PdfReportPageOperation FromImage(
        PdfImage image,
        double x,
        double y,
        double width,
        double height,
        PdfRectangle? clip) =>
        new(
            PdfReportPageOperationKind.Image,
            image: image,
            x: x,
            y: y,
            width: width,
            height: height,
            clip: clip);

    /// <summary>Paints the operation onto a report page surface.</summary>
    /// <param name="surface">The surface to paint on.</param>
    public void Paint(PdfReportPageSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);

        switch (kind)
        {
            case PdfReportPageOperationKind.Text:
                surface.DrawTextLine(text.Style, text.Line, text.Origin);
                break;

            case PdfReportPageOperationKind.Line:
                surface.DrawLine(from, to, stroke!);
                break;

            case PdfReportPageOperationKind.Rectangle:
                surface.DrawRectangle(rectangle!, fill, stroke);
                break;

            case PdfReportPageOperationKind.Path:
                surface.DrawPath(path!, fill, stroke);
                break;

            case PdfReportPageOperationKind.Image:
                if (clip is { } bounds)
                {
                    surface.SaveState();
                    surface.SetClip(PageDrawing.RectanglePath(bounds));
                    surface.DrawImage(image!, x, y, width, height);
                    surface.RestoreState();
                }
                else
                {
                    surface.DrawImage(image!, x, y, width, height);
                }

                break;

            default:
                throw new InvalidOperationException(
                    $"The report page operation kind '{kind}' is not one the painter knows.");
        }
    }
}
