using System.Globalization;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// A fixed-height header or footer band drawn on every page of a report.
/// </summary>
/// <remarks>
/// <para>
/// The narrow profile offers one-line text bands and caller-drawn bands. A text band replaces the
/// placeholders <c>{page}</c> and <c>{pages}</c> with the formatted page number and report page count,
/// and <c>{section}</c> and <c>{title}</c> with the section and report titles, so a footer such as
/// <c>"Page {page} of {pages}"</c> needs no second pass by the caller.
/// </para>
/// <para>
/// <see cref="None"/> is a sentinel for page templates that suppress an inherited band.
/// </para>
/// <para>
/// The band is laid out within the content width of the page and must fit that width; text that is wider
/// is refused rather than clipped. A custom band receives a <see cref="PdfReportBandContext"/> and draws
/// on the page canvas in its top-left coordinates.
/// </para>
/// </remarks>
public sealed class PdfReportBand
{
    private const int DirectBufferLength = 1024;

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

    /// <summary>Gets a band that draws nothing and occupies no height, for suppressing an inherited template band.</summary>
    public static PdfReportBand None { get; } = new(0d, template: null, style: null, PdfReportBandAlignment.Left, draw: null);

    /// <summary>Gets the height of the band in points.</summary>
    public double Height { get; }

    internal bool IsNone => template is null && draw is null && surfaceDraw is null;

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

        if (IsNone)
        {
            return;
        }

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

