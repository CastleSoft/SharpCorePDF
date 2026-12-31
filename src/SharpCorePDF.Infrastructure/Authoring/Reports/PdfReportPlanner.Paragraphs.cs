using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The paragraph flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    /// <summary>Wraps one paragraph and places its lines across pages under its break policy.</summary>
    /// <param name="paragraph">The paragraph element.</param>
    private void PlanParagraph(PdfReportParagraphElement paragraph)
    {
        var style = paragraph.Style;
        var options = paragraph.Options;
        var layout = PdfTextLayouter.Layout(
            paragraph.Text,
            style,
            new PdfTextLayoutOptions(ContentWidth, options.Alignment, breakWords: true));
        var lineHeight = layout.LineHeight;
        var lineCount = layout.LineCount;

        if (LineHeight(style) > ContentHeight + Tolerance)
        {
            throw new InvalidOperationException(
                $"A paragraph line is {lineHeight:0.###} points high and does not fit the {ContentHeight:0.###} point report content area.");
        }

        var fullLines = LinesThatFit(ContentHeight, lineHeight);
        var ascent = Ascent(style);
        var index = 0;

        while (index < lineCount)
        {
            var remaining = lineCount - index;
            var capacity = LinesThatFit(Remaining, lineHeight);

            if (capacity <= 0)
            {
                NewPage();
                continue;
            }

            if (remaining <= capacity)
            {
                PlaceLines(index, remaining);
                break;
            }

            var take = ChooseParagraphChunk(options.BreakPolicy, remaining, capacity, fullLines);
            if (take < 0)
            {
                continue;
            }

            PlaceLines(index, take);
            index += take;

            if (index < lineCount)
            {
                NewPage();
            }
        }

        CursorY += options.SpaceAfter;

        void PlaceLines(int start, int count)
        {
            for (var offset = 0; offset < count; offset++)
            {
                var line = layout.Lines[start + offset];
                AddLine(style, line, ContentLeft, CursorY + (offset * lineHeight) + ascent);
            }

            CursorY += count * lineHeight;
        }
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
            if (remaining <= fullLines)
            {
                NewPage();
                return -1;
            }

            return capacity;
        }

        if (capacity < 2)
        {
            if (!IsFreshPage && fullLines >= 2)
            {
                NewPage();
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

            NewPage();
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
