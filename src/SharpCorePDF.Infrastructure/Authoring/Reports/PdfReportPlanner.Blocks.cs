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
            var paragraphOptions = new PdfReportParagraphOptions(
                item.ParagraphOptions.Alignment,
                item.ParagraphOptions.SpaceAfter,
                options.BreakPolicy);
            var layout = PdfReportRichTextLayouter.Layout(
                item.Inlines,
                paragraphOptions,
                textWidth,
                StopCheck);
            var marker = ListMarker(options, depth, index + 1);
            var markerStyle = options.MarkerStyle ?? FirstInlineStyle(item.Inlines);

            if (markerStyle is null)
            {
                throw new ArgumentException(
                    "A list item needs a text style for its marker, either on its first text inline or in PdfReportListOptions.MarkerStyle.");
            }

            var markerDraw = PdfReportRichTextLayouter.EffectiveDrawStyle(markerStyle, PdfReportTextScript.Normal);
            var markerWidth = PdfReportRichTextLayouter.Advance(marker, markerDraw);
            var firstLineAscent = layout.Lines.Count > 0 ? layout.Lines[0].Ascent : 0d;

            await PlaceRichLayoutAsync(
                layout,
                paragraphOptions,
                textLeft,
                textWidth,
                onFirstLine: (lineLeft, top) =>
                {
                    if (target is null || !target.RequiresLineContent)
                    {
                        return;
                    }

                    target.AddOperation(new PdfReportStyledTextOperation(
                        marker,
                        lineLeft - options.MarkerGap - markerWidth,
                        top + firstLineAscent,
                        markerDraw));
                },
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

    private static PdfReportTextStyle? FirstInlineStyle(IReadOnlyList<PdfReportInline> inlines) =>
        inlines.Select(inline => inline.Style).FirstOrDefault(style => style is not null);

    private static string ListMarker(PdfReportListOptions options, int depth, int number)
    {
        return options.Kind switch
        {
            PdfReportListKind.Bullet => options.BulletGlyph ?? DefaultBulletGlyph(depth),
            PdfReportListKind.Numeric => string.Create(CultureInfo.InvariantCulture, $"{number}."),
            PdfReportListKind.LowerAlpha => Alpha(number, upper: false) + ".",
            PdfReportListKind.UpperAlpha => Alpha(number, upper: true) + ".",
            PdfReportListKind.LowerRoman => Roman(number, upper: false) + ".",
            PdfReportListKind.UpperRoman => Roman(number, upper: true) + ".",
            _ => string.Create(CultureInfo.InvariantCulture, $"{number}."),
        };
    }

    private static string DefaultBulletGlyph(int depth) => depth switch
    {
        1 => "\u2022",
        2 => "\u2013",
        _ => "\u00B7",
    };

    private static string Alpha(int number, bool upper)
    {
        var value = Math.Max(1, number);
        var builder = new List<char>();

        while (value > 0)
        {
            value--;
            builder.Add((char)((upper ? 'A' : 'a') + (value % 26)));
            value /= 26;
        }

        builder.Reverse();
        return new string([.. builder]);
    }

    private static string Roman(int number, bool upper)
    {
        if (number is < 1 or > 3999)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        ReadOnlySpan<(int Value, string Text)> numerals =
        [
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
            (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
            (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
        ];
        var remaining = number;
        var builder = new System.Text.StringBuilder();

        foreach (var (value, text) in numerals)
        {
            while (remaining >= value)
            {
                builder.Append(text);
                remaining -= value;
            }
        }

        return upper ? builder.ToString() : builder.ToString().ToLowerInvariant();
    }

    private async ValueTask PlanBoxAsync(
        string? title,
        IReadOnlyList<PdfReportInline> body,
        PdfReportBlockStyle style,
        PdfReportParagraphOptions paragraphOptions)
    {
        foreach (var inline in body)
        {
            if (inline.Kind == PdfReportInlineKind.Footnote)
            {
                throw new InvalidOperationException(
                    "Footnote references inside callout or block quote boxes are not supported; place the footnote in a top-level rich paragraph.");
            }
        }

        var padding = style.Padding;
        var accentWidth = style.AccentBar.IsNone ? 0d : style.AccentBar.Width;
        var innerInset = padding.Left + accentWidth;
        var innerWidth = ContentWidth - padding.Left - padding.Right - accentWidth;

        if (!double.IsFinite(innerWidth) || innerWidth <= 0d)
        {
            throw new InvalidOperationException(
                $"The box padding and accent bar leave no positive content width in the {ContentWidth:0.###} point content area.");
        }

        var lines = new List<PdfReportRichLine>();
        long estimatedBytes = 0;
        var titleHeight = 0d;
        var titleLineCount = 0;

        if (title is not null)
        {
            var titleStyle = style.TitleStyle ?? FirstInlineStyle(body)
                ?? throw new ArgumentException("A callout title needs PdfReportBlockStyle.TitleStyle or a body text style to inherit.");
            var titleLayout = PdfReportRichTextLayouter.Layout(
                [PdfReportInline.Text(title, titleStyle)],
                new PdfReportParagraphOptions(titleStyle.HorizontalAlignment, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether),
                innerWidth,
                StopCheck);
            lines.AddRange(titleLayout.Lines);
            estimatedBytes += titleLayout.EstimatedBytes;
            titleLineCount = titleLayout.Lines.Count;
            titleHeight = titleLayout.Lines.Sum(line => line.Height) + (titleLineCount > 0 ? 3d : 0d);
        }

        var bodyLayout = PdfReportRichTextLayouter.Layout(
            body,
            paragraphOptions,
            innerWidth,
            StopCheck);
        lines.AddRange(bodyLayout.Lines);
        estimatedBytes += bodyLayout.EstimatedBytes;
        budget.Reserve(estimatedBytes, "box lines");

        try
        {
            var contentHeight = titleHeight + bodyLayout.Lines.Sum(line => line.Height);
            var boxHeight = padding.Top + contentHeight + padding.Bottom;

            if (boxHeight <= ContentHeight + Tolerance)
            {
                if (!IsFreshPage && boxHeight > Remaining + Tolerance)
                {
                    await NewPageAsync().ConfigureAwait(false);
                }

                PlaceBoxFragment(style, CursorY, boxHeight, lines, titleLineCount, innerInset, padding.Top, 0, lines.Count);
                CursorY += boxHeight + style.SpaceAfter;
                return;
            }

            var lineIndex = 0;

            while (lineIndex < lines.Count)
            {
                var availableContent = Remaining - padding.Top - padding.Bottom;

                if (availableContent < lines[lineIndex].Height - Tolerance)
                {
                    if (IsFreshPage && !(inColumns && !columnExpanded))
                    {
                        throw new InvalidOperationException(
                            $"A box line is {lines[lineIndex].Height:0.###} points high and does not fit the {ContentHeight:0.###} point content area with its padding.");
                    }

                    await NewPageAsync().ConfigureAwait(false);
                    continue;
                }

                var chunkHeight = 0d;
                var start = lineIndex;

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
                    chunkHeight = lines[lineIndex].Height;
                    lineIndex++;
                }

                var fragmentHeight = padding.Top + chunkHeight + padding.Bottom;
                PlaceBoxFragment(style, CursorY, fragmentHeight, lines, start == 0 ? titleLineCount : 0, innerInset, padding.Top, start, lineIndex);
                CursorY += fragmentHeight;

                if (lineIndex < lines.Count)
                {
                    await NewPageAsync().ConfigureAwait(false);
                }
            }

            CursorY += style.SpaceAfter;
        }
        finally
        {
            budget.Release(estimatedBytes);
        }
    }

    private void PlaceBoxFragment(
        PdfReportBlockStyle style,
        double top,
        double height,
        List<PdfReportRichLine> lines,
        double titleHeight,
        double innerLeft,
        double paddingTop,
        int startLine,
        int endLine)
    {
        DrawBoxFrame(style, top, height);
        var cursor = top + paddingTop;
        var titleConsumed = false;

        for (var index = startLine; index < endLine; index++)
        {
            var line = lines[index];
            EmitRichLine(line, innerLeft, cursor, markerNumbers: null);
            RecordWork();
            cursor += line.Height;

            if (!titleConsumed && startLine == 0 && titleHeight > 0d && cursor - top - paddingTop >= titleHeight - 3d - Tolerance)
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
        var fill = style.Background.ToPaint();

        if (fill is not null)
        {
            target.AddOperation(new PdfReportRectangleOperation(bounds, fill, null));
        }

        if (!style.AccentBar.IsNone)
        {
            var accent = new PdfRectangle(ContentLeft, top, ContentLeft + style.AccentBar.Width, top + height);
            target.AddOperation(new PdfReportRectangleOperation(
                accent,
                new PdfPaint(style.AccentBar.Color, style.AccentBar.Opacity),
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

    private async ValueTask PlanFigureAsync(PdfReportFigureElement figure)
    {
        var options = figure.Options;
        PdfReportRichLayout? captionLayout = null;

        if (figure.Caption is not null && figure.CaptionStyle is not null)
        {
            captionLayout = PdfReportRichTextLayouter.Layout(
                [PdfReportInline.Text(figure.Caption, figure.CaptionStyle)],
                new PdfReportParagraphOptions(options.CaptionAlignment, breakPolicy: PdfReportParagraphBreakPolicy.Allow),
                ContentWidth,
                StopCheck);
        }
        var captionHeight = captionLayout is null ? 0d : captionLayout.Lines.Sum(line => line.Height);
        var captionGap = captionLayout is null ? 0d : options.CaptionGap;
        var natural = options.ImageStyle.NaturalSize(figure.Image.WidthPixels, figure.Image.HeightPixels);
        var maxImageHeight = Math.Max(1d, ContentHeight - captionGap - Math.Min(captionHeight, ContentHeight * 0.5d));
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

        var horizontalFraction = options.ImageStyle.HorizontalAlignment switch
        {
            PdfReportHorizontalAlignment.Center => 0.5d,
            PdfReportHorizontalAlignment.Right => 1d,
            _ => 0d,
        };
        var needed = height + captionGap + captionHeight;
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
                new PdfReportParagraphOptions(options.CaptionAlignment, breakPolicy: PdfReportParagraphBreakPolicy.Allow),
                ContentLeft,
                ContentWidth,
                onFirstLine: null,
                applySpaceAfter: false).ConfigureAwait(false);
        }

        CursorY += options.SpaceAfter;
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

        const double LabelGap = 8d;
        const double RowSpacing = 2d;
        const double TitleGap = 4d;
        var labelDraw = PdfReportRichTextLayouter.EffectiveDrawStyle(panel.LabelStyle, PdfReportTextScript.Normal);
        var maxLabelWidth = panel.Fields.Max(field => PdfReportRichTextLayouter.Advance(field.Label, labelDraw));
        var labelWidth = Math.Min(innerWidth * 0.45d, Math.Max(1d, maxLabelWidth));
        var valueWidth = innerWidth - labelWidth - LabelGap;

        if (valueWidth <= 0d)
        {
            throw new InvalidOperationException(
                "The summary panel label column leaves no room for its value column.");
        }

        var titleLines = new List<PdfReportRichLine>();
        long estimatedBytes = 0;

        if (panel.Title is not null)
        {
            var titleStyle = style.TitleStyle ?? panel.LabelStyle;
            var titleLayout = PdfReportRichTextLayouter.Layout(
                [PdfReportInline.Text(panel.Title, titleStyle)],
                new PdfReportParagraphOptions(titleStyle.HorizontalAlignment, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether),
                innerWidth,
                StopCheck);
            titleLines.AddRange(titleLayout.Lines);
            estimatedBytes += titleLayout.EstimatedBytes;
        }

        var rows = new List<SummaryRowLayout>();
        var labelOptions = new PdfReportParagraphOptions(PdfTextAlignment.Left, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether);
        var valueOptions = new PdfReportParagraphOptions(PdfTextAlignment.Left, breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether);

        foreach (var field in panel.Fields)
        {
            var label = PdfReportRichTextLayouter.Layout([PdfReportInline.Text(field.Label, panel.LabelStyle)], labelOptions, labelWidth, StopCheck);
            var value = PdfReportRichTextLayouter.Layout([PdfReportInline.Text(field.Value, panel.ValueStyle)], valueOptions, valueWidth, StopCheck);
            estimatedBytes += label.EstimatedBytes + value.EstimatedBytes;
            var height = Math.Max(label.Lines.Sum(line => line.Height), value.Lines.Sum(line => line.Height)) + RowSpacing;
            rows.Add(new SummaryRowLayout(label.Lines, value.Lines, height));
        }

        budget.Reserve(estimatedBytes, "summary panel");

        try
        {
            var titleHeight = titleLines.Count > 0 ? titleLines.Sum(line => line.Height) + TitleGap : 0d;
            var totalHeight = padding.Top + titleHeight + rows.Sum(row => row.Height) + padding.Bottom;

            if (totalHeight <= ContentHeight + Tolerance)
            {
                if (!IsFreshPage && totalHeight > Remaining + Tolerance)
                {
                    await NewPageAsync().ConfigureAwait(false);
                }

                var top = CursorY;
                DrawBoxFrame(style, top, totalHeight);
                var cursor = top + padding.Top;
                EmitSummaryTitle(titleLines, ContentLeft + innerInset, ref cursor, TitleGap);
                foreach (var row in rows)
                {
                    EmitSummaryRow(row, ContentLeft + innerInset, labelWidth + LabelGap, cursor);
                    cursor += row.Height;
                }

                CursorY = top + totalHeight + style.SpaceAfter;
                return;
            }

            var rowIndex = 0;
            var titleEmitted = false;

            while (rowIndex < rows.Count || !titleEmitted)
            {
                if (IsFreshPage && Remaining - padding.Top - padding.Bottom - (titleEmitted ? 0d : titleHeight) < rows[Math.Min(rowIndex, rows.Count - 1)].Height - Tolerance && !(inColumns && !columnExpanded))
                {
                    var nextHeight = titleEmitted ? rows[Math.Min(rowIndex, rows.Count - 1)].Height : titleHeight + rows[Math.Min(rowIndex, rows.Count - 1)].Height;
                    if (nextHeight + padding.Top + padding.Bottom > ContentHeight + Tolerance)
                    {
                        throw new InvalidOperationException(
                            $"A summary panel row is too tall for the {ContentHeight:0.###} point content area.");
                    }
                }

                if (!titleEmitted && Remaining - padding.Top - padding.Bottom - titleHeight < rows[0].Height - Tolerance)
                {
                    if (IsFreshPage && !(inColumns && !columnExpanded))
                    {
                        throw new InvalidOperationException(
                            $"A summary panel row is too tall for the {ContentHeight:0.###} point content area.");
                    }

                    await NewPageAsync().ConfigureAwait(false);
                    continue;
                }

                var available = Remaining - padding.Top - padding.Bottom - (titleEmitted ? 0d : titleHeight);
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

                    await NewPageAsync().ConfigureAwait(false);
                    continue;
                }

                var fragmentHeight = padding.Top + (titleEmitted ? 0d : titleHeight) + chunkHeight + padding.Bottom;
                var top = CursorY;
                DrawBoxFrame(style, top, fragmentHeight);
                var cursor = top + padding.Top;

                if (!titleEmitted)
                {
                    EmitSummaryTitle(titleLines, ContentLeft + innerInset, ref cursor, TitleGap);
                    titleEmitted = true;
                }

                for (var index = startRow; index < rowIndex; index++)
                {
                    EmitSummaryRow(rows[index], ContentLeft + innerInset, labelWidth + LabelGap, cursor);
                    cursor += rows[index].Height;
                }

                CursorY = top + fragmentHeight;

                if (rowIndex < rows.Count)
                {
                    await NewPageAsync().ConfigureAwait(false);
                }
            }

            CursorY += style.SpaceAfter;
        }
        finally
        {
            budget.Release(estimatedBytes);
        }
    }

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
