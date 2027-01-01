namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How the markers of a report list are numbered.</summary>
public enum PdfReportListKind
{
    /// <summary>A configurable bullet glyph.</summary>
    Bullet = 0,

    /// <summary>Decimal numbers: 1., 2., 3.</summary>
    Numeric = 1,

    /// <summary>Lower-case alphabetic markers: a., b., c.</summary>
    LowerAlpha = 2,

    /// <summary>Upper-case alphabetic markers: A., B., C.</summary>
    UpperAlpha = 3,

    /// <summary>Lower-case Roman numerals: i., ii., iii.</summary>
    LowerRoman = 4,

    /// <summary>Upper-case Roman numerals: I., II., III.</summary>
    UpperRoman = 5,
}

/// <summary>The marker style, indentation and spacing of a flow list.</summary>
/// <remarks>
/// The defaults produce a tight bulleted list: each nesting level is indented
/// <see cref="IndentPerLevel"/> points, the marker is right-aligned <see cref="MarkerGap"/> points
/// before the item text, and wrapped lines of an item hang at the item text column.
/// </remarks>
public sealed record PdfReportListOptions
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportListOptions"/> record.</summary>
    /// <param name="kind">How markers are numbered.</param>
    /// <param name="bulletGlyph">The bullet glyph, or <see langword="null"/> for the default glyph of the level.</param>
    /// <param name="indentPerLevel">The hanging indent per nesting level in points; finite and greater than zero.</param>
    /// <param name="markerGap">The gap between the marker and the item text in points; finite and non-negative.</param>
    /// <param name="loose">Whether items are spaced loosely.</param>
    /// <param name="looseItemSpacing">The extra space after an item in a loose list, in points; finite and non-negative.</param>
    /// <param name="spaceAfter">The extra space after the list, in points; finite and non-negative.</param>
    /// <param name="breakPolicy">How an item paragraph may be split between pages.</param>
    /// <param name="markerStyle">The marker style, or <see langword="null"/> to use the item's first text style.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An enum is not defined, an indent is not positive, or a spacing is negative or not finite.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="bulletGlyph"/> is empty.</exception>
    public PdfReportListOptions( // NOSONAR S107: published options record constructor with optional defaults; changing it would break PublicAPI.
        PdfReportListKind kind = PdfReportListKind.Bullet,
        string? bulletGlyph = null,
        double indentPerLevel = 18d,
        double markerGap = 4d,
        bool loose = false,
        double looseItemSpacing = 4d,
        double spaceAfter = 0d,
        PdfReportParagraphBreakPolicy breakPolicy = PdfReportParagraphBreakPolicy.AvoidWidowsAndOrphans,
        PdfReportTextStyle? markerStyle = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "The list kind is not one the report layout defines.");
        }

        if (bulletGlyph is not null && bulletGlyph.Length == 0)
        {
            throw new ArgumentException("A bullet glyph must not be empty when it is stated.", nameof(bulletGlyph));
        }

        if (!double.IsFinite(indentPerLevel) || indentPerLevel <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(indentPerLevel), indentPerLevel, "A list indent must be finite and greater than zero.");
        }

        ValidateNonNegative(markerGap, nameof(markerGap), "A list marker gap must be finite and non-negative.");
        ValidateNonNegative(looseItemSpacing, nameof(looseItemSpacing), "A list item spacing must be finite and non-negative.");
        ValidateNonNegative(spaceAfter, nameof(spaceAfter), "A list spacing must be finite and non-negative.");

        if (!Enum.IsDefined(breakPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(breakPolicy), breakPolicy, "The paragraph break policy is not one the layout defines.");
        }

        Kind = kind;
        BulletGlyph = bulletGlyph;
        IndentPerLevel = indentPerLevel;
        MarkerGap = markerGap;
        Loose = loose;
        LooseItemSpacing = looseItemSpacing;
        SpaceAfter = spaceAfter;
        BreakPolicy = breakPolicy;
        MarkerStyle = markerStyle;
    }

    /// <summary>Gets the default tight bulleted list options.</summary>
    public static PdfReportListOptions Default { get; } = new();

    /// <summary>Gets how markers are numbered.</summary>
    public PdfReportListKind Kind { get; }

    /// <summary>Gets the bullet glyph, or <see langword="null"/> for the default glyph of the level.</summary>
    public string? BulletGlyph { get; }

    /// <summary>Gets the hanging indent per nesting level in points.</summary>
    public double IndentPerLevel { get; }

    /// <summary>Gets the gap between the marker and the item text in points.</summary>
    public double MarkerGap { get; }

    /// <summary>Gets a value indicating whether items are spaced loosely.</summary>
    public bool Loose { get; }

    /// <summary>Gets the extra space after an item in a loose list, in points.</summary>
    public double LooseItemSpacing { get; }

    /// <summary>Gets the extra space after the list, in points.</summary>
    public double SpaceAfter { get; }

    /// <summary>Gets how an item paragraph may be split between pages.</summary>
    public PdfReportParagraphBreakPolicy BreakPolicy { get; }

    /// <summary>Gets the marker style, or <see langword="null"/> to use the item's first text style.</summary>
    public PdfReportTextStyle? MarkerStyle { get; }

    private static void ValidateNonNegative(double value, string name, string message)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, message);
        }
    }
}

