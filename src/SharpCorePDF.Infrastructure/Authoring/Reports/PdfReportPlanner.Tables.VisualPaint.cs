using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The measured cells of one visual table row and its resolved height.</summary>
internal sealed class PdfReportVisualRowLayout
{
    public PdfReportVisualRowLayout(
        int rowIndex,
        List<PdfReportVisualCellMetrics> metrics,
        double baseHeight,
        double height)
    {
        RowIndex = rowIndex;
        Metrics = metrics;
        BaseHeight = baseHeight;
        Height = height;
    }

    public int RowIndex { get; }

    public List<PdfReportVisualCellMetrics> Metrics { get; }

    public double BaseHeight { get; }

    public double Height { get; set; }
}

/// <summary>One cell placed on a visual table page chunk, ready to paint.</summary>
internal sealed class PdfReportVisualPageCell
{
    public PdfReportVisualCell Cell { get; init; } = null!;

    public PdfReportVisualCellMetrics Metrics { get; init; } = null!;

    public double Left { get; init; }

    public double Top { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public int StartLine { get; init; }

    public int LineCount { get; init; }

    public bool IsSplitChunk { get; init; }

    public bool SuppressTopEdge { get; init; }

    public bool SuppressBottomEdge { get; init; }
}

/// <summary>The cells placed on one table page chunk before painting.</summary>
internal sealed class PdfReportVisualPageChunk
{
    public List<PdfReportVisualPageCell> Cells { get; } = [];
}

/// <summary>Paints visual table page chunks through the report planner's target.</summary>
internal sealed partial class PdfReportPlanner
{
    private const double GeometryTolerance = 1e-6d;

    private void EmitVisualChunk(
        PdfReportVisualPageChunk chunk,
        PdfReportVisualTable grid,
        PdfReportTableOptions options)
    {
        if (chunk.Cells.Count == 0 || !target!.RequiresLineContent)
        {
            return;
        }

        var spacingInset = options.BorderCollapse == PdfReportBorderCollapse.Separate
            ? options.BorderSpacing / 2d
            : 0d;
        EmitVisualFills(chunk, grid, spacingInset);
        EmitVisualContent(chunk, grid, spacingInset);
        EmitVisualBorders(chunk, options, spacingInset);
    }

    private void EmitVisual(IPdfReportVisualOperation operation) => target!.AddVisual(operation);

    private static bool TryGetPaintedRect(
        PdfReportVisualPageCell entry,
        double spacingInset,
        out double left,
        out double top,
        out double width,
        out double height)
    {
        left = entry.Left + spacingInset;
        top = entry.Top + spacingInset;
        width = entry.Width - (2d * spacingInset);
        height = entry.Height - (2d * spacingInset);
        return width > GeometryTolerance && height > GeometryTolerance;
    }

    private static (double Left, double Top, double Width, double Height) ContentBox(
        PdfReportVisualPageCell entry,
        double left,
        double top,
        double width,
        double height)
    {
        var padding = entry.Cell.Padding;
        var contentLeft = left + padding.Left;
        var contentTop = top + padding.Top;
        var contentWidth = width - padding.Horizontal;
        var contentHeight = height - padding.Vertical;
        return (contentLeft, contentTop, contentWidth, contentHeight);
    }

    private void EmitVisualFills(PdfReportVisualPageChunk chunk, PdfReportVisualTable grid, double spacingInset)
    {
        foreach (var entry in chunk.Cells)
        {
            if (!TryGetPaintedRect(entry, spacingInset, out var left, out var top, out var width, out var height))
            {
                continue;
            }

            var background = entry.Cell.Style.Background;

            if (background.IsNone)
            {
                continue;
            }

            var paint = background.ToPaint();

            if (paint is null)
            {
                continue;
            }

            var radius = entry.Cell.Style.CornerRadius;

            if (radius.IsZero)
            {
                EmitVisual(new PdfReportVisualRectangleFillOperation(
                    new PdfRectangle(left, top, left + width, top + height),
                    paint));
            }
            else
            {
                EmitVisual(new PdfReportVisualPathFillOperation(
                    PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, radius),
                    paint));
            }
        }

        _ = grid;
    }

    private void EmitVisualContent(PdfReportVisualPageChunk chunk, PdfReportVisualTable grid, double spacingInset)
    {
        foreach (var entry in chunk.Cells)
        {
            if (!TryGetPaintedRect(entry, spacingInset, out var left, out var top, out var width, out var height))
            {
                continue;
            }

            var content = ContentBox(entry, left, top, width, height);

            if (content.Width <= GeometryTolerance || content.Height <= GeometryTolerance)
            {
                if (entry.Cell.IsText && entry.Metrics.Layout is { LineCount: 0 })
                {
                    continue;
                }

                if (!entry.Cell.IsText)
                {
                    continue;
                }
            }

            switch (entry.Cell.Cell.Content)
            {
                case PdfReportTextContent:
                    EmitVisualText(entry, content, grid);
                    break;

                case PdfReportImageContent image:
                    EmitVisualImage(entry, image, left, top, width, height, content);
                    break;

                case PdfReportCustomContent custom:
                    EmitVisualCustom(entry, custom, left, top, width, height, content);
                    break;
            }
        }
    }

