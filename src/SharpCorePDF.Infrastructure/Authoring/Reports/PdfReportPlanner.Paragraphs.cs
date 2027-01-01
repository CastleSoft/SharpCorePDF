using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The paragraph flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    /// <summary>Wraps one paragraph and places its lines across pages under its break policy.</summary>
    /// <param name="paragraph">The paragraph element.</param>
    private async ValueTask PlanParagraphAsync(PdfReportParagraphElement paragraph)
    {
        var style = paragraph.Style;
        var options = paragraph.Options;
        var lineHeight = LineHeight(style);

        if (lineHeight > ContentHeight + Tolerance)
        {
            throw new InvalidOperationException(
                $"A paragraph line is {lineHeight:0.###} points high and does not fit the {ContentHeight:0.###} point report content area.");
        }

        Action? stopCheck = guard is null ? null : guard.ThrowIfStopped;
        walker.Reset(paragraph.Text, style, options.Alignment, ContentWidth, lineHeight, stopCheck);

        try
        {
            var lineCount = walker.CountLines();
            ChargeWalkerBudget(walker);
            walker.Reset(paragraph.Text, style, options.Alignment, ContentWidth, lineHeight, stopCheck);

            var fullLines = LinesThatFit(ContentHeight, lineHeight);
            var ascent = Ascent(style);
            var index = 0;

            while (index < lineCount)
            {
                var remaining = lineCount - index;
                var capacity = LinesThatFit(Remaining, lineHeight);

                if (capacity <= 0)
                {
                    await NewPageAsync().ConfigureAwait(false);
                    continue;
                }

                if (remaining <= capacity)
                {
                    PlaceWalkerLines(style, remaining, lineHeight, ascent);
                    break;
                }

                var take = ChooseParagraphChunk(options.BreakPolicy, remaining, capacity, fullLines);
                if (take < 0)
                {
                    await NewPageAsync().ConfigureAwait(false);
                    continue;
                }

                PlaceWalkerLines(style, take, lineHeight, ascent);
                index += take;

                if (index < lineCount)
                {
                    await NewPageAsync().ConfigureAwait(false);
                }
            }

            CursorY += options.SpaceAfter;
        }
        finally
        {
            ReleaseWalkerBudget();
        }
    }

    private void PlaceWalkerLines(PdfTextStyle style, int count, double lineHeight, double ascent)
    {
        var top = CursorY;

        for (var offset = 0; offset < count; offset++)
        {
            if (!walker.NextLine())
            {
                throw new InvalidOperationException(
                    "The paragraph line walker ended before the line count it reported.");
            }

            ChargeWalkerBudget(walker);
            PlaceWalkerLine(style, ContentLeft, top + (offset * lineHeight) + ascent);
        }

        CursorY = top + (count * lineHeight);
    }

    /// <summary>Places the walker's current line directly or as a full line object.</summary>
    /// <param name="style">The style the line is drawn with.</param>
    /// <param name="left">The x coordinate of the layout's left edge on the page.</param>
    /// <param name="baseline">The baseline y coordinate the line lands on.</param>
    private void PlaceWalkerLine(PdfTextStyle style, double left, double baseline)
    {
        RecordWork();

        if (!target!.RequiresLineContent)
        {
            return;
        }

        if (target is IPdfReportDirectTextTarget direct && !walker.IsMultiRun)
        {
            if (!walker.IsEmpty)
            {
                direct.AddSpanLine(style, walker.LineText, left + walker.Start, baseline);
            }

            return;
        }

        var line = walker.BuildLine();
        target.AddLine(new PdfReportTextOperation(style, line, new PdfPoint(left, baseline - line.Baseline)));
    }

    /// <summary>Chooses how many lines of a paragraph to place before a break, or moves it to a new page.</summary>
    /// <param name="policy">The paragraph break policy.</param>
    /// <param name="remaining">The lines of the paragraph still to place.</param>
    /// <param name="capacity">The lines that fit in the space left on the current page.</param>
    /// <param name="fullLines">The lines that fit on a fresh page.</param>
    /// <returns>The number of lines to place, or -1 when the paragraph moved to a new page and must be reconsidered.</returns>
    private int ChooseParagraphChunk(
        PdfReportParagraphBreakPolicy policy,
        int remaining,
        int capacity,
        int fullLines)
    {
        if (policy == PdfReportParagraphBreakPolicy.Allow)
        {
            return capacity;
        }

        if (policy == PdfReportParagraphBreakPolicy.KeepTogether)
        {
            return remaining <= fullLines ? -1 : capacity;
        }

        if (capacity < 2)
        {
            if (!IsFreshPage && fullLines >= 2)
            {
                return -1;
            }

            return capacity;
        }

        if (remaining <= fullLines)
        {
            if (remaining - capacity >= 2)
            {
                return capacity;
            }

            if (capacity - 1 >= 2)
            {
                return capacity - 1;
            }

            return -1;
        }

        var take = capacity;
        if (remaining - take == 1 && take >= 3)
        {
            take--;
        }

        return take;
    }
}
