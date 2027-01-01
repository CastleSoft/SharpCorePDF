using System.Buffers;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>
/// Walks the wrapped lines of a paragraph lazily, matching <see cref="PdfTextLayouter"/>'s greedy
/// wrapping so a streaming report never materialises all lines of a long paragraph.
/// </summary>
/// <remarks>
/// One instance is reused across paragraphs and passes. The current line's characters live in a
/// reusable buffer; <see cref="NextLine"/> allocates nothing once the buffer has grown to its largest
/// line. Counting and emission use the exact same state machine, so they agree on the line count.
/// </remarks>
internal sealed class PdfReportParagraphWalker
{
    private readonly struct WordSlice(int start, int length)
    {
        public int Start { get; } = start;

        public int Length { get; } = length;
    }

    private readonly List<WordSlice> words = [];
    private readonly List<WordSlice> outputWords = [];
    private string text = string.Empty;
    private PdfTextStyle style = null!;
    private PdfTextAlignment alignment;
    private double maxWidth;
    private double lineHeight;
    private double spaceWidth;
    private Action? checkpoint;
    private int checkpointCount;
    private int position;
    private int paragraphEnd;
    private int scanPos;
    private bool paragraphsDone;
    private bool loaded;
    private bool paragraphFinished;
    private bool paragraphEmittedLine;
    private bool oversized;
    private int oversizedEnd;
    private int oversizedCursor;
    private double used;
    private char[] buffer = [];
    private int bufferLength;
    private double currentWidth;
    private double currentStart;
    private double currentStretch;
    private double currentBaseline;
    private double nextBaseline;

    /// <summary>Gets the characters of the current line, words joined by one space.</summary>
    public ReadOnlySpan<char> LineText => buffer.AsSpan(0, bufferLength);

    /// <summary>Gets the x offset of the current line inside the layout box.</summary>
    public double Start => currentStart;

    /// <summary>Gets the advance width of the current line.</summary>
    public double Width => currentWidth;

    /// <summary>Gets the baseline of the current line in the layout's own space.</summary>
    public double Baseline => currentBaseline;

    /// <summary>Gets a value indicating whether the current line is split into justified runs.</summary>
    public bool IsMultiRun => currentStretch > 0d;

    /// <summary>Gets a value indicating whether the current line has no text.</summary>
    public bool IsEmpty => bufferLength == 0;

    /// <summary>Gets the number of bytes of reusable state the walker currently holds.</summary>
    public int EstimatedBytes => (buffer.Length * sizeof(char)) + ((words.Capacity + outputWords.Capacity) * 16) + 128;

    /// <summary>Prepares the walker for one paragraph text value.</summary>
    /// <param name="value">The text to flow; line breaks split it into paragraphs.</param>
    /// <param name="textStyle">The style used for wrapping and measurement.</param>
    /// <param name="textAlignment">The alignment applied to each line.</param>
    /// <param name="width">The content width in points.</param>
    /// <param name="height">The line height in points.</param>
    /// <param name="stopCheck">A callback that observes cancellation and deadlines periodically.</param>
    public void Reset(
        string value,
        PdfTextStyle textStyle,
        PdfTextAlignment textAlignment,
        double width,
        double height,
        Action? stopCheck = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(textStyle);

        text = value;
        style = textStyle;
        alignment = textAlignment;
        maxWidth = width;
        lineHeight = height;
        checkpoint = stopCheck;
        checkpointCount = 0;
        var metrics = textStyle.Typeface.Metrics;
        var ascent = metrics.Ascent * textStyle.FontSize / metrics.UnitsPerEm;
        spaceWidth = Advance(" ");
        position = 0;
        paragraphsDone = false;
        loaded = false;
        paragraphFinished = false;
        paragraphEnd = 0;
        scanPos = 0;
        paragraphEmittedLine = false;
        oversized = false;
        used = 0d;
        bufferLength = 0;
        words.Clear();
        outputWords.Clear();
        nextBaseline = ascent;
    }

    /// <summary>Counts the wrapped lines the paragraph produces without retaining them.</summary>
    /// <returns>The line count, at least one.</returns>
    public int CountLines()
    {
        var count = 0;

        while (NextLine())
        {
            count++;
        }

        return count;
    }

