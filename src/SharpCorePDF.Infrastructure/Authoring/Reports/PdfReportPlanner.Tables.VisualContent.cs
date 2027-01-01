using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Paints visual table content cells through the planner target.</summary>
internal sealed partial class PdfReportPlanner
{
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
        EmitVisualTextBackground(entry, content);

        if (content.Width <= GeometryTolerance)
        {
            return;
        }

        var style = entry.Cell.ResolvedTextStyle;
        var decorationStroke = entry.Cell.TextStyle.Underline || entry.Cell.TextStyle.StrikeThrough
            ? new PdfStroke(
                new PdfPaint(entry.Cell.TextStyle.ForegroundColor),
                Math.Max(0.25d, style.FontSize * 0.05d))
            : null;

        if (entry.Metrics.IsSingleLineText
            && target is IPdfReportVisualFastTarget fastText
            && entry.Cell.Cell.Content is PdfReportTextContent singleContent)
        {
            EmitSingleLineVisualText(entry, content, style, decorationStroke, fastText, singleContent);
            return;
        }

        EmitWrappedVisualText(entry, content, style, decorationStroke);
        _ = grid;
    }

    private void EmitVisualTextBackground(
        PdfReportVisualPageCell entry,
        (double Left, double Top, double Width, double Height) content)
    {
        var textBackground = entry.Cell.TextStyle.Background;

        if (!textBackground.IsNone && content.Width > GeometryTolerance && content.Height > GeometryTolerance)
        {
            EmitVisualRectangle(
                content.Left,
                content.Top,
                content.Left + content.Width,
                content.Top + content.Height,
                VisualFillPaint(textBackground));
        }
    }

    private void EmitSingleLineVisualText(
        PdfReportVisualPageCell entry,
        (double Left, double Top, double Width, double Height) content,
        PdfTextStyle style,
        PdfStroke? decorationStroke,
        IPdfReportVisualFastTarget fastText,
        PdfReportTextContent singleContent)
    {
        var startLine = entry.IsSplitChunk ? entry.StartLine : 0;
        var lineLimit = entry.IsSplitChunk ? entry.LineCount : 1;
        var linesToDraw = Math.Max(0, Math.Min(lineLimit, 1 - startLine));

        if (linesToDraw == 0)
        {
            return;
        }

        var ascent = PdfReportVisualGeometry.Ascent(style);
        var blockHeight = entry.IsSplitChunk
            ? linesToDraw * entry.Metrics.LineHeight
            : entry.Metrics.LineHeight;
        var verticalOffset = ResolveVerticalOffset(entry, content.Height, blockHeight);
        var baseline = content.Top + verticalOffset + ascent;
        var startX = content.Left + entry.Metrics.SingleLineStartX;
        fastText.AddVisualTextSpan(style, singleContent.Text, startX, baseline);

        if (decorationStroke is null || entry.Metrics.SingleLineWidth <= 0d)
        {
            return;
        }

        EmitTextDecorations(
            entry,
            style,
            decorationStroke,
            startX,
            startX + entry.Metrics.SingleLineWidth,
            baseline);
    }

    private void EmitWrappedVisualText(
        PdfReportVisualPageCell entry,
        (double Left, double Top, double Width, double Height) content,
        PdfTextStyle style,
        PdfStroke? decorationStroke)
    {
        var layout = entry.Metrics.Layout;

        if (layout is null)
        {
            return;
        }

        var firstLine = entry.IsSplitChunk ? entry.StartLine : 0;
        var layoutLineLimit = entry.IsSplitChunk ? entry.LineCount : layout.LineCount;
        var layoutLinesToDraw = Math.Max(0, Math.Min(layoutLineLimit, layout.LineCount - firstLine));

        if (layoutLinesToDraw == 0)
        {
            return;
        }

        var layoutAscent = PdfReportVisualGeometry.Ascent(style);
        var layoutBlockHeight = entry.IsSplitChunk
            ? layoutLinesToDraw * layout.LineHeight
            : layout.LineCount * layout.LineHeight;
        var layoutVerticalOffset = ResolveVerticalOffset(entry, content.Height, layoutBlockHeight);

        for (var offset = 0; offset < layoutLinesToDraw; offset++)
        {
            var line = layout.Lines[firstLine + offset];
            var baseline = content.Top + layoutVerticalOffset + (offset * layout.LineHeight) + layoutAscent;
            EmitVisualTextLine(style, line, content.Left, baseline - line.Baseline);

            if (decorationStroke is null || line.Width <= 0d)
            {
                continue;
            }

            var startX = content.Left + line.Start.X;
            EmitTextDecorations(entry, style, decorationStroke, startX, startX + line.Width, baseline);
        }
    }

    private static double ResolveVerticalOffset(
        PdfReportVisualPageCell entry,
        double contentHeight,
        double blockHeight)
    {
        if (!entry.IsSplitChunk && contentHeight > GeometryTolerance && blockHeight < contentHeight)
        {
            return entry.Cell.VerticalAlignment switch
            {
                PdfReportVerticalAlignment.Center => (contentHeight - blockHeight) / 2d,
                PdfReportVerticalAlignment.Bottom => contentHeight - blockHeight,
                _ => 0d,
            };
        }

        return 0d;
    }

    private void EmitTextDecorations(
        PdfReportVisualPageCell entry,
        PdfTextStyle style,
        PdfStroke decorationStroke,
        double startX,
        double endX,
        double baseline)
    {
        if (entry.Cell.TextStyle.Underline)
        {
            var underlineY = baseline + (style.FontSize * 0.1d);
            EmitVisualLine(startX, underlineY, endX, underlineY, decorationStroke);
        }

        if (entry.Cell.TextStyle.StrikeThrough)
        {
            var strikeY = baseline - (style.FontSize * 0.3d);
            EmitVisualLine(startX, strikeY, endX, strikeY, decorationStroke);
        }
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

        EmitVisualSave();

        if (!entry.Cell.Style.CornerRadius.IsZero)
        {
            EmitVisualClip(
                PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, entry.Cell.Style.CornerRadius),
                PdfFillRule.NonZero);
        }

        EmitVisualClipRectangle(
            content.Left,
            content.Top,
            content.Left + content.Width,
            content.Top + content.Height,
            PdfFillRule.NonZero);
        EmitVisualImageDraw(image.Image, x, y, placement.Width, placement.Height);
        EmitVisualRestore();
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

        EmitVisualSave();

        if (!entry.Cell.Style.CornerRadius.IsZero)
        {
            EmitVisualClip(
                PdfReportVisualGeometry.RoundedRectanglePath(left, top, width, height, entry.Cell.Style.CornerRadius),
                PdfFillRule.NonZero);
        }

        EmitVisualClipRectangle(
            content.Left,
            content.Top,
            content.Left + content.Width,
            content.Top + content.Height,
            PdfFillRule.NonZero);
        EmitVisual(new PdfReportVisualCustomOperation(custom.Paint, context));
        EmitVisualRestore();
    }
}
