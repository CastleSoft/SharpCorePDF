using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Extensions;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the additive automatic seek-based policy for large seekable sources: threshold selection,
/// fallback rules, parity with the full-read path and backwards-compatible explicit options.
/// </summary>
public sealed partial class PdfSeekBasedReaderTests
{
    private static PdfEngineOptions AutomaticOptions(long threshold = 0) =>
        PdfEngineOptions.Default with
        {
            UseAutomaticSeekBasedRead = true,
            AutomaticSeekBasedReadThresholdBytes = threshold,
        };

    /// <summary>A large seekable FileStream follows the low-memory path with only the additive option.</summary>
    [Fact]
    public async Task Large_seekable_file_uses_the_low_memory_path_automatically()
    {
        using var folder = TestAssets.NewTemporaryFolder("automatic-seek");
        var path = CreatePaddedFile(folder.File("large.pdf"), PdfContentFixtures.TextPages(), 65 * 1024 * 1024);
        var options = AutomaticOptions();
        var inspector = new PdfInspectorService(new PdfDocumentReader(options));

        // Warm the code path and shared page pool.
        await inspector.InspectAsync(new PdfFileSource(path), cancellationToken: Token);
        await inspector.InspectAsync(new PdfFileSource(path), cancellationToken: Token);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var info = await inspector.InspectAsync(new PdfFileSource(path), cancellationToken: Token);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(2, info.PageCount);
        Assert.True(new FileInfo(path).Length > options.AutomaticSeekBasedReadThresholdBytes);
        Assert.True(allocated < 512 * 1024, $"Inspecting the 65 MiB file automatically allocated {allocated} B.");
        Assert.Equal(new FileInfo(path).Length, info.SourceLengthBytes);
    }

    /// <summary>The threshold selects the lazy path at or above it and the full-read path below it.</summary>
    [Fact]
    public async Task Automatic_threshold_boundary_selects_lazy_or_full_read()
    {
        var bytes = PdfContentFixtures.TextPages();
        await using var lazyStream = new PaddedPdfStream(bytes, 512 * 1024);
        var length = lazyStream.Length;
        var lazyInfo = await new PdfDocumentReader(AutomaticOptions(length))
            .ReadAsync("boundary.pdf", lazyStream, null, Token);

        Assert.Equal(2, lazyInfo.PageCount);
        Assert.True(lazyStream.BytesRead < length, $"The threshold boundary read {lazyStream.BytesRead} of {length} bytes; expected the lazy path.");

        await using var fullStream = new PaddedPdfStream(bytes, 512 * 1024);
        var fullInfo = await new PdfDocumentReader(AutomaticOptions(length + 1))
            .ReadAsync("boundary.pdf", fullStream, null, Token);

        Assert.Equal(2, fullInfo.PageCount);
        Assert.Equal(length, fullStream.BytesRead);
    }

    /// <summary>Default options and explicit flags keep their backwards-compatible semantics.</summary>
    [Fact]
    public async Task Default_and_explicit_options_keep_their_existing_semantics()
    {
        var encrypted = await File.ReadAllBytesAsync(TestAssets.Encrypted, Token);

        var defaultInfo = await new PdfDocumentReader().ReadAsync(
            "Encrypted.pdf",
            new MemoryStream(encrypted),
            TestAssets.EncryptedUserPassword,
            Token);
        Assert.True(defaultInfo.IsReadable);

        var forcedOptions = PdfEngineOptions.Default with
        {
            UseSeekBasedRead = true,
            UseAutomaticSeekBasedRead = true,
            AutomaticSeekBasedReadThresholdBytes = 0,
        };
        var refused = await Assert.ThrowsAsync<PdfUnsupportedFeatureException>(() =>
            new PdfDocumentReader(forcedOptions).ReadAsync("Encrypted.pdf", new MemoryStream(encrypted), null, Token));
        Assert.Equal("seek-based read of encrypted documents", refused.Feature);

        await using var huge = new PaddedPdfStream(PdfContentFixtures.TextPages(), 600 * 1024 * 1024);
        var oversized = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader().ReadAsync("huge.pdf", huge, null, Token));
        Assert.Contains("configured limit", oversized.Detail, StringComparison.Ordinal);