        if (surface is IPdfReportDirectTextSurface direct && template is not null)
        {
            DrawDirect(direct, context);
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

    private void DrawDirect(IPdfReportDirectTextSurface surface, PdfReportBandContext context)
    {
        var source = template!;
        Span<char> buffer = stackalloc char[DirectBufferLength];

        if (NeedsFallbackDirect(source))
        {
            DrawFallbackDirect(surface, context, source);
            return;
        }

        var length = ResolveTemplate(source, context, buffer);
        var write = CollapseBandSpaces(buffer, length, out var lineBreak);

        if (lineBreak)
        {
            throw new ArgumentException(
                "A band draws one line of text; the resolved placeholder contains a line break, so remove it or use a custom band.",
                nameof(context));
        }

        var text = buffer[..write];
        var textStyle = style!;
        var alignmentValue = MapAlignment(alignment);
        var space = Advance(" ", textStyle);
        ValidateBandText(text, textStyle, space, context);

        var lineWidth = Advance(text, textStyle);
        var start = alignmentValue switch
        {
            PdfTextAlignment.Center => (context.Width - lineWidth) / 2d,
            PdfTextAlignment.Right => context.Width - lineWidth,
            _ => 0d,
        };
        var metrics = textStyle.Typeface.Metrics;
        var ascent = metrics.Ascent * textStyle.FontSize / metrics.UnitsPerEm;
        surface.DrawSpanText(textStyle, text, context.Left + start, context.Top + ascent);
    }

    private static bool NeedsFallbackDirect(string source) =>
        source.Contains("{section}", StringComparison.Ordinal)
        || source.Contains("{title}", StringComparison.Ordinal)
        || (source.Length * 2) + 24 > DirectBufferLength;

    private void DrawFallbackDirect(
        IPdfReportDirectTextSurface surface,
        PdfReportBandContext context,
        string source)
    {
        var fallbackOptions = new PdfTextLayoutOptions(context.Width, MapAlignment(alignment));
        var fallback = PdfTextLayouter.Layout(Resolve(source, context), style!, fallbackOptions);

        if (fallback.LineCount != 1)
        {
            throw new ArgumentException(
                $"The band text '{Resolve(source, context)}' is wider than the {context.Width:0.###} points of the content area and a band draws one line.",
                nameof(context));
        }

        surface.DrawSpanText(
            style!,
            fallback.Lines[0].Text,
            context.Left + fallback.Lines[0].Start.X,
            context.Top + fallback.Lines[0].Start.Y);
    }

    private static int CollapseBandSpaces(Span<char> buffer, int length, out bool lineBreak)
    {
        // Collapse spaces the same way PdfTextLayouter does before measuring.
        var write = 0;
        var pendingSpace = false;
        lineBreak = false;

        for (var index = 0; index < length; index++)
        {
            var character = buffer[index];

            if (character is '\n' or '\r')
            {
                lineBreak = true;
                break;
            }

            if (character == ' ')
            {
                pendingSpace = write > 0;
                continue;
            }

            if (pendingSpace)
            {
                buffer[write++] = ' ';
                pendingSpace = false;
            }

            buffer[write++] = character;
        }

        return write;
    }

    private static void ValidateBandText(
        ReadOnlySpan<char> text,
        PdfTextStyle textStyle,
        double space,
        PdfReportBandContext context)
    {
        var used = 0d;
        var hasWord = false;
        var position = 0;

        while (TryReadBandWord(text, ref position, out var word))
        {
            var width = Advance(word, textStyle);
            ValidateBandWord(word, text, width, space, context, ref used, ref hasWord);
        }
    }

    private static bool TryReadBandWord(
        ReadOnlySpan<char> text,
        ref int position,
        out ReadOnlySpan<char> word)
    {
        while (position < text.Length && text[position] == ' ')
        {
            position++;
        }

        if (position >= text.Length)
        {
            word = default;
            return false;
        }

        var wordStart = position;

        while (position < text.Length && text[position] != ' ')
        {
            position++;
        }

        word = text[wordStart..position];
        return true;
    }

    private static void ValidateBandWord(
        ReadOnlySpan<char> word,
        ReadOnlySpan<char> text,
        double width,
        double space,
        PdfReportBandContext context,
        ref double used,
        ref bool hasWord)
    {
        if (width > context.Width)
        {
            throw new ArgumentException(
                $"The word '{word.ToString()}' is {width:0.###} points wide, wider than the {context.Width:0.###} points a line may occupy, and the options do not allow breaking words.");
        }

        var candidate = hasWord ? used + space + width : width;

        if (hasWord && candidate > context.Width)
        {
            throw new ArgumentException(
                $"The band text '{text.ToString()}' is wider than the {context.Width:0.###} points of the content area and a band draws one line.",
                nameof(context));
        }

        used = candidate;
        hasWord = true;
    }

    private static int ResolveTemplate(string source, PdfReportBandContext context, Span<char> destination)
    {
        var position = 0;

        for (var index = 0; index < source.Length;)
        {
            if (source[index] == '{'
                && TryWriteTemplatePlaceholder(source, index, context, destination[position..], out var consumed, out var written))
            {
                position += written;
                index += consumed;
                continue;
            }

            destination[position++] = source[index++];
        }

        return position;
    }

    private static bool TryWriteTemplatePlaceholder(
        string source,
        int index,
        PdfReportBandContext context,
        Span<char> destination,
        out int consumed,
        out int written)
    {
        if (MatchesTemplateToken(source, index, "{page}"))
        {
            context.PageLabel.AsSpan().CopyTo(destination);
            consumed = 6;
            written = context.PageLabel.Length;
            return true;
        }

        if (MatchesTemplateToken(source, index, "{pages}"))
        {
            context.PageCountLabel.AsSpan().CopyTo(destination);
            consumed = 7;
            written = context.PageCountLabel.Length;
            return true;
        }

        if (MatchesTemplateToken(source, index, "{section}"))
        {
            context.SectionTitle.AsSpan().CopyTo(destination);
            consumed = 9;
            written = context.SectionTitle.Length;
            return true;
        }

        if (MatchesTemplateToken(source, index, "{title}"))
        {
            context.DocumentTitle.AsSpan().CopyTo(destination);
            consumed = 7;
            written = context.DocumentTitle.Length;
            return true;
        }

        consumed = 0;
        written = 0;
        return false;
    }

    private static bool MatchesTemplateToken(string source, int index, string token) =>
        index + token.Length <= source.Length
        && string.CompareOrdinal(source, index, token, 0, token.Length) == 0;

    private static double Advance(ReadOnlySpan<char> text, PdfTextStyle style) =>
        text.IsEmpty
            ? 0d
            : style.Typeface.Measure(text, style.FontSize, style.CharacterSpacing, style.WordSpacing)
                * style.HorizontalScale / 100d;

    private static string Resolve(string template, PdfReportBandContext context) =>
        template
            .Replace("{page}", context.PageLabel, StringComparison.Ordinal)
            .Replace("{pages}", context.PageCountLabel, StringComparison.Ordinal)
            .Replace("{section}", context.SectionTitle, StringComparison.Ordinal)
            .Replace("{title}", context.DocumentTitle, StringComparison.Ordinal);

    private static PdfTextAlignment MapAlignment(PdfReportBandAlignment value) =>
        value switch
        {
            PdfReportBandAlignment.Left => PdfTextAlignment.Left,
            PdfReportBandAlignment.Center => PdfTextAlignment.Center,
            _ => PdfTextAlignment.Right,
        };
}
