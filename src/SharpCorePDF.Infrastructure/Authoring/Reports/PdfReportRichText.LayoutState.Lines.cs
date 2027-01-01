using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

internal static partial class PdfReportRichTextLayouter
{
    internal sealed partial class LayoutState
    {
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
                    }
                    else
                    {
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
            else
            {
                ReleaseWord(piece);
            }

            ReleaseWord(word);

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

            pieces.Clear();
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
            var fragments = line.Fragments;
            var images = line.Images;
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
            var hasPrevious = false;
            PdfTextStyle? lastDrawStyle = null;
            PdfReportTextStyle? lastSourceStyle = null;

            foreach (var word in lineWords)
            {
                if (hasPrevious && stretch > 0d)
                {
                    cursor += stretch;
                }

                if (word.SpaceBefore > 0d && lastDrawStyle is not null && lastSourceStyle is not null)
                {
                    var hasSpaceSegment = word.Segments.Count > 0;
                    var spaceSegment = hasSpaceSegment ? word.Segments[0] : default;
                    var spaceDrawStyle = hasSpaceSegment ? spaceSegment.DrawStyle : lastDrawStyle;
                    var spaceSourceStyle = hasSpaceSegment ? spaceSegment.Inline.Style! : lastSourceStyle;
                    fragments.Add(new PdfReportRichFragment
                    {
                        Literal = " ",
                        X = cursor,
                        Width = word.SpaceBefore,
                        DrawStyle = spaceDrawStyle,
                        SourceStyle = spaceSourceStyle,
                        Ascent = hasSpaceSegment ? spaceSegment.Ascent : ascent,
                        Descent = hasSpaceSegment ? spaceSegment.Descent : descent,
                        LineHeight = hasSpaceSegment ? spaceSegment.LineHeight : lineHeight,
                        Uri = hasSpaceSegment ? spaceSegment.Inline.Uri : null,
                        Anchor = hasSpaceSegment ? spaceSegment.Inline.Anchor : null,
                    });
                    ascent = Math.Max(ascent, hasSpaceSegment ? spaceSegment.Ascent : 0d);
                    descent = Math.Max(descent, hasSpaceSegment ? spaceSegment.Descent : 0d);
                    lineHeight = Math.Max(lineHeight, hasSpaceSegment ? spaceSegment.LineHeight : 0d);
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
                            Literal = segment.Literal,
                            Inline = segment.Inline,
                            Start = segment.Start,
                            Length = segment.Length,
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

                hasPrevious = true;
            }

            if (lineWords.Count == 0)
            {
                ascent = defaultMetrics.Ascent;
                descent = defaultMetrics.Descent;
                lineHeight = defaultMetrics.LineHeight;
            }

            var height = Math.Max(Math.Max(lineHeight, ascent + descent), 0d);
            var lineWidth = justify ? maxWidth : naturalWidth;
            line.Width = lineWidth;
            line.NaturalWidth = naturalWidth;
            line.Ascent = ascent;
            line.Descent = descent;
            line.Height = height;
            line.IsJustified = justify;
            layout.MutableLines.Add(line);

            for (var index = 0; index < lineWords.Count; index++)
            {
                ReleaseWord(lineWords[index]);
            }

            lineWords.Clear();
            usedWidth = 0d;
            pendingSpaceWidth = 0d;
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
