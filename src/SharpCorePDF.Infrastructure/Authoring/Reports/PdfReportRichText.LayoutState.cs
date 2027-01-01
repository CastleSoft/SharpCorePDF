using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

internal static partial class PdfReportRichTextLayouter
{
    private readonly struct Segment
    {
        public string? Literal { get; init; }

        public PdfReportInline Inline { get; init; }

        public int Start { get; init; }

        public int Length { get; init; }

        public PdfTextStyle DrawStyle { get; init; }

        public double Width { get; init; }

        public double Ascent { get; init; }

        public double Descent { get; init; }

        public double LineHeight { get; init; }

        public ReadOnlySpan<char> TextSpan =>
            Literal is not null ? Literal.AsSpan() : Inline.Content.AsSpan(Start, Length);

        public string CreateText() => Literal ?? Inline.Content.Substring(Start, Length);
    }

    private sealed class Word
    {
        public List<Segment> Segments { get; } = [];

        public double Width { get; set; }

        public double Ascent { get; set; }

        public double Descent { get; set; }

        public double LineHeight { get; set; }

        public bool IsImage { get; set; }

        public bool IsFootnote { get; set; }

        public PdfReportInline? Inline { get; set; }

        public double ImageWidth { get; set; }

        public double ImageHeight { get; set; }

        public PdfReportInline? Footnote { get; set; }

        public PdfReportTextStyle? MarkerStyle { get; set; }

        public bool IsTextOnly => !IsImage && !IsFootnote;

        public double SpaceBefore { get; set; }

        public void Reset()
        {
            Segments.Clear();
            Width = 0d;
            Ascent = 0d;
            Descent = 0d;
            LineHeight = 0d;
            IsImage = false;
            IsFootnote = false;
            Inline = null;
            ImageWidth = 0d;
            ImageHeight = 0d;
            Footnote = null;
            MarkerStyle = null;
            SpaceBefore = 0d;
        }
    }

    internal sealed partial class LayoutState
    {
        private const int StyleCacheSize = 32;
        private readonly PdfReportRichLayout layout = new();
        private readonly List<Word> lineWords = [];
        private readonly Stack<Word> wordPool = new();
        private readonly Stack<PdfReportRichLine> linePool = new();
        private readonly List<Word> widePieces = [];
        private readonly StyleKey[] styleKeys = new StyleKey[StyleCacheSize];
        private readonly PdfTextStyle?[] styleValues = new PdfTextStyle?[StyleCacheSize];
        private PdfTextAlignment alignment;
        private double maxWidth;
        private LineMetrics defaultMetrics;
        private Action? stopCheck;
        private PdfReportInline? segmentInline;
        private PdfTextStyle? segmentDrawStyle;
        private int segmentStart;
        private int segmentLength;
        private double segmentAscent;
        private double segmentDescent;
        private double segmentLineHeight;
        private Word? currentWord;
        private double pendingSpaceWidth;
        private double usedWidth;
        private bool lastWasBreak;
        private int tokenCount;
        private int styleCount;
        private int styleNext;

        public void Begin(PdfTextAlignment alignment, double maxWidth, LineMetrics defaultMetrics, Action? stopCheck)
        {
            Cleanup();

            var previousLines = layout.MutableLines;

            for (var index = 0; index < previousLines.Count; index++)
            {
                var line = previousLines[index];
                line.Reset();
                linePool.Push(line);
            }

            previousLines.Clear();
            layout.EstimatedBytes = 0;
            this.alignment = alignment;
            this.maxWidth = maxWidth;
            this.defaultMetrics = defaultMetrics;
            this.stopCheck = stopCheck;
            pendingSpaceWidth = 0d;
            usedWidth = 0d;
            lastWasBreak = false;
            tokenCount = 0;
            segmentLength = 0;
            segmentInline = null;
            segmentDrawStyle = null;
            currentWord = null;
        }

        public PdfTextStyle EffectiveStyle(PdfReportTextStyle style, PdfReportTextScript script)
        {
            var key = new StyleKey(style, script);

            for (var index = 0; index < styleCount; index++)
            {
                if (styleKeys[index].Equals(key))
                {
                    return styleValues[index]!;
                }
            }

            var effective = PdfReportRichTextLayouter.EffectiveDrawStyle(style, script);
            var slot = styleCount < StyleCacheSize ? styleCount++ : styleNext;
            styleNext = (slot + 1) % StyleCacheSize;
            styleKeys[slot] = key;
            styleValues[slot] = effective;
            return effective;
        }

        private void Cleanup()
        {
            if (currentWord is not null)
            {
                ReleaseWord(currentWord);
                currentWord = null;
            }

            for (var index = 0; index < lineWords.Count; index++)
            {
                ReleaseWord(lineWords[index]);
            }

            lineWords.Clear();

            widePieces.Clear();
        }

        private Word AcquireWord() => wordPool.Count > 0 ? wordPool.Pop() : new Word();

        private void ReleaseWord(Word word)
        {
            word.Reset();
            wordPool.Push(word);
        }

        public void FeedText(PdfReportInline inline)
        {
            var style = inline.Style!;
            var effective = EffectiveStyle(style, inline.Script);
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

                AppendCharacter(inline, effective, new CharacterMetrics(ascent, descent, lineHeight), character, ref index, text);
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

            var word = AcquireWord();
            word.IsImage = true;
            word.Inline = inline;
            word.Width = inline.Width;
            word.Ascent = inline.Height;
            word.Descent = 0d;
            word.LineHeight = inline.Height;
            word.ImageWidth = inline.Width;
            word.ImageHeight = inline.Height;
            AddWord(word);
        }

        public void FeedFootnote(PdfReportInline inline)
        {
            FlushWord();
            Tick();
            var style = inline.Style!;
            var effective = EffectiveStyle(style, PdfReportTextScript.Superscript);
            var (ascent, descent) = VerticalMetrics(style, effective);
            var lineHeight = EffectiveLineHeight(style, effective);
            var width = Advance("00", effective);
            var word = AcquireWord();
            word.IsFootnote = true;
            word.Footnote = inline;
            word.MarkerStyle = style;
            word.Width = width;
            word.Ascent = ascent;
            word.Descent = descent;
            word.LineHeight = lineHeight;
            word.Segments.Add(new Segment
            {
                Literal = "00",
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
            var lines = layout.MutableLines;

            if (lineWords.Count > 0 || lines.Count == 0 || lastWasBreak)
            {
                FinalizeLine(isLast: true);
            }

            long bytes = 128 + (lines.Count * 96L);

            foreach (var line in lines)
            {
                bytes += (line.Fragments.Count + line.Images.Count) * 112L;
            }

            layout.EstimatedBytes = bytes;
            return layout;
        }

    }
}