/// <summary>One item of a flow list: rich text followed by optional nested child lists.</summary>
public sealed class PdfReportListItem
{
    private readonly PdfReportInline[] inlines;
    private readonly PdfReportListItem[] children;

    /// <summary>Initializes a new instance of the <see cref="PdfReportListItem"/> class.</summary>
    /// <param name="inlines">The item's inline content; at least one item and no null.</param>
    /// <param name="children">Nested child items, in order; may be empty.</param>
    /// <param name="paragraphOptions">The item's alignment and spacing, or <see langword="null"/> for the defaults.</param>
    /// <param name="childOptions">The options of the child list, or <see langword="null"/> to inherit the parent's.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inlines"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An inline or child is null, or the item has no inline.</exception>
    public PdfReportListItem(
        IEnumerable<PdfReportInline> inlines,
        IEnumerable<PdfReportListItem>? children = null,
        PdfReportParagraphOptions? paragraphOptions = null,
        PdfReportListOptions? childOptions = null)
    {
        ArgumentNullException.ThrowIfNull(inlines);
        var copied = new List<PdfReportInline>();

        foreach (var inline in inlines)
        {
            if (inline is null)
            {
                throw new ArgumentException($"The inline at position {copied.Count} is null.", nameof(inlines));
            }

            copied.Add(inline);
        }

        if (copied.Count == 0)
        {
            throw new ArgumentException("A list item needs at least one inline.", nameof(inlines));
        }

        var copiedChildren = new List<PdfReportListItem>();

        if (children is not null)
        {
            foreach (var child in children)
            {
                if (child is null)
                {
                    throw new ArgumentException($"The child at position {copiedChildren.Count} is null.", nameof(children));
                }

                copiedChildren.Add(child);
            }
        }

        this.inlines = [.. copied];
        this.children = [.. copiedChildren];
        ParagraphOptions = paragraphOptions ?? new PdfReportParagraphOptions();
        ChildOptions = childOptions;
    }

    /// <summary>Gets the item's inline content.</summary>
    public IReadOnlyList<PdfReportInline> Inlines => inlines;

    /// <summary>Gets the nested child items.</summary>
    public IReadOnlyList<PdfReportListItem> Children => children;

    /// <summary>Gets the item's alignment and spacing.</summary>
    public PdfReportParagraphOptions ParagraphOptions { get; }

    /// <summary>Gets the options of the child list, or <see langword="null"/> to inherit the parent's.</summary>
    public PdfReportListOptions? ChildOptions { get; }

    /// <summary>Creates a list item with one plain-text inline.</summary>
    /// <param name="text">The item text.</param>
    /// <param name="style">The item text style.</param>
    /// <param name="children">Nested child items, or <see langword="null"/> for none.</param>
    /// <param name="childOptions">The options of the child list, or <see langword="null"/> to inherit the parent's.</param>
    /// <param name="paragraphOptions">The item's alignment and spacing, or <see langword="null"/> for the defaults.</param>
    /// <returns>The list item.</returns>
    public static PdfReportListItem Text(
        string text,
        PdfReportTextStyle style,
        IEnumerable<PdfReportListItem>? children = null,
        PdfReportListOptions? childOptions = null,
        PdfReportParagraphOptions? paragraphOptions = null) =>
        new([PdfReportInline.Text(text, style)], children, paragraphOptions, childOptions);
}
