using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Extensions;
using SharpCorePDF.Infrastructure.Reading;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Competitive;

internal sealed class SharpCorePdfAdapter : EngineAdapter
{
    private readonly PdfLayoutReaderService reader = new(new PdfLayoutReader());

    public SharpCorePdfAdapter(byte[] fontBytes, byte[] fullFontBytes)
        : base("SharpCorePDF", typeof(PdfDocumentBuilder).Assembly, fontBytes, fullFontBytes)
    {
    }

    public override bool SupportsExtraction => true;
    public override bool SupportsCreation => true;
    public override bool SupportsMerge => true;
    public override bool SupportsBlocks => true;

    public override ValueTask<ExtractionObservation> ExtractTwiceAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken) =>
        ExtractTwiceCoreAsync(content, selection, cancellationToken);

    private async ValueTask<ExtractionObservation> ExtractTwiceCoreAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken)
    {
        var range = Range(selection);
        var source = new PdfByteArraySource(content, "competitive.pdf");

        await using var session = await reader.OpenAsync(source, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The first question is the letters; the second is the words, which a session answers by grouping
        // glyphs it has already walked. Two calls through the one-shot reader would walk the pages twice,
        // which is the shape this row exists to measure.
        _ = await session.ReadLettersAsync(range, cancellationToken).ConfigureAwait(false);

        return Observe(await session.ReadWordsAsync(range, cancellationToken: cancellationToken).ConfigureAwait(false), selection);
    }

    private static PageRange Range(PageSelection selection) =>
        selection.PageCount is { } count
            ? PageRange.FromTo(selection.FirstPage, selection.FirstPage + count - 1)
            : PageRange.All;

    private static ExtractionObservation Observe(PdfReadResult<PdfWord> result, PageSelection selection)
    {
        var words = result.Items.Select(word => new WordObservation(
            word.PageNumber,
            word.Text,
            Convert(word.BoundingBox),
            word.Letters.Select(letter => new LetterObservation(
                letter.PageNumber,
                letter.Value,
                Convert(letter.BoundingBox))).ToArray())).ToArray();

        var (warnings, notes) = Split(result.Warnings);

        return new ExtractionObservation(
            words.Length == 0 ? 0 : words.Max(word => word.PageNumber) - selection.FirstPage + 1,
            words,
            warnings,
            notes);
    }

    public override async ValueTask<ExtractionObservation> ExtractAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken)
    {
        var source = new PdfByteArraySource(content, "competitive.pdf");
        var result = await reader
            .ReadWordsAsync(source, Range(selection), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return Observe(result, selection);
    }


    public override async ValueTask<ExtractionObservation> ExtractWarmAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken)
    {
        var range = Range(selection);
        var source = new PdfByteArraySource(content, "competitive.pdf");
        await using var session = await reader.OpenAsync(source, cancellationToken: cancellationToken).ConfigureAwait(false);
        var result = await session.ReadWordsAsync(range, cancellationToken: cancellationToken).ConfigureAwait(false);

        return Observe(result, selection);
    }

    public override async ValueTask<BlockObservation> ExtractBlocksAsync(
        byte[] content,
        PageSelection selection,
        CancellationToken cancellationToken)
    {
        var range = selection.PageCount is { } count
            ? PageRange.FromTo(selection.FirstPage, selection.FirstPage + count - 1)
            : PageRange.All;
        var source = new PdfByteArraySource(content, "competitive.pdf");
        var result = await reader.ReadBlocksAsync(
            source,
            range,
            new PdfLayoutOptions { Segmentation = PdfPageSegmentationStrategy.Docstrum },
            cancellationToken: cancellationToken);

        var (warnings, notes) = Split(result.Warnings);

        return new BlockObservation(
            result.Items.Count == 0 ? 0 : result.Items.Max(block => block.PageNumber) - selection.FirstPage + 1,
            result.Items.Count,
            result.Items.Sum(block => block.Words.Count),
            notes);
    }

    public override ValueTask<WriteObservation> CreateAsync(
        int pages,
        int linesPerPage,
        CancellationToken cancellationToken,
        string? capturePath = null) =>
        CreateCoreAsync(FontBytes, pages, linesPerPage, capturePath, cancellationToken);

    public override ValueTask<WriteObservation> CreateWithFullFontAsync(
        int pages,
        int linesPerPage,
        CancellationToken cancellationToken,
        string? capturePath = null) =>
        CreateCoreAsync(FullFontBytes, pages, linesPerPage, capturePath, cancellationToken);

    private static async ValueTask<WriteObservation> CreateCoreAsync(
        byte[] fontBytes,
        int pages,
        int linesPerPage,
        string? capturePath,
        CancellationToken cancellationToken)
    {
        // Parse the same supplied TrueType bytes inside every measured job. PdfPig and PDFsharp also
        // construct their font resources inside their document-creation APIs.
        var typeface = PdfTypeface.FromTrueType(fontBytes);
        var builder = PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
        });

        for (var pageNumber = 1; pageNumber <= pages; pageNumber++)
        {
            var capturedPage = pageNumber;
            builder.AddPage(PdfPageSize.A4, canvas =>
            {
                for (var line = 1; line <= linesPerPage; line++)
                {
                    canvas.DrawText(
                        CreationText(capturedPage, line),
                        40,
                        40 + ((line - 1) * 14),
                        typeface,
                        12);
                }
            });
        }

        using Stream destination = capturePath is null ? new CountingStream() : File.Create(capturePath);
        await builder.SaveAsync(destination, cancellationToken);
        return new WriteObservation(destination.Length, pages);
    }

    public override async ValueTask<WriteObservation> MergeAsync(
        IReadOnlyList<byte[]> sources,
        CancellationToken cancellationToken,
        string? capturePath = null)
    {
        var plan = MergePlan.Create();
        for (var index = 0; index < sources.Count; index++)
        {
            plan = plan.AddBytes(sources[index], $"source-{index + 1}.pdf");
        }

        var merger = new PdfMergerService(new PdfDocumentReader(), new PdfMergeEngine());
        using Stream destination = capturePath is null ? new CountingStream() : File.Create(capturePath);
        var result = await merger.MergeAsync(plan, destination, cancellationToken);
        return new WriteObservation(destination.Length, result.PageCount);
    }

    /// <summary>
    /// Splits the remarks a read made into the ones that are problems and the ones that are notes. The
    /// encryption remark ("opened and read decrypted") is a note: it says the document was read, not that
    /// anything was lost, and counting it as a warning would make a password-free protected file look broken.
    /// </summary>
    private static (int Warnings, int Notes) Split(IReadOnlyList<PdfWarning> remarks)
    {
        var notes = remarks.Count(remark => remark.Kind == PdfWarningKind.EncryptionOpened);

        return (remarks.Count - notes, notes);
    }

    internal static string CreationText(int page, int line) =>
        $"Page {page} line {line}: the quick brown fox jumps over the lazy dog 0123456789.";

    private static Box Convert(PdfRectangle value) => new(value.Left, value.Bottom, value.Right, value.Top);
}
