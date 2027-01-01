using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

internal sealed partial class PdfReportPlanner
{
    private enum RichFirstLineKind
    {
        None = 0,
        ListMarker = 1,
        Heading = 2,
    }

    private readonly struct RichFirstLineAction
    {
        public static RichFirstLineAction None => default;

        public RichFirstLineKind Kind { get; init; }

        public PdfReportHeadingElement? Heading { get; init; }

        public string? Anchor { get; init; }

        public PdfTextStyle? MarkerStyle { get; init; }

        public int MarkerLength { get; init; }

        public double MarkerX { get; init; }

        public double MarkerBaselineOffset { get; init; }
    }

    private readonly char[] pendingListMarker = new char[64];
    private readonly List<PageFootnote> preparedFootnotes = [];
    private readonly Dictionary<int, int> footnoteMarkers = [];
    private readonly List<PdfReportRichLine> boxLines = [];
    private PdfReportParagraphOptions? footnoteParagraphOptions;
    private PdfTextAlignment footnoteParagraphAlignment;
    private PdfReportParagraphOptions? boxTitleParagraphOptions;
    private PdfTextAlignment boxTitleParagraphAlignment;
    private PdfReportParagraphOptions? captionParagraphOptions;
    private PdfTextAlignment captionParagraphAlignment;
    private PdfReportFill? cachedBoxFill;
    private PdfPaint? cachedBoxFillPaint;
    private PdfReportBorderSide? cachedAccentBar;
    private PdfPaint? cachedAccentPaint;
    private PdfColor cachedForegroundColor;
    private PdfPaint? cachedForegroundPaint;

    private bool TracksAnchors => !measurementOnly && knownAnchors is null && (scan is null || scan.RequiresAnchorResolution);

    private void InvokeRichFirstLine(RichFirstLineAction action, double lineLeft, double top)
    {
        switch (action.Kind)
        {
            case RichFirstLineKind.Heading:
                if (action.Anchor is not null)
                {
                    RecordAnchor(action.Anchor, lineLeft, top);
                }

                if (action.Heading!.Bookmark)
                {
                    EmitOutline(action.Heading, lineLeft, top);
                }

                break;

            case RichFirstLineKind.ListMarker:
                if (target is not null && target.RequiresLineContent)
                {
                    EmitStyledText(
                        pendingListMarker.AsSpan(0, action.MarkerLength),
                        lineLeft + action.MarkerX,
                        top + action.MarkerBaselineOffset,
                        action.MarkerStyle!);
                }

                break;
        }
    }

    private PdfReportParagraphOptions FootnoteParagraphOptions(PdfTextAlignment alignment)
    {
        if (footnoteParagraphOptions is not null && footnoteParagraphAlignment == alignment)
        {
            return footnoteParagraphOptions;
        }

        footnoteParagraphAlignment = alignment;
        footnoteParagraphOptions = new PdfReportParagraphOptions(
            alignment: alignment,
            breakPolicy: PdfReportParagraphBreakPolicy.Allow);
        return footnoteParagraphOptions;
    }

    private PdfReportParagraphOptions BoxTitleParagraphOptions(PdfTextAlignment alignment)
    {
        if (boxTitleParagraphOptions is not null && boxTitleParagraphAlignment == alignment)
        {
            return boxTitleParagraphOptions;
        }

        boxTitleParagraphAlignment = alignment;
        boxTitleParagraphOptions = new PdfReportParagraphOptions(
            alignment,
            breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether);
        return boxTitleParagraphOptions;
    }

    private PdfPaint ForegroundPaint(PdfColor color)
    {
        if (cachedForegroundPaint is not null && color.Equals(cachedForegroundColor))
        {
            return cachedForegroundPaint;
        }

        cachedForegroundColor = color;
        cachedForegroundPaint = new PdfPaint(color);
        return cachedForegroundPaint;
    }

    private PdfReportParagraphOptions CaptionParagraphOptions(PdfTextAlignment alignment)
    {
        if (captionParagraphOptions is not null && captionParagraphAlignment == alignment)
        {
            return captionParagraphOptions;
        }

        captionParagraphAlignment = alignment;
        captionParagraphOptions = new PdfReportParagraphOptions(
            alignment,
            breakPolicy: PdfReportParagraphBreakPolicy.Allow);
        return captionParagraphOptions;
    }
}
