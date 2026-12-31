using System.Globalization;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A fixed-height header or footer band drawn on every page of a report.
/// </summary>
/// <remarks>
/// <para>
/// The narrow profile offers one-line text bands and caller-drawn bands. A text band replaces the
/// placeholders <c>{page}</c> and <c>{pages}</c> with the one-based page number and the page count, so a
/// footer such as <c>"Page {page} of {pages}"</c> needs no second pass by the caller.
/// </para>
/// <para>
/// The band is laid out within the content width of the page and must fit that width; text that is wider
/// is refused rather than clipped. A custom band receives a <see cref="PdfReportBandContext"/> and draws
/// on the page canvas in its top-left coordinates.
/// </para>
/// </remarks>
public sealed class PdfReportBand
{
    private readonly string? template;
    private readonly PdfTextStyle? style;
    private readonly PdfReportBandAlignment alignment;
    private readonly Action<PdfPageCanvas, PdfReportBandContext>? draw;
    private readonly Action<PdfReportPageSurface, PdfReportBandContext>? surfaceDraw;

    private PdfReportBand(
        double height,
        string? template,
        PdfTextStyle? style,
        PdfReportBandAlignment alignment,
        Action<PdfPageCanvas, PdfReportBandContext>? draw,
        Action<PdfReportPageSurface, PdfReportBandContext>? surfaceDraw = null)
    {
        Height = height;
        this.template = template;
        this.style = style;
        this.alignment = alignment;
        this.draw = draw;
        this.surfaceDraw = surfaceDraw;
    }

    /// <summary>Gets the height of the band in points.</summary>
    public double Height { get; }

    /// <summary>Creates a one-line text band.</summary>
    /// <param name="text">The text, which may contain <c>{page}</c> and <c>{pages}</c>; no line breaks.</param>
    /// <param name="style">The face, size, colour and leading the text is drawn with.</param>
    /// <param name="alignment">How the line is aligned within the content width.</param>
    /// <returns>The band, whose height is the line height of <paramref name="style"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> contains a line break.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="alignment"/> is not defined.</exception>
    public static PdfReportBand Text(
        string text,
        PdfTextStyle style,
        PdfReportBandAlignment alignment = PdfReportBandAlignment.Left)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        if (!Enum.IsDefined(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "The band alignment is not one the layout defines.");
        }

        if (text.Contains('\n') || text.Contains('\r'))
        {
            throw new ArgumentException("A band draws one line of text; remove the line break or use a custom band.", nameof(text));
        }

        var height = style.Leading > 0d
            ? style.Leading
            : style.Typeface.Metrics.LineHeight(style.FontSize);

        return new PdfReportBand(height, text, style, alignment, draw: null);
    }

    /// <summary>Creates a band whose drawing is a caller-supplied callback.</summary>
    /// <param name="height">The height of the band in points; positive and finite.</param>
    /// <param name="draw">The callback that draws the band on each page.</param>
    /// <returns>The band.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="draw"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="height"/> is not finite or not greater than zero.</exception>
    public static PdfReportBand Custom(double height, Action<PdfPageCanvas, PdfReportBandContext> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);

        if (!double.IsFinite(height) || height <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A band height must be finite and greater than zero.");
        }

        return new PdfReportBand(height, template: null, style: null, PdfReportBandAlignment.Left, draw);
    }

    /// <summary>Creates a band whose drawing is a caller-supplied callback on the backend-neutral page surface.</summary>
    /// <param name="height">The height of the band in points; positive and finite.</param>
    /// <param name="draw">The callback that draws the band on each page through the shared report page surface.</param>
    /// <returns>The band.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="draw"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="height"/> is not finite or not greater than zero.</exception>
    /// <remarks>
    /// Unlike <see cref="Custom(double, Action{PdfPageCanvas, PdfReportBandContext})"/>, this callback works
    /// through either report backend because it receives <see cref="PdfReportPageSurface"/> rather than a
    /// builder canvas. Its callback receives a <see cref="PdfReportBandContext"/> that carries the final
    /// page count, so single-pass streaming reports refused total-dependent custom bands.
    /// </remarks>
    public static PdfReportBand CustomSurface(double height, Action<PdfReportPageSurface, PdfReportBandContext> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);

        if (!double.IsFinite(height) || height <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A band height must be finite and greater than zero.");
        }

        return new PdfReportBand(height, template: null, style: null, PdfReportBandAlignment.Left, draw: null, surfaceDraw: draw);
    }

    /// <summary>Gets a value indicating whether drawing the band depends on the report's total page count.</summary>
    internal bool RequiresPageCount =>
        draw is not null
        || surfaceDraw is not null
        || (template?.Contains("{pages}", StringComparison.Ordinal) ?? false);

    internal void Draw(PdfReportPageSurface surface, PdfReportBandContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        if (surfaceDraw is not null)
        {
            surfaceDraw(surface, context);
            return;
        }

        if (draw is not null)
        {
            var canvas = new PdfPageCanvas(surface.Size);
            draw(canvas, context);
            PdfReportCanvasReplay.Paint(canvas, surface);
            return;
        }

        var text = Resolve(template!, context);
        var options = new PdfTextLayoutOptions(context.Width, MapAlignment(alignment));
        var layout = PdfTextLayouter.Layout(text, style!, options);

        if (layout.LineCount != 1)
        {
            throw new ArgumentException(
                $"The band text '{text}' is wider than the {context.Width:0.###} points of the content area and a band draws one line.",
                nameof(context));
        }

        surface.DrawTextLayout(layout, new PdfPoint(context.Left, context.Top));
    }

    private static string Resolve(string template, PdfReportBandContext context) =>
        template
            .Replace("{page}", context.PageNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{pages}", context.PageCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static PdfTextAlignment MapAlignment(PdfReportBandAlignment value) =>
        value switch
        {
            PdfReportBandAlignment.Left => PdfTextAlignment.Left,
            PdfReportBandAlignment.Center => PdfTextAlignment.Center,
            _ => PdfTextAlignment.Right,
        };
}
