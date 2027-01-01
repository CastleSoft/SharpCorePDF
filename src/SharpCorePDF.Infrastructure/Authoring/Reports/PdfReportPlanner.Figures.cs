using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The figure and callout block flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    private static PdfRectangle CreateRectangle(double left, double top, double width, double height) =>
        new(left, top, left + width, top + height);

    private static PdfPath RoundedRectanglePath(
        double left,
        double top,
        double width,
        double height,
        PdfReportCornerRadius cornerRadius)
    {
        const double Control = 0.5522847498307936d;
        var radius = cornerRadius.Fit(width, height);
        var right = left + width;
        var bottom = top + height;
        var tl = radius.TopLeft;
        var tr = radius.TopRight;
        var br = radius.BottomRight;
        var bl = radius.BottomLeft;
        var segments = new List<PdfPathSegment>
        {
            new PdfPathSegment.MoveTo(new PdfPoint(left + tl, top)),
            new PdfPathSegment.LineTo(new PdfPoint(right - tr, top)),
        };

        if (tr > 0d)
        {
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(right - tr + (tr * Control), top),
                new PdfPoint(right, top + tr - (tr * Control)),
                new PdfPoint(right, top + tr)));
        }

        segments.Add(new PdfPathSegment.LineTo(new PdfPoint(right, bottom - br)));

        if (br > 0d)
        {
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(right, bottom - br + (br * Control)),
                new PdfPoint(right - br + (br * Control), bottom),
                new PdfPoint(right - br, bottom)));
        }

        segments.Add(new PdfPathSegment.LineTo(new PdfPoint(left + bl, bottom)));

        if (bl > 0d)
        {
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(left + bl - (bl * Control), bottom),
                new PdfPoint(left, bottom - bl + (bl * Control)),
                new PdfPoint(left, bottom - bl)));
        }

        segments.Add(new PdfPathSegment.LineTo(new PdfPoint(left, top + tl)));

        if (tl > 0d)
        {
            segments.Add(new PdfPathSegment.CubicTo(
                new PdfPoint(left, top + tl - (tl * Control)),
                new PdfPoint(left + tl - (tl * Control), top),
                new PdfPoint(left + tl, top)));
        }

        return new PdfPath(segments, isClosed: true);
    }

    private double AlignBoxLeft(PdfReportHorizontalAlignment alignment, double boxWidth) => alignment switch
    {
        PdfReportHorizontalAlignment.Center => ContentLeft + ((ContentWidth - boxWidth) / 2d),
        PdfReportHorizontalAlignment.Right => ContentLeft + ContentWidth - boxWidth,
        _ => ContentLeft,
    };

    private FigureLayout MeasureFigure(PdfReportFigure figure)
    {
        var style = figure.Style;
        var naturalWidth = figure.Image.WidthPixels * 72d / style.Dpi;
        var naturalHeight = figure.Image.HeightPixels * 72d / style.Dpi;
        var boxWidth = figure.Width ?? naturalWidth;
        var boxHeight = figure.Height ?? naturalHeight * (boxWidth / naturalWidth);

        if (figure.Width is null || figure.Height is null)
        {
            if (boxWidth > ContentWidth + Tolerance)
            {
                var scale = ContentWidth / boxWidth;
                boxWidth *= scale;
                boxHeight *= scale;
            }

            if (figure.Width is null && style.MaxWidth is { } maxWidth && boxWidth > maxWidth)
            {
                var scale = maxWidth / boxWidth;
                boxWidth *= scale;
                boxHeight *= scale;
            }

            if (figure.Height is null && style.MaxHeight is { } maxHeight && boxHeight > maxHeight)
            {
                var scale = maxHeight / boxHeight;
                boxWidth *= scale;
                boxHeight *= scale;
            }
        }

        if (boxWidth > ContentWidth + Tolerance)
        {
            throw new InvalidOperationException(
                $"The figure box is {boxWidth:0.###} points wide and does not fit the {ContentWidth:0.###} point report content width.");
        }

        var placement = style.Place(naturalWidth, naturalHeight, new PdfReportSize(boxWidth, boxHeight));
        PdfTextLayout? captionLayout = null;
        var captionLineHeight = 0d;
        var captionHeight = 0d;

        if (figure.Caption is not null)
        {
            var captionStyle = figure.CaptionStyle!;
            captionLineHeight = LineHeight(captionStyle);
            captionLayout = PdfTextLayouter.Layout(
                figure.Caption,
                captionStyle,
                new PdfTextLayoutOptions(
                    ContentWidth,
                    figure.CaptionAlignment,
                    lineHeight: captionLineHeight,
                    breakWords: true));
            captionHeight = captionLayout.LineCount * captionLineHeight;
        }

        var totalHeight = boxHeight + (captionLayout is null ? 0d : figure.CaptionSpacing + captionHeight);
        return new FigureLayout(
            boxWidth,
            boxHeight,
            placement.OffsetX,
            placement.OffsetY,
            placement.Width,
            placement.Height,
            captionLayout,
            captionLineHeight,
            totalHeight);
    }

    private async ValueTask PlanFigureAsync(
        PdfReportFigure figure,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        var options = figure.Options;
        var charge = EstimateBlockState((figure.Caption?.Length ?? 0) + 32);
        await PrepareBlockAsync(options).ConfigureAwait(false);
        budget.Reserve(charge, "figure caption layout");

        try
        {
            while (true)
            {
                var layout = MeasureFigure(figure);

                if (layout.TotalHeight > ContentHeight + Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The figure is {layout.TotalHeight:0.###} points tall and does not fit the {ContentHeight:0.###} point report content area.");
                }

                var before = LeadingSpace(options);
                var keepAfter = KeepHeightAfter(figure, sequence, index);

                if (before + layout.TotalHeight + keepAfter <= Remaining + Tolerance || !pageHasContent)
                {
                    var top = CursorY + before;
                    var boxLeft = AlignBoxLeft(figure.Style.HorizontalAlignment, layout.BoxWidth);
                    var clip = figure.Style.Fit == PdfReportImageFit.Cover
                        ? CreateRectangle(boxLeft, top, layout.BoxWidth, layout.BoxHeight)
                        : null;
                    AddDrawing(PdfReportPageOperation.FromImage(
                        figure.Image,
                        boxLeft + layout.OffsetX,
                        top + layout.OffsetY,
                        layout.PlacementWidth,
                        layout.PlacementHeight,
                        clip));

                    PaintFigureCaption(figure, layout, top);
                    CursorY = top + layout.TotalHeight + options.SpaceAfter;
                    SetBreakAfter(options);
                    return;
                }

                await NewPageAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            budget.Release(charge);
        }
    }

    private void PaintFigureCaption(PdfReportFigure figure, FigureLayout layout, double top)
    {
        if (layout.CaptionLayout is { } caption && figure.CaptionStyle is { } captionStyle)
        {
            var captionTop = top + layout.BoxHeight + figure.CaptionSpacing;
            var ascent = caption.Baseline;

            for (var lineIndex = 0; lineIndex < caption.LineCount; lineIndex++)
            {
                AddLine(
                    captionStyle,
                    caption.Lines[lineIndex],
                    ContentLeft,
                    captionTop + (lineIndex * layout.CaptionLineHeight) + ascent);
            }
        }
    }

    private CalloutLayout MeasureCallout(PdfReportCallout callout)
    {
        var padding = callout.Style.Padding;
        var innerWidth = ContentWidth - padding.Horizontal;

        if (!double.IsFinite(innerWidth) || innerWidth <= 0d)
        {
            throw new InvalidOperationException(
                $"The callout padding leaves no positive text width in the {ContentWidth:0.###} point report content area.");
        }

        var textStyle = callout.TextStyle.ResolveTextStyle();
        var lineHeight = LineHeight(textStyle);
        var layout = PdfTextLayouter.Layout(
            callout.Text,
            textStyle,
            new PdfTextLayoutOptions(
                innerWidth,
                callout.TextStyle.HorizontalAlignment,
                lineHeight: lineHeight,
                breakWords: true));
        var height = (layout.LineCount * lineHeight) + padding.Vertical;
        return new CalloutLayout(layout, TextLineHeight: lineHeight, PanelHeight: height);
    }

    private async ValueTask PlanCalloutAsync(
        PdfReportCallout callout,
        IReadOnlyList<IPdfReportElement> sequence,
        int index)
    {
        var options = callout.Options;
        var charge = EstimateBlockState(callout.Text.Length);
        await PrepareBlockAsync(options).ConfigureAwait(false);
        budget.Reserve(charge, "callout layout");

        try
        {
            while (true)
            {
                var layout = MeasureCallout(callout);

                if (layout.PanelHeight > ContentHeight + Tolerance)
                {
                    throw new InvalidOperationException(
                        $"The callout is {layout.PanelHeight:0.###} points tall and does not fit the {ContentHeight:0.###} point report content area.");
                }

                var before = LeadingSpace(options);
                var keepAfter = KeepHeightAfter(callout, sequence, index);

                if (before + layout.PanelHeight + keepAfter <= Remaining + Tolerance || !pageHasContent)
                {
                    var top = CursorY + before;
                    PaintCalloutPanel(callout.Style, ContentLeft, top, ContentWidth, layout.PanelHeight);
                    var textStyle = callout.TextStyle.ResolveTextStyle();
                    var textTop = top + callout.Style.Padding.Top;
                    var textLeft = ContentLeft + callout.Style.Padding.Left;

                    for (var lineIndex = 0; lineIndex < layout.Text.LineCount; lineIndex++)
                    {
                        var line = layout.Text.Lines[lineIndex];
                        AddLine(
                            textStyle,
                            line,
                            textLeft,
                            textTop + (lineIndex * layout.TextLineHeight) + line.Baseline);
                    }

                    CursorY = top + layout.PanelHeight + options.SpaceAfter;
                    SetBreakAfter(options);
                    return;
                }

                await NewPageAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            budget.Release(charge);
        }
    }

    private void PaintCalloutPanel(PdfReportStyle style, double left, double top, double width, double height)
    {
        var box = CreateRectangle(left, top, width, height);
        var border = style.Border;
        var uniform = !border.IsNone
            && border.Top == border.Right
            && border.Top == border.Bottom
            && border.Top == border.Left;

        if (!style.CornerRadius.IsZero)
        {
            var path = RoundedRectanglePath(left, top, width, height, style.CornerRadius);

            if (!style.Background.IsNone)
            {
                AddDrawing(PdfReportPageOperation.FromPath(path, style.Background.ToPaint(), null));
            }

            if (uniform)
            {
                AddDrawing(PdfReportPageOperation.FromPath(path, null, border.Top.ToStroke()));
            }
            else
            {
                PaintCalloutBorder(border, left, top, width, height);
            }

            return;
        }

        if (!style.Background.IsNone)
        {
            AddDrawing(PdfReportPageOperation.FromRectangle(box, style.Background.ToPaint(), null));
        }

        PaintCalloutBorder(border, left, top, width, height);
    }

    private void PaintCalloutBorder(PdfReportBorder border, double left, double top, double width, double height)
    {
        if (border.IsNone)
        {
            return;
        }

        var right = left + width;
        var bottom = top + height;

        foreach (var edge in PdfReportBorder.PaintingOrder)
        {
            var stroke = border.Get(edge).ToStroke();

            if (stroke is null)
            {
                continue;
            }

            var (from, to) = edge switch
            {
                PdfReportBorderEdge.Top => (new PdfPoint(left, top), new PdfPoint(right, top)),
                PdfReportBorderEdge.Right => (new PdfPoint(right, top), new PdfPoint(right, bottom)),
                PdfReportBorderEdge.Bottom => (new PdfPoint(right, bottom), new PdfPoint(left, bottom)),
                _ => (new PdfPoint(left, bottom), new PdfPoint(left, top)),
            };
            AddDrawing(PdfReportPageOperation.FromLine(from, to, stroke));
        }
    }

    private readonly record struct FigureLayout(
        double BoxWidth,
        double BoxHeight,
        double OffsetX,
        double OffsetY,
        double PlacementWidth,
        double PlacementHeight,
        PdfTextLayout? CaptionLayout,
        double CaptionLineHeight,
        double TotalHeight);

    private readonly record struct CalloutLayout(
        PdfTextLayout Text,
        double TextLineHeight,
        double PanelHeight);
}