        var reader = new PdfDocumentReader(AutomaticOptions(1000));
        Assert.True(reader.PrefersSeekBasedRead);
        Assert.True(reader.PrefersSeekBasedReadFor(1000));
        Assert.False(reader.PrefersSeekBasedReadFor(999));
        Assert.False(reader.PrefersSeekBasedReadFor(-1));
        Assert.False(new PdfDocumentReader().PrefersSeekBasedRead);
    }

    /// <summary>Automatic selection falls back to the full-read path for an encrypted document within the limit.</summary>
    [Fact]
    public async Task Automatic_encrypted_document_falls_back_and_refuses_when_over_max_source_bytes()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.Encrypted, Token);
        var baseline = await new PdfDocumentReader().ReadAsync(
            "Encrypted.pdf",
            new MemoryStream(bytes),
            TestAssets.EncryptedUserPassword,
            Token);
        var automatic = await new PdfDocumentReader(AutomaticOptions()).ReadAsync(
            "Encrypted.pdf",
            new TrackingSeekableStream(bytes),
            TestAssets.EncryptedUserPassword,
            Token);

        Assert.True(automatic.IsReadable);
        Assert.Equal(baseline.PageCount, automatic.PageCount);
        Assert.Equal(baseline.Metadata, automatic.Metadata);
        Assert.Equal(baseline.Pages, automatic.Pages);
        Assert.Equal(baseline.Warnings, automatic.Warnings);

        var overLimit = AutomaticOptions() with { MaxSourceBytes = 1024 };
        var exception = await Assert.ThrowsAsync<PdfUnsupportedFeatureException>(() =>
            new PdfDocumentReader(overLimit).ReadAsync("Encrypted.pdf", new TrackingSeekableStream(bytes), null, Token));
        Assert.Equal("seek-based read of encrypted documents", exception.Feature);
        Assert.Contains("MaxSourceBytes", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Automatic selection follows the damaged-xref fallback and refusal rules.</summary>
    [Fact]
    public async Task Automatic_damaged_xref_falls_back_and_refuses_when_over_max_source_bytes()
    {
        var bytes = WithBrokenStartXref(await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token));
        var baseline = await new PdfDocumentReader().ReadAsync("damaged.pdf", new MemoryStream(bytes), null, Token);
        var automatic = await new PdfDocumentReader(AutomaticOptions()).ReadAsync(
            "damaged.pdf",
            new TrackingSeekableStream(bytes),
            null,
            Token);

        Assert.Equal(baseline.PageCount, automatic.PageCount);
        Assert.Equal(baseline.Metadata, automatic.Metadata);
        Assert.Equal(baseline.Pages, automatic.Pages);
        Assert.Equal(baseline.Warnings.Select(warning => warning.Kind), automatic.Warnings.Select(warning => warning.Kind));
        Assert.Contains(automatic.Warnings, warning => warning.Kind == PdfWarningKind.CrossReferenceRebuilt);

        var overLimit = AutomaticOptions() with { MaxSourceBytes = 64 * 1024 };
        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(overLimit).ReadAsync("damaged.pdf", new TrackingSeekableStream(bytes), null, Token));
        Assert.Contains("MaxSourceBytes", exception.Detail, StringComparison.Ordinal);
    }

    /// <summary>A non-seekable stream keeps the full-read path under automatic selection, including its limit.</summary>
    [Fact]
    public async Task Automatic_non_seekable_stream_keeps_the_full_read_path()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var baseline = await new PdfDocumentReader().ReadAsync("SafeWebCore.pdf", new MemoryStream(bytes), null, Token);
        var automatic = await new PdfDocumentReader(AutomaticOptions()).ReadAsync(
            "SafeWebCore.pdf",
            new NonSeekableStream(bytes),
            null,
            Token);

        Assert.Equal(baseline.PageCount, automatic.PageCount);
        Assert.Equal(baseline.Metadata, automatic.Metadata);
        Assert.Equal(baseline.Pages, automatic.Pages);
        Assert.Equal(baseline.Warnings, automatic.Warnings);

        var overLimit = AutomaticOptions() with { MaxSourceBytes = 64 * 1024 };
        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(overLimit).ReadAsync("SafeWebCore.pdf", new NonSeekableStream(bytes), null, Token));
        Assert.Contains("configured limit", exception.Detail, StringComparison.Ordinal);
    }

    /// <summary>Automatic selection reads a seekable source past the default MaxSourceBytes without materialising it.</summary>
    [Fact]
    public async Task Automatic_selection_reads_a_560_megabyte_seekable_source_past_max_source_bytes()
    {
        var bytes = PdfContentFixtures.TextPages();
        await using var stream = new PaddedPdfStream(bytes, 560L * 1024 * 1024);
        var info = await new PdfDocumentReader(AutomaticOptions())
            .ReadAsync("large.pdf", stream, null, Token);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(stream.Length, info.SourceLengthBytes);
        Assert.True(info.SourceLengthBytes > PdfEngineOptions.Default.MaxSourceBytes);
        Assert.True(stream.BytesRead < 4 * 1024 * 1024);
    }

    /// <summary>Inspection, text, glyphs, merge and edit through the automatic path match the full-read path.</summary>
    [Fact]
    public async Task Automatic_selection_matches_the_full_read_path_for_inspect_text_glyphs_merge_and_edit()
    {
        var path = TestAssets.SafeWebCore;
        var fullOptions = PdfEngineOptions.Default;
        var automaticOptions = AutomaticOptions();
        var fullInfo = await new PdfInspectorService(new PdfDocumentReader(fullOptions)).InspectAsync(new PdfFileSource(path), cancellationToken: Token);
        var automaticInfo = await new PdfInspectorService(new PdfDocumentReader(automaticOptions)).InspectAsync(new PdfFileSource(path), cancellationToken: Token);
        Assert.Equal(fullInfo.PageCount, automaticInfo.PageCount);
        Assert.Equal(fullInfo.Version, automaticInfo.Version);
        Assert.Equal(fullInfo.Metadata, automaticInfo.Metadata);
        Assert.Equal(fullInfo.Pages, automaticInfo.Pages);
        Assert.Equal(fullInfo.Warnings, automaticInfo.Warnings);

        var bytes = PdfContentFixtures.TextPages();
        var baselineText = await new PdfPageContentReader(fullOptions).ReadTextAsync(
            "small.pdf",
            new MemoryStream(bytes),
            PageRange.Single(1),
            null,
            Token);
        var automaticText = await new PdfPageContentReader(automaticOptions).ReadTextAsync(
            "small.pdf",
            new MemoryStream(bytes),
            PageRange.Single(1),
            null,
            Token);
        Assert.Equal(baselineText.Warnings, automaticText.Warnings);
        Assert.Equal(
            baselineText.Items.Select(block => (block.Text, block.BoundingBox)),
            automaticText.Items.Select(block => (block.Text, block.BoundingBox)));

        var baselineGlyphs = await new PdfPageContentReader(fullOptions).ReadGlyphsAsync(
            "small.pdf",
            new MemoryStream(bytes),
            PageRange.Single(1),
            null,
            Token);
        var automaticGlyphs = await new PdfPageContentReader(automaticOptions).ReadGlyphsAsync(
            "small.pdf",
            new MemoryStream(bytes),
            PageRange.Single(1),
            null,
            Token);
        Assert.Equal(baselineGlyphs.Warnings, automaticGlyphs.Warnings);
        Assert.Equal(baselineGlyphs.Items, automaticGlyphs.Items);

        var mergeOutput = MergeOutputOptions.Default with
        {
            ModificationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var mergePlan = MergePlan.Create().AddFile(path, pages: "1,6").WithOutput(mergeOutput);
        var fullMerge = new PdfMergerService(new PdfDocumentReader(fullOptions), new PdfMergeEngine(fullOptions));
        var automaticMerge = new PdfMergerService(new PdfDocumentReader(automaticOptions), new PdfMergeEngine(automaticOptions));
        Assert.Equal(
            await fullMerge.MergeToBytesAsync(mergePlan, Token),
            await automaticMerge.MergeToBytesAsync(mergePlan, Token));

        var editOutput = PdfEditOutputOptions.Default with
        {
            ModificationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
            DocumentId = "automatic-edit",
        };
        var editPlan = PdfEditPlan.Create(editOutput).RotatePage(1, PageRotation.Clockwise90);
        var fullEdit = new PdfDocumentEditorService(new PdfDocumentReader(fullOptions), new PdfEditEngine(fullOptions));
        var automaticEdit = new PdfDocumentEditorService(new PdfDocumentReader(automaticOptions), new PdfEditEngine(automaticOptions));
        Assert.Equal(
            await fullEdit.ApplyToArrayAsync(new PdfFileSource(path), editPlan, cancellationToken: Token),
            await automaticEdit.ApplyToArrayAsync(new PdfFileSource(path), editPlan, cancellationToken: Token));
    }

    /// <summary>Automatic selection honours cancellation, the byte budget and the deadline.</summary>
    [Fact]
    public async Task Automatic_selection_honours_cancellation_budget_and_deadline()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new PdfDocumentReader(AutomaticOptions()).ReadAsync("cancelled.pdf", new TrackingSeekableStream(bytes), null, cancelled.Token));

        var budget = await Assert.ThrowsAsync<PdfReadLimitException>(() =>
            new PdfDocumentReader(AutomaticOptions() with { MaxSeekReadBytes = PageSize })
                .ReadAsync("budget.pdf", new TrackingSeekableStream(bytes), null, Token));
        Assert.Contains("MaxSeekReadBytes", budget.Detail, StringComparison.Ordinal);

        var deadline = await Assert.ThrowsAsync<PdfReadLimitException>(() =>
            new PdfDocumentReader(AutomaticOptions() with { SeekReadTimeout = TimeSpan.FromMilliseconds(10) })
                .ReadAsync("slow.pdf", new SlowStream(bytes), null, Token));
        Assert.Contains("SeekReadTimeout", deadline.Detail, StringComparison.Ordinal);
    }

    /// <summary>An automatic read leaves the caller's stream open and reusable.</summary>
    [Fact]
    public async Task Automatic_read_leaves_the_callers_stream_open()
    {
        var bytes = PdfContentFixtures.TextPages();
        await using var stream = new MemoryStream(bytes, writable: false);
        var reader = new PdfDocumentReader(AutomaticOptions());

        var first = await reader.ReadAsync("small.pdf", stream, null, Token);
        Assert.Equal(2, first.PageCount);
        Assert.True(stream.CanRead);
        Assert.Equal(bytes.Length, stream.Length);

        stream.Position = 0;
        var second = await reader.ReadAsync("small.pdf", stream, null, Token);
        Assert.Equal(first.PageCount, second.PageCount);
    }

    private static string CreatePaddedFile(string path, byte[] document, long padding)
    {
        var at = document.AsSpan().LastIndexOf("startxref"u8);
        using var output = File.Create(path);
        output.Write(document.AsSpan(0, at));
        output.SetLength(at + padding);
        output.Position = at + padding;
        output.Write(document.AsSpan(at));
        return path;
    }
}
