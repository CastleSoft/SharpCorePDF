using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure;

/// <summary>Internal operation hooks used by the backend-neutral report page surface adapter.</summary>
public sealed partial class PdfPageCanvas
{
    internal void RegisterReportFont(PdfTypeface typeface)
    {
        ArgumentNullException.ThrowIfNull(typeface);
        operations.Add(new FontResourceOperation(typeface));
    }

    internal void RegisterReportImage(PdfImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        operations.Add(new ImageResourceOperation(image.Content));
    }

    internal void AddReportTextOperation(TextOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (operation.Text.Length > 0)
        {
            operations.Add(operation);
        }
    }

    internal void DrawReportEmbeddedImage(IEmbeddedImage image, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(image);
        PageDrawing.ValidatePosition(x, y, nameof(x), nameof(y));
        PageDrawing.ValidateSize(width, height);
        AddImage(image, x, y, width, height);
    }
}
