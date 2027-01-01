using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Paints report drawing calls onto a <see cref="PdfDocumentBuilder"/> page canvas.</summary>
internal sealed class PdfReportBuilderPageSurface : PdfReportPageSurface, IPdfReportPageSurfaceOperations
{
    private readonly PdfPageCanvas canvas;

    internal PdfReportBuilderPageSurface(PdfPageCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        this.canvas = canvas;
    }

    internal PdfPageCanvas Canvas => canvas;

    public override PdfPageSize Size => canvas.Size;

    public override PdfReportPageSurface DrawText(
        string text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize,
        PdfColor? color = null)
    {
        canvas.DrawText(text, x, y, typeface, fontSize, color);
        return this;
    }

    public override PdfReportPageSurface DrawTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin)
    {
        PdfReportSurfaceValidation.ValidateTextLine(style, line, origin);
        canvas.DrawTextLine(style, line, origin);
        return this;
    }

    public override PdfReportPageSurface DrawTextLayout(PdfTextLayout layout, PdfPoint origin)
    {
        canvas.DrawTextLayout(layout, origin);
        return this;
    }

    public override PdfReportPageSurface DrawLine(PdfPoint from, PdfPoint toPoint, PdfStroke stroke)
    {
        canvas.DrawLine(from, toPoint, stroke);
        return this;
    }

    public override PdfReportPageSurface DrawRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke)
    {
        canvas.DrawRectangle(rectangle, fill, stroke);
        return this;
    }

    public override PdfReportPageSurface DrawEllipse(PdfRectangle bounds, PdfPaint? fill, PdfStroke? stroke)
    {
        canvas.DrawEllipse(bounds, fill, stroke);
        return this;
    }

    public override PdfReportPageSurface DrawPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke)
    {
        canvas.DrawPath(path, fill, stroke);
        return this;
    }

    public override PdfReportPageSurface SaveState()
    {
        canvas.SaveState();
        return this;
    }

    public override PdfReportPageSurface RestoreState()
    {
        canvas.RestoreState();
        return this;
    }

    public override PdfReportPageSurface SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal)
    {
        canvas.SetAlpha(alpha, blendMode);
        return this;
    }

    public override PdfReportPageSurface SetClip(PdfPath path, PdfFillRule fillRule = PdfFillRule.NonZero)
    {
        canvas.SetClip(path, fillRule);
        return this;
    }

    public override PdfReportPageSurface SetTransform(SharpCorePDF.Domain.ValueObjects.PdfMatrix matrix)
    {
        canvas.SetTransform(matrix);
        return this;
    }

    public override PdfReportPageSurface FillPath(PdfPath path)
    {
        canvas.FillPath(path);
        return this;
    }

    public override PdfReportPageSurface StrokePath(PdfPath path)
    {
        canvas.StrokePath(path);
        return this;
    }

    public override PdfReportPageSurface SetFillColor(string colorSpaceName, IReadOnlyList<double> components)
    {
        canvas.SetFillColor(colorSpaceName, components);
        return this;
    }

    public override PdfReportPageSurface SetStrokeColor(string colorSpaceName, IReadOnlyList<double> components)
    {
        canvas.SetStrokeColor(colorSpaceName, components);
        return this;
    }

    public override PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y, double width, double height)
    {
        canvas.DrawImage(image, x, y, width, height);
        return this;
    }

    public override PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y)
    {
        canvas.DrawImage(image, x, y);
        return this;
    }

    public override PdfReportPageSurface DrawImage(PdfImage image, double x, double y, double width, double height)
    {
        canvas.DrawImage(image, x, y, width, height);
        return this;
    }

    public override PdfReportPageSurface DrawImage(PdfImage image, double x, double y)
    {
        canvas.DrawImage(image, x, y);
        return this;
    }

    public override PdfReportPageSurface RegisterFont(PdfTypeface typeface)
    {
        canvas.RegisterReportFont(typeface);
        return this;
    }

    public override PdfReportPageSurface RegisterImage(PdfImage image)
    {
        canvas.RegisterReportImage(image);
        return this;
    }

    public override PdfReportPageSurface AddAnnotation(PdfAnnotation annotation)
    {
        PdfReportAnnotationSupport.ValidateLink(annotation);
        canvas.AddReportAnnotation(annotation);
        return this;
    }

    void IPdfReportPageSurfaceOperations.DrawTextOperation(TextOperation operation) =>
        canvas.AddReportTextOperation(operation);

    void IPdfReportPageSurfaceOperations.DrawEmbeddedImage(
        IEmbeddedImage image,
        double x,
        double y,
        double width,
        double height) =>
        canvas.DrawReportEmbeddedImage(image, x, y, width, height);
}

/// <summary>Paints report drawing calls onto a streaming writer page.</summary>
internal sealed class PdfReportStreamingPageSurface : PdfReportPageSurface, IPdfReportPageSurfaceOperations, IPdfReportDirectTextSurface
{
    private readonly PdfStreamingPage page;

    internal PdfReportStreamingPageSurface(PdfStreamingPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        this.page = page;
    }

    internal PdfStreamingPage Page => page;

    public override PdfPageSize Size => page.Size;

    public override PdfReportPageSurface DrawText(
        string text,
        double x,
        double y,
        PdfTypeface typeface,
        double fontSize,
        PdfColor? color = null)
    {
        page.DrawText(text, x, y, typeface, fontSize, color ?? PdfColor.Black);
        return this;
    }

