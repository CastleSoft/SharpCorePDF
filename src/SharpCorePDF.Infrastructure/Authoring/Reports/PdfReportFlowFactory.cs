using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The values a heading element is created from.</summary>
/// <param name="Inlines">The heading content.</param>
/// <param name="Title">The plain title used for the bookmark and table of contents, or <see langword="null"/> to derive it from the inlines.</param>
/// <param name="Level">The one-based heading level.</param>
/// <param name="Anchor">The explicit anchor, or <see langword="null"/> for a generated one.</param>
/// <param name="Bookmark">Whether the heading adds a bookmark.</param>
/// <param name="IncludeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
/// <param name="KeepWithNext">Whether the heading avoids being left alone at the foot of a page.</param>
/// <param name="IsOpen">Whether the bookmark is open by default.</param>
/// <param name="Options">The alignment, spacing and break policy; the defaults when omitted.</param>
internal sealed record PdfReportHeadingParameters(
    IEnumerable<PdfReportInline> Inlines,
    string? Title,
    int Level,
    string? Anchor,
    bool Bookmark,
    bool IncludeInTableOfContents,
    bool KeepWithNext,
    bool IsOpen,
    PdfReportParagraphOptions? Options);

/// <summary>Validates and copies the public flow models into immutable internal elements.</summary>
internal static class PdfReportFlowFactory
{
    public static PdfReportParagraphElement Paragraph(
        string text,
        PdfTextStyle style,
        PdfReportParagraphOptions? options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        return new PdfReportParagraphElement(text, style, options ?? new PdfReportParagraphOptions());
    }

    public static PdfReportRichParagraphElement RichParagraph(
        IEnumerable<PdfReportInline> inlines,
        PdfReportParagraphOptions? options)
    {
        var copied = CopyInlines(inlines, nameof(inlines));
        return new PdfReportRichParagraphElement(copied, options ?? new PdfReportParagraphOptions());
    }

