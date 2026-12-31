using System.Text;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One positioned text fragment of a laid-out rich line.</summary>
internal sealed class PdfReportRichFragment
{
    public required string Text { get; init; }

    public required double X { get; set; }

    public required double Width { get; init; }

    public required PdfTextStyle DrawStyle { get; init; }

    public required PdfReportTextStyle SourceStyle { get; init; }

    public required double Ascent { get; init; }

    public required double Descent { get; init; }

    public required double LineHeight { get; init; }

    public string? Uri { get; init; }

    public string? Anchor { get; init; }

    /// <summary>Gets the footnote item a marker fragment refers to, or <see langword="null"/>.</summary>
    public PdfReportInline? Footnote { get; init; }

    public bool IsFootnoteMarker => Footnote is not null;
}

/// <summary>One inline image positioned on a laid-out rich line.</summary>
internal sealed class PdfReportRichImage
{
    public required PdfReportInline Inline { get; init; }

    public required double X { get; set; }

    public double Width => Inline.Width;

    public double Height => Inline.Height;

    public string? Uri => Inline.Uri;

    public string? Anchor => Inline.Anchor;

    public PdfImage Image => Inline.PreparedImage!;
}

/// <summary>One laid-out line of a rich paragraph.</summary>
internal sealed class PdfReportRichLine
{
    public required IReadOnlyList<PdfReportRichFragment> Fragments { get; init; }

    public required IReadOnlyList<PdfReportRichImage> Images { get; init; }

    public required double Width { get; init; }

    public required double NaturalWidth { get; init; }

    public required double Ascent { get; init; }

    public required double Descent { get; init; }

    public required double Height { get; init; }

    public required bool IsJustified { get; init; }

    public bool IsEmpty => Fragments.Count == 0 && Images.Count == 0;
}

/// <summary>The laid-out lines of one rich paragraph and their estimated plan-state size.</summary>
internal sealed class PdfReportRichLayout
{
    public PdfReportRichLayout(IReadOnlyList<PdfReportRichLine> lines, long estimatedBytes)
    {
        Lines = lines;
        EstimatedBytes = estimatedBytes;
    }

    public IReadOnlyList<PdfReportRichLine> Lines { get; }

    public long EstimatedBytes { get; }
}

/// <summary>
/// Wraps and measures inline styled runs across run boundaries, hard breaks, inline images and footnote
/// references, producing positioned fragments for one paragraph at a width.
/// </summary>
internal static class PdfReportRichTextLayouter
{
    private const double ScriptScale = 0.65d;
    private const double SuperscriptRise = 0.33d;
    private const double SubscriptDrop = 0.15d;
    private const double Tolerance = 1e-6;

    public static PdfReportRichLayout Layout(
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

        var defaultMetrics = DefaultMetrics(inlines);
        var state = new LayoutState(options.Alignment, maxWidth, defaultMetrics, stopCheck);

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

    internal static double Advance(string text, PdfTextStyle style) =>
        text.Length == 0
            ? 0d
            : style.Typeface.Measure(text, style.FontSize, style.CharacterSpacing, style.WordSpacing)
                * style.HorizontalScale / 100d;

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

    private static LineMetrics DefaultMetrics(IReadOnlyList<PdfReportInline> inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline.Kind == PdfReportInlineKind.Text && inline.Style is { } style)
            {
                var effective = EffectiveDrawStyle(style, PdfReportTextScript.Normal);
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
                var effective = EffectiveDrawStyle(footnoteStyle, PdfReportTextScript.Normal);
                var (ascent, descent) = VerticalMetrics(footnoteStyle, effective);
                return new LineMetrics(ascent, descent, EffectiveLineHeight(footnoteStyle, effective));
            }
        }

