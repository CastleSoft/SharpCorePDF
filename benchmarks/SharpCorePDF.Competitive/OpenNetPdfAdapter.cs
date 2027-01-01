using OpenNetPdf;

namespace SharpCorePDF.Competitive;

/// <summary>
/// Adapter for OpenNetPdf 0.1.0. Its stable profile is narrower than the other engines: reading admits
/// static TrueType resources (not the base-14 Type1 fonts used by the shared parity fixtures), creation
/// accepts a full TrueType program (not the shared DejaVuSans subset's Cmap), and ImportPages has a
/// fixed 10,000,000 AggregateWork budget with no public option to raise it. Scenarios that cannot use
/// equal inputs therefore report n/a with the reason rather than being run against another fixture.
/// </summary>
internal sealed class OpenNetPdfAdapter : EngineAdapter
{
    private static readonly Dictionary<string, string> SkipReasons = new(StringComparer.Ordinal)
        {
            ["text-200-all"] =
                "OpenNetPDF 0.1.0 GetPageText rejects the base-14 Type1 Helvetica fixture (PDF-030 UnsupportedFeature); its stable extraction profile admits static TrueType resources only.",
            ["text-200-all-warm"] =
                "OpenNetPDF 0.1.0 GetPageText rejects the base-14 Type1 Helvetica fixture (PDF-030 UnsupportedFeature); its stable extraction profile admits static TrueType resources only.",
            ["text-200-pages-1-10"] =
                "OpenNetPDF 0.1.0 GetPageText rejects the base-14 Type1 Helvetica fixture (PDF-030 UnsupportedFeature); its stable extraction profile admits static TrueType resources only.",
            ["create-10x20-truetype"] =
                "OpenNetPDF 0.1.0 EmbedTrueTypeFont rejects the shared DejaVuSans-subset.ttf Cmap (PDF-012 UnsupportedFeature); it is measured with the full Lato-Regular.ttf bytes in create-10x20-truetype-lato instead.",
            ["text-200-all-blocks-docstrum"] =
                "OpenNetPDF 0.1.0 exposes no block/Docstrum segmentation API.",
            ["merge-10x10"] =
                "OpenNetPDF 0.1.0 ImportPages rejects the base-14 Type1 resources (PDF-030) and has a fixed 10,000,000 AggregateWork budget per import that no option raises; the merge row uses five-page TrueType sources in merge-10x5-truetype instead.",
            ["extract-1-inline-image-1mb"] =
                "OpenNetPDF 0.1.0 exceeds the default MaxWorkPerOperation while opening the 1 MiB inline image (PDF-080) and then rejects the page's base-14 Type1 font in GetPageText (PDF-030 UnsupportedFeature).",
            ["text-200-two-questions"] =
                "OpenNetPDF 0.1.0 exposes one text-extraction call (glyphs plus text) and no separate letters/words session question, so the two-question row has no equivalent.",
            ["truetype-text-200-two-questions"] =
                "OpenNetPDF 0.1.0 exposes one text-extraction call (glyphs plus text) and no separate letters/words session question, so the two-question row has no equivalent.",
        };

    public OpenNetPdfAdapter(byte[] fontBytes, byte[] fullFontBytes)
        : base("OpenNetPDF", typeof(PdfDocument).Assembly, fontBytes, fullFontBytes)
    {
    }

    public override bool SupportsExtraction => true;
    public override bool SupportsCreation => true;
    public override bool SupportsMerge => true;
    public override bool SupportsFullFontCreation => true;
    public override bool SupportsLabelledCorrectness => false;
    public override string? LabelledCorrectnessSkipReason =>
        "OpenNetPDF 0.1.0 Open rejects the labelled parity corpus (PDF-006 UnsupportedFeature); those fixtures use base-14 Type1 fonts while its stable profile admits static TrueType resources only.";

    public override string? GetSkipReason(string scenario) =>
        SkipReasons.TryGetValue(scenario, out var reason) ? reason : null;

