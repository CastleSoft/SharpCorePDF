using System.Globalization;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The list, box, figure, summary, rule and column flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    private async ValueTask PlanListAsync(PdfReportListElement list)
    {
        await PlanListItemsAsync(list.Items, list.Options, depth: 1).ConfigureAwait(false);
        CursorY += list.Options.SpaceAfter;
    }

    private async ValueTask PlanListItemsAsync(
        IReadOnlyList<PdfReportListItem> items,
        PdfReportListOptions options,
        int depth)
    {
        var indent = options.IndentPerLevel * depth;
        var textLeft = ContentLeft + indent;
        var textWidth = ContentWidth - indent;

        if (!double.IsFinite(textWidth) || textWidth <= 0d)
        {
            throw new InvalidOperationException(
                $"List level {depth} indents the text by {indent:0.###} points, which leaves no positive width in the {ContentWidth:0.###} point content area.");
        }

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var paragraphOptions = item.ParagraphOptions.BreakPolicy == options.BreakPolicy
                ? item.ParagraphOptions
                : new PdfReportParagraphOptions(
                    item.ParagraphOptions.Alignment,
                    item.ParagraphOptions.SpaceAfter,
                    options.BreakPolicy);
            var layout = richWorkspace.Layout(
                item.Inlines,
                paragraphOptions,
                textWidth,
                StopCheck);
            var markerLength = FormatListMarker(options, depth, index + 1);
            var markerStyle = options.MarkerStyle ?? FirstInlineStyle(item.Inlines);

            if (markerStyle is null)
            {
                throw new ArgumentException(
                    "A list item needs a text style for its marker, either on its first text inline or in PdfReportListOptions.MarkerStyle.");
            }

            var markerDraw = richWorkspace.EffectiveStyle(markerStyle, PdfReportTextScript.Normal);
            var markerWidth = PdfReportRichTextLayouter.Advance(pendingListMarker.AsSpan(0, markerLength), markerDraw);
            var firstLineAscent = layout.Lines.Count > 0 ? layout.Lines[0].Ascent : 0d;
            var firstLine = new RichFirstLineAction
            {
                Kind = RichFirstLineKind.ListMarker,
                MarkerStyle = markerDraw,
                MarkerLength = markerLength,
                MarkerX = -options.MarkerGap - markerWidth,
                MarkerBaselineOffset = firstLineAscent,
            };

            await PlaceRichLayoutAsync(
                layout,
                paragraphOptions,
                textLeft,
                textWidth,
                firstLine,
                applySpaceAfter: true).ConfigureAwait(false);

            if (options.Loose)
            {
                CursorY += options.LooseItemSpacing;
            }

            if (item.Children.Count > 0)
            {
                await PlanListItemsAsync(item.Children, item.ChildOptions ?? options, depth + 1).ConfigureAwait(false);
            }
        }
    }

    private static PdfReportTextStyle? FirstInlineStyle(IReadOnlyList<PdfReportInline> inlines)
    {
        for (var index = 0; index < inlines.Count; index++)
        {
            if (inlines[index].Style is { } style)
            {
                return style;
            }
        }

        return null;
    }

    private int FormatListMarker(PdfReportListOptions options, int depth, int number)
    {
        var buffer = pendingListMarker.AsSpan();

        switch (options.Kind)
        {
            case PdfReportListKind.Bullet:
                var glyph = (options.BulletGlyph ?? DefaultBulletGlyph(depth)).AsSpan();
                glyph.CopyTo(buffer);
                return glyph.Length;

            case PdfReportListKind.LowerAlpha:
                return FormatAlphaMarker(buffer, number, upper: false);

            case PdfReportListKind.UpperAlpha:
                return FormatAlphaMarker(buffer, number, upper: true);

            case PdfReportListKind.LowerRoman:
                return FormatRomanMarker(buffer, number, upper: false);

            case PdfReportListKind.UpperRoman:
                return FormatRomanMarker(buffer, number, upper: true);

            default:
                return FormatNumericMarker(buffer, number);
        }
    }

    private static int FormatNumericMarker(Span<char> buffer, int number)
    {
        if (!number.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException("A list marker number could not be formatted.");
        }

        buffer[written] = '.';
        return written + 1;
    }

    private static int FormatAlphaMarker(Span<char> buffer, int number, bool upper)
    {
        Span<char> reversed = stackalloc char[16];
        var count = 0;
        var value = Math.Max(1, number);

        while (value > 0)
        {
            value--;
            reversed[count++] = (char)((upper ? 'A' : 'a') + (value % 26));
            value /= 26;
        }

        for (var index = 0; index < count; index++)
        {
            buffer[index] = reversed[count - 1 - index];
        }

        buffer[count] = '.';
        return count + 1;
    }

    private static int FormatRomanMarker(Span<char> buffer, int number, bool upper)
    {
        if (number is < 1 or > 3999)
        {
            return FormatNumericMarker(buffer, number);
        }

        ReadOnlySpan<(int Value, char First, char Second)> numerals =
        [
            (1000, 'M', '\0'), (900, 'C', 'M'), (500, 'D', '\0'), (400, 'C', 'D'),
            (100, 'C', '\0'), (90, 'X', 'C'), (50, 'L', '\0'), (40, 'X', 'L'),
            (10, 'X', '\0'), (9, 'I', 'X'), (5, 'V', '\0'), (4, 'I', 'V'), (1, 'I', '\0'),
        ];
        var remaining = number;
        var written = 0;

        foreach (var (value, first, second) in numerals)
        {
            while (remaining >= value)
            {
                buffer[written++] = upper ? first : char.ToLowerInvariant(first);

                if (second != '\0')
                {
                    buffer[written++] = upper ? second : char.ToLowerInvariant(second);
                }

                remaining -= value;
            }
        }

        buffer[written] = '.';
        return written + 1;
    }

    private static string DefaultBulletGlyph(int depth) => depth switch
    {
        1 => "\u2022",
        2 => "\u2013",
        _ => "\u00B7",
    };

    private async ValueTask PlanBoxAsync(
        string? title,
        IReadOnlyList<PdfReportInline> body,
        PdfReportBlockStyle style,
        PdfReportParagraphOptions paragraphOptions)
    {
        ValidateBoxBody(body);
        var padding = style.Padding;
        var accentWidth = style.AccentBar.IsNone ? 0d : style.AccentBar.Width;
        var innerWidth = ContentWidth - padding.Left - padding.Right - accentWidth;

        if (!double.IsFinite(innerWidth) || innerWidth <= 0d)
        {
            throw new InvalidOperationException(
                $"The box padding and accent bar leave no positive content width in the {ContentWidth:0.###} point content area.");
        }

        var lines = boxLines;
        lines.Clear();
        long estimatedBytes = 0;
        var titleHeight = 0d;
        var titleLineCount = 0;

        if (title is not null)
        {
            var titleLayout = LayoutBoxTitle(title, body, style, innerWidth, lines);
            titleHeight = titleLayout.Height;
            titleLineCount = titleLayout.LineCount;
            estimatedBytes += titleLayout.EstimatedBytes;
        }

        var bodyLayout = AppendBoxBody(body, paragraphOptions, innerWidth, lines);
        var bodyHeight = bodyLayout.Height;
        estimatedBytes += bodyLayout.EstimatedBytes;
        budget.Reserve(estimatedBytes, "box lines");

        try
        {
            var contentHeight = titleHeight + bodyHeight;
            var boxHeight = padding.Top + contentHeight + padding.Bottom;
            await PlaceBoxLinesAsync(style, lines, titleLineCount, boxHeight).ConfigureAwait(false);
        }
        finally
        {
            budget.Release(estimatedBytes);
        }
    }

    private static void ValidateBoxBody(IReadOnlyList<PdfReportInline> body)
    {
        foreach (var inline in body)
        {
            if (inline.Kind == PdfReportInlineKind.Footnote)
            {
                throw new InvalidOperationException(
                    "Footnote references inside callout or block quote boxes are not supported; place the footnote in a top-level rich paragraph.");
            }
        }
    }

    private (double Height, int LineCount, long EstimatedBytes) LayoutBoxTitle(
        string title,
        IReadOnlyList<PdfReportInline> body,
        PdfReportBlockStyle style,
        double innerWidth,
        List<PdfReportRichLine> lines)
    {
        var titleStyle = style.TitleStyle ?? FirstInlineStyle(body)
            ?? throw new ArgumentException("A callout title needs PdfReportBlockStyle.TitleStyle or a body text style to inherit.");
        var titleLayout = boxTitleWorkspace.LayoutSingleText(
            title,
            titleStyle,
            BoxTitleParagraphOptions(titleStyle.HorizontalAlignment),
            innerWidth,
            StopCheck);
        var titleLineCount = titleLayout.Lines.Count;
        var titleHeight = 0d;

        for (var index = 0; index < titleLineCount; index++)
        {
            lines.Add(titleLayout.Lines[index]);
            titleHeight += titleLayout.Lines[index].Height;
        }

        if (titleLineCount > 0)
        {
            titleHeight += 3d;
        }

        return (titleHeight, titleLineCount, titleLayout.EstimatedBytes);
    }

    private (double Height, long EstimatedBytes) AppendBoxBody(
        IReadOnlyList<PdfReportInline> body,
        PdfReportParagraphOptions paragraphOptions,
        double innerWidth,
        List<PdfReportRichLine> lines)
    {
        var bodyLayout = boxBodyWorkspace.Layout(
            body,
            paragraphOptions,
            innerWidth,
            StopCheck);
        var bodyLineCount = bodyLayout.Lines.Count;
        var bodyHeight = 0d;

        for (var index = 0; index < bodyLineCount; index++)
        {
            var line = bodyLayout.Lines[index];
            lines.Add(line);
            bodyHeight += line.Height;
        }

        return (bodyHeight, bodyLayout.EstimatedBytes);
    }

    private async ValueTask PlaceBoxLinesAsync(
        PdfReportBlockStyle style,
        List<PdfReportRichLine> lines,
        int titleLineCount,
        double boxHeight)
    {
        var padding = style.Padding;

        if (boxHeight <= ContentHeight + Tolerance)
        {
            if (!IsFreshPage && boxHeight > Remaining + Tolerance)
            {
                await NewPageAsync().ConfigureAwait(false);
            }

            PlaceBoxFragment(style, CursorY, boxHeight, lines, titleLineCount, 0, lines.Count);
            CursorY += boxHeight + style.SpaceAfter;
            return;
        }

        var lineIndex = 0;

        while (lineIndex < lines.Count)
        {
            var availableContent = Remaining - padding.Top - padding.Bottom;

            if (availableContent < lines[lineIndex].Height - Tolerance)
            {
                ThrowIfBoxLineDoesNotFit(lines[lineIndex].Height);
                await NewPageAsync().ConfigureAwait(false);
                continue;
            }

            var chunk = TakeBoxChunk(lines, lineIndex, availableContent, titleLineCount);
            var fragmentHeight = padding.Top + chunk.Height + padding.Bottom;
            PlaceBoxFragment(style, CursorY, fragmentHeight, lines, chunk.Start == 0 ? titleLineCount : 0, chunk.Start, chunk.End);
            CursorY += fragmentHeight;
            lineIndex = chunk.End;

            if (lineIndex < lines.Count)
            {
                await NewPageAsync().ConfigureAwait(false);
            }
        }

        CursorY += style.SpaceAfter;
    }

    private void ThrowIfBoxLineDoesNotFit(double lineHeight)
    {
        if (IsFreshPage && !(inColumns && !columnExpanded))
        {
            throw new InvalidOperationException(
                $"A box line is {lineHeight:0.###} points high and does not fit the {ContentHeight:0.###} point content area with its padding.");
        }
    }

    private static (int Start, int End, double Height) TakeBoxChunk(
        List<PdfReportRichLine> lines,
        int start,
        double availableContent,
        int titleLineCount)
    {
        var lineIndex = start;
        var chunkHeight = 0d;

        while (lineIndex < lines.Count)
        {
            var extra = start == 0 && titleLineCount > 0 && lineIndex == titleLineCount - 1 ? 3d : 0d;

            if (chunkHeight + lines[lineIndex].Height + extra > availableContent + Tolerance)
            {
                break;
            }

            chunkHeight += lines[lineIndex].Height + extra;
            lineIndex++;
        }

        if (lineIndex == start)
        {
            chunkHeight = lines[start].Height;
            lineIndex++;
        }

        return (start, lineIndex, chunkHeight);
    }

    private void PlaceBoxFragment(
        PdfReportBlockStyle style,
        double top,
        double height,
        List<PdfReportRichLine> lines,
        int titleLineCount,
        int startLine,
        int endLine)
    {
        DrawBoxFrame(style, top, height);
        var padding = style.Padding;
        var innerLeft = padding.Left + (style.AccentBar.IsNone ? 0d : style.AccentBar.Width);
        var paddingTop = padding.Top;
        var cursor = top + paddingTop;
        var titleConsumed = false;

        for (var index = startLine; index < endLine; index++)
        {
            var line = lines[index];
            EmitRichLine(line, innerLeft, cursor, markerNumbers: null);
            RecordWork();
            cursor += line.Height;

            if (!titleConsumed && startLine == 0 && titleLineCount > 0 && cursor - top - paddingTop >= titleLineCount - 3d - Tolerance)
            {
                cursor += 3d;
                titleConsumed = true;
            }
        }
    }

    private void DrawBoxFrame(PdfReportBlockStyle style, double top, double height)
    {
        if (target is null || !target.RequiresLineContent || height <= 0d)
        {
            return;
        }

        var bounds = new PdfRectangle(ContentLeft, top, ContentLeft + ContentWidth, top + height);
        var fill = BoxFillPaint(style.Background);

        if (fill is not null)
        {
            target.AddOperation(new PdfReportRectangleOperation(bounds, fill, null));
        }

        if (!style.AccentBar.IsNone)
        {
            var accent = new PdfRectangle(ContentLeft, top, ContentLeft + style.AccentBar.Width, top + height);
            target.AddOperation(new PdfReportRectangleOperation(
                accent,
                BoxAccentPaint(style.AccentBar),
                null));
        }

        DrawBorderEdge(style.Border.Top, new PdfPoint(ContentLeft, top), new PdfPoint(ContentLeft + ContentWidth, top));
        DrawBorderEdge(style.Border.Right, new PdfPoint(ContentLeft + ContentWidth, top), new PdfPoint(ContentLeft + ContentWidth, top + height));
        DrawBorderEdge(style.Border.Bottom, new PdfPoint(ContentLeft, top + height), new PdfPoint(ContentLeft + ContentWidth, top + height));
        DrawBorderEdge(style.Border.Left, new PdfPoint(ContentLeft, top), new PdfPoint(ContentLeft, top + height));
    }

    private void DrawBorderEdge(PdfReportBorderSide side, PdfPoint from, PdfPoint to)
    {
        if (side.ToStroke() is { } stroke)
        {
            target!.AddOperation(new PdfReportLineOperation(from, to, stroke));
        }
    }

    private PdfPaint? BoxFillPaint(PdfReportFill fill)
    {
        if (fill.IsNone)
        {
            return null;
        }

        if (cachedBoxFill is not null && fill.Equals(cachedBoxFill))
        {
            return cachedBoxFillPaint;
        }

        cachedBoxFill = fill;
        cachedBoxFillPaint = fill.ToPaint();
        return cachedBoxFillPaint;
    }

    private PdfPaint BoxAccentPaint(PdfReportBorderSide accent)
    {
        if (cachedAccentBar is { } cached && accent.Equals(cached))
        {
            return cachedAccentPaint!;
        }

        cachedAccentBar = accent;
        cachedAccentPaint = new PdfPaint(accent.Color, accent.Opacity);
        return cachedAccentPaint;
    }

    private async ValueTask PlanFigureAsync(PdfReportFigureElement figure)
    {
        var options = figure.Options;
        var captionLayout = LayoutFigureCaption(figure);
        var captionHeight = MeasureCaptionHeight(captionLayout);
        var captionGap = captionLayout is null ? 0d : options.CaptionGap;
        var maxImageHeight = Math.Max(1d, ContentHeight - captionGap - Math.Min(captionHeight, ContentHeight * 0.5d));
        var (width, height) = ResolveFigureImageSize(figure, maxImageHeight);
        var horizontalFraction = FigureHorizontalFraction(options.ImageStyle.HorizontalAlignment);
        var needed = height + captionGap + captionHeight;
        var top = await ResolveFigureTopAsync(options, needed, height).ConfigureAwait(false);

        if (options.Anchor is { } anchor)
        {
            RecordAnchor(anchor, ContentLeft, top);
        }

        var imageLeft = ContentLeft + Math.Max(0d, (ContentWidth - width) * horizontalFraction);

        if (target is not null && target.RequiresLineContent)
        {
            target.AddOperation(new PdfReportImageOperation(figure.Image, imageLeft, top, width, height));
        }

        RecordWork();
        CursorY = top + height;

        if (captionLayout is not null)
        {
            CursorY += captionGap;
            await PlaceRichLayoutAsync(
                captionLayout,
                CaptionParagraphOptions(options.CaptionAlignment),
                ContentLeft,
                ContentWidth,
                RichFirstLineAction.None,
                applySpaceAfter: false).ConfigureAwait(false);
        }

        CursorY += options.SpaceAfter;
    }

    private PdfReportRichLayout? LayoutFigureCaption(PdfReportFigureElement figure)
    {
        var options = figure.Options;

        if (figure.Caption is null || figure.CaptionStyle is null)
        {
            return null;
        }

        return richWorkspace.LayoutSingleText(
            figure.Caption,
            figure.CaptionStyle,
            CaptionParagraphOptions(options.CaptionAlignment),
            ContentWidth,
            StopCheck);
    }

    private static double MeasureCaptionHeight(PdfReportRichLayout? captionLayout)
    {
        if (captionLayout is null)
        {
            return 0d;
        }

        var captionLines = captionLayout.Lines;
        var captionHeight = 0d;

        for (var index = 0; index < captionLines.Count; index++)
        {
            captionHeight += captionLines[index].Height;
        }

        return captionHeight;
    }

    private (double Width, double Height) ResolveFigureImageSize(
        PdfReportFigureElement figure,
        double maxImageHeight)
    {
        var options = figure.Options;
        var natural = options.ImageStyle.NaturalSize(figure.Image.WidthPixels, figure.Image.HeightPixels);
        var box = new PdfReportSize(ContentWidth, maxImageHeight);
        var placement = options.ImageStyle.Place(natural.Width, natural.Height, box);
        var width = placement.Width;
        var height = placement.Height;

        if (options.ImageStyle.Fit != PdfReportImageFit.Stretch && (width > ContentWidth + Tolerance || height > maxImageHeight + Tolerance))
        {
            var scale = Math.Min(ContentWidth / width, maxImageHeight / height);
            width *= scale;
            height *= scale;
        }

        if (width > ContentWidth + Tolerance)
        {
            var scale = ContentWidth / width;
            width *= scale;
            height *= scale;
        }

        if (height > maxImageHeight + Tolerance)
        {
            var scale = maxImageHeight / height;
            width *= scale;
            height *= scale;
        }

        return (width, height);
    }

    private static double FigureHorizontalFraction(PdfReportHorizontalAlignment alignment) =>
        alignment switch
        {
            PdfReportHorizontalAlignment.Center => 0.5d,
            PdfReportHorizontalAlignment.Right => 1d,
            _ => 0d,
        };

    private async ValueTask<double> ResolveFigureTopAsync(
        PdfReportFigureOptions options,
        double needed,
        double height)
    {
        var top = CursorY + options.SpaceBefore;

        if (!IsFreshPage && top + needed > FlowBottom + Tolerance && needed <= ContentHeight + Tolerance)
        {
            await NewPageAsync().ConfigureAwait(false);
            top = ContentTop;
        }

        if (top + height > FlowBottom + Tolerance)
        {
            if (IsFreshPage && !(inColumns && !columnExpanded))
            {
                throw new InvalidOperationException(
                    $"The figure image is {height:0.###} points high and does not fit the {ContentHeight:0.###} point content area.");
            }

            await NewPageAsync().ConfigureAwait(false);
            top = ContentTop;
        }

        return top;
    }

    private double NaturalFigureHeight(PdfReportFigureElement figure)
    {
        var natural = figure.Options.ImageStyle.NaturalSize(figure.Image.WidthPixels, figure.Image.HeightPixels);
        var maxImageHeight = Math.Max(1d, ContentHeight - figure.Options.CaptionGap);
        var scale = Math.Min(1d, Math.Min(ContentWidth / natural.Width, maxImageHeight / natural.Height));
        return (natural.Height * scale) + figure.Options.CaptionGap;
    }

    private async ValueTask PlanRuleAsync(PdfReportRuleElement rule)
    {
        var options = rule.Options;

        if (options.Line.IsNone)
        {
            CursorY += options.SpaceBefore + options.SpaceAfter;
            return;
        }

        var thickness = Math.Max(0.5d, options.Line.Width);
        var needed = options.SpaceBefore + thickness + options.SpaceAfter;

        if (Remaining < needed - Tolerance && (!IsFreshPage || (inColumns && !columnExpanded)))
        {
            await NewPageAsync().ConfigureAwait(false);
        }

        if (IsFreshPage && Remaining < needed - Tolerance)
        {
            throw new InvalidOperationException(
                $"A horizontal rule with its {needed:0.###} points of spacing does not fit the {Remaining:0.###} points left in the content area.");
        }

        var y = CursorY + options.SpaceBefore + (thickness / 2d);

        if (target is not null && target.RequiresLineContent && options.Line.ToStroke() is { } stroke)
        {
            target.AddOperation(new PdfReportLineOperation(
                new PdfPoint(ContentLeft, y),
                new PdfPoint(ContentLeft + ContentWidth, y),
                stroke));
        }

        CursorY += needed;
    }

    private sealed record SummaryRowLayout(
        IReadOnlyList<PdfReportRichLine> LabelLines,
        IReadOnlyList<PdfReportRichLine> ValueLines,
        double Height);

    private const double SummaryLabelGap = 8d;
    private const double SummaryRowSpacing = 2d;
    private const double SummaryTitleGap = 4d;

    private readonly record struct SummaryPanelLayout(
        PdfReportBlockStyle Style,
        PdfReportThickness Padding,
        double InnerLeft,
        double ValueOffset,
        List<PdfReportRichLine> TitleLines,
        List<SummaryRowLayout> Rows,
        double TitleHeight);

    private struct SummaryPanelPaginationState
    {
        public int RowIndex { get; set; }

        public bool TitleEmitted { get; set; }
    }

    private async ValueTask PlanSummaryPanelAsync(PdfReportSummaryPanelElement panel)
    {
        var style = panel.Style;
        var padding = style.Padding;
        var innerInset = padding.Left;
        var innerWidth = ContentWidth - padding.Left - padding.Right;

        if (!double.IsFinite(innerWidth) || innerWidth <= 0d)
        {
            throw new InvalidOperationException(
                $"The summary panel padding leaves no positive content width in the {ContentWidth:0.###} point content area.");
        }

        var labelDraw = PdfReportRichTextLayouter.EffectiveDrawStyle(panel.LabelStyle, PdfReportTextScript.Normal);
        var maxLabelWidth = panel.Fields.Max(field => PdfReportRichTextLayouter.Advance(field.Label, labelDraw));
        var labelWidth = Math.Min(innerWidth * 0.45d, Math.Max(1d, maxLabelWidth));
        var valueWidth = innerWidth - labelWidth - SummaryLabelGap;

        if (valueWidth <= 0d)
        {
            throw new InvalidOperationException(
                "The summary panel label column leaves no room for its value column.");
        }

        var titleLines = new List<PdfReportRichLine>();
        long estimatedBytes = 0;
        LayoutSummaryTitle(panel, style, innerWidth, titleLines, ref estimatedBytes);

        var rows = new List<SummaryRowLayout>();
        LayoutSummaryRows(panel, labelWidth, valueWidth, rows, ref estimatedBytes);

        var layout = new SummaryPanelLayout(
            style,
            padding,
            ContentLeft + innerInset,
            labelWidth + SummaryLabelGap,
            titleLines,
            rows,
            MeasureSummaryTitleHeight(titleLines));

        budget.Reserve(estimatedBytes, "summary panel");

        try
        {
            await PlaceSummaryPanelAsync(layout).ConfigureAwait(false);
        }
        finally
        {
            budget.Release(estimatedBytes);
        }
    }

    private void LayoutSummaryTitle(
        PdfReportSummaryPanelElement panel,
        PdfReportBlockStyle style,
        double innerWidth,
        List<PdfReportRichLine> titleLines,
        ref long estimatedBytes)
    {
        if (panel.Title is null)
        {
            return;
        }

        var titleStyle = style.TitleStyle ?? panel.LabelStyle;
        var titleLayout = PdfReportRichTextLayouter.Layout(
            [PdfReportInline.Text(panel.Title, titleStyle)],
            new PdfReportParagraphOptions(titleStyle.HorizontalAlignment, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether),
            innerWidth,
            StopCheck);
        titleLines.AddRange(titleLayout.Lines);
        estimatedBytes += titleLayout.EstimatedBytes;
    }

    private void LayoutSummaryRows(
        PdfReportSummaryPanelElement panel,
        double labelWidth,
        double valueWidth,
        List<SummaryRowLayout> rows,
        ref long estimatedBytes)
    {
        var labelOptions = new PdfReportParagraphOptions(PdfTextAlignment.Left, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether);
        var valueOptions = new PdfReportParagraphOptions(PdfTextAlignment.Left, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether);

        foreach (var field in panel.Fields)
        {
            var label = PdfReportRichTextLayouter.Layout([PdfReportInline.Text(field.Label, panel.LabelStyle)], labelOptions, labelWidth, StopCheck);
            var value = PdfReportRichTextLayouter.Layout([PdfReportInline.Text(field.Value, panel.ValueStyle)], valueOptions, valueWidth, StopCheck);
            estimatedBytes += label.EstimatedBytes + value.EstimatedBytes;
            var height = Math.Max(label.Lines.Sum(line => line.Height), value.Lines.Sum(line => line.Height)) + SummaryRowSpacing;
            rows.Add(new SummaryRowLayout(label.Lines, value.Lines, height));
        }
    }

    private static double MeasureSummaryTitleHeight(List<PdfReportRichLine> titleLines) =>
        titleLines.Count > 0 ? titleLines.Sum(line => line.Height) + SummaryTitleGap : 0d;

    private async ValueTask PlaceSummaryPanelAsync(SummaryPanelLayout layout)
    {
        var totalHeight = layout.Padding.Top + layout.TitleHeight + layout.Rows.Sum(row => row.Height) + layout.Padding.Bottom;

        if (totalHeight <= ContentHeight + Tolerance)
        {
            await PlaceSinglePageSummaryPanelAsync(layout, totalHeight).ConfigureAwait(false);
            return;
        }

        await PlacePaginatedSummaryPanelAsync(layout).ConfigureAwait(false);
    }

    private async ValueTask PlaceSinglePageSummaryPanelAsync(SummaryPanelLayout layout, double totalHeight)
    {
        if (!IsFreshPage && totalHeight > Remaining + Tolerance)
        {
            await NewPageAsync().ConfigureAwait(false);
        }

        var top = CursorY;
        DrawBoxFrame(layout.Style, top, totalHeight);
        var cursor = top + layout.Padding.Top;
        EmitSummaryTitle(layout.TitleLines, layout.InnerLeft, ref cursor, SummaryTitleGap);
        EmitSummaryRows(layout.Rows, 0, layout.Rows.Count, layout, ref cursor);
        CursorY = top + totalHeight + layout.Style.SpaceAfter;
    }

    private async ValueTask PlacePaginatedSummaryPanelAsync(SummaryPanelLayout layout)
    {
        var state = new SummaryPanelPaginationState();

        while (state.RowIndex < layout.Rows.Count || !state.TitleEmitted)
        {
            ValidateSummaryPanelFreshPageFit(layout, state);

            if (await EnsureSummaryTitleFitsAsync(layout, state).ConfigureAwait(false))
            {
                continue;
            }

            var available = Remaining - layout.Padding.Top - layout.Padding.Bottom - (state.TitleEmitted ? 0d : layout.TitleHeight);
            var chunk = TakeSummaryChunk(layout, state, available, out var mustBreakPage);

            if (mustBreakPage)
            {
                await NewPageAsync().ConfigureAwait(false);
                continue;
            }

            await EmitSummaryPanelChunkAsync(layout, state, chunk).ConfigureAwait(false);
            state.RowIndex = chunk.EndRow;
            state.TitleEmitted = true;
        }

        CursorY += layout.Style.SpaceAfter;
    }

    private void ValidateSummaryPanelFreshPageFit(SummaryPanelLayout layout, SummaryPanelPaginationState state)
    {
        var currentRow = layout.Rows[Math.Min(state.RowIndex, layout.Rows.Count - 1)];

        if (!IsFreshPage
            || !(Remaining - layout.Padding.Top - layout.Padding.Bottom - (state.TitleEmitted ? 0d : layout.TitleHeight) < currentRow.Height - Tolerance)
            || (inColumns && !columnExpanded))
        {
            return;
        }

        var nextHeight = state.TitleEmitted ? currentRow.Height : layout.TitleHeight + currentRow.Height;

        if (nextHeight + layout.Padding.Top + layout.Padding.Bottom > ContentHeight + Tolerance)
        {
            throw new InvalidOperationException(
                $"A summary panel row is too tall for the {ContentHeight:0.###} point content area.");
        }
    }

    private async ValueTask<bool> EnsureSummaryTitleFitsAsync(SummaryPanelLayout layout, SummaryPanelPaginationState state)
    {
        if (state.TitleEmitted
            || !(Remaining - layout.Padding.Top - layout.Padding.Bottom - layout.TitleHeight < layout.Rows[0].Height - Tolerance))
        {
            return false;
        }

        if (IsFreshPage && !(inColumns && !columnExpanded))
        {
            throw new InvalidOperationException(
                $"A summary panel row is too tall for the {ContentHeight:0.###} point content area.");
        }

        await NewPageAsync().ConfigureAwait(false);
        return true;
    }

    private SummaryPanelChunk TakeSummaryChunk(
        SummaryPanelLayout layout,
        SummaryPanelPaginationState state,
        double available,
        out bool mustBreakPage)
    {
        var rows = layout.Rows;
        var rowIndex = state.RowIndex;
        var startRow = rowIndex;
        var chunkHeight = 0d;

        while (rowIndex < rows.Count && chunkHeight + rows[rowIndex].Height <= available + Tolerance)
        {
            chunkHeight += rows[rowIndex].Height;
            rowIndex++;
        }

        if (rowIndex == startRow)
        {
            if (IsFreshPage && !(inColumns && !columnExpanded))
            {
                throw new InvalidOperationException(
                    $"A summary panel row is {rows[rowIndex].Height:0.###} points high and does not fit the {ContentHeight:0.###} point content area with its padding.");
            }

            mustBreakPage = true;
            return new SummaryPanelChunk(startRow, rowIndex, chunkHeight);
        }

        mustBreakPage = false;
        return new SummaryPanelChunk(startRow, rowIndex, chunkHeight);
    }

    private async ValueTask EmitSummaryPanelChunkAsync(
        SummaryPanelLayout layout,
        SummaryPanelPaginationState state,
        SummaryPanelChunk chunk)
    {
        var fragmentHeight = layout.Padding.Top + (state.TitleEmitted ? 0d : layout.TitleHeight) + chunk.Height + layout.Padding.Bottom;
        var top = CursorY;
        DrawBoxFrame(layout.Style, top, fragmentHeight);
        var cursor = top + layout.Padding.Top;

        if (!state.TitleEmitted)
        {
            EmitSummaryTitle(layout.TitleLines, layout.InnerLeft, ref cursor, SummaryTitleGap);
        }

        EmitSummaryRows(layout.Rows, chunk.StartRow, chunk.EndRow, layout, ref cursor);
        CursorY = top + fragmentHeight;

        if (chunk.EndRow < layout.Rows.Count)
        {
            await NewPageAsync().ConfigureAwait(false);
        }
    }

    private void EmitSummaryRows(
        List<SummaryRowLayout> rows,
        int startRow,
        int endRow,
        SummaryPanelLayout layout,
        ref double cursor)
    {
        for (var index = startRow; index < endRow; index++)
        {
            EmitSummaryRow(rows[index], layout.InnerLeft, layout.ValueOffset, cursor);
            cursor += rows[index].Height;
        }
    }

    private readonly record struct SummaryPanelChunk(int StartRow, int EndRow, double Height);

    private void EmitSummaryTitle(List<PdfReportRichLine> lines, double left, ref double cursor, double gap)
    {
        if (lines.Count == 0)
        {
            return;
        }

        foreach (var line in lines)
        {
            EmitRichLine(line, left, cursor, markerNumbers: null);
            RecordWork();
            cursor += line.Height;
        }

        cursor += gap;
    }

    private void EmitSummaryRow(SummaryRowLayout row, double innerLeft, double valueOffset, double top)
    {
        var labelCursor = top;
        var valueCursor = top;

        foreach (var line in row.LabelLines)
        {
            EmitRichLine(line, innerLeft, labelCursor, markerNumbers: null);
            RecordWork();
            labelCursor += line.Height;
        }

        foreach (var line in row.ValueLines)
        {
            EmitRichLine(line, innerLeft + valueOffset, valueCursor, markerNumbers: null);
            RecordWork();
            valueCursor += line.Height;
        }
    }

    private async ValueTask PlanColumnsAsync(PdfReportColumns columns)
    {
        if (inColumns)
        {
            throw new InvalidOperationException("Nested column sections are not supported.");
        }

        var initialTop = CursorY;

        if (!IsFreshPage && ContentBottom - initialTop < ContentHeight * 0.25d)
        {
            await BreakPageAsync().ConfigureAwait(false);
            initialTop = CursorY;
        }

        var count = columns.ColumnCount;
        var gap = columns.Gap;
        var colWidth = (ContentWidth - (gap * (count - 1))) / count;

        if (!double.IsFinite(colWidth) || colWidth <= 0d)
        {
            throw new InvalidOperationException(
                $"The {count} column(s) and {gap:0.###} point gap leave no positive column width in the {ContentWidth:0.###} point content area.");
        }

        List<double>? targets = null;

        if (columns.Fill == PdfReportColumnFill.Balanced)
        {
            var totalHeight = await MeasureColumnHeightAsync(columns, colWidth).ConfigureAwait(false);
            targets = BuildBalancedTargets(totalHeight, count, initialTop, ContentHeight, ContentBottom, MinimumFirstChunkHeight(columns.Elements.Count > 0 ? columns.Elements[0] : null));
        }

        outerColumnLeft = ContentLeft;
        outerColumnWidth = ContentWidth;
        columnCount = count;
        currentColumnIndex = 0;
        columnGap = gap;
        columnWidth = colWidth;
        columnTop = initialTop;
        columnFill = columns.Fill;
        balancedTargets = targets;
        balancedTargetIndex = 0;
        columnPageMaxBottom = initialTop;
        inColumns = true;
        ApplyColumnGeometry();

        try
        {
            await PlanElementsAsync(columns.Elements).ConfigureAwait(false);
            columnPageMaxBottom = Math.Max(columnPageMaxBottom, CursorY);
        }
        finally
        {
            var finalBottom = Math.Min(columnPageMaxBottom, ContentBottom);
            inColumns = false;
            ContentLeft = outerColumnLeft;
            ContentWidth = outerColumnWidth;
            CursorY = finalBottom;
            balancedTargets = null;
            columnCount = 1;
            currentColumnIndex = 0;
            columnLimitBottom = ContentBottom;
        }

        CursorY += columns.SpaceAfter;
    }

    private async ValueTask<double> MeasureColumnHeightAsync(PdfReportColumns columns, double columnWidth)
    {
        var measureOptions = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(Math.Max(columnWidth, 1e-3d), 1_000_000_000_000d),
            Margins = PdfReportMargins.Uniform(0d),
        };
        var planner = new PdfReportPlanner(
            measureOptions,
            guard,
            maxWork: null,
            maxPlanBytes: null,
            knownAnchors: null,
            pageOffset: 0,
            measurementOnly: true);
        var counting = new PdfReportCountingTarget();
        await planner.PlanToAsync(columns.Elements, counting).ConfigureAwait(false);
        return Math.Max(0d, planner.LastFlowHeight);
    }

    private static List<double> BuildBalancedTargets(
        double totalHeight,
        int count,
        double initialTop,
        double contentHeight,
        double contentBottom,
        double minChunk)
    {
        var targets = new List<double>();
        var remaining = totalHeight;
        var capacity = Math.Max(0d, contentBottom - initialTop);
        var firstCapacity = capacity;

        if (capacity <= 0d)
        {
            capacity = contentHeight;
        }

        var guardCount = 0;

        while (remaining > Tolerance && guardCount++ < 1_000_000)
        {
            var pageCapacity = count * capacity;

            if (remaining <= pageCapacity + Tolerance)
            {
                var target = Math.Max(Tolerance * 10d, Math.Max(remaining / count, Math.Min(minChunk, capacity)));
                targets.Add(Math.Min(target, capacity));
                remaining = 0d;
            }
            else
            {
                targets.Add(capacity);
                remaining -= pageCapacity;
                capacity = contentHeight;

                if (firstCapacity <= 0d)
                {
                    firstCapacity = contentHeight;
                }
            }
        }

        if (targets.Count == 0)
        {
            targets.Add(contentHeight);
        }

        return targets;
    }

    private async ValueTask AdvanceColumnAsync()
    {
        if (!inColumns)
        {
            await BreakPageAsync().ConfigureAwait(false);
            return;
        }

        if (columnFill == PdfReportColumnFill.Balanced && IsFreshPage && !columnExpanded)
        {
            columnExpanded = true;
            columnLimitBottom = ContentBottom;
            CursorY = columnTop;
            return;
        }

        columnPageMaxBottom = Math.Max(columnPageMaxBottom, CursorY);

        if (currentColumnIndex < columnCount - 1)
        {
            currentColumnIndex++;
            ApplyColumnGeometry();
            return;
        }

        await BreakPageAsync().ConfigureAwait(false);
        columnTop = ContentTop;
        columnPageMaxBottom = ContentTop;
        outerColumnLeft = ContentLeft;
        outerColumnWidth = ContentWidth;
        columnWidth = (ContentWidth - (columnGap * (columnCount - 1))) / columnCount;
        currentColumnIndex = 0;

        if (balancedTargets is not null)
        {
            balancedTargetIndex++;
        }

        ApplyColumnGeometry();
    }

    private void ApplyColumnGeometry()
    {
        ContentLeft = outerColumnLeft + (currentColumnIndex * (columnWidth + columnGap));
        ContentWidth = columnWidth;
        CursorY = columnTop;
        columnExpanded = false;

        if (balancedTargets is not null && balancedTargetIndex < balancedTargets.Count)
        {
            var balancedTarget = Math.Max(1d, balancedTargets[balancedTargetIndex]);
            columnLimitBottom = Math.Min(ContentBottom, columnTop + balancedTarget);
        }
        else
        {
            columnLimitBottom = ContentBottom;
        }
    }
}