    /// <summary>Advances to the next wrapped line.</summary>
    /// <returns><see langword="true"/> when a line was produced; <see langword="false"/> at the end.</returns>
    public bool NextLine()
    {
        checkpointCount++;

        if ((checkpointCount & 0xFF) == 0)
        {
            checkpoint?.Invoke();
        }

        while (true)
        {
            switch (AdvanceLine())
            {
                case LineStep.Emit:
                    return true;
                case LineStep.Done:
                    return false;
            }
        }
    }

    /// <summary>Builds the immutable line object of the current line for the builder backend.</summary>
    /// <returns>The line, with its style-space baseline and runs.</returns>
    public PdfTextLine BuildLine()
    {
        var lineText = new string(buffer, 0, bufferLength);
        var baseline = currentBaseline;

        if (currentStretch > 0d)
        {
            var runs = new List<PdfTextRun>(outputWords.Count);
            var cursor = 0d;

            for (var index = 0; index < outputWords.Count; index++)
            {
                var slice = outputWords[index];
                var word = text.Substring(slice.Start, slice.Length);
                var piece = index < outputWords.Count - 1 ? word + " " : word;
                var pieceWidth = Advance(piece);
                runs.Add(new PdfTextRun(piece, new PdfPoint(cursor, baseline), pieceWidth));
                cursor += pieceWidth + (index < outputWords.Count - 1 ? currentStretch : 0d);
            }

            return new PdfTextLine(lineText, new PdfPoint(0d, baseline), maxWidth, baseline, runs);
        }

        return new PdfTextLine(lineText, new PdfPoint(currentStart, baseline), currentWidth, baseline);
    }

    private LineStep AdvanceLine()
    {
        if (!loaded && !LoadParagraph())
        {
            return LineStep.Done;
        }

        if (paragraphFinished)
        {
            loaded = false;
            return LineStep.Continue;
        }

        if (oversized)
        {
            return ProcessOversizedPiece() ? LineStep.Emit : LineStep.Continue;
        }

        SkipSpaces();

        if (scanPos >= paragraphEnd)
        {
            return FinishParagraphLine();
        }

        var wordStart = scanPos;
        ScanWord();
        var wordLength = scanPos - wordStart;
        var width = Advance(text.AsSpan(wordStart, wordLength));

        return width > maxWidth
            ? HandleOversizedWord(wordStart)
            : PlaceWord(wordStart, wordLength, width);
    }

    private void SkipSpaces()
    {
        while (scanPos < paragraphEnd && text[scanPos] == ' ')
        {
            scanPos++;
        }
    }

    private void ScanWord()
    {
        while (scanPos < paragraphEnd && text[scanPos] != ' ')
        {
            scanPos++;
        }
    }

    private LineStep FinishParagraphLine()
    {
        if (words.Count > 0)
        {
            EmitOutput(last: true);
            words.Clear();
            used = 0d;
            paragraphEmittedLine = true;
            paragraphFinished = true;
            return LineStep.Emit;
        }

        if (!paragraphEmittedLine)
        {
            outputWords.Clear();
            PublishOutput(last: true);
            paragraphEmittedLine = true;
            paragraphFinished = true;
            return LineStep.Emit;
        }

        paragraphFinished = true;
        return LineStep.Continue;
    }

    private LineStep HandleOversizedWord(int wordStart)
    {
        if (words.Count > 0)
        {
            EmitOutput(last: false);
            words.Clear();
            used = 0d;
            paragraphEmittedLine = true;
            scanPos = wordStart;
            return LineStep.Emit;
        }

        oversized = true;
        oversizedEnd = scanPos;
        oversizedCursor = wordStart;
        return ProcessOversizedPiece() ? LineStep.Emit : LineStep.Continue;
    }

    private LineStep PlaceWord(int wordStart, int wordLength, double width)
    {
        var candidate = words.Count == 0 ? width : used + spaceWidth + width;

        if (words.Count > 0 && candidate > maxWidth)
        {
            EmitOutput(last: false);
            paragraphEmittedLine = true;
            words.Clear();
            words.Add(new WordSlice(wordStart, wordLength));
            used = width;
            return LineStep.Emit;
        }

        words.Add(new WordSlice(wordStart, wordLength));
        used = candidate;
        return LineStep.Continue;
    }