    public static PdfReportHeadingElement Heading(PdfReportHeadingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        ValidateHeadingLevel(parameters.Level);
        ValidateHeadingAnchor(parameters.Anchor);

        var copied = CopyInlines(parameters.Inlines, "inlines");
        var resolvedTitle = parameters.Title;

        if (resolvedTitle is null)
        {
            resolvedTitle = string.Concat(copied.Select(inline => inline.Kind switch
            {
                PdfReportInlineKind.Text or PdfReportInlineKind.Footnote => inline.Content,
                PdfReportInlineKind.LineBreak => " ",
                _ => string.Empty,
            }));
        }

        ValidateHeadingTitle(resolvedTitle);

        return new PdfReportHeadingElement(
            copied,
            resolvedTitle,
            parameters.Level,
            parameters.Anchor,
            parameters.Bookmark,
            parameters.IncludeInTableOfContents,
            parameters.KeepWithNext,
            parameters.IsOpen,
            parameters.Options ?? new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether));
    }

    private static void ValidateHeadingLevel(int level)
    {
        if (level is < 1 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "A heading level must be between one and eight.");
        }
    }

    private static void ValidateHeadingAnchor(string? anchor)
    {
        if (anchor is not null && string.IsNullOrWhiteSpace(anchor))
        {
            throw new ArgumentException("A heading anchor must not be empty or whitespace when it is stated.", nameof(anchor));
        }
    }

    private static void ValidateHeadingTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("A heading needs a title or inline text for its bookmark and table of contents entry.", nameof(title));
        }
    }

    public static PdfReportAnchorElement Anchor(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("An anchor name must not be empty or whitespace.", nameof(name));
        }

        return new PdfReportAnchorElement(name);
    }

    public static PdfReportListElement List(
        IEnumerable<PdfReportListItem> items,
        PdfReportListOptions? options)
    {
        ArgumentNullException.ThrowIfNull(items);
        var copied = new List<PdfReportListItem>();

        foreach (var item in items)
        {
            if (item is null)
            {
                throw new ArgumentException($"The list item at position {copied.Count} is null.", nameof(items));
            }

            copied.Add(item);
        }

        return new PdfReportListElement(options ?? PdfReportListOptions.Default, copied.AsReadOnly());
    }

    public static PdfReportCalloutElement Callout(
        string? title,
        IEnumerable<PdfReportInline> body,
        PdfReportBlockStyle? style,
        PdfReportParagraphOptions? options)
    {
        if (title is not null && string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("A callout title must not be empty or whitespace when it is stated.", nameof(title));
        }

        var copied = CopyInlines(body, nameof(body));
        return new PdfReportCalloutElement(
            title,
            copied,
            style ?? PdfReportBlockStyle.Callout,
            options ?? new PdfReportParagraphOptions());
    }

    public static PdfReportBlockQuoteElement BlockQuote(
        IEnumerable<PdfReportInline> body,
        PdfReportBlockStyle? style,
        PdfReportParagraphOptions? options)
    {
        var copied = CopyInlines(body, nameof(body));
        return new PdfReportBlockQuoteElement(
            copied,
            style ?? PdfReportBlockStyle.Quote,
            options ?? new PdfReportParagraphOptions());
    }

    public static PdfReportFigureElement Figure(
        ReadOnlyMemory<byte> image,
        string? caption,
        PdfReportTextStyle? captionStyle,
        PdfReportFigureOptions? options)
    {
        var effective = options ?? new PdfReportFigureOptions();
        ValidateNonNegative(effective.CaptionGap, nameof(options), "A figure caption gap must be finite and non-negative.");
        ValidateNonNegative(effective.SpaceBefore, nameof(options), "A figure spacing must be finite and non-negative.");
        ValidateNonNegative(effective.SpaceAfter, nameof(options), "A figure spacing must be finite and non-negative.");

        if (!Enum.IsDefined(effective.CaptionAlignment))
        {
            throw new ArgumentOutOfRangeException(nameof(options), effective.CaptionAlignment, "The caption alignment is not one the report layout defines.");
        }

        if (effective.Anchor is not null && string.IsNullOrWhiteSpace(effective.Anchor))
        {
            throw new ArgumentException("A figure anchor must not be empty or whitespace when it is stated.", nameof(options));
        }

        if (caption is not null && captionStyle is null)
        {
            throw new ArgumentNullException(nameof(captionStyle), "A figure with a caption needs a caption style.");
        }

        if (image.IsEmpty)
        {
            throw new ArgumentException("A figure needs the bytes of an image file.", nameof(image));
        }

        var prepared = PdfImage.Open(image);
        return new PdfReportFigureElement(
            prepared,
            string.IsNullOrEmpty(caption) ? null : caption,
            captionStyle,
            effective);
    }

    public static PdfReportSummaryPanelElement SummaryPanel(
        string? title,
        IEnumerable<PdfReportSummaryField> fields,
        PdfReportTextStyle labelStyle,
        PdfReportTextStyle valueStyle,
        PdfReportBlockStyle? style)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(labelStyle);
        ArgumentNullException.ThrowIfNull(valueStyle);
        var copied = new List<PdfReportSummaryField>();

        foreach (var field in fields)
        {
            if (field is null)
            {
                throw new ArgumentException($"The summary field at position {copied.Count} is null.", nameof(fields));
            }

            copied.Add(field);
        }

        if (copied.Count == 0)
        {
            throw new ArgumentException("A summary panel needs at least one field.", nameof(fields));
        }

        return new PdfReportSummaryPanelElement(
            string.IsNullOrWhiteSpace(title) ? null : title,
            copied.AsReadOnly(),
            style ?? PdfReportBlockStyle.Summary,
            labelStyle,
            valueStyle);
    }

    public static PdfReportRuleElement Rule(PdfReportRuleOptions? options) =>
        new(options ?? PdfReportRuleOptions.Default);

    public static PdfReportTableOfContentsElement TableOfContents(PdfReportTableOfContentsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.MaxLevel < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxLevel, "A table of contents MaxLevel must be at least one.");
        }

        if (options.Entries is { } entries)
        {
            for (var index = 0; index < entries.Count; index++)
            {
                if (entries[index] is null)
                {
                    throw new ArgumentException($"The table of contents entry at position {index} is null.", nameof(options));
                }
            }
        }

        return new PdfReportTableOfContentsElement(options);
    }

    public static IReadOnlyList<PdfReportInline> CopyInlines(IEnumerable<PdfReportInline> inlines, string name)
    {
        ArgumentNullException.ThrowIfNull(inlines);
        var copied = new List<PdfReportInline>();

        foreach (var inline in inlines)
        {
            if (inline is null)
            {
                throw new ArgumentException($"The inline at position {copied.Count} is null.", name);
            }

            copied.Add(inline);
        }

        if (copied.Count == 0)
        {
            throw new ArgumentException("A rich paragraph needs at least one inline item.", name);
        }

        return copied.AsReadOnly();
    }

    private static void ValidateNonNegative(double value, string name, string message)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, message);
        }
    }
}