    public override PdfReportPageSurface DrawTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin)
    {
        PdfReportSurfaceValidation.ValidateTextLine(style, line, origin);
        page.DrawReportTextLine(style, line, origin);
        return this;
    }

    void IPdfReportDirectTextSurface.DrawSpanText(PdfTextStyle style, ReadOnlySpan<char> text, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(style);

        if (text.IsEmpty)
        {
            return;
        }

        PageDrawing.ValidateText(text, x, y, style.FontSize);
        page.DrawReportTextSpan(style, text, x, y);
    }

    public override PdfReportPageSurface DrawTextLayout(PdfTextLayout layout, PdfPoint origin)
    {
        page.DrawTextLayout(layout, origin);
        return this;
    }

    public override PdfReportPageSurface DrawLine(PdfPoint from, PdfPoint toPoint, PdfStroke stroke)
    {
        page.DrawLine(from, toPoint, stroke);
        return this;
    }

    public override PdfReportPageSurface DrawRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke)
    {
        page.DrawRectangle(rectangle, fill, stroke);
        return this;
    }

    internal void DrawRectangleCoordinates(double left, double upper, double right, double lower, PdfPaint fill) =>
        page.DrawReportRectangle(left, upper, right, lower, fill);

    internal void SetClipCoordinates(double left, double upper, double right, double lower, PdfFillRule fillRule) =>
        page.SetReportClipRectangle(left, upper, right, lower, fillRule);

    public override PdfReportPageSurface DrawEllipse(PdfRectangle bounds, PdfPaint? fill, PdfStroke? stroke)
    {
        page.DrawEllipse(bounds, fill, stroke);
        return this;
    }

    public override PdfReportPageSurface DrawPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke)
    {
        page.DrawPath(path, fill, stroke);
        return this;
    }

    public override PdfReportPageSurface SaveState()
    {
        page.SaveState();
        return this;
    }

    public override PdfReportPageSurface RestoreState()
    {
        page.RestoreState();
        return this;
    }

    public override PdfReportPageSurface SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal)
    {
        page.SetAlpha(alpha, blendMode);
        return this;
    }

    public override PdfReportPageSurface SetClip(PdfPath path, PdfFillRule fillRule = PdfFillRule.NonZero)
    {
        page.SetClip(path, fillRule);
        return this;
    }

    public override PdfReportPageSurface SetTransform(SharpCorePDF.Domain.ValueObjects.PdfMatrix matrix)
    {
        page.SetTransform(matrix);
        return this;
    }

    public override PdfReportPageSurface FillPath(PdfPath path)
    {
        page.FillPath(path);
        return this;
    }

    public override PdfReportPageSurface StrokePath(PdfPath path)
    {
        page.StrokePath(path);
        return this;
    }

    public override PdfReportPageSurface SetFillColor(string colorSpaceName, IReadOnlyList<double> components)
    {
        page.SetFillColor(colorSpaceName, components);
        return this;
    }

    public override PdfReportPageSurface SetStrokeColor(string colorSpaceName, IReadOnlyList<double> components)
    {
        page.SetStrokeColor(colorSpaceName, components);
        return this;
    }

    public override PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y, double width, double height)
    {
        page.DrawImage(image, x, y, width, height);
        return this;
    }

    public override PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y)
    {
        page.DrawImage(image, x, y);
        return this;
    }

    public override PdfReportPageSurface DrawImage(PdfImage image, double x, double y, double width, double height)
    {
        page.DrawImage(image, x, y, width, height);
        return this;
    }

    public override PdfReportPageSurface DrawImage(PdfImage image, double x, double y)
    {
        page.DrawImage(image, x, y);
        return this;
    }

    public override PdfReportPageSurface RegisterFont(PdfTypeface typeface)
    {
        page.RegisterReportFont(typeface);
        return this;
    }

    public override PdfReportPageSurface RegisterImage(PdfImage image)
    {
        page.RegisterReportImage(image);
        return this;
    }

    public override PdfReportPageSurface AddAnnotation(PdfAnnotation annotation)
    {
        PdfReportAnnotationSupport.ValidateLink(annotation);
        var rectangle = annotation.Rectangle;
        var topLeft = new PdfRectangle(
            rectangle.Left,
            page.Height - rectangle.Top,
            rectangle.Right,
            page.Height - rectangle.Bottom);
        var destination = annotation.Destination!;
        var effective = destination.Uri is { } uri
            ? new PdfDestination { Uri = uri }
            : destination;
        page.AddLink(topLeft, effective);
        return this;
    }

    void IPdfReportPageSurfaceOperations.DrawTextOperation(TextOperation operation) =>
        page.DrawReportTextOperation(operation);

    void IPdfReportPageSurfaceOperations.DrawEmbeddedImage(
        IEmbeddedImage image,
        double x,
        double y,
        double width,
        double height) =>
        page.DrawReportEmbeddedImage(image, x, y, width, height);
}

/// <summary>Validates annotations both report page surface adapters accept.</summary>
internal static class PdfReportAnnotationSupport
{
    public static void ValidateLink(PdfAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);

        if (annotation.Kind != PdfAnnotationKind.Link)
        {
            throw new NotSupportedException(
                $"The report page surface currently writes link annotations only, not {annotation.Kind} annotations.");
        }

        var problems = annotation.Validate();

        if (problems.Count > 0)
        {
            throw new ArgumentException(
                $"The link annotation is not valid: {string.Join(" ", problems)}",
                nameof(annotation));
        }
    }
}

/// <summary>Shared validation for the report page surface adapters.</summary>
internal static class PdfReportSurfaceValidation
{
    public static void ValidateTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(line);
        PageDrawing.ValidatePosition(origin.X, origin.Y, nameof(origin), nameof(origin));

        foreach (var run in line.Runs)
        {
            if (run.Text.Length > 0)
            {
                PageDrawing.ValidateText(run.Text, origin.X + run.Start.X, origin.Y + run.Start.Y, style.FontSize);
            }
        }
    }
}
