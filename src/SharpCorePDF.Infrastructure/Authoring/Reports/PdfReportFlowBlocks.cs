using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The background, border, accent bar, padding and text styles of a flow box block.</summary>
/// <remarks>
/// A box paints its background and border around the block's content, an optional accent bar along the
/// left edge, and shapes its title and body with the styles stated here. The presets
/// <see cref="Callout"/>, <see cref="Quote"/> and <see cref="Summary"/> are starting points rather than
/// fixed themes; every value can be replaced with <c>with</c>.
/// </remarks>
public sealed record PdfReportBlockStyle
{
    private PdfReportFill background = PdfReportFill.None;
    private double spaceAfter = 6d;

    /// <summary>Gets the background fill of the box; none for a bare box.</summary>
    public PdfReportFill Background
    {
        get => background;
        init => background = value ?? throw new ArgumentNullException(nameof(value), "A block background must be a fill; use PdfReportFill.None for none.");
    }

    /// <summary>Gets the border painted around the box.</summary>
    public PdfReportBorder Border { get; init; } = PdfReportBorder.None;

    /// <summary>Gets the accent bar painted along the left edge of the box; none for no bar.</summary>
    public PdfReportBorderSide AccentBar { get; init; } = PdfReportBorderSide.None;

    /// <summary>Gets the padding between the box edge and its content.</summary>
    public PdfReportThickness Padding { get; init; } = PdfReportThickness.Symmetric(8d, 6d);

    /// <summary>Gets the extra vertical space after the box, in points.</summary>
    public double SpaceAfter
    {
        get => spaceAfter;
        init
        {
            if (!double.IsFinite(value) || value < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A block spacing must be finite and non-negative.");
            }

            spaceAfter = value;
        }
    }

    /// <summary>Gets the optional title style; the body's first text style is used when omitted.</summary>
    public PdfReportTextStyle? TitleStyle { get; init; }

    /// <summary>Gets the default unstyled box.</summary>
    public static PdfReportBlockStyle Default { get; } = new();

    /// <summary>Gets the preset for a callout or admonition: tinted background and a coloured accent bar.</summary>
    public static PdfReportBlockStyle Callout { get; } = new()
    {
        Background = PdfReportFill.Solid(new PdfColor(240, 245, 250)),
        AccentBar = PdfReportBorderSide.Solid(3d, new PdfColor(45, 110, 180)),
        Padding = PdfReportThickness.Symmetric(10d, 6d),
        SpaceAfter = 8d,
    };

    /// <summary>Gets the preset for a block quote: a bare box with a grey left rule.</summary>
    public static PdfReportBlockStyle Quote { get; } = new()
    {
        AccentBar = PdfReportBorderSide.Solid(2.5d, new PdfColor(160, 160, 160)),
        Padding = new PdfReportThickness(0d, 0d, 0d, 10d),
        SpaceAfter = 8d,
    };

    /// <summary>Gets the preset for a summary panel: a lightly tinted bordered box.</summary>
    public static PdfReportBlockStyle Summary { get; } = new()
    {
        Background = PdfReportFill.Solid(new PdfColor(246, 247, 249)),
        Border = PdfReportBorder.Uniform(0.5d, new PdfColor(190, 196, 204)),
        Padding = PdfReportThickness.Symmetric(10d, 6d),
        SpaceAfter = 8d,
    };
}

/// <summary>How a figure image is sized, aligned and spaced, and how its caption is drawn.</summary>
public sealed record PdfReportFigureOptions
{
    /// <summary>Gets the image fit, alignment, resolution and maximum dimensions.</summary>
    public PdfReportImageStyle ImageStyle { get; init; } = PdfReportImageStyle.Default;

    /// <summary>Gets how the caption lines are aligned within the content width.</summary>
    public PdfTextAlignment CaptionAlignment { get; init; } = PdfTextAlignment.Center;

    /// <summary>Gets the gap between the image and its caption, in points.</summary>
    public double CaptionGap { get; init; } = 4d;

    /// <summary>Gets the space before the figure, in points.</summary>
    public double SpaceBefore { get; init; } = 4d;

    /// <summary>Gets the space after the figure, in points.</summary>
    public double SpaceAfter { get; init; } = 8d;

    /// <summary>Gets an anchor whose destination is the top of the figure, or <see langword="null"/> for none.</summary>
    public string? Anchor { get; init; }

    /// <summary>Gets the alternative text of the figure, or <see langword="null"/> for none.</summary>
    public string? AltText { get; init; }

    /// <summary>Gets a value indicating whether the image and the first caption line are kept on one page.</summary>
    public bool KeepTogether { get; init; } = true;
}

/// <summary>The line and spacing of a horizontal rule block.</summary>
public sealed record PdfReportRuleOptions
{
    private double spaceBefore = 6d;
    private double spaceAfter = 6d;

    /// <summary>Gets the line style of the rule.</summary>
    public PdfReportBorderSide Line { get; init; } = PdfReportBorderSide.Solid(0.5d, new PdfColor(180, 180, 180));