        throw new ArgumentException(
            "A rich paragraph needs at least one text, image or footnote item to determine its line height.",
            nameof(inlines));
    }

    private readonly record struct LineMetrics(double Ascent, double Descent, double LineHeight);

    private sealed class Segment
    {
        public required string Text { get; init; }

        public required PdfReportInline Inline { get; init; }

        public required PdfTextStyle DrawStyle { get; init; }

        public required double Width { get; init; }

        public required double Ascent { get; init; }

        public required double Descent { get; init; }

        public required double LineHeight { get; init; }

    }

    private sealed class Word
    {
        public List<Segment> Segments { get; } = [];

        public double Width { get; set; }

        public double Ascent { get; set; }

        public double Descent { get; set; }

        public double LineHeight { get; set; }

        public bool IsImage { get; init; }

        public bool IsFootnote { get; init; }

        public PdfReportInline? Inline { get; init; }

        public double ImageWidth { get; init; }

        public double ImageHeight { get; init; }

        public PdfReportInline? Footnote { get; init; }

        public string MarkerStyleText { get; init; } = "00";

        public PdfReportTextStyle? MarkerStyle { get; init; }

        public bool IsTextOnly => !IsImage && !IsFootnote;

        public double SpaceBefore { get; set; }
    }

    private sealed class LayoutState
    {
        private readonly PdfTextAlignment alignment;
        private readonly double maxWidth;
        private readonly LineMetrics defaultMetrics;
        private readonly Action? stopCheck;
        private readonly List<PdfReportRichLine> lines = [];
        private readonly List<Word> lineWords = [];
        private readonly StringBuilder segmentBuffer = new();
        private PdfReportInline? segmentInline;
        private PdfTextStyle? segmentDrawStyle;
        private double segmentAscent;
        private double segmentDescent;
        private double segmentLineHeight;
        private Word? currentWord;
        private double pendingSpaceWidth;
        private double usedWidth;
        private bool lastWasBreak;
        private int tokenCount;

        public LayoutState(
            PdfTextAlignment alignment,
            double maxWidth,
            LineMetrics defaultMetrics,
            Action? stopCheck)
        {
            this.alignment = alignment;
            this.maxWidth = maxWidth;
            this.defaultMetrics = defaultMetrics;
            this.stopCheck = stopCheck;
        }

        public void FeedText(PdfReportInline inline)
        {
            var style = inline.Style!;
            var effective = EffectiveDrawStyle(style, inline.Script);
            var (ascent, descent) = VerticalMetrics(style, effective);
            var lineHeight = EffectiveLineHeight(style, effective);
            var text = inline.Content;

            for (var index = 0; index < text.Length;)
            {
                var character = text[index];

                if (character is ' ' or '\t')
                {
                    FlushWord();
                    var spaceWidth = Advance(" ", effective);

                    if (pendingSpaceWidth <= 0d)
                    {
                        pendingSpaceWidth = spaceWidth;
                    }

                    index++;
                    continue;
                }

                if (character is '\r' or '\n')
                {
                    FlushWord();
                    pendingSpaceWidth = 0d;
                    index += character == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
                    BreakLine();
                    continue;
                }

                AppendCharacter(inline, effective, ascent, descent, lineHeight, character, ref index, text);
            }
        }

        public void FeedImage(PdfReportInline inline)
        {
            FlushWord();
            Tick();

            if (inline.Width > maxWidth + Tolerance)
            {
                throw new ArgumentException(
                    $"An inline image is {inline.Width:0.###} points wide, wider than the {maxWidth:0.###} points a line may occupy.",
                    nameof(inline));
            }

            var word = new Word
            {
                IsImage = true,
                Inline = inline,
                Width = inline.Width,
                Ascent = inline.Height,
                Descent = 0d,
                LineHeight = inline.Height,
                ImageWidth = inline.Width,
                ImageHeight = inline.Height,
            };

            AddWord(word);
        }

        public void FeedFootnote(PdfReportInline inline)
        {
            FlushWord();
            Tick();
            var style = inline.Style!;
            var effective = EffectiveDrawStyle(style, PdfReportTextScript.Superscript);
            var (ascent, descent) = VerticalMetrics(style, effective);
            var lineHeight = EffectiveLineHeight(style, effective);
            var width = Advance("00", effective);
            var word = new Word
            {
                IsFootnote = true,
                Footnote = inline,
                MarkerStyle = style,
                Width = width,
                Ascent = ascent,
                Descent = descent,
                LineHeight = lineHeight,
            };
            word.Segments.Add(new Segment
            {
                Text = "00",
                Inline = inline,
                DrawStyle = effective,
                Width = width,
                Ascent = ascent,
                Descent = descent,
                LineHeight = lineHeight,
            });
            AddWord(word);
        }

        public void BreakLine()
        {
            Tick();
            FlushWord();
            pendingSpaceWidth = 0d;
            FinalizeLine(isLast: true);
            lastWasBreak = true;
        }

        public PdfReportRichLayout Finish()
        {
            FlushWord();
            pendingSpaceWidth = 0d;

            if (lineWords.Count > 0 || lines.Count == 0 || lastWasBreak)
            {
                FinalizeLine(isLast: true);
            }

            long bytes = 128 + (lines.Count * 96L);

            foreach (var line in lines)
            {
                bytes += (line.Fragments.Count + line.Images.Count) * 112L;
            }

            return new PdfReportRichLayout(lines.AsReadOnly(), bytes);
        }

        private void AppendCharacter(
            PdfReportInline inline,
            PdfTextStyle drawStyle,
            double ascent,
            double descent,
            double lineHeight,
            char character,
            ref int index,
            string text)
        {
            var consumed = 1;

            if (char.IsHighSurrogate(character) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                consumed = 2;
            }

            if (currentWord is null || !ReferenceEquals(segmentInline, inline) || segmentDrawStyle != drawStyle)
            {
                FlushSegment();
                segmentInline = inline;
                segmentDrawStyle = drawStyle;
                segmentAscent = ascent;
                segmentDescent = descent;
                segmentLineHeight = lineHeight;
            }

            if (currentWord is null)
            {
                currentWord = new Word();
            }

            segmentBuffer.Append(text, index, consumed);
            index += consumed;
        }

        private void FlushSegment()
        {
            if (currentWord is null || segmentBuffer.Length == 0)
            {
                segmentBuffer.Clear();
                return;
            }

            var segmentText = segmentBuffer.ToString();
            segmentBuffer.Clear();
            var segment = new Segment
            {
                Text = segmentText,
                Inline = segmentInline!,
                DrawStyle = segmentDrawStyle!,
                Width = Advance(segmentText, segmentDrawStyle!),
                Ascent = segmentAscent,
                Descent = segmentDescent,
                LineHeight = segmentLineHeight,
            };
            currentWord.Segments.Add(segment);
            currentWord.Width += segment.Width;
            currentWord.Ascent = Math.Max(currentWord.Ascent, segment.Ascent);
            currentWord.Descent = Math.Max(currentWord.Descent, segment.Descent);
            currentWord.LineHeight = Math.Max(currentWord.LineHeight, segment.LineHeight);
        }

        private void FlushWord()
        {
            FlushSegment();

            if (currentWord is null || (currentWord.Width <= 0d && !currentWord.IsImage && !currentWord.IsFootnote))
            {
                currentWord = null;
                segmentInline = null;
                segmentDrawStyle = null;
                return;
            }

            var word = currentWord;
            currentWord = null;
            segmentInline = null;
            segmentDrawStyle = null;
            AddWord(word);
        }

        private void AddWord(Word word)
        {
            var space = lineWords.Count == 0 ? 0d : pendingSpaceWidth;

            if (lineWords.Count > 0 && usedWidth + space + word.Width > maxWidth + Tolerance)
            {
                FinalizeLine(isLast: false);
                space = 0d;
            }

            if (word.Width > maxWidth + Tolerance && word.IsTextOnly)
            {
                if (lineWords.Count > 0)
                {
                    FinalizeLine(isLast: false);
                }

                SplitWideWord(word);
                pendingSpaceWidth = 0d;
                lastWasBreak = false;
                return;
            }

            word.SpaceBefore = space;

            if (lineWords.Count > 0 && space > 0d)
            {
                usedWidth += space;
            }

            lineWords.Add(word);
            usedWidth += word.Width;
            pendingSpaceWidth = 0d;
            lastWasBreak = false;
        }

        private void SplitWideWord(Word word)
        {
            var pieces = new List<Word>();
            var piece = new Word();
            var pieceWidth = 0d;

            foreach (var segment in word.Segments)
            {
                foreach (var rune in segment.Text.EnumerateRunes())
                {
                    var character = rune.ToString();
                    var characterWidth = Advance(character, segment.DrawStyle);

                    if (characterWidth > maxWidth + Tolerance)
                    {
                        throw new ArgumentException(
                            $"The character '{character}' is {characterWidth:0.###} points wide, wider than the {maxWidth:0.###} points a line may occupy.");
                    }

                    if (pieceWidth > 0d && pieceWidth + characterWidth > maxWidth + Tolerance)
                    {
                        pieces.Add(piece);
                        piece = new Word();
                        pieceWidth = 0d;
                    }

                    var text = piece.Segments.Count > 0 && ReferenceEquals(piece.Segments[^1].Inline, segment.Inline)
                        && piece.Segments[^1].DrawStyle == segment.DrawStyle
                        ? piece.Segments[^1].Text + character
                        : character;

                    if (piece.Segments.Count > 0 && ReferenceEquals(piece.Segments[^1].Inline, segment.Inline)
                        && piece.Segments[^1].DrawStyle == segment.DrawStyle)
                    {
                        piece.Segments[^1] = new Segment
                        {
                            Text = text,
                            Inline = segment.Inline,
                            DrawStyle = segment.DrawStyle,
                            Width = Advance(text, segment.DrawStyle),
                            Ascent = segment.Ascent,
                            Descent = segment.Descent,
                            LineHeight = segment.LineHeight,
                        };
                    }
                    else
                    {
                        piece.Segments.Add(new Segment
                        {
                            Text = character,
                            Inline = segment.Inline,
                            DrawStyle = segment.DrawStyle,
                            Width = characterWidth,
                            Ascent = segment.Ascent,
                            Descent = segment.Descent,
                            LineHeight = segment.LineHeight,
                        });
                    }

                    pieceWidth += characterWidth;
                    piece.Width = pieceWidth;
                    piece.Ascent = Math.Max(piece.Ascent, segment.Ascent);
                    piece.Descent = Math.Max(piece.Descent, segment.Descent);
                    piece.LineHeight = Math.Max(piece.LineHeight, segment.LineHeight);
                }
            }

            if (piece.Segments.Count > 0)
            {
                pieces.Add(piece);
            }

            for (var index = 0; index < pieces.Count; index++)
            {
                RecalculateWidth(pieces[index]);
                lineWords.Add(pieces[index]);
                usedWidth = pieces[index].Width;

                if (index < pieces.Count - 1)
                {
                    FinalizeLine(isLast: false);
                }
            }
        }

        private static void RecalculateWidth(Word word)
        {
            var width = 0d;

            foreach (var segment in word.Segments)
            {
                width += segment.Width;
            }

            word.Width = width;
        }

        private void FinalizeLine(bool isLast)
        {
            var fragments = new List<PdfReportRichFragment>();
            var images = new List<PdfReportRichImage>();
            var naturalWidth = usedWidth;
            var justify = alignment == PdfTextAlignment.Justify && !isLast && lineWords.Count > 1 && naturalWidth < maxWidth - Tolerance;
            var stretch = justify ? (maxWidth - naturalWidth) / (lineWords.Count - 1) : 0d;
            var startX = justify
                ? 0d
                : alignment switch
                {
                    PdfTextAlignment.Center => Math.Max(0d, (maxWidth - naturalWidth) / 2d),
                    PdfTextAlignment.Right => Math.Max(0d, maxWidth - naturalWidth),
                    _ => 0d,
                };
            var cursor = startX;
            double ascent = 0d;
            double descent = 0d;
            double lineHeight = 0d;
            Word? previous = null;
            PdfTextStyle? lastDrawStyle = null;
            PdfReportTextStyle? lastSourceStyle = null;

            foreach (var word in lineWords)
            {
                if (previous is not null && stretch > 0d)
                {
                    cursor += stretch;
                }

                if (word.SpaceBefore > 0d && lastDrawStyle is not null && lastSourceStyle is not null)
                {
                    var spaceSegment = word.Segments.Count > 0 ? word.Segments[0] : null;
                    var spaceDrawStyle = spaceSegment?.DrawStyle ?? lastDrawStyle;
                    var spaceSourceStyle = spaceSegment?.Inline.Style ?? lastSourceStyle;
                    fragments.Add(new PdfReportRichFragment
                    {
                        Text = " ",
                        X = cursor,
                        Width = word.SpaceBefore,
                        DrawStyle = spaceDrawStyle,
                        SourceStyle = spaceSourceStyle,
                        Ascent = spaceSegment?.Ascent ?? ascent,
                        Descent = spaceSegment?.Descent ?? descent,
                        LineHeight = spaceSegment?.LineHeight ?? lineHeight,
                        Uri = spaceSegment?.Inline.Uri,
                        Anchor = spaceSegment?.Inline.Anchor,
                    });
                    ascent = Math.Max(ascent, spaceSegment?.Ascent ?? 0d);
                    descent = Math.Max(descent, spaceSegment?.Descent ?? 0d);
                    lineHeight = Math.Max(lineHeight, spaceSegment?.LineHeight ?? 0d);
                }

                cursor += word.SpaceBefore;

                if (word.IsImage)
                {
                    images.Add(new PdfReportRichImage { Inline = word.Inline!, X = cursor });
                    cursor += word.ImageWidth;
                    ascent = Math.Max(ascent, word.ImageHeight);
                    lineHeight = Math.Max(lineHeight, word.ImageHeight);
                }
                else
                {
                    foreach (var segment in word.Segments)
                    {
                        fragments.Add(new PdfReportRichFragment
                        {
                            Text = segment.Text,
                            X = cursor,
                            Width = segment.Width,
                            DrawStyle = segment.DrawStyle,
                            SourceStyle = segment.Inline.Style!,
                            Ascent = segment.Ascent,
                            Descent = segment.Descent,
                            LineHeight = segment.LineHeight,
                            Uri = word.IsFootnote ? null : segment.Inline.Uri,
                            Anchor = word.IsFootnote ? null : segment.Inline.Anchor,
                            Footnote = word.IsFootnote ? word.Footnote : null,
                        });
                        cursor += segment.Width;
                        ascent = Math.Max(ascent, segment.Ascent);
                        descent = Math.Max(descent, segment.Descent);
                        lineHeight = Math.Max(lineHeight, segment.LineHeight);
                        lastDrawStyle = segment.DrawStyle;
                        lastSourceStyle = segment.Inline.Style;
                    }
                }

                previous = word;
            }

            if (lineWords.Count == 0)
            {
                ascent = defaultMetrics.Ascent;
                descent = defaultMetrics.Descent;
                lineHeight = defaultMetrics.LineHeight;
            }

            var height = Math.Max(Math.Max(lineHeight, ascent + descent), 0d);
            var lineWidth = justify ? maxWidth : naturalWidth;
            lines.Add(new PdfReportRichLine
            {
                Fragments = fragments.AsReadOnly(),
                Images = images.AsReadOnly(),
                Width = lineWidth,
                NaturalWidth = naturalWidth,
                Ascent = ascent,
                Descent = descent,
                Height = height,
                IsJustified = justify,
            });
            lineWords.Clear();
            usedWidth = 0d;
            pendingSpaceWidth = 0d;
        }

        private void Tick()
        {
            tokenCount++;

            if ((tokenCount & 0xFF) == 0)
            {
                stopCheck?.Invoke();
            }
        }
    }
}
