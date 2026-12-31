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
