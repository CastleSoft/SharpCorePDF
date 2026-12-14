using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// Walks a page's content and produces the glyphs it draws, in the order it draws them.
/// </summary>
/// <remarks>
/// <para>
/// The walk is the part of text reading that is about the document rather than about typography: it
/// follows the text state (<c>Tf</c>, <c>Tm</c>, <c>Td</c>, <c>TD</c>, <c>T*</c>, <c>Tz</c>, <c>TL</c>,
/// <c>Tc</c>, <c>Tw</c>, <c>Ts</c>), applies the page transform and the current transform matrix, and
/// hands every string to the font that is selected, which is the only thing that can say what a code
/// means or how wide it is.
/// </para>
/// <para>
/// Glyph placement follows the specification's text rendering matrix, which is the text matrix applied
/// first and the page transform second, so a glyph lands where a viewer would draw it even inside a
/// scaled or rotated form.
/// </para>
/// <para>
/// Nothing here invents text. A glyph whose code no font entry maps is skipped, and the font is named
/// in a single <see cref="PdfWarningKind.TextUnreadable"/> warning per page, so a document with an
/// unreadable font yields fewer glyphs and one remark rather than a page of plausible nonsense
/// (NFR-7.8).
/// </para>
/// </remarks>
internal sealed partial class PdfTextCollector
{
    /// <summary>The depth to which a form inside a form is followed, as a guard against cycles.</summary>
    private const int MaxFormDepth = 8;

    private readonly PdfFileReader reader;
    private readonly int pageNumber;
    private readonly List<PdfWarning> warnings;
    private readonly Dictionary<PdfDictionary, Dictionary<string, PdfFont>>? fontCache;
    private readonly List<PdfGlyph> glyphs = [];

    // The list the current Collect fills: the collector's own, or a caller-owned one when a read walks
    // several pages and would rather not copy each page's glyphs into the shared list afterwards.
    private List<PdfGlyph> sink = [];
    private readonly HashSet<string> reported = new(StringComparer.Ordinal);
    private readonly HashSet<long> formsInProgress = [];
    private readonly PdfFormBudget formBudget;

    /// <summary>Initializes a new instance of the <see cref="PdfTextCollector"/> class.</summary>
    /// <param name="reader">The document.</param>
    /// <param name="pageNumber">The one-based number of the page being read.</param>
    /// <param name="warnings">The list that receives a remark per font that could not be read.</param>
    /// <param name="fontCache">
    /// The fonts already read for a resource dictionary of this document, shared over the pages of one
    /// read, or <see langword="null"/> to read every page's fonts afresh. A caller that walks several
    /// pages of one open document passes a shared cache so the /ToUnicode map and the width table of a
    /// shared font are read once for the read rather than once per page.
    /// </param>
    public PdfTextCollector(
        PdfFileReader reader,
        int pageNumber,
        List<PdfWarning> warnings,
        Dictionary<PdfDictionary, Dictionary<string, PdfFont>>? fontCache = null)
    {
        this.reader = reader;
        this.pageNumber = pageNumber;
        this.warnings = warnings;
        this.fontCache = fontCache;
        formBudget = new PdfFormBudget(reader.Options.MaxFormPaintsPerPage);
        formBudget.StartPage(pageNumber);
    }

    /// <summary>Collects the glyphs a page's content draws.</summary>
    /// <param name="content">The decoded content of the page, its streams concatenated.</param>
    /// <param name="resources">The resources in scope, which may be <see langword="null"/>.</param>
    /// <param name="target">
    /// The list that receives the glyphs, or <see langword="null"/> for the collector's own list. A read
    /// that walks several pages of one open document passes the list of the whole read, so the glyphs of
    /// page two do not travel through a per-page list and an <c>AddRange</c> on the way.
    /// </param>
    /// <returns>The list the glyphs were added to, in drawing order.</returns>
    public List<PdfGlyph> Collect(byte[] content, PdfDictionary? resources, List<PdfGlyph>? target = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        sink = target ?? glyphs;

        Walk(content, resources, PdfMatrix.Identity, 0);

        return sink;
    }

