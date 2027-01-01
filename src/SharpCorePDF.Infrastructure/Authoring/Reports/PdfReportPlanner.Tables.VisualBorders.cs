using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Border conflict resolution and painting for visual table cells.</summary>
internal sealed partial class PdfReportPlanner
{
    private readonly List<CollapsedSegment> collapsedSegments = [];
    private readonly List<double> collapsedEndpoints = [];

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
                && VisualBorderStroke(border.Top) is { } uniformStroke)
            {
                EmitVisualPathStroke(
                    PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, radius),
                    uniformStroke);
                continue;
            }

            EmitStraightEdges(border, left, top, width, height);
        }
    }

    private void EmitStraightEdges(PdfReportBorder border, double left, double top, double width, double height)
    {
        var right = left + width;
        var bottom = top + height;

        if (VisualBorderStroke(border.Top) is { } topStroke)
        {
            EmitVisualLine(left, top, right, top, topStroke);
        }

        if (VisualBorderStroke(border.Right) is { } rightStroke)
        {
            EmitVisualLine(right, top, right, bottom, rightStroke);
        }

        if (VisualBorderStroke(border.Bottom) is { } bottomStroke)
        {
            EmitVisualLine(left, bottom, right, bottom, bottomStroke);
        }

        if (VisualBorderStroke(border.Left) is { } leftStroke)
        {
            EmitVisualLine(left, top, left, bottom, leftStroke);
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
        var segments = collapsedSegments;
        CollectCollapsedSegments(chunk);

        if (segments.Count == 0)
        {
            return;
        }

        segments.Sort(CompareCollapsedSegments);

        var groupStart = 0;

        while (groupStart < segments.Count)
        {
            var horizontal = segments[groupStart].Horizontal;
            var coordinate = segments[groupStart].Coordinate;
            var groupEnd = groupStart + 1;

            while (groupEnd < segments.Count
                && segments[groupEnd].Horizontal == horizontal
                && segments[groupEnd].Coordinate.CompareTo(coordinate) == 0)
            {
                groupEnd++;
            }

            EmitCollapsedGroup(segments, groupStart, groupEnd, horizontal, coordinate);
            groupStart = groupEnd;
        }
    }

    private void CollectCollapsedSegments(PdfReportVisualPageChunk chunk)
    {
        var segments = collapsedSegments;
        segments.Clear();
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

            AddBorderSegment(segments, true, roundedTop, roundedLeft, right, border.Top, order++);
            AddBorderSegment(segments, false, right, roundedTop, bottom, border.Right, order++);
            AddBorderSegment(segments, true, bottom, roundedLeft, right, border.Bottom, order++);
            AddBorderSegment(segments, false, roundedLeft, roundedTop, bottom, border.Left, order++);
        }
    }

    private static int CompareCollapsedSegments(CollapsedSegment left, CollapsedSegment right)
    {
        var compare = (left.Horizontal ? 0 : 1).CompareTo(right.Horizontal ? 0 : 1);

        if (compare != 0)
        {
            return compare;
        }

        compare = left.Coordinate.CompareTo(right.Coordinate);
        return compare != 0 ? compare : left.Order.CompareTo(right.Order);
    }

    private void EmitCollapsedGroup(
        List<CollapsedSegment> segments,
        int groupStart,
        int groupEnd,
        bool horizontal,
        double coordinate)
    {
        var endpoints = CollectGroupEndpoints(segments, groupStart, groupEnd);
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
            var winner = FindSegmentWinner(segments, groupStart, groupEnd, midpoint);

            if (winner is null || winner.Value.IsNone)
            {
                EmitResolvedBorder(ref merged, horizontal, coordinate);
                continue;
            }

            if (merged is { } current
                && current.Side == winner.Value
                && Math.Abs(current.End - start) <= GeometryTolerance)
            {
                merged = current with { End = end };
                continue;
            }

            EmitResolvedBorder(ref merged, horizontal, coordinate);
            merged = new ResolvedSegment(horizontal, coordinate, start, end, winner.Value);
        }

        EmitResolvedBorder(ref merged, horizontal, coordinate);
    }

    private List<double> CollectGroupEndpoints(List<CollapsedSegment> segments, int groupStart, int groupEnd)
    {
        var endpoints = collapsedEndpoints;
        endpoints.Clear();

        for (var index = groupStart; index < groupEnd; index++)
        {
            endpoints.Add(segments[index].Start);
            endpoints.Add(segments[index].End);
        }

        endpoints.Sort();
        CompactEndpoints(endpoints);
        return endpoints;
    }

    private static PdfReportBorderSide? FindSegmentWinner(
        List<CollapsedSegment> segments,
        int groupStart,
        int groupEnd,
        double midpoint)
    {
        PdfReportBorderSide? winner = null;

        for (var segmentIndex = groupStart; segmentIndex < groupEnd; segmentIndex++)
        {
            var segment = segments[segmentIndex];

            if (midpoint < segment.Start - GeometryTolerance || midpoint > segment.End + GeometryTolerance)
            {
                continue;
            }

            winner = winner is null ? segment.Side : PdfReportBorderSide.Collapse(winner.Value, segment.Side);
        }

        return winner;
    }

    private static void AddBorderSegment(
        List<CollapsedSegment> segments,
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

        segments.Add(new CollapsedSegment(horizontal, coordinate, start, end, side, order));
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
        if (segment is not { } resolved || VisualBorderStroke(resolved.Side) is not { } stroke)
        {
            segment = null;
            return;
        }

        if (horizontal)
        {
            EmitVisualLine(resolved.Start, coordinate, resolved.End, coordinate, stroke);
        }
        else
        {
            EmitVisualLine(coordinate, resolved.Start, coordinate, resolved.End, stroke);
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