    public override ValueTask<ExtractionObservation> ExtractAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var document = PdfDocument.Open(stream, CreateOpenOptions(), cancellationToken);
        return ValueTask.FromResult(Observe(document, selection, cancellationToken));
    }

    public override ValueTask<ExtractionObservation> ExtractWarmAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken) =>
        // OpenNetPdf opens and extracts from one PdfDocument; the warm row has the same shape, exactly as
        // PdfPig's adapter records for its document API.
        ExtractAsync(content, selection, cancellationToken);

    public override async ValueTask<WriteObservation> CreateAsync(
        int pages,
        int linesPerPage,
        CancellationToken cancellationToken,
        string? capturePath = null) =>
        await CreateCoreAsync(FontBytes, pages, linesPerPage, capturePath, cancellationToken).ConfigureAwait(false);

    public override async ValueTask<WriteObservation> CreateWithFullFontAsync(
        int pages,
        int linesPerPage,
        CancellationToken cancellationToken,
        string? capturePath = null) =>
        await CreateCoreAsync(FullFontBytes, pages, linesPerPage, capturePath, cancellationToken).ConfigureAwait(false);

    public override async ValueTask<WriteObservation> MergeAsync(
        IReadOnlyList<byte[]> sources,
        CancellationToken cancellationToken,
        string? capturePath = null)
    {
        using var builder = PdfDocumentBuilder.Create(CreateBuildOptions());
        var pageCount = 0;

        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(source, writable: false);
            using var document = PdfDocument.Open(stream, CreateOpenOptions(), cancellationToken);
            var indexes = Enumerable.Range(0, document.PageCount).ToArray();
            builder.ImportPages(document, indexes, new PdfImportOptions(), cancellationToken);
            pageCount += document.PageCount;
        }

        using Stream destination = capturePath is null ? new CountingStream() : File.Create(capturePath);
        builder.Save(destination, CreateSaveOptions(), cancellationToken);
        destination.Flush();
        return new WriteObservation(destination.Length, pageCount);
    }

    private static async ValueTask<WriteObservation> CreateCoreAsync(
        byte[] fontBytes,
        int pages,
        int linesPerPage,
        string? capturePath,
        CancellationToken cancellationToken)
    {
        using var builder = PdfDocumentBuilder.Create(CreateBuildOptions());
        using var fontStream = new MemoryStream(fontBytes, writable: false);
        var font = builder.EmbedTrueTypeFont(fontStream, new PdfFontOptions(), cancellationToken);

        for (var pageNumber = 1; pageNumber <= pages; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = builder.AddPage(PdfPageSize.A4);
            for (var line = 1; line <= linesPerPage; line++)
            {
                page.DrawText(
                    font,
                    SharpCorePdfAdapter.CreationText(pageNumber, line),
                    40,
                    800 - ((line - 1) * 14),
                    12,
                    cancellationToken);
            }
        }

        using Stream destination = capturePath is null ? new CountingStream() : File.Create(capturePath);
        builder.Save(destination, CreateSaveOptions(), cancellationToken);
        destination.Flush();
        return new WriteObservation(destination.Length, pages);
    }

    private static ExtractionObservation Observe(
        PdfDocument document,
        PageSelection selection,
        CancellationToken cancellationToken)
    {
        var lastPage = selection.PageCount is { } count
            ? Math.Min(document.PageCount, selection.FirstPage + count - 1)
            : document.PageCount;
        var words = new List<WordObservation>();

        for (var pageNumber = selection.FirstPage; pageNumber <= lastPage; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pageText = document.GetPageText(pageNumber - 1, CreateExtractionOptions(), cancellationToken);
            CollectWords(pageText, pageNumber, words);
        }

        return new ExtractionObservation(
            Math.Max(0, lastPage - selection.FirstPage + 1),
            words,
            0);
    }

    private static void CollectWords(PdfPageText pageText, int pageNumber, List<WordObservation> words)
    {
        var current = new List<LetterObservation>();
        var text = pageText.Text;
        double? lastBaselineY = null;
        Box? lastBox = null;

        foreach (var glyph in pageText.Glyphs)
        {
            var bounds = Convert(glyph.MetricQuad);
            var height = Math.Max(1d, bounds.Top - bounds.Bottom);
            var slice = text.AsSpan(glyph.Utf16Start, glyph.Utf16Length);
            foreach (var character in slice)
            {
                if (char.IsWhiteSpace(character))
                {
                    FlushWord(pageNumber, current, words);
                    lastBaselineY = null;
                    lastBox = null;
                    continue;
                }

                if (current.Count > 0 && lastBaselineY is { } previousY && lastBox is { } previousBox)
                {
                    // OpenNetPDF joins adjacent text runs across lines without inserting a space. Split a
                    // word on a baseline change or a geometric gap, as the other engines' word extractors do,
                    // so the work counts are comparable. Whitespace glyphs still split words explicitly.
                    var sameLine = Math.Abs(glyph.Baseline.Y - previousY) <= Math.Max(1d, height * 0.1d);
                    var gap = bounds.Left - previousBox.Right;
                    if (!sameLine || gap > Math.Max(0.5d, height * 0.25d))
                    {
                        FlushWord(pageNumber, current, words);
                    }
                }

                current.Add(new LetterObservation(pageNumber, character.ToString(), bounds));
                lastBaselineY = glyph.Baseline.Y;
                lastBox = bounds;
            }
        }

        FlushWord(pageNumber, current, words);
    }

    private static void FlushWord(int pageNumber, List<LetterObservation> current, List<WordObservation> words)
    {
        if (current.Count == 0)
        {
            return;
        }

        var letters = current.ToArray();
        var box = new Box(
            letters.Min(letter => letter.Bounds.Left),
            letters.Min(letter => letter.Bounds.Bottom),
            letters.Max(letter => letter.Bounds.Right),
            letters.Max(letter => letter.Bounds.Top));
        words.Add(new WordObservation(
            pageNumber,
            string.Concat(letters.Select(letter => letter.Text)),
            box,
            letters));
        current.Clear();
    }

    private static Box Convert(PdfTextQuad quad)
    {
        var points = new[] { quad.TopLeft, quad.TopRight, quad.BottomLeft, quad.BottomRight };
        return new Box(
            points.Min(point => point.X),
            points.Min(point => point.Y),
            points.Max(point => point.X),
            points.Max(point => point.Y));
    }

    /// <summary>
    /// Benchmark limits: MaxInputBytes is 64 MiB (the fixtures are below 2 MiB; OpenNetPdf defaults to
    /// 256 MiB), while the per-operation and lifetime work limits are raised above OpenNetPdf's defaults
    /// (10,000,000 and 100,000,000) so the 200-page extraction does not stop at MaxLifetimeWork. The
    /// MergePages AggregateWork budget is fixed inside 0.1.0 and is not an option.
    /// </summary>
    internal static PdfOpenOptions CreateOpenOptions() => new()
    {
        MaxInputBytes = 64L * 1024 * 1024,
        MaxPages = 10_000,
        MaxWorkPerOperation = 1_000_000_000,
        MaxLifetimeWork = 10_000_000_000,
        MaxLifetimeContentBytes = 2_000_000_000,
        MaxContentOperatorsPerPage = 1_000_000,
        Deadline = TimeSpan.FromMinutes(5),
    };

    internal static PdfBuildOptions CreateBuildOptions() => new()
    {
        MaxPages = 10_000,
        MaxWorkPerOperation = 1_000_000_000,
        MaxLifetimeWork = 10_000_000_000,
        MaxLifetimeTextCodeUnits = 10_000_000,
        MaxLifetimeContentBytes = 2_000_000_000,
        MaxAccountedStorageBytes = 1_000_000_000,
        Deadline = TimeSpan.FromMinutes(5),
    };

    internal static PdfSaveOptions CreateSaveOptions() => new()
    {
        MaxOutputBytes = 512L * 1024 * 1024,
        Deadline = TimeSpan.FromMinutes(5),
    };

    private static PdfTextExtractionOptions CreateExtractionOptions() => new()
    {
        MaxGlyphs = 1_000_000,
        MaxTextCodeUnits = 10_000_000,
        Deadline = TimeSpan.FromMinutes(5),
    };
}
