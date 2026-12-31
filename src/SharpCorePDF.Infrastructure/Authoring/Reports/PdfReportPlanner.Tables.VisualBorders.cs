using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Border conflict resolution and painting for visual table cells.</summary>
internal sealed partial class PdfReportPlanner
{
    private void EmitVisualBorders(PdfReportVisualPageChunk chunk, PdfReportTableOptions options, double spacingInset)
    {
        if (options.BorderCollapse == PdfReportBorderCollapse.Separate)
        {
            EmitSeparateBorders(chunk, spacingInset);
        }
        else
        {
            EmitCollapsedBorders(chunk);
        }
    }

    private void EmitSeparateBorders(PdfReportVisualPageChunk chunk, double spacingInset)
    {
        foreach (var entry in chunk.Cells)
        {
            if (!TryGetPaintedRect(entry, spacingInset, out var left, out var top, out var width, out var height))
            {
                continue;
            }

            var border = EffectiveBorder(entry);
            var radius = entry.Cell.Style.CornerRadius;

            if (!radius.IsZero
                && !border.Top.IsNone
                && border.Top == border.Right
                && border.Right == border.Bottom
                && border.Bottom == border.Left
                && border.Top.ToStroke() is { } uniformStroke)
            {
                EmitVisual(new PdfReportVisualPathStrokeOperation(
                    PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, radius),
                    uniformStroke));
                continue;
            }

            EmitStraightEdges(border, left, top, width, height);
        }
    }

    private void EmitStraightEdges(PdfReportBorder border, double left, double top, double width, double height)
    {
        var right = left + width;
        var bottom = top + height;

        if (border.Top.ToStroke() is { } topStroke)
        {
            EmitVisual(new PdfReportVisualLineOperation(new PdfPoint(left, top), new PdfPoint(right, top), topStroke));
        }

        if (border.Right.ToStroke() is { } rightStroke)
        {
            EmitVisual(new PdfReportVisualLineOperation(new PdfPoint(right, top), new PdfPoint(right, bottom), rightStroke));
        }

        if (border.Bottom.ToStroke() is { } bottomStroke)
        {
            EmitVisual(new PdfReportVisualLineOperation(new PdfPoint(left, bottom), new PdfPoint(right, bottom), bottomStroke));
        }

        if (border.Left.ToStroke() is { } leftStroke)
        {
            EmitVisual(new PdfReportVisualLineOperation(new PdfPoint(left, top), new PdfPoint(left, bottom), leftStroke));
        }
    }

    private static PdfReportBorder EffectiveBorder(PdfReportVisualPageCell entry)
    {
        var border = entry.Cell.Style.Border;

        if (!entry.SuppressTopEdge && !entry.SuppressBottomEdge)
        {
            return border;
        }

        return new PdfReportBorder(
            entry.SuppressTopEdge ? PdfReportBorderSide.None : border.Top,
            border.Right,
            entry.SuppressBottomEdge ? PdfReportBorderSide.None : border.Bottom,
            border.Left);
    }

    private void EmitCollapsedBorders(PdfReportVisualPageChunk chunk)
    {
        var groups = new Dictionary<(bool Horizontal, double Coordinate), List<CollapsedSegment>>();
        var order = 0;

        foreach (var entry in chunk.Cells)
        {
            if (!TryGetPaintedRect(entry, spacingInset: 0d, out var left, out var top, out var width, out var height))
            {
                continue;
            }

            var border = EffectiveBorder(entry);
            var right = Round6(left + width);
            var bottom = Round6(top + height);
            var roundedLeft = Round6(left);
            var roundedTop = Round6(top);

            AddBorderSegment(groups, true, roundedTop, roundedLeft, right, border.Top, order++);
            AddBorderSegment(groups, false, right, roundedTop, bottom, border.Right, order++);
            AddBorderSegment(groups, true, bottom, roundedLeft, right, border.Bottom, order++);
            AddBorderSegment(groups, false, roundedLeft, roundedTop, bottom, border.Left, order++);
        }

        if (groups.Count == 0)
        {
            return;
        }

        var keys = new List<(bool Horizontal, double Coordinate)>(groups.Keys);
        keys.Sort(static (left, right) =>
        {
            var compare = (left.Horizontal ? 0 : 1).CompareTo(right.Horizontal ? 0 : 1);
            return compare != 0 ? compare : left.Coordinate.CompareTo(right.Coordinate);
        });

        foreach (var key in keys)
        {
            var group = groups[key];
            group.Sort(static (left, right) => left.Order.CompareTo(right.Order));
            var endpoints = new List<double>(group.Count * 2);

            foreach (var segment in group)
            {
                endpoints.Add(segment.Start);
                endpoints.Add(segment.End);
            }

            endpoints.Sort();
            CompactEndpoints(endpoints);

            var merged = new ResolvedSegment?();

            for (var index = 0; index + 1 < endpoints.Count; index++)
            {
                var start = endpoints[index];
                var end = endpoints[index + 1];

                if (end - start <= GeometryTolerance)
                {
                    continue;
                }

                var midpoint = (start + end) / 2d;
                PdfReportBorderSide? winner = null;

                foreach (var segment in group)
                {
                    if (midpoint < segment.Start - GeometryTolerance || midpoint > segment.End + GeometryTolerance)
                    {
                        continue;
                    }

                    winner = winner is null ? segment.Side : PdfReportBorderSide.Collapse(winner.Value, segment.Side);
                }

                if (winner is null || winner.Value.IsNone)
                {
                    EmitResolvedBorder(ref merged, key.Horizontal, key.Coordinate);
                    continue;
                }

                if (merged is { } current
                    && current.Side == winner.Value
                    && Math.Abs(current.End - start) <= GeometryTolerance)
                {
                    merged = current with { End = end };
                    continue;
                }

                EmitResolvedBorder(ref merged, key.Horizontal, key.Coordinate);
                merged = new ResolvedSegment(key.Horizontal, key.Coordinate, start, end, winner.Value);
            }

            EmitResolvedBorder(ref merged, key.Horizontal, key.Coordinate);
        }
    }

    private static void AddBorderSegment(
        Dictionary<(bool Horizontal, double Coordinate), List<CollapsedSegment>> groups,
        bool horizontal,
        double coordinate,
        double start,
        double end,
        PdfReportBorderSide side,
        int order)
    {
        if (side.IsNone)
        {
            return;
        }

        var key = (horizontal, coordinate);

        if (!groups.TryGetValue(key, out var list))
        {
            list = new List<CollapsedSegment>(4);
            groups[key] = list;
        }

        list.Add(new CollapsedSegment(horizontal, coordinate, start, end, side, order));
    }

    private static void CompactEndpoints(List<double> endpoints)
    {
        var write = 0;

        for (var read = 0; read < endpoints.Count; read++)
        {
            if (write > 0 && Math.Abs(endpoints[read] - endpoints[write - 1]) <= GeometryTolerance)
            {
                continue;
            }

            endpoints[write++] = endpoints[read];
        }

        if (write < endpoints.Count)
        {
            endpoints.RemoveRange(write, endpoints.Count - write);
        }
    }

    private void EmitResolvedBorder(ref ResolvedSegment? segment, bool horizontal, double coordinate)
    {
        if (segment is not { } resolved || resolved.Side.ToStroke() is not { } stroke)
        {
            segment = null;
            return;
        }

        if (horizontal)
        {
            EmitVisual(new PdfReportVisualLineOperation(
                new PdfPoint(resolved.Start, coordinate),
                new PdfPoint(resolved.End, coordinate),
                stroke));
        }
        else
        {
            EmitVisual(new PdfReportVisualLineOperation(
                new PdfPoint(coordinate, resolved.Start),
                new PdfPoint(coordinate, resolved.End),
                stroke));
        }

        segment = null;
    }

    private static double Round6(double value) => Math.Round(value, 6);

    private readonly record struct CollapsedSegment(
        bool Horizontal,
        double Coordinate,
        double Start,
        double End,
        PdfReportBorderSide Side,
        int Order);

    private readonly record struct ResolvedSegment(
        bool Horizontal,
        double Coordinate,
        double Start,
        double End,
        PdfReportBorderSide Side);
}