    /// <summary>Gets the space before the rule, in points.</summary>
    public double SpaceBefore
    {
        get => spaceBefore;
        init
        {
            if (!double.IsFinite(value) || value < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A rule spacing must be finite and non-negative.");
            }

            spaceBefore = value;
        }
    }

    /// <summary>Gets the space after the rule, in points.</summary>
    public double SpaceAfter
    {
        get => spaceAfter;
        init
        {
            if (!double.IsFinite(value) || value < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A rule spacing must be finite and non-negative.");
            }

            spaceAfter = value;
        }
    }

    /// <summary>Gets the default rule.</summary>
    public static PdfReportRuleOptions Default { get; } = new();
}

/// <summary>One label and value pair of a summary panel.</summary>
public sealed record PdfReportSummaryField
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportSummaryField"/> record.</summary>
    /// <param name="label">The label text.</param>
    /// <param name="value">The value text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="label"/> or <paramref name="value"/> is <see langword="null"/>.</exception>
    public PdfReportSummaryField(string label, string value)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(value);
        Label = label;
        Value = value;
    }

    /// <summary>Gets the label text.</summary>
    public string Label { get; }

    /// <summary>Gets the value text.</summary>
    public string Value { get; }
}

/// <summary>One entry of a table of contents: the anchor it points at and an optional title and level.</summary>
public sealed record PdfReportTocEntry
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportTocEntry"/> record.</summary>
    /// <param name="anchor">The anchor the entry points at.</param>
    /// <param name="title">The title, or <see langword="null"/> to use the title of the heading at the anchor.</param>
    /// <param name="level">The one-based indentation level of the entry.</param>
    /// <exception cref="ArgumentException"><paramref name="anchor"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is less than one.</exception>
    public PdfReportTocEntry(string anchor, string? title = null, int level = 1)
    {
        if (string.IsNullOrWhiteSpace(anchor))
        {
            throw new ArgumentException("A table of contents anchor must not be empty or whitespace.", nameof(anchor));
        }

        if (level < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "A table of contents level is one-based.");
        }

        Anchor = anchor;
        Title = title;
        Level = level;
    }

    /// <summary>Gets the anchor the entry points at.</summary>
    public string Anchor { get; }

    /// <summary>Gets the title, or <see langword="null"/> to use the title of the heading at the anchor.</summary>
    public string? Title { get; }

    /// <summary>Gets the one-based indentation level of the entry.</summary>
    public int Level { get; }
}

/// <summary>The style, entries and layout of a table of contents block.</summary>
public sealed record PdfReportTableOfContentsOptions
{
    private double indentPerLevel = 12d;
    private double pageNumberGap = 4d;
    private double spaceAfter = 8d;

    /// <summary>Initializes a new instance of the <see cref="PdfReportTableOfContentsOptions"/> record.</summary>
    /// <param name="style">The style the entries and page numbers are drawn with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="style"/> is <see langword="null"/>.</exception>
    public PdfReportTableOfContentsOptions(PdfReportTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        Style = style;
    }

    /// <summary>Gets the style the entries and page numbers are drawn with.</summary>
    public PdfReportTextStyle Style { get; }

    /// <summary>
    /// Gets the explicit entries, or <see langword="null"/> to include every heading that opts into the
    /// table of contents automatically.
    /// </summary>
    public IReadOnlyList<PdfReportTocEntry>? Entries { get; init; }

    /// <summary>Gets the deepest heading level an automatic table of contents includes; one-based.</summary>
    public int MaxLevel { get; init; } = 3;

    /// <summary>Gets the indentation per entry level, in points.</summary>
    public double IndentPerLevel
    {
        get => indentPerLevel;
        init
        {
            if (!double.IsFinite(value) || value < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A table of contents indent must be finite and non-negative.");
            }

            indentPerLevel = value;
        }
    }

    /// <summary>Gets the gap between the title and the page number column, in points.</summary>
    public double PageNumberGap
    {
        get => pageNumberGap;
        init
        {
            if (!double.IsFinite(value) || value < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A table of contents gap must be finite and non-negative.");
            }

            pageNumberGap = value;
        }
    }

    /// <summary>Gets the space after the table of contents, in points.</summary>
    public double SpaceAfter
    {
        get => spaceAfter;
        init
        {
            if (!double.IsFinite(value) || value < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A table of contents spacing must be finite and non-negative.");
            }

            spaceAfter = value;
        }
    }

    /// <summary>Gets a value indicating whether dotted leaders connect titles to page numbers.</summary>
    public bool DotLeaders { get; init; } = true;
}

/// <summary>How a multi-column section fills its columns.</summary>
public enum PdfReportColumnFill
{
    /// <summary>Fill each column to the bottom of the content area before moving to the next.</summary>
    Sequential = 0,

    /// <summary>Balance the section's content across the columns of its pages.</summary>
    Balanced = 1,
}
