using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Pdf;

// The show pass: the text-showing operators and the form XObjects they can paint, where glyphs are produced.
internal sealed partial class PdfTextCollector
{
    /// <summary>Shows a string, adding a glyph per code it decodes to.</summary>
    /// <param name="state">The text state the string is shown in.</param>
    /// <param name="bytes">The raw bytes of the string, which only the font can decode.</param>
    /// <remarks>
    /// The text matrix advances by the width of every code whether or not the code has text. Skipping
    /// the advance of an unreadable glyph would slide the rest of the line into the space it occupies,
    /// which would place readable text where the document does not draw it.
    /// </remarks>
    private void Show(TextState state, ReadOnlyMemory<byte> bytes)
    {
        var font = state.Font;

        if (font is null)
        {
            Report(
                $"font:{state.FontName ?? "none"}",
                state.FontName is null
                    ? $"'{reader.SourceName}': page {pageNumber} shows text before selecting a font, so the text it shows is not reported."
                    : $"'{reader.SourceName}': page {pageNumber} selects the font /{state.FontName}, which its resources do not define, so the text it draws with it is not reported.");

            return;
        }

        if (!font.CanDecode)
        {
            Report($"font:{font.ResourceName}", DescribeUnreadable(font));
        }

        var offset = 0;
        var fontSize = state.FontSize;
        var horizontalScale = state.HorizontalScale;
        var characterSpacing = state.CharacterSpacing;
        var wordSpacing = state.WordSpacing;
        var rise = state.Rise;

        while (offset < bytes.Length)
        {
            var hasText = font.TryDecodeGlyph(bytes.Span, offset, out var text, out var consumed, out var width);

            if (consumed <= 0)
            {
                break;
            }

            // One em-scaled width serves both the glyph's box and the advance it makes: the advance is the
            // same width plus the character spacing (and the word spacing for a space), all of it scaled by
            // Tz, which is what a viewer applies before it moves the text matrix.
            var unitWidth = width * fontSize;
            var scaledWidth = unitWidth * horizontalScale;

            if (hasText)
            {
                var (x, y) = ToPage(state.PageTransform, state.TextMatrix, 0d, rise);

                sink.Add(new PdfGlyph
                {
                    Text = text,
                    PageNumber = pageNumber,
                    X = x,
                    Y = y,
                    Width = scaledWidth,
                    FontSize = fontSize,
                    FontName = font.ResourceName,
                    BaseFont = font.BaseFont,
                });
            }
            else if (font.CanDecode && consumed == font.CodeLength)
            {
                Report($"font:{font.ResourceName}", DescribeUnmapped(font));
            }

            var advance = (unitWidth + characterSpacing + (IsSpace(text) ? wordSpacing : 0d)) * horizontalScale;

            state.TextMatrix = Advance(state.TextMatrix, advance);
            offset += consumed;
        }
    }

    /// <summary>Decides whether a decoded code is the single space the word spacing applies to.</summary>
    /// <param name="text">The text of the code.</param>
    /// <returns><see langword="true"/> when the code is one space character.</returns>
    private static bool IsSpace(string text) => text.Length == 1 && text[0] == ' ';

    /// <summary>Shows an array of strings and spacing adjustments, as <c>TJ</c> does.</summary>
    /// <param name="state">The text state the array is shown in.</param>
    /// <param name="items">The numbers and strings of the array, in the order they were written.</param>
    private void ShowArray(TextState state, List<TjItem> items)
    {
        foreach (var item in items)
        {
            if (item.Kind == TjItemKind.Number)
            {
                // A thousandth of a unit of text space in the negative direction of the writing.
                state.TextMatrix = Advance(
                    state.TextMatrix,
                    -item.Number / 1000d * state.FontSize * state.HorizontalScale);

                continue;
            }

            Show(state, item.Bytes);
        }
    }

    /// <summary>Walks the content of a form a <c>Do</c> paints, when it is one.</summary>
    /// <param name="name">The name the <c>Do</c> states.</param>
    /// <param name="resources">The resources in scope, which name the form.</param>
    /// <param name="state">The text state in force where the form is painted, which the form starts from.</param>
    /// <param name="depth">How many forms deep the walk is.</param>
    /// <remarks>
    /// <para>
    /// A form paints into the space its own <c>/Matrix</c> describes, so its text is walked with that
    /// matrix applied before the transform in force. A form that names its own resources replaces the
    /// ones in scope; one that names none inherits them, as the specification states. A form painted
    /// while it is already being walked is left alone, which is how a document can repeat a form
    /// without a reader running forever.
    /// </para>
    /// <para>
    /// A form starts from a copy of the graphics state in force where it is painted, and the text state
    /// is part of it, so text the form draws without selecting a font, a size or a spacing itself is
    /// read exactly as the page around it would be. Only the text matrix starts over, which is why the
    /// copy the form takes does not carry one.
    /// </para>
    /// </remarks>
    private void PaintForm(string name, PdfDictionary? resources, TextState state, int depth)
    {
        var value = reader.ResolveDictionary(resources?.Get("XObject"))?.Get(name);

        if (reader.Resolve(value) is not PdfStream stream
            || stream.Dictionary.GetName("Subtype") != "Form"
            || depth >= MaxFormDepth)
        {
            return;
        }

        if (!formBudget.TryPaint(warnings, reader.SourceName))
        {
            return;
        }

        var reference = value as PdfReference;

        if (reference is not null && !formsInProgress.Add(reference.ObjectNumber))
        {
            return;
        }

        try
        {
            var objectNumber = reference?.ObjectNumber ?? 0;

            if (!formBudget.TryGetCached(objectNumber, out var formContent))
            {
                if (!TryDecodeContent(stream, reader.Options.MaxDecodedStreamBytes, out formContent))
                {
                    warnings.Add(new(
                        PdfWarningKind.ContentStreamUnreadable,
                        $"'{reader.SourceName}': the content stream of a form on page {pageNumber} could not be decoded, so its text is not reported."));

                    return;
                }

                formBudget.Spend(objectNumber, formContent);
            }

            var formResources = reader.ResolveDictionary(stream.Dictionary.Get("Resources")) ?? resources;
            var formMatrix = ReadFormMatrix(stream.Dictionary.Get("Matrix"));

            Walk(formContent, formResources, Combine(formMatrix, state.PageTransform), depth + 1, state);
        }
        finally
        {
            if (reference is not null)
            {
                formsInProgress.Remove(reference.ObjectNumber);
            }
        }
    }

}