    /// <summary>Walks one content stream, and every form it paints.</summary>
    /// <param name="content">The decoded bytes of the stream.</param>
    /// <param name="resources">The resources in scope, which the stream's operators name things through.</param>
    /// <param name="ctm">The transform from the stream's space to page space.</param>
    /// <param name="depth">How many forms deep the walk is.</param>
    /// <param name="inherited">
    /// The text state in force where the stream is painted, which a form starts from, or
    /// <see langword="null"/> for a page, which starts from the defaults.
    /// </param>
    private void Walk(
        byte[] content,
        PdfDictionary? resources,
        PdfMatrix ctm,
        int depth,
        TextState? inherited = null)
    {
        var fonts = LoadFonts(reader, resources);
        var saved = new Stack<(PdfMatrix PageTransform, TextState Text)>();
        var state = inherited?.Copy() ?? new TextState();

        state.PageTransform = ctm;

        foreach (var operation in PdfTextScanner.Scan(content))
        {
            switch (operation.Operator)
            {
                case "q":
                    saved.Push((state.PageTransform, state.Copy()));
                    break;

                case "Q" when saved.Count > 0:
                    var (pageTransform, restored) = saved.Pop();

                    state.PageTransform = pageTransform;
                    state.Restore(restored);
                    break;

                case "cm" when operation.Numbers.Count >= 6:
                    state.PageTransform = Combine(ToMatrix(operation.Numbers, 0), state.PageTransform);
                    break;

                case "BT":
                    state.TextMatrix = PdfMatrix.Identity;
                    state.LineMatrix = state.TextMatrix;
                    break;

                case "Tf" when operation.Names.Count > 0 && operation.Numbers.Count > 0:
                    state.FontName = operation.Names[0];
                    state.Font = fonts.GetValueOrDefault(state.FontName);
                    state.FontSize = operation.Numbers[0];
                    break;

                case "Tc" when operation.Numbers.Count > 0:
                    state.CharacterSpacing = operation.Numbers[0];
                    break;

                case "Tw" when operation.Numbers.Count > 0:
                    state.WordSpacing = operation.Numbers[0];
                    break;

                case "Tz" when operation.Numbers.Count > 0:
                    state.HorizontalScale = operation.Numbers[0] / 100d;
                    break;

                case "TL" when operation.Numbers.Count > 0:
                    state.Leading = operation.Numbers[0];
                    break;

                case "Ts" when operation.Numbers.Count > 0:
                    state.Rise = operation.Numbers[0];
                    break;

                case "Td" when operation.Numbers.Count >= 2:
                    state.LineMatrix = Translate(state.LineMatrix, operation.Numbers[0], operation.Numbers[1]);
                    state.TextMatrix = state.LineMatrix;
                    break;

                case "TD" when operation.Numbers.Count >= 2:
                    state.Leading = -operation.Numbers[1];
                    state.LineMatrix = Translate(state.LineMatrix, operation.Numbers[0], operation.Numbers[1]);
                    state.TextMatrix = state.LineMatrix;
                    break;

                case "Tm" when operation.Numbers.Count >= 6:
                    state.LineMatrix = ToMatrix(operation.Numbers, 0);
                    state.TextMatrix = state.LineMatrix;
                    break;

                case "T*":
                    NextLine(state);
                    break;

                case "Tj" when operation.Strings.Count > 0:
                    Show(state, operation.Strings[0]);
                    break;

                case "'" when operation.Strings.Count > 0:
                    NextLine(state);
                    Show(state, operation.Strings[0]);
                    break;

                case "\"" when operation.Strings.Count > 0 && operation.Numbers.Count >= 2:
                    state.WordSpacing = operation.Numbers[0];
                    state.CharacterSpacing = operation.Numbers[1];
                    NextLine(state);
                    Show(state, operation.Strings[0]);
                    break;

                case "TJ" when operation.Items is not null:
                    ShowArray(state, operation.Items);
                    break;

                case "Do" when operation.Names.Count > 0:
                    PaintForm(operation.Names[0], resources, state, depth);
                    break;
            }
        }
    }

    /// <summary>Reads the fonts of a resource dictionary, reusing the read of a dictionary seen before.</summary>
    /// <param name="reader">The document.</param>
    /// <param name="resources">The resources in scope.</param>
    /// <returns>The fonts the dictionary names.</returns>
    /// <remarks>
    /// Pages of one document usually inherit the same resource dictionary, and a form usually inherits
    /// its page's, so the same resolved dictionary comes back page after page. The cache is keyed by
    /// that instance: a font table is built where it is read, not where it is shared from.
    /// </remarks>
    private Dictionary<string, PdfFont> LoadFonts(PdfFileReader reader, PdfDictionary? resources)
    {
        if (resources is null || fontCache is null)
        {
            return PdfFontDecoder.Load(reader, resources);
        }

        if (!fontCache.TryGetValue(resources, out var fonts))
        {
        
            fonts = PdfFontDecoder.Load(reader, resources);
            fontCache[resources] = fonts;
        }

        return fonts;
    }

    /// <summary>Moves to the start of the next line, as <c>T*</c> and the quote operators do.</summary>
    /// <param name="state">The text state to move.</param>
    private static void NextLine(TextState state)
    {
        state.LineMatrix = Translate(state.LineMatrix, 0d, -state.Leading);
        state.TextMatrix = state.LineMatrix;
    }

