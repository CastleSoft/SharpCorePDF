using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A heading block with a level, spacing and an outline/bookmark hint.</summary>
/// <remarks>
/// A heading is placed whole on one page and never split. It emits a <see cref="PdfReportOutlineHint"/>
/// with its level and title to <see cref="PdfReportLayoutOptions.OutlineHintHandler"/> when one is set,
/// giving the link/outline and table-of-contents work a stable hook without writing outlines today.
/// </remarks>
public sealed class PdfReportHeading : PdfReportBlock
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportHeading"/> class.</summary>
    /// <param name="text">The heading text; line breaks are kept and long lines wrap.</param>
    /// <param name="level">The heading level from 1 to 6.</param>
    /// <param name="style">The face, size, colour and leading the heading is drawn with.</param>
    /// <param name="options">The spacing, break and keep options; the defaults when omitted.</param>
    /// <param name="outlineTitle">The outline hint title, or <see langword="null"/> to use the heading text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is not between 1 and 6.</exception>
    /// <exception cref="ArgumentException"><paramref name="outlineTitle"/> is set but empty.</exception>
    public PdfReportHeading(
        string text,
        int level,
        PdfTextStyle style,
        PdfReportBlockOptions? options = null,
        string? outlineTitle = null)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        if (level is < 1 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "A heading level must be between 1 and 6.");
        }

        if (outlineTitle is not null && string.IsNullOrWhiteSpace(outlineTitle))
        {
            throw new ArgumentException("An outline title must not be blank when it is set.", nameof(outlineTitle));
        }

        Text = text;
        Level = level;
        Style = style;
        OutlineTitle = outlineTitle;
    }

    /// <summary>Gets the heading text.</summary>
    public string Text { get; }

    /// <summary>Gets the heading level from 1 to 6.</summary>
    public int Level { get; }

    /// <summary>Gets the text style the heading is drawn with.</summary>
    public PdfTextStyle Style { get; }

    /// <summary>Gets the outline hint title, or <see langword="null"/> to use <see cref="Text"/>.</summary>
    public string? OutlineTitle { get; }
}