    private enum LineStep
    {
        Continue,
        Emit,
        Done,
    }

    private static bool IsLineBreak(char value) => value is '\n' or '\r';

    private bool LoadParagraph()
    {
        if (paragraphsDone)
        {
            return false;
        }

        var start = position;
        var scan = position;

        while (scan < text.Length && !IsLineBreak(text[scan]))
        {
            scan++;
        }

        paragraphEnd = scan;

        if (scan < text.Length)
        {
            if (text[scan] == '\r' && scan + 1 < text.Length && text[scan + 1] == '\n')
            {
                scan += 2;
            }
            else
            {
                scan++;
            }

            position = scan;
        }
        else
        {
            position = scan;
            paragraphsDone = true;
        }

        scanPos = start;
        words.Clear();
        outputWords.Clear();
        used = 0d;
        paragraphEmittedLine = false;
        paragraphFinished = false;
        oversized = false;
        loaded = true;
        return true;
    }

    private bool ProcessOversizedPiece()
    {
        var cursor = oversizedCursor;
        var accumulated = 0d;

        while (cursor < oversizedEnd)
        {
            var status = Rune.DecodeFromUtf16(text.AsSpan(cursor, oversizedEnd - cursor), out var rune, out var consumed);

            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }

            var characterWidth = Advance(text.AsSpan(cursor, consumed));

            if (characterWidth > maxWidth)
            {
                var character = rune.ToString();
                var word = text.Substring(oversizedCursor, oversizedEnd - oversizedCursor);
                throw new ArgumentException(
                    $"The character '{character}' of the word '{word}' is {characterWidth:0.###} points wide, wider than the {maxWidth:0.###} points a line may occupy.");
            }

            if (accumulated > 0d && accumulated + characterWidth > maxWidth)
            {
                break;
            }

            accumulated += characterWidth;
            cursor += consumed;
        }

        if (cursor < oversizedEnd)
        {
            var start = oversizedCursor;
            outputWords.Clear();
            outputWords.Add(new WordSlice(start, cursor - start));
            oversizedCursor = cursor;
            paragraphEmittedLine = true;
            PublishOutput(last: false);
            return true;
        }

        var pieceStart = oversizedCursor;
        var pieceLength = cursor - pieceStart;
        oversized = false;
        words.Add(new WordSlice(pieceStart, pieceLength));
        used = Advance(text.AsSpan(pieceStart, pieceLength));
        return false;
    }

    private void EmitOutput(bool last)
    {
        outputWords.Clear();
        outputWords.AddRange(words);
        PublishOutput(last);
    }

    private void PublishOutput(bool last)
    {
        var needed = 0;

        for (var index = 0; index < outputWords.Count; index++)
        {
            needed += outputWords[index].Length;

            if (index > 0)
            {
                needed++;
            }
        }

        EnsureBuffer(needed);
        var offset = 0;

        for (var index = 0; index < outputWords.Count; index++)
        {
            var slice = outputWords[index];

            if (index > 0)
            {
                buffer[offset++] = ' ';
            }

            text.AsSpan(slice.Start, slice.Length).CopyTo(buffer.AsSpan(offset, slice.Length));
            offset += slice.Length;
        }

        bufferLength = offset;
        currentWidth = Advance(buffer.AsSpan(0, bufferLength));
        currentStretch = alignment == PdfTextAlignment.Justify && !last && outputWords.Count > 1
            ? (maxWidth - currentWidth) / (outputWords.Count - 1)
            : 0d;
        currentStart = alignment switch
        {
            PdfTextAlignment.Center => (maxWidth - currentWidth) / 2d,
            PdfTextAlignment.Right => maxWidth - currentWidth,
            _ => 0d,
        };
        currentBaseline = nextBaseline;
        nextBaseline += lineHeight;
    }

    private void EnsureBuffer(int length)
    {
        if (length <= buffer.Length)
        {
            return;
        }

        var size = Math.Max(buffer.Length == 0 ? 64 : buffer.Length * 2, length);
        Array.Resize(ref buffer, size);
    }

    private double Advance(ReadOnlySpan<char> value) =>
        value.IsEmpty
            ? 0d
            : style.Typeface.Measure(value, style.FontSize, style.CharacterSpacing, style.WordSpacing)
                * style.HorizontalScale / 100d;
}
