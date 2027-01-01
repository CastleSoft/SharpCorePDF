using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One positioned text fragment of a laid-out rich line.</summary>
internal struct PdfReportRichFragment
{
    public string? Literal { get; set; }

    public PdfReportInline? Inline { get; set; }

    public int Start { get; set; }

    public int Length { get; set; }

    public double X { get; set; }

    public double Width { get; set; }

    public PdfTextStyle DrawStyle { get; set; }

    public PdfReportTextStyle SourceStyle { get; set; }

    public double Ascent { get; set; }

    public double Descent { get; set; }

    public double LineHeight { get; set; }

    public string? Uri { get; set; }

    public string? Anchor { get; set; }

    /// <summary>Gets the footnote item a marker fragment refers to, or <see langword="null"/>.</summary>
    public PdfReportInline? Footnote { get; set; }

    public bool IsFootnoteMarker => Footnote is not null;

    public int TextLength => Literal is not null ? Literal.Length : Length;

    public ReadOnlySpan<char> TextSpan => Literal is not null ? Literal.AsSpan() : Inline!.Content.AsSpan(Start, Length);
}

/// <summary>One inline image positioned on a laid-out rich line.</summary>
internal struct PdfReportRichImage
{
    public PdfReportInline Inline { get; set; }

    public double X { get; set; }

    public double Width => Inline.Width;

    public double Height => Inline.Height;

    public string? Uri => Inline.Uri;

    public string? Anchor => Inline.Anchor;

    public PdfImage Image => Inline.PreparedImage!;
}

/// <summary>One laid-out line of a rich paragraph, reused by a layout workspace.</summary>
internal sealed class PdfReportRichLine
{
    public List<PdfReportRichFragment> Fragments { get; } = [];

    public List<PdfReportRichImage> Images { get; } = [];

    public double Width { get; set; }

    public double NaturalWidth { get; set; }

    public double Ascent { get; set; }

    public double Descent { get; set; }

    public double Height { get; set; }

    public bool IsJustified { get; set; }

    public bool IsEmpty => Fragments.Count == 0 && Images.Count == 0;

    internal void Reset()
    {
        Fragments.Clear();
        Images.Clear();
        Width = 0d;
        NaturalWidth = 0d;
        Ascent = 0d;
        Descent = 0d;
        Height = 0d;
        IsJustified = false;
    }
}

/// <summary>The laid-out lines of one rich paragraph and their estimated plan-state size.</summary>
internal sealed class PdfReportRichLayout
{
    private readonly List<PdfReportRichLine> lines = [];

    public IReadOnlyList<PdfReportRichLine> Lines => lines;

    public long EstimatedBytes { get; internal set; }

    internal List<PdfReportRichLine> MutableLines => lines;
}

/// <summary>
/// Reusable buffers and layout state for rich text: one workspace is owned by a planner (or a
/// concurrently live layout such as a box title/body or a footnote) and its lines, fragments, words and
/// style cache are reused across paragraphs and pages so streaming planning allocates almost nothing
/// per page.
/// </summary>
internal sealed class PdfReportRichTextWorkspace
{
    private readonly PdfReportRichTextLayouter.LayoutState state = new();
    private readonly PdfReportInline[] singleInline = new PdfReportInline[1];
    private PdfReportInline? cachedInline;
    private string? cachedInlineText;
    private PdfReportTextStyle? cachedInlineStyle;

    internal PdfTextStyle EffectiveStyle(PdfReportTextStyle style, PdfReportTextScript script) =>
        state.EffectiveStyle(style, script);

    public PdfReportRichLayout LayoutSingleText(
        string text,
        PdfReportTextStyle style,
        PdfReportParagraphOptions options,
        double maxWidth,
        Action? stopCheck = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        if (cachedInline is null || !ReferenceEquals(cachedInlineText, text) || !ReferenceEquals(cachedInlineStyle, style))
        {
            cachedInline = PdfReportInline.Text(text, style);
            cachedInlineText = text;
            cachedInlineStyle = style;
        }

        singleInline[0] = cachedInline;
        return Layout(singleInline, options, maxWidth, stopCheck);
    }

    public PdfReportRichLayout Layout(
        IReadOnlyList<PdfReportInline> inlines,
        PdfReportParagraphOptions options,
        double maxWidth,
        Action? stopCheck = null)
    {
        ArgumentNullException.ThrowIfNull(inlines);
        ArgumentNullException.ThrowIfNull(options);

        if (!double.IsFinite(maxWidth) || maxWidth <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(maxWidth), maxWidth, "A rich paragraph needs a finite positive width.");
        }

        var defaultMetrics = PdfReportRichTextLayouter.DefaultMetrics(inlines, state);
        state.Begin(options.Alignment, maxWidth, defaultMetrics, stopCheck);

