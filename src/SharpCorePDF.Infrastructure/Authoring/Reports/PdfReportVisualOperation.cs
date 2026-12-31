using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One backend-neutral drawing operation on a planned report page.</summary>
internal interface IPdfReportVisualOperation : IPdfReportPageItem;

/// <summary>A placed text line operation on a page that carries visual drawing operations.</summary>
/// <param name="Text">The placed text line.</param>
internal sealed record PdfReportVisualTextOperation(PdfReportTextOperation Text) : IPdfReportVisualOperation;

/// <summary>A filled rectangle.</summary>
/// <param name="Rectangle">The rectangle, in authoring top-left coordinates.</param>
/// <param name="Fill">The fill.</param>
internal sealed record PdfReportVisualRectangleFillOperation(PdfRectangle Rectangle, PdfPaint Fill) : IPdfReportVisualOperation;

/// <summary>A filled path, used for rounded cell backgrounds.</summary>
/// <param name="Path">The path, in authoring top-left coordinates.</param>
/// <param name="Fill">The fill.</param>
internal sealed record PdfReportVisualPathFillOperation(PdfPath Path, PdfPaint Fill) : IPdfReportVisualOperation;

/// <summary>A stroked path, used for a rounded uniform cell border.</summary>
/// <param name="Path">The path, in authoring top-left coordinates.</param>
/// <param name="Stroke">The stroke.</param>
internal sealed record PdfReportVisualPathStrokeOperation(PdfPath Path, PdfStroke Stroke) : IPdfReportVisualOperation;

/// <summary>One straight border segment.</summary>
/// <param name="From">The start point.</param>
/// <param name="ToPoint">The end point.</param>
/// <param name="Stroke">The stroke.</param>
internal sealed record PdfReportVisualLineOperation(PdfPoint From, PdfPoint ToPoint, PdfStroke Stroke) : IPdfReportVisualOperation;

/// <summary>One image drawn at a placed size.</summary>
/// <param name="Image">The prepared image.</param>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The placed width.</param>
/// <param name="Height">The placed height.</param>
internal sealed record PdfReportVisualImageOperation(
    PdfImage Image,
    double X,
    double Y,
    double Width,
    double Height) : IPdfReportVisualOperation;

/// <summary>Saves the graphics state before a clip or custom cell.</summary>
internal sealed record PdfReportVisualSaveOperation : IPdfReportVisualOperation;

/// <summary>Restores the graphics state after a clip or custom cell.</summary>
internal sealed record PdfReportVisualRestoreOperation : IPdfReportVisualOperation;

/// <summary>Clips subsequent drawing to a path.</summary>
/// <param name="Path">The clipping path.</param>
/// <param name="FillRule">The clip fill rule.</param>
internal sealed record PdfReportVisualClipOperation(PdfPath Path, PdfFillRule FillRule) : IPdfReportVisualOperation;

/// <summary>Invokes a custom cell painter during emission.</summary>
/// <param name="Paint">The caller callback.</param>
/// <param name="Context">The cell geometry and merge context.</param>
internal sealed record PdfReportVisualCustomOperation(
    Action<PdfReportCellPaintContext, PdfReportPageSurface> Paint,
    PdfReportCellPaintContext Context) : IPdfReportVisualOperation;

/// <summary>Applies a visual operation to a report page surface.</summary>
internal static class PdfReportVisualOperationPainter
{
    /// <summary>Paints one operation on the active page surface.</summary>
    /// <param name="surface">The page surface.</param>
    /// <param name="operation">The operation to paint.</param>
    public static void Paint(PdfReportPageSurface surface, IPdfReportVisualOperation operation)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(operation);

        switch (operation)
        {
            case PdfReportVisualTextOperation text:
                surface.DrawTextLine(text.Text.Style, text.Text.Line, text.Text.Origin);
                break;

            case PdfReportVisualRectangleFillOperation rectangle:
                surface.DrawRectangle(rectangle.Rectangle, rectangle.Fill, stroke: null);
                break;

            case PdfReportVisualPathFillOperation fill:
                surface.DrawPath(fill.Path, fill.Fill, stroke: null);
                break;

            case PdfReportVisualPathStrokeOperation pathStroke:
                surface.DrawPath(pathStroke.Path, fill: null, pathStroke.Stroke);
                break;

            case PdfReportVisualLineOperation line:
                surface.DrawLine(line.From, line.ToPoint, line.Stroke);
                break;

            case PdfReportVisualImageOperation image:
                surface.DrawImage(image.Image, image.X, image.Y, image.Width, image.Height);
                break;

            case PdfReportVisualSaveOperation:
                surface.SaveState();
                break;

            case PdfReportVisualRestoreOperation:
                surface.RestoreState();
                break;

            case PdfReportVisualClipOperation clip:
                surface.SetClip(clip.Path, clip.FillRule);
                break;

            case PdfReportVisualCustomOperation custom:
                custom.Paint(custom.Context, surface);
                break;

            default:
                throw new InvalidOperationException(
                    $"The visual report operation type '{operation.GetType().Name}' is not one the painter knows.");
        }
    }
}