    private void EmitVisualText(
        PdfReportVisualPageCell entry,
        (double Left, double Top, double Width, double Height) content,
        PdfReportVisualTable grid)
    {
        var layout = entry.Metrics.Layout;

        if (layout is null)
        {
            return;
        }

        var textBackground = entry.Cell.TextStyle.Background;

        if (!textBackground.IsNone && textBackground.ToPaint() is { } textPaint && content.Width > GeometryTolerance && content.Height > GeometryTolerance)
        {
            EmitVisual(new PdfReportVisualRectangleFillOperation(
                new PdfRectangle(content.Left, content.Top, content.Left + content.Width, content.Top + content.Height),
                textPaint));
        }

        if (content.Width <= GeometryTolerance)
        {
            return;
        }

        var startLine = entry.IsSplitChunk ? entry.StartLine : 0;
        var lineLimit = entry.IsSplitChunk ? entry.LineCount : layout.LineCount;
        var linesToDraw = Math.Max(0, Math.Min(lineLimit, layout.LineCount - startLine));

        if (linesToDraw == 0)
        {
            return;
        }

        var style = entry.Cell.ResolvedTextStyle;
        var ascent = PdfReportVisualGeometry.Ascent(style);
        var blockHeight = entry.IsSplitChunk
            ? linesToDraw * layout.LineHeight
            : layout.LineCount * layout.LineHeight;
        var verticalOffset = 0d;

        if (!entry.IsSplitChunk && content.Height > GeometryTolerance && blockHeight < content.Height)
        {
            verticalOffset = entry.Cell.VerticalAlignment switch
            {
                PdfReportVerticalAlignment.Center => (content.Height - blockHeight) / 2d,
                PdfReportVerticalAlignment.Bottom => content.Height - blockHeight,
                _ => 0d,
            };
        }

        var decorationStroke = entry.Cell.TextStyle.Underline || entry.Cell.TextStyle.StrikeThrough
            ? new PdfStroke(
                new PdfPaint(entry.Cell.TextStyle.ForegroundColor),
                Math.Max(0.25d, style.FontSize * 0.05d))
            : null;

        for (var offset = 0; offset < linesToDraw; offset++)
        {
            var line = layout.Lines[startLine + offset];
            var baseline = content.Top + verticalOffset + (offset * layout.LineHeight) + ascent;
            var origin = new PdfPoint(content.Left, baseline - line.Baseline);
            EmitVisual(new PdfReportVisualTextOperation(new PdfReportTextOperation(style, line, origin)));

            if (decorationStroke is null || line.Width <= 0d)
            {
                continue;
            }

            var startX = content.Left + line.Start.X;
            var endX = startX + line.Width;

            if (entry.Cell.TextStyle.Underline)
            {
                var underlineY = baseline + (style.FontSize * 0.1d);
                EmitVisual(new PdfReportVisualLineOperation(
                    new PdfPoint(startX, underlineY),
                    new PdfPoint(endX, underlineY),
                    decorationStroke));
            }

            if (entry.Cell.TextStyle.StrikeThrough)
            {
                var strikeY = baseline - (style.FontSize * 0.3d);
                EmitVisual(new PdfReportVisualLineOperation(
                    new PdfPoint(startX, strikeY),
                    new PdfPoint(endX, strikeY),
                    decorationStroke));
            }
        }

        _ = grid;
    }

    private void EmitVisualImage(
        PdfReportVisualPageCell entry,
        PdfReportImageContent image,
        double left,
        double top,
        double width,
        double height,
        (double Left, double Top, double Width, double Height) content)
    {
        if (content.Width <= GeometryTolerance || content.Height <= GeometryTolerance)
        {
            return;
        }

        var style = entry.Cell.ImageStyle;
        var natural = style.NaturalSize(image.Image.WidthPixels, image.Image.HeightPixels);
        var placement = style.Place(natural.Width, natural.Height, new PdfReportSize(content.Width, content.Height));
        var x = content.Left + placement.OffsetX;
        var y = content.Top + placement.OffsetY;

        EmitVisual(new PdfReportVisualSaveOperation());

        if (!entry.Cell.Style.CornerRadius.IsZero)
        {
            EmitVisual(new PdfReportVisualClipOperation(
                PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, entry.Cell.Style.CornerRadius),
                PdfFillRule.NonZero));
        }

        EmitVisual(new PdfReportVisualClipOperation(
            PdfReportVisualGeometry.RectanglePath(content.Left, content.Top, content.Width, content.Height),
            PdfFillRule.NonZero));
        EmitVisual(new PdfReportVisualImageOperation(image.Image, x, y, placement.Width, placement.Height));
        EmitVisual(new PdfReportVisualRestoreOperation());
    }

    private void EmitVisualCustom(
        PdfReportVisualPageCell entry,
        PdfReportCustomContent custom,
        double left,
        double top,
        double width,
        double height,
        (double Left, double Top, double Width, double Height) content)
    {
        if (content.Width <= GeometryTolerance || content.Height <= GeometryTolerance)
        {
            return;
        }

        var cellRect = new PdfRectangle(left, top, left + width, top + height);
        var contentRect = new PdfRectangle(content.Left, content.Top, content.Left + content.Width, content.Top + content.Height);
        var context = new PdfReportCellPaintContext(
            cellRect,
            contentRect,
            entry.Cell.RowIndex,
            entry.Cell.ColumnIndex,
            entry.Cell.ColumnSpan,
            entry.Cell.RowSpan,
            entry.Cell.Cell.AltText);

        EmitVisual(new PdfReportVisualSaveOperation());

        if (!entry.Cell.Style.CornerRadius.IsZero)
        {
            EmitVisual(new PdfReportVisualClipOperation(
                PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, entry.Cell.Style.CornerRadius),
                PdfFillRule.NonZero));
        }

        EmitVisual(new PdfReportVisualClipOperation(
            PdfReportVisualGeometry.RectanglePath(content.Left, content.Top, content.Width, content.Height),
            PdfFillRule.NonZero));
        EmitVisual(new PdfReportVisualCustomOperation(custom.Paint, context));
        EmitVisual(new PdfReportVisualRestoreOperation());
    }

}