        foreach (var inline in inlines)
        {
            switch (inline.Kind)
            {
                case PdfReportInlineKind.Text:
                    state.FeedText(inline);
                    break;

                case PdfReportInlineKind.LineBreak:
                    state.BreakLine();
                    break;

                case PdfReportInlineKind.Image:
                    state.FeedImage(inline);
                    break;

                case PdfReportInlineKind.Footnote:
                    state.FeedFootnote(inline);
                    break;
            }
        }

        return state.Finish();
    }
}

/// <summary>
/// Wraps and measures inline styled runs across run boundaries, hard breaks, inline images and footnote
/// references, producing positioned fragments for one paragraph at a width.
/// </summary>
internal static partial class PdfReportRichTextLayouter
{
    private const double ScriptScale = 0.65d;
    private const double SuperscriptRise = 0.33d;
    private const double SubscriptDrop = 0.15d;
    private const double Tolerance = 1e-6;

    public static PdfReportRichLayout Layout(
        IReadOnlyList<PdfReportInline> inlines,
        PdfReportParagraphOptions options,
        double maxWidth,
        Action? stopCheck = null) =>
        new PdfReportRichTextWorkspace().Layout(inlines, options, maxWidth, stopCheck);

    internal static PdfTextStyle EffectiveDrawStyle(PdfReportTextStyle style, PdfReportTextScript script, double fontScale = 1d)
    {
        var source = style.TextStyle;
        var ratio = script == PdfReportTextScript.Normal ? 1d : ScriptScale;
        var fontSize = source.FontSize * ratio * fontScale;
        var rise = source.Rise + (script switch
        {
            PdfReportTextScript.Superscript => source.FontSize * SuperscriptRise,
            PdfReportTextScript.Subscript => -source.FontSize * SubscriptDrop,
            _ => 0d,
        });
        var leading = source.Leading > 0d ? source.Leading * ratio * fontScale : 0d;
        return new PdfTextStyle(
            source.Typeface,
            fontSize,
            style.ForegroundColor,
            leading,
            source.CharacterSpacing,
            source.WordSpacing,
            source.HorizontalScale,
            rise);
    }

    internal static double Advance(ReadOnlySpan<char> text, PdfTextStyle style) =>
        text.IsEmpty
            ? 0d
            : style.Typeface.Measure(text, style.FontSize, style.CharacterSpacing, style.WordSpacing)
                * style.HorizontalScale / 100d;

    internal static double Advance(string text, PdfTextStyle style) =>
        text.Length == 0 ? 0d : Advance(text.AsSpan(), style);

    internal static double EffectiveLineHeight(PdfReportTextStyle style, PdfTextStyle effective)
    {
        if (effective.Leading > 0d)
        {
            return effective.Leading;
        }

        if (style.TextStyle.Leading > 0d)
        {
            return style.TextStyle.Leading;
        }

        return effective.Typeface.Metrics.LineHeight(effective.FontSize);
    }

    internal static (double Ascent, double Descent) VerticalMetrics(PdfReportTextStyle style, PdfTextStyle effective)
    {
        var metrics = effective.Typeface.Metrics;
        var ascent = (metrics.Ascent * effective.FontSize / metrics.UnitsPerEm) + effective.Rise;
        var descent = Math.Max(0d, (-metrics.Descent * effective.FontSize / metrics.UnitsPerEm) - effective.Rise);
        return (ascent, descent);
    }

    internal static string FootnoteMarkerText(int number) =>
        number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static LineMetrics DefaultMetrics(IReadOnlyList<PdfReportInline> inlines, LayoutState state)
    {
        foreach (var inline in inlines)
        {
            if (inline.Kind == PdfReportInlineKind.Text && inline.Style is { } style)
            {
                var effective = state.EffectiveStyle(style, PdfReportTextScript.Normal);
                var (ascent, descent) = VerticalMetrics(style, effective);
                return new LineMetrics(ascent, descent, EffectiveLineHeight(style, effective));
            }
        }

        foreach (var inline in inlines)
        {
            if (inline.Kind == PdfReportInlineKind.Image)
            {
                return new LineMetrics(inline.Height, 0d, inline.Height);
            }

            if (inline.Kind == PdfReportInlineKind.Footnote && inline.Style is { } footnoteStyle)
            {
                var effective = state.EffectiveStyle(footnoteStyle, PdfReportTextScript.Normal);
                var (ascent, descent) = VerticalMetrics(footnoteStyle, effective);
                return new LineMetrics(ascent, descent, EffectiveLineHeight(footnoteStyle, effective));
            }
        }

        throw new ArgumentException(
            "A rich paragraph needs at least one text, image or footnote item to determine its line height.",
            nameof(inlines));
    }

    internal readonly record struct LineMetrics(double Ascent, double Descent, double LineHeight);
}
