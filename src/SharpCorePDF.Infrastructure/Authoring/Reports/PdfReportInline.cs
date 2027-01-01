using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The kind of one inline item of a rich flow paragraph.</summary>
public enum PdfReportInlineKind
{
    /// <summary>Styled text, optionally a link or a core cross-reference.</summary>
    Text = 0,

    /// <summary>A forced line break.</summary>
    LineBreak = 1,

    /// <summary>An inline image occupying its stated box on the line.</summary>
    Image = 2,

    /// <summary>A superscript footnote reference whose body is drawn at the foot of its page.</summary>
    Footnote = 3,
}

/// <summary>How an inline text run is positioned relative to the line baseline.</summary>
public enum PdfReportTextScript
{
    /// <summary>Normal baseline text.</summary>
    Normal = 0,

    /// <summary>Reduced text raised above the baseline.</summary>
    Superscript = 1,

    /// <summary>Reduced text lowered below the baseline.</summary>
    Subscript = 2,
}

/// <summary>
/// One item of a rich flow paragraph: styled text, a hard line break, an inline image or a footnote
/// reference.
/// </summary>
/// <remarks>
/// The item is immutable. Inline text carries a <see cref="PdfReportTextStyle"/>, which states the face,
/// size, colour, background, underline, strike-through and alignment; the script scales the font and
/// shifts the baseline deterministically. A text run or image may be a link to an absolute URL
/// (<see cref="Uri"/>) or to a report anchor (<see cref="Anchor"/>), but not both.
/// </remarks>
public sealed class PdfReportInline
{
    private static readonly PdfReportInline BreakItem = new(new InlineValues(
        PdfReportInlineKind.LineBreak,
        string.Empty,
        Style: null,
        PdfReportTextScript.Normal,
        Uri: null,
        Anchor: null,
        ImageData: ReadOnlyMemory<byte>.Empty,
        Width: 0d,
        Height: 0d,
        AltText: null,
        PreparedImage: null));

    private PdfReportInline(InlineValues values)
    {
        Kind = values.Kind;
        Content = values.TextContent;
        Style = values.Style;
        Script = values.Script;
        Uri = values.Uri;
        Anchor = values.Anchor;
        ImageData = values.ImageData;
        Width = values.Width;
        Height = values.Height;
        AltText = values.AltText;
        PreparedImage = values.PreparedImage;
    }

    private readonly record struct InlineValues(
        PdfReportInlineKind Kind,
        string TextContent,
        PdfReportTextStyle? Style,
        PdfReportTextScript Script,
        string? Uri,
        string? Anchor,
        ReadOnlyMemory<byte> ImageData,
        double Width,
        double Height,
        string? AltText,
        PdfImage? PreparedImage);

    /// <summary>Gets the kind of the item.</summary>
    public PdfReportInlineKind Kind { get; }

    /// <summary>Gets the text of a text item, or the body of a footnote item; empty for other kinds.</summary>
    public string Content { get; }

    /// <summary>Gets the style of a text item or a footnote item, or <see langword="null"/> for other kinds.</summary>
    public PdfReportTextStyle? Style { get; }

    /// <summary>Gets how a text item is positioned relative to the baseline.</summary>
    public PdfReportTextScript Script { get; }

    /// <summary>Gets the absolute URL a text or image item links to, or <see langword="null"/> for none.</summary>
    public string? Uri { get; }

    /// <summary>Gets the report anchor a text or image item links to, or <see langword="null"/> for none.</summary>
    public string? Anchor { get; }

    /// <summary>Gets the image bytes of an image item; empty for other kinds.</summary>
    public ReadOnlyMemory<byte> ImageData { get; }

    /// <summary>Gets the width of an image item in points; zero for other kinds.</summary>
    public double Width { get; }

    /// <summary>Gets the height of an image item in points; zero for other kinds.</summary>
    public double Height { get; }

    /// <summary>Gets the alternative text of an image item, or <see langword="null"/> for none.</summary>
    public string? AltText { get; }

    /// <summary>Gets a forced line break item.</summary>
    public static PdfReportInline LineBreak => BreakItem;

    /// <summary>Gets the prepared image of an image item, or <see langword="null"/> for other kinds.</summary>
    internal PdfImage? PreparedImage { get; }

    /// <summary>Creates a styled inline text item.</summary>
    /// <param name="text">The text; line breaks inside the string act as hard breaks.</param>
    /// <param name="style">The visual text style.</param>
    /// <param name="script">How the run is positioned relative to the baseline.</param>
    /// <param name="uri">An absolute URL the run links to, or <see langword="null"/>.</param>
    /// <param name="anchor">A report anchor the run links to, or <see langword="null"/>.</param>
    /// <returns>The inline text item.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="script"/> is not defined.</exception>
    /// <exception cref="ArgumentException">Both a URL and an anchor are stated, or one of them is blank.</exception>
    public static PdfReportInline Text(
        string text,
        PdfReportTextStyle style,
        PdfReportTextScript script = PdfReportTextScript.Normal,
        string? uri = null,
        string? anchor = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        ValidateScript(script);
        ValidateLink(uri, anchor);

        return new PdfReportInline(new InlineValues(
            PdfReportInlineKind.Text,
            text,
            style,
            script,
            uri,
            anchor,
            ReadOnlyMemory<byte>.Empty,
            0d,
            0d,
            AltText: null,
            PreparedImage: null));
    }