    /// <summary>Adds a warning once per subject, however many glyphs the subject fails for.</summary>
    /// <param name="key">The subject, which makes the remark unique.</param>
    /// <param name="message">The remark.</param>
    private void Report(string key, string message)
    {
        if (reported.Add(key))
        {
            warnings.Add(new(PdfWarningKind.TextUnreadable, message));
        }
    }

    /// <summary>Describes a font that cannot be read at all.</summary>
    /// <param name="font">The font.</param>
    /// <returns>The remark.</returns>
    private string DescribeUnreadable(PdfFont font) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"'{reader.SourceName}': page {pageNumber} draws text with /{font.ResourceName} ({font.BaseFont ?? "an unnamed font"}), which {font.FailureReason}; that text is not reported.");

    /// <summary>Describes a font that maps some of its codes to no text.</summary>
    /// <param name="font">The font.</param>
    /// <returns>The remark.</returns>
    private string DescribeUnmapped(PdfFont font) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"'{reader.SourceName}': page {pageNumber} draws text with /{font.ResourceName} ({font.BaseFont ?? "an unnamed font"}), which maps no text to one or more of the codes it is given; those glyphs are not reported.");

    /// <summary>Decodes the content stream of a form.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="maxDecodedBytes">The largest number of bytes the stream may decode to.</param>
    /// <param name="content">The decoded bytes when decoding succeeded.</param>
    /// <returns><see langword="true"/> when the stream could be decoded.</returns>
    private static bool TryDecodeContent(PdfStream stream, long maxDecodedBytes, out byte[] content)
    {
        try
        {
            content = PdfFilters.Decode(stream, "form content stream", maxDecodedBytes);
            return true;
        }
        catch (Domain.Exceptions.PdfUnsupportedFeatureException)
        {
            content = [];
            return false;
        }
        catch (Domain.Exceptions.PdfSourceFormatException)
        {
            content = [];
            return false;
        }
    }

    /// <summary>The text state a content stream carries from one operator to the next.</summary>
    private sealed class TextState
    {
        /// <summary>Gets or sets the transform from user space to page space.</summary>
        public PdfMatrix PageTransform { get; set; } = PdfMatrix.Identity;

        /// <summary>Gets or sets the matrix that maps text space to the space the text is drawn in.</summary>
        public PdfMatrix TextMatrix { get; set; } = PdfMatrix.Identity;

        /// <summary>Gets or sets the matrix the next line starts from.</summary>
        public PdfMatrix LineMatrix { get; set; } = PdfMatrix.Identity;

        /// <summary>Gets or sets the name of the selected font, without its leading slash.</summary>
        public string? FontName { get; set; }

        /// <summary>Gets or sets the selected font, or <see langword="null"/> when the resources lack it.</summary>
        public PdfFont? Font { get; set; }

        /// <summary>Gets or sets the size of the em box of the selected font, in text space units.</summary>
        public double FontSize { get; set; }

        /// <summary>Gets or sets the space added after every glyph.</summary>
        public double CharacterSpacing { get; set; }

        /// <summary>Gets or sets the space added after every space glyph.</summary>
        public double WordSpacing { get; set; }

        /// <summary>Gets or sets the horizontal scale, as a fraction rather than a percentage.</summary>
        public double HorizontalScale { get; set; } = 1d;

        /// <summary>Gets or sets the distance the quote operators and <c>T*</c> move a line.</summary>
        public double Leading { get; set; }

        /// <summary>Gets or sets how far the text is raised above its baseline.</summary>
        public double Rise { get; set; }

        /// <summary>Copies the parameters that the graphics state carries.</summary>
        /// <returns>A copy of them, without a text matrix, because one is not part of the graphics state.</returns>
        public TextState Copy() => new()
        {
            PageTransform = PageTransform,
            FontName = FontName,
            Font = Font,
            FontSize = FontSize,
            CharacterSpacing = CharacterSpacing,
            WordSpacing = WordSpacing,
            HorizontalScale = HorizontalScale,
            Leading = Leading,
            Rise = Rise,
        };

        /// <summary>Restores the parameters that the graphics state carries, as <c>Q</c> does.</summary>
        /// <param name="other">The copy taken when the graphics state was pushed.</param>
        public void Restore(TextState other)
        {
            FontName = other.FontName;
            Font = other.Font;
            FontSize = other.FontSize;
            CharacterSpacing = other.CharacterSpacing;
            WordSpacing = other.WordSpacing;
            HorizontalScale = other.HorizontalScale;
            Leading = other.Leading;
            Rise = other.Rise;
        }
    }
}
