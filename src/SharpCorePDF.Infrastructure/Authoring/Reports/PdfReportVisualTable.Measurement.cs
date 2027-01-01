using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

internal sealed partial class PdfReportVisualTable
{
    /// <summary>Lays text out in the cell width, using a single-line fast path when the text fits.</summary>
    public static PdfTextLayout CreateTextLayout(PdfReportVisualCell cell, double innerWidth)
    {
        var text = ((PdfReportTextContent)cell.Cell.Content).Text;
        var style = cell.ResolvedTextStyle;

        if (TrySingleLine(text, style, innerWidth, out var width))
        {
            return BuildSingleLineLayout(text, style, cell.HorizontalAlignment, innerWidth, width);
        }

        var options = new PdfTextLayoutOptions(innerWidth, cell.HorizontalAlignment, breakWords: true);
        return PdfTextLayouter.Layout(text, style, options);
    }

    public PdfReportVisualCellMetrics MeasureCell(PdfReportVisualCell cell, bool includeLayout, bool fastSingleLineText = false)
    {
        var innerWidth = InnerWidth(cell);

        if (cell.Cell.Content is PdfReportTextContent text)
        {
            var style = cell.ResolvedTextStyle;
            var lineHeight = PdfReportVisualGeometry.LineHeight(style);

            if (TrySingleLine(text.Text, style, innerWidth, out var width))
            {
                var start = SingleLineStart(cell.HorizontalAlignment, innerWidth, width);
                var layout = includeLayout && !fastSingleLineText
                    ? BuildSingleLineLayout(text.Text, style, cell.HorizontalAlignment, innerWidth, width)
                    : null;
                return new PdfReportVisualCellMetrics
                {
                    Cell = cell,
                    Layout = layout,
                    PreferredHeight = lineHeight,
                    LineCount = 1,
                    LineHeight = lineHeight,
                    IsSingleLineText = true,
                    SingleLineStartX = start,
                    SingleLineWidth = width,
                };
            }

            var wrapped = PdfTextLayouter.Layout(
                text.Text,
                style,
                new PdfTextLayoutOptions(innerWidth, cell.HorizontalAlignment, breakWords: true));
            return new PdfReportVisualCellMetrics
            {
                Cell = cell,
                Layout = includeLayout ? wrapped : null,
                PreferredHeight = wrapped.LineCount * wrapped.LineHeight,
                LineCount = wrapped.LineCount,
                LineHeight = wrapped.LineHeight,
            };
        }

        if (cell.Cell.Content is PdfReportImageContent image)
        {
            return new PdfReportVisualCellMetrics
            {
                Cell = cell,
                Layout = null,
                PreferredHeight = PreferredImageHeight(cell.ImageStyle, image.Image, innerWidth),
            };
        }

        var custom = (PdfReportCustomContent)cell.Cell.Content;
        return new PdfReportVisualCellMetrics
        {
            Cell = cell,
            Layout = null,
            PreferredHeight = custom.Size?.Height ?? 0d,
        };
    }

    private static bool TrySingleLine(string text, PdfTextStyle style, double innerWidth, out double width)
    {
        width = 0d;

        if (text.IndexOfAny(['\r', '\n', '\t']) >= 0)
        {
            return false;
        }

        if (text.Length > 0 && (text[0] == ' ' || text[^1] == ' ' || text.Contains("  ", StringComparison.Ordinal)))
        {
            return false;
        }

        width = PdfReportVisualGeometry.MeasureIntrinsicText(text, style);
        return width <= innerWidth;
    }

    private static PdfTextLayout BuildSingleLineLayout(
        string text,
        PdfTextStyle style,
        PdfTextAlignment alignment,
        double innerWidth,
        double width)
    {
        var ascent = PdfReportVisualGeometry.Ascent(style);
        var lineHeight = PdfReportVisualGeometry.LineHeight(style);
        var start = SingleLineStart(alignment, innerWidth, width);
        var line = new PdfTextLine(text, new PdfPoint(start, ascent), width, ascent);
        var height = Math.Max(0d, ascent - PdfReportVisualGeometry.Descent(style));
        return new PdfTextLayout(style, [line], new PdfRectangle(0d, 0d, innerWidth, height), lineHeight);
    }

    private static double SingleLineStart(PdfTextAlignment alignment, double innerWidth, double width) =>
        alignment switch
        {
            PdfTextAlignment.Center => (innerWidth - width) / 2d,
            PdfTextAlignment.Right => innerWidth - width,
            _ => 0d,
        };

    /// <summary>Measures the preferred height of an image cell inside a content width.</summary>
    /// <param name="style">The effective image style.</param>
    /// <param name="image">The image.</param>
    /// <param name="innerWidth">The content box width.</param>
    /// <returns>The preferred content height in points.</returns>
    public static double PreferredImageHeight(PdfReportImageStyle style, PdfImage image, double innerWidth)
    {
        var natural = style.NaturalSize(image.WidthPixels, image.HeightPixels);

        switch (style.Fit)
        {
            case PdfReportImageFit.Natural:
            {
                var boxHeight = style.MaxHeight ?? natural.Height;
                return style.Place(natural.Width, natural.Height, new PdfReportSize(innerWidth, boxHeight)).Height;
            }

            case PdfReportImageFit.Contain:
            {
                var boxHeight = style.MaxHeight ?? natural.Height;
                return style.Place(natural.Width, natural.Height, new PdfReportSize(innerWidth, boxHeight)).Height;
            }

            case PdfReportImageFit.Cover:
            case PdfReportImageFit.Stretch:
            {
                return style.MaxHeight ?? natural.Height * innerWidth / natural.Width;
            }

            default:
                return natural.Height;
        }
    }
}