    /// <summary>Creates an inline image item.</summary>
    /// <param name="image">The bytes of a PNG, JPEG, BMP or GIF image.</param>
    /// <param name="width">The width the image occupies in points; finite and greater than zero.</param>
    /// <param name="height">The height the image occupies in points; finite and greater than zero.</param>
    /// <param name="uri">An absolute URL the image links to, or <see langword="null"/>.</param>
    /// <param name="anchor">A report anchor the image links to, or <see langword="null"/>.</param>
    /// <param name="altText">Alternative text for the image, or <see langword="null"/>.</param>
    /// <returns>The inline image item.</returns>
    /// <exception cref="ArgumentException">The bytes are not a supported image, or both a URL and an anchor are stated.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is not finite or not greater than zero, or a link is blank.</exception>
    public static PdfReportInline Image(
        ReadOnlyMemory<byte> image,
        double width,
        double height,
        string? uri = null,
        string? anchor = null,
        string? altText = null)
    {
        if (image.IsEmpty)
        {
            throw new ArgumentException("An inline image needs the bytes of an image file.", nameof(image));
        }

        ValidateSize(width, nameof(width), "An inline image width must be finite and greater than zero.");
        ValidateSize(height, nameof(height), "An inline image height must be finite and greater than zero.");
        ValidateLink(uri, anchor);
        var prepared = PdfImage.Open(image);
        var bytes = image.ToArray();

        return new PdfReportInline(new InlineValues(
            PdfReportInlineKind.Image,
            string.Empty,
            Style: null,
            PdfReportTextScript.Normal,
            uri,
            anchor,
            bytes,
            width,
            height,
            altText,
            prepared));
    }

    /// <summary>Creates an inline footnote reference whose body is drawn at the foot of its page.</summary>
    /// <param name="text">The footnote body text.</param>
    /// <param name="style">The body style; the superscript marker derives from its face and size.</param>
    /// <returns>The inline footnote reference.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="style"/> is <see langword="null"/>.</exception>
    public static PdfReportInline Footnote(string text, PdfReportTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);

        return new PdfReportInline(new InlineValues(
            PdfReportInlineKind.Footnote,
            text,
            style,
            PdfReportTextScript.Normal,
            Uri: null,
            Anchor: null,
            ReadOnlyMemory<byte>.Empty,
            0d,
            0d,
            AltText: null,
            PreparedImage: null));
    }

    /// <summary>Creates a styled text item that links to an absolute URL.</summary>
    /// <param name="text">The link text.</param>
    /// <param name="style">The visual text style.</param>
    /// <param name="uri">The absolute URL the link opens.</param>
    /// <param name="script">How the run is positioned relative to the baseline.</param>
    /// <returns>The linked inline text item.</returns>
    public static PdfReportInline UrlLink(
        string text,
        PdfReportTextStyle style,
        string uri,
        PdfReportTextScript script = PdfReportTextScript.Normal) =>
        Text(text, style, script, uri: uri);

    /// <summary>Creates a styled text item that links to a report anchor.</summary>
    /// <param name="text">The link text.</param>
    /// <param name="style">The visual text style.</param>
    /// <param name="anchor">The report anchor the link jumps to.</param>
    /// <param name="script">How the run is positioned relative to the baseline.</param>
    /// <returns>The linked inline text item.</returns>
    public static PdfReportInline AnchorLink(
        string text,
        PdfReportTextStyle style,
        string anchor,
        PdfReportTextScript script = PdfReportTextScript.Normal) =>
        Text(text, style, script, anchor: anchor);

    private static void ValidateScript(PdfReportTextScript script)
    {
        if (!Enum.IsDefined(script))
        {
            throw new ArgumentOutOfRangeException(nameof(script), script, "The text script is not one the report layout defines.");
        }
    }

    private static void ValidateLink(string? uri, string? anchor)
    {
        if (uri is not null && anchor is not null)
        {
            throw new ArgumentException("An inline item links to a URL or to a report anchor, not both.", nameof(anchor));
        }

        if (uri is not null && string.IsNullOrWhiteSpace(uri))
        {
            throw new ArgumentException("A link URL must not be empty or whitespace.", nameof(uri));
        }

        if (anchor is not null && string.IsNullOrWhiteSpace(anchor))
        {
            throw new ArgumentException("A link anchor must not be empty or whitespace.", nameof(anchor));
        }
    }

    private static void ValidateSize(double value, string name, string message)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, message);
        }
    }
}
