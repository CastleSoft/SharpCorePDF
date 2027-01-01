using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

internal static partial class PdfReportRichTextLayouter
{
    internal sealed partial class LayoutState
    {
        private readonly record struct CharacterMetrics(double Ascent, double Descent, double LineHeight);

        private void AppendCharacter(
            PdfReportInline inline,
            PdfTextStyle drawStyle,
            CharacterMetrics metrics,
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
                segmentAscent = metrics.Ascent;
                segmentDescent = metrics.Descent;
                segmentLineHeight = metrics.LineHeight;
                segmentStart = index;
                segmentLength = 0;
            }

            if (currentWord is null)
            {
                currentWord = AcquireWord();
            }

            segmentLength += consumed;
            index += consumed;
        }

        private void FlushSegment()
        {
            if (currentWord is null || segmentLength == 0)
            {
                segmentLength = 0;
                return;
            }

            var span = segmentInline!.Content.AsSpan(segmentStart, segmentLength);
            var width = Advance(span, segmentDrawStyle!);
            var segment = new Segment
            {
                Inline = segmentInline,
                Start = segmentStart,
                Length = segmentLength,
                DrawStyle = segmentDrawStyle!,
                Width = width,
                Ascent = segmentAscent,
                Descent = segmentDescent,
                LineHeight = segmentLineHeight,
            };
            currentWord.Segments.Add(segment);
            currentWord.Width += width;
            currentWord.Ascent = Math.Max(currentWord.Ascent, segment.Ascent);
            currentWord.Descent = Math.Max(currentWord.Descent, segment.Descent);
            currentWord.LineHeight = Math.Max(currentWord.LineHeight, segment.LineHeight);
            segmentLength = 0;
        }

