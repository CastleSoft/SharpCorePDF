using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

/// <summary>Internal drawing hooks used by the backend-neutral report page surface adapter.</summary>
public sealed partial class PdfStreamingPage
{
    internal void DrawReportTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(line);
        owner.EnsurePageActive(this);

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

    internal void DrawReportRectangle(double left, double upper, double right, double lower, PdfPaint fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(left, upper, nameof(left), nameof(upper));
        PageDrawing.ValidatePosition(right, lower, nameof(right), nameof(lower));

        if (right - left <= 0d || lower - upper <= 0d)
        {
            throw new ArgumentException(
                "A rectangle drawn on a page needs a width and a height greater than zero.",
                nameof(left));
        }

        owner.ContentBuilder.DrawCanvasRectangle(left, upper, right, lower, Height, fill, stroke: null);
    }

    internal void SetReportClipRectangle(double left, double upper, double right, double lower, PdfFillRule fillRule)
    {
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(left, upper, nameof(left), nameof(upper));
        PageDrawing.ValidatePosition(right, lower, nameof(right), nameof(lower));

        if (right - left <= 0d || lower - upper <= 0d)
        {
            throw new ArgumentException(
                "A clipping rectangle drawn on a page needs a width and a height greater than zero.",
                nameof(left));
        }

        owner.ContentBuilder.SetCanvasClipRectangle(left, upper, right, lower, Height, fillRule);
    }

    internal void DrawReportTextSpan(PdfTextStyle style, ReadOnlySpan<char> text, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(style);
        owner.EnsurePageActive(this);

        if (text.IsEmpty)
        {
            return;
        }

        TextLayoutWriter.Write(
            owner.ContentBuilder,
            Height,
            text,
            x,
            y,
            style.Typeface,
            style.FontSize,
            style.Color,
            style.CharacterSpacing,
            style.WordSpacing,
            style.HorizontalScale,
            style.Rise,
            owner.PageResources);
    }

    internal void DrawReportTextOperation(TextOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        owner.EnsurePageActive(this);

        if (operation.Text.Length == 0)
        {
            return;
        }

        TextLayoutWriter.Write(
            owner.ContentBuilder,
            Height,
            operation.Text,
            operation.X,
            operation.Y,
            operation.Typeface,
            operation.Size,
            operation.Color,
            operation.CharacterSpacing,
            operation.WordSpacing,
            operation.HorizontalScale,
            operation.Rise,
            owner.PageResources);
    }

    internal void DrawReportEmbeddedImage(IEmbeddedImage image, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(image);
        owner.EnsurePageActive(this);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageDrawing.ValidateSize(width, height);
        PageContentWriter.WriteImage(owner.ContentBuilder, Height, image, x, y, width, height, owner.PageResources);
    }

    internal void RegisterReportFont(PdfTypeface typeface)
    {
        ArgumentNullException.ThrowIfNull(typeface);
        owner.EnsurePageActive(this);
        owner.PageResources.Font(typeface);
    }

    internal void RegisterReportImage(PdfImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        owner.EnsurePageActive(this);
        owner.PageResources.Image(image.Content);
    }
}
