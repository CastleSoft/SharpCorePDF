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
    public PdfReportVisualCell Cell { get; set; } = null!;

    public PdfReportVisualCellMetrics Metrics { get; set; } = null!;

    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public int StartLine { get; set; }

    public int LineCount { get; set; }

    public bool IsSplitChunk { get; set; }

    public bool SuppressTopEdge { get; set; }

    public bool SuppressBottomEdge { get; set; }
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
    private readonly List<(PdfReportFill Fill, PdfPaint Paint)> visualFillPaints = [];
    private readonly List<(PdfReportBorderSide Side, PdfStroke Stroke)> visualBorderStrokes = [];
    private readonly List<PdfReportVisualPageCell> visualPageCellPool = [];

    private PdfReportVisualPageCell AcquireVisualPageCell()
    {
        var pool = visualPageCellPool;

        if (pool.Count == 0)
        {
            return new PdfReportVisualPageCell();
        }

        var index = pool.Count - 1;
        var cell = pool[index];
        pool.RemoveAt(index);
        return cell;
    }

    private void RecycleVisualChunk(PdfReportVisualPageChunk chunk)
    {
        var cells = chunk.Cells;

        for (var index = 0; index < cells.Count; index++)
        {
            visualPageCellPool.Add(cells[index]);
        }

        cells.Clear();
    }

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

    private PdfPaint VisualFillPaint(PdfReportFill fill)
    {
        for (var index = 0; index < visualFillPaints.Count; index++)
        {
            if (visualFillPaints[index].Fill.Equals(fill))
            {
                return visualFillPaints[index].Paint;
            }
        }

        var paint = fill.ToPaint()!;

        if (visualFillPaints.Count < 32)
        {
            visualFillPaints.Add((fill, paint));
        }

        return paint;
    }

    private PdfStroke? VisualBorderStroke(PdfReportBorderSide side)
    {
        if (side.IsNone)
        {
            return null;
        }

        for (var index = 0; index < visualBorderStrokes.Count; index++)
        {
            if (visualBorderStrokes[index].Side.Equals(side))
            {
                return visualBorderStrokes[index].Stroke;
            }
        }

        var stroke = side.ToStroke()!;

        if (visualBorderStrokes.Count < 32)
        {
            visualBorderStrokes.Add((side, stroke));
        }

        return stroke;
    }

    private void EmitVisual(IPdfReportVisualOperation operation) => target!.AddVisual(operation);

    private void EmitVisualRectangle(double left, double upper, double right, double lower, PdfPaint fill)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualRectangle(left, upper, right, lower, fill);
            return;
        }

        EmitVisual(new PdfReportVisualRectangleFillOperation(
            new PdfRectangle(left, upper, right, lower),
            fill));
    }

    private void EmitVisualPathFill(PdfPath path, PdfPaint fill)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualPathFill(path, fill);
            return;
        }

        EmitVisual(new PdfReportVisualPathFillOperation(path, fill));
    }

    private void EmitVisualPathStroke(PdfPath path, PdfStroke stroke)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualPathStroke(path, stroke);
            return;
        }

        EmitVisual(new PdfReportVisualPathStrokeOperation(path, stroke));
    }

    private void EmitVisualLine(double x1, double y1, double x2, double y2, PdfStroke stroke)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualLine(x1, y1, x2, y2, stroke);
            return;
        }

        EmitVisual(new PdfReportVisualLineOperation(
            new PdfPoint(x1, y1),
            new PdfPoint(x2, y2),
            stroke));
    }

    private void EmitVisualTextLine(PdfTextStyle style, PdfTextLine line, double x, double y)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualText(style, line, x, y);
            return;
        }

        EmitVisual(new PdfReportVisualTextOperation(
            new PdfReportTextOperation(style, line, new PdfPoint(x, y))));
    }

    private void EmitVisualImageDraw(PdfImage image, double x, double y, double width, double height)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualImage(image, x, y, width, height);
            return;
        }

        EmitVisual(new PdfReportVisualImageOperation(image, x, y, width, height));
    }

    private void EmitVisualSave()
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualSave();
            return;
        }

        EmitVisual(new PdfReportVisualSaveOperation());
    }

    private void EmitVisualRestore()
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualRestore();
            return;
        }

        EmitVisual(new PdfReportVisualRestoreOperation());
    }

    private void EmitVisualClip(PdfPath path, PdfFillRule fillRule)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualClip(path, fillRule);
            return;
        }

        EmitVisual(new PdfReportVisualClipOperation(path, fillRule));
    }

    private void EmitVisualClipRectangle(double left, double upper, double right, double lower, PdfFillRule fillRule)
    {
        if (target is IPdfReportVisualFastTarget fast)
        {
            fast.AddVisualClipRectangle(left, upper, right, lower, fillRule);
            return;
        }

        EmitVisualClip(
            PdfReportVisualGeometry.RectanglePath(left, upper, right - left, lower - upper),
            fillRule);
    }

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

            var paint = VisualFillPaint(background);
            var radius = entry.Cell.Style.CornerRadius;

            if (radius.IsZero)
            {
                EmitVisualRectangle(left, top, left + width, top + height, paint);
            }
            else
            {
                EmitVisualPathFill(
                    PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, radius),
                    paint);
            }
        }

        _ = grid;
    }
}