        private void FlushWord()
        {
            FlushSegment();

            if (currentWord is null)
            {
                segmentInline = null;
                segmentDrawStyle = null;
                return;
            }

            if (currentWord.Width <= 0d && !currentWord.IsImage && !currentWord.IsFootnote)
            {
                ReleaseWord(currentWord);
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
            var pieces = widePieces;
            pieces.Clear();
            var piece = AcquireWord();
            var pieceWidth = 0d;

            foreach (var segment in word.Segments)
            {
                AppendSegmentPieces(pieces, segment, ref piece, ref pieceWidth);
            }

            if (piece.Segments.Count > 0)
            {
                pieces.Add(piece);
            }
            else
            {
                ReleaseWord(piece);
            }

            ReleaseWord(word);
            EmitWidePieces(pieces);

            pieces.Clear();
        }

        private void AppendSegmentPieces(
            List<Word> pieces,
            Segment segment,
            ref Word piece,
            ref double pieceWidth)
        {
            foreach (var rune in segment.TextSpan.EnumerateRunes())
            {
                var character = rune.ToString();
                var characterWidth = Advance(character.AsSpan(), segment.DrawStyle);

                if (characterWidth > maxWidth + Tolerance)
                {
                    throw new ArgumentException(
                        $"The character '{character}' is {characterWidth:0.###} points wide, wider than the {maxWidth:0.###} points a line may occupy.");
                }

                if (pieceWidth > 0d && pieceWidth + characterWidth > maxWidth + Tolerance)
                {
                    pieces.Add(piece);
                    piece = AcquireWord();
                    pieceWidth = 0d;
                }

                AppendRunCharacter(piece, segment, character, characterWidth);
                pieceWidth += characterWidth;
                piece.Width = pieceWidth;
                GrowPiece(piece, segment);
            }
        }

        private static void AppendRunCharacter(
            Word piece,
            Segment segment,
            string character,
            double characterWidth)
        {
            var same = piece.Segments.Count > 0 && ReferenceEquals(piece.Segments[^1].Inline, segment.Inline)
                && piece.Segments[^1].DrawStyle == segment.DrawStyle;

            if (same)
            {
                var text = piece.Segments[^1].CreateText() + character;
                piece.Segments[^1] = new Segment
                {
                    Literal = text,
                    Inline = segment.Inline,
                    DrawStyle = segment.DrawStyle,
                    Width = Advance(text.AsSpan(), segment.DrawStyle),
                    Ascent = segment.Ascent,
                    Descent = segment.Descent,
                    LineHeight = segment.LineHeight,
                };
                return;
            }

            piece.Segments.Add(new Segment
            {
                Literal = character,
                Inline = segment.Inline,
                DrawStyle = segment.DrawStyle,
                Width = characterWidth,
                Ascent = segment.Ascent,
                Descent = segment.Descent,
                LineHeight = segment.LineHeight,
            });
        }

        private static void GrowPiece(Word piece, Segment segment)
        {
            piece.Ascent = Math.Max(piece.Ascent, segment.Ascent);
            piece.Descent = Math.Max(piece.Descent, segment.Descent);
            piece.LineHeight = Math.Max(piece.LineHeight, segment.LineHeight);
        }

        private void EmitWidePieces(List<Word> pieces)
        {
            for (var index = 0; index < pieces.Count; index++)
            {
                var current = pieces[index];
                RecalculateWidth(current);
                lineWords.Add(current);
                usedWidth = current.Width;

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
            var line = linePool.Count > 0 ? linePool.Pop() : new PdfReportRichLine();
            var naturalWidth = usedWidth;
            var justify = alignment == PdfTextAlignment.Justify && !isLast && lineWords.Count > 1 && naturalWidth < maxWidth - Tolerance;
            var stretch = justify ? (maxWidth - naturalWidth) / (lineWords.Count - 1) : 0d;
            var state = new LinePaintState { Cursor = StartX(justify, naturalWidth) };

            PaintLineWords(line, stretch, ref state);
            ApplyDefaultMetrics(ref state);
            PublishLine(line, naturalWidth, justify, state);

            for (var index = 0; index < lineWords.Count; index++)
            {
                ReleaseWord(lineWords[index]);
            }

            lineWords.Clear();
            usedWidth = 0d;
            pendingSpaceWidth = 0d;
        }

        private double StartX(bool justify, double naturalWidth)
        {
            if (justify)
            {
                return 0d;
            }

            return alignment switch
            {
                PdfTextAlignment.Center => Math.Max(0d, (maxWidth - naturalWidth) / 2d),
                PdfTextAlignment.Right => Math.Max(0d, maxWidth - naturalWidth),
                _ => 0d,
            };
        }

        private void PaintLineWords(PdfReportRichLine line, double stretch, ref LinePaintState state)
        {
            var fragments = line.Fragments;
            var images = line.Images;
            var hasPrevious = false;

            foreach (var word in lineWords)
            {
                if (hasPrevious && stretch > 0d)
                {
                    state.Cursor += stretch;
                }

                PaintWordSpace(word, fragments, ref state);
                state.Cursor += word.SpaceBefore;

                if (word.IsImage)
                {
                    PaintImageWord(word, images, ref state);
                }
                else
                {
                    PaintSegments(word, fragments, ref state);
                }

                hasPrevious = true;
            }
        }

        private static void PaintWordSpace(Word word, List<PdfReportRichFragment> fragments, ref LinePaintState state)
        {
            var lastDrawStyle = state.LastDrawStyle;
            var lastSourceStyle = state.LastSourceStyle;

            if (!(word.SpaceBefore > 0d) || lastDrawStyle is null || lastSourceStyle is null)
            {
                return;
            }

            if (word.Segments.Count > 0)
            {
                PaintSpaceFromSegment(word.Segments[0], word.SpaceBefore, fragments, ref state);
                return;
            }

            fragments.Add(new PdfReportRichFragment
            {
                Literal = " ",
                X = state.Cursor,
                Width = word.SpaceBefore,
                DrawStyle = lastDrawStyle,
                SourceStyle = lastSourceStyle,
                Ascent = state.Ascent,
                Descent = state.Descent,
                LineHeight = state.LineHeight,
            });
            state.Ascent = Math.Max(state.Ascent, 0d);
            state.Descent = Math.Max(state.Descent, 0d);
            state.LineHeight = Math.Max(state.LineHeight, 0d);
        }

        private static void PaintSpaceFromSegment(
            Segment segment,
            double width,
            List<PdfReportRichFragment> fragments,
            ref LinePaintState state)
        {
            fragments.Add(new PdfReportRichFragment
            {
                Literal = " ",
                X = state.Cursor,
                Width = width,
                DrawStyle = segment.DrawStyle,
                SourceStyle = segment.Inline.Style!,
                Ascent = segment.Ascent,
                Descent = segment.Descent,
                LineHeight = segment.LineHeight,
                Uri = segment.Inline.Uri,
                Anchor = segment.Inline.Anchor,
            });
            state.Ascent = Math.Max(state.Ascent, segment.Ascent);
            state.Descent = Math.Max(state.Descent, segment.Descent);
            state.LineHeight = Math.Max(state.LineHeight, segment.LineHeight);
        }

        private static void PaintImageWord(Word word, List<PdfReportRichImage> images, ref LinePaintState state)
        {
            images.Add(new PdfReportRichImage { Inline = word.Inline!, X = state.Cursor });
            state.Cursor += word.ImageWidth;
            state.Ascent = Math.Max(state.Ascent, word.ImageHeight);
            state.LineHeight = Math.Max(state.LineHeight, word.ImageHeight);
        }

        private static void PaintSegments(Word word, List<PdfReportRichFragment> fragments, ref LinePaintState state)
        {
            foreach (var segment in word.Segments)
            {
                fragments.Add(new PdfReportRichFragment
                {
                    Literal = segment.Literal,
                    Inline = segment.Inline,
                    Start = segment.Start,
                    Length = segment.Length,
                    X = state.Cursor,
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
                state.Cursor += segment.Width;
                state.Ascent = Math.Max(state.Ascent, segment.Ascent);
                state.Descent = Math.Max(state.Descent, segment.Descent);
                state.LineHeight = Math.Max(state.LineHeight, segment.LineHeight);
                state.LastDrawStyle = segment.DrawStyle;
                state.LastSourceStyle = segment.Inline.Style;
            }
        }

        private void ApplyDefaultMetrics(ref LinePaintState state)
        {
            if (lineWords.Count == 0)
            {
                state.Ascent = defaultMetrics.Ascent;
                state.Descent = defaultMetrics.Descent;
                state.LineHeight = defaultMetrics.LineHeight;
            }
        }

        private void PublishLine(PdfReportRichLine line, double naturalWidth, bool justify, in LinePaintState state)
        {
            var height = Math.Max(Math.Max(state.LineHeight, state.Ascent + state.Descent), 0d);
            line.Width = justify ? maxWidth : naturalWidth;
            line.NaturalWidth = naturalWidth;
            line.Ascent = state.Ascent;
            line.Descent = state.Descent;
            line.Height = height;
            line.IsJustified = justify;
            layout.MutableLines.Add(line);
        }

        private struct LinePaintState
        {
            public double Cursor { get; set; }

            public double Ascent { get; set; }

            public double Descent { get; set; }

            public double LineHeight { get; set; }

            public PdfTextStyle? LastDrawStyle { get; set; }

            public PdfReportTextStyle? LastSourceStyle { get; set; }
        }

        private readonly struct StyleKey : IEquatable<StyleKey>
        {
            public StyleKey(PdfReportTextStyle style, PdfReportTextScript script)
            {
                Style = style;
                Script = script;
            }

            public PdfReportTextStyle Style { get; }

            public PdfReportTextScript Script { get; }

            public bool Equals(StyleKey other) =>
                Script == other.Script && Style.Equals(other.Style);

            public override bool Equals(object? obj) => obj is StyleKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(Style, Script);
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
