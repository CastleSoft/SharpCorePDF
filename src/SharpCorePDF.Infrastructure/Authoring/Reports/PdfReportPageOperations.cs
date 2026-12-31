using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One ordered item of a planned report page.</summary>
internal interface IPdfReportPageItem;

/// <summary>One drawing operation of a planned report page, in the surface's top-left coordinates.</summary>
internal interface IPdfReportPageOperation : IPdfReportPageItem;

/// <summary>One styled text fragment positioned by its baseline.</summary>
/// <param name="Text">The text to draw.</param>
/// <param name="X">The x coordinate of the baseline start.</param>
/// <param name="Y">The y coordinate of the baseline.</param>
/// <param name="Style">The full text state, including rise, spacing and scale.</param>
internal sealed record PdfReportStyledTextOperation(string Text, double X, double Y, PdfTextStyle Style) : IPdfReportPageOperation;

/// <summary>One filled or stroked rectangle.</summary>
/// <param name="Bounds">The rectangle in top-left coordinates.</param>
/// <param name="Fill">The fill, or <see langword="null"/>.</param>
/// <param name="Stroke">The stroke, or <see langword="null"/>.</param>
internal sealed record PdfReportRectangleOperation(PdfRectangle Bounds, PdfPaint? Fill, PdfStroke? Stroke) : IPdfReportPageOperation;

/// <summary>One straight rule.</summary>
/// <param name="From">The start point in top-left coordinates.</param>
/// <param name="To">The end point in top-left coordinates.</param>
/// <param name="Stroke">The line stroke.</param>
internal sealed record PdfReportLineOperation(PdfPoint From, PdfPoint To, PdfStroke Stroke) : IPdfReportPageOperation;

/// <summary>One prepared image drawn at an explicit position and size.</summary>
/// <param name="Image">The prepared image.</param>
/// <param name="X">The left edge in top-left coordinates.</param>
/// <param name="Y">The top edge in top-left coordinates.</param>
/// <param name="Width">The drawn width in points.</param>
/// <param name="Height">The drawn height in points.</param>
internal sealed record PdfReportImageOperation(PdfImage Image, double X, double Y, double Width, double Height) : IPdfReportPageOperation;

/// <summary>One annotation whose rectangle is in PDF page space.</summary>
/// <param name="Annotation">The annotation to add.</param>
internal sealed record PdfReportAnnotationOperation(PdfAnnotation Annotation) : IPdfReportPageOperation;

/// <summary>One heading bookmark a planner sends to a navigation-aware target.</summary>
/// <param name="Level">The zero-based nesting level, contiguous from zero.</param>
/// <param name="Title">The bookmark title.</param>
/// <param name="Destination">The destination in document page numbers.</param>
/// <param name="IsOpen">Whether the bookmark shows its children by default.</param>
internal sealed record PdfReportOutlineEntry(int Level, string Title, PdfDestination Destination, bool IsOpen);

/// <summary>One resolved report anchor: its report-relative page and its document destination.</summary>
/// <param name="ReportPageNumber">The one-based page number within the report.</param>
/// <param name="Destination">The destination in document page numbers.</param>
internal sealed record PdfReportAnchor(int ReportPageNumber, PdfDestination Destination);

/// <summary>Builds the nested bookmark tree of the planner's flattened heading entries.</summary>
internal static class PdfReportOutlineBuilder
{
    public static IReadOnlyList<PdfOutlineItem> Build(IReadOnlyList<PdfReportOutlineEntry> entries)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var roots = new List<OutlineNode>();
        var stack = new List<OutlineNode>();

        foreach (var entry in entries)
        {
            while (stack.Count > entry.Level)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            var node = new OutlineNode(entry);

            if (stack.Count == 0)
            {
                roots.Add(node);
            }
            else
            {
                stack[^1].Children.Add(node);
            }

            stack.Add(node);
        }

        return [.. roots.Select(ToItem)];

        static PdfOutlineItem ToItem(OutlineNode node) => new()
        {
            Title = node.Entry.Title,
            Destination = node.Entry.Destination,
            IsOpen = node.Entry.IsOpen,
            Children = node.Children.Count == 0 ? [] : [.. node.Children.Select(ToItem)],
        };
    }

    private sealed class OutlineNode(PdfReportOutlineEntry entry)
    {
        public PdfReportOutlineEntry Entry { get; } = entry;

        public List<OutlineNode> Children { get; } = [];
    }
}

/// <summary>Applies a planned page operation to a shared report page surface.</summary>
internal static class PdfReportOperationPainter
{
    public static void Paint(IPdfReportPageOperation operation, PdfReportPageSurface surface)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(surface);

        switch (operation)
        {
            case PdfReportStyledTextOperation text:
                surface.DrawText(text.Text, text.X, text.Y, text.Style);
                break;

            case PdfReportRectangleOperation rectangle:
                surface.DrawRectangle(rectangle.Bounds, rectangle.Fill, rectangle.Stroke);
                break;

            case PdfReportLineOperation line:
                surface.DrawLine(line.From, line.To, line.Stroke);
                break;

            case PdfReportImageOperation image:
                surface.DrawImage(image.Image, image.X, image.Y, image.Width, image.Height);
                break;

            case PdfReportAnnotationOperation annotation:
                surface.AddAnnotation(annotation.Annotation);
                break;

            default:
                throw new InvalidOperationException(
                    $"The page operation type '{operation.GetType().Name}' is not one the report painter knows.");
        }
    }
}
