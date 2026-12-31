using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Replays the operations a legacy canvas custom callback recorded onto a shared report surface.</summary>
internal static class PdfReportCanvasReplay
{
    public static void Paint(PdfPageCanvas canvas, PdfReportPageSurface surface)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(surface);

        foreach (var operation in canvas.Operations)
        {
            switch (operation)
            {
                case TextOperation text:
                    PaintText(text, surface);
                    break;

                case ImageOperation image:
                    if (surface is not IPdfReportPageSurfaceOperations rawImage)
                    {
                        throw new NotSupportedException(
                            "Replaying a legacy canvas image callback needs a report page surface adapter supplied by the report layout.");
                    }

                    rawImage.DrawEmbeddedImage(image.Image, image.X, image.Y, image.Width, image.Height);
                    break;

                case PathOperation path:
                    surface.DrawPath(path.Path, path.Fill, path.Stroke);
                    break;

                case SaveStateOperation:
                    surface.SaveState();
                    break;

                case RestoreStateOperation:
                    surface.RestoreState();
                    break;

                case AlphaOperation alpha:
                    surface.SetAlpha(alpha.Alpha, alpha.BlendMode);
                    break;

                case ClipOperation clip:
                    surface.SetClip(clip.Path, clip.FillRule);
                    break;

                case TransformOperation transform:
                    surface.SetTransform(transform.Matrix);
                    break;

                case ColorSpaceOperation colorSpace:
                    if (colorSpace.Stroke)
                    {
                        surface.SetStrokeColor(colorSpace.Name, colorSpace.Components);
                    }
                    else
                    {
                        surface.SetFillColor(colorSpace.Name, colorSpace.Components);
                    }

                    break;

                case SelectedColourPathOperation selected:
                    if (selected.Stroke)
                    {
                        surface.StrokePath(selected.Path);
                    }
                    else
                    {
                        surface.FillPath(selected.Path);
                    }

                    break;

                default:
                    throw new InvalidOperationException(
                        $"The page operation type '{operation.GetType().Name}' is not one the report surface can replay.");
            }
        }
    }

    private static void PaintText(TextOperation text, PdfReportPageSurface surface)
    {
        var style = new PdfTextStyle(
            text.Typeface,
            text.Size,
            text.Color,
            characterSpacing: text.CharacterSpacing,
            wordSpacing: text.WordSpacing,
            horizontalScale: text.HorizontalScale,
            rise: text.Rise);

        if (surface is IPdfReportPageSurfaceOperations raw)
        {
            raw.DrawTextOperation(text);
            return;
        }

        surface.DrawText(text.Text, text.X, text.Y, style);
    }
}
