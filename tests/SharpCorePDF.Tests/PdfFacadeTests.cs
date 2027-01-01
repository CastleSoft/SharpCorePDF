using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Entities;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Extensions;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>Tests of the task-oriented facade, its limits, delegation and parity with the layered API.</summary>
public sealed class PdfFacadeTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";

    private const string LogoPng =
        "iVBORw0KGgoAAAANSUhEUgAAAJgAAABXCAYAAAD4fIxAAAAA6klEQVR42u3awQkAIAwEwevEPmwm/VehLzsQDDgH20CYZ5LLG7OWdApgAkyAASbABJgAA0yACTABBpgAE2ACDDABJsAcVYAJMAEGmAATYAIMMAEmwAQYYAJMgEmACTABBpgAE2ACDDABJsAEGGACTIC16vUAAwwwwAADDDDAAAMMMMAAAwwwwAADDDDAAAMMMMAAAwwwwAADDDDAAAPMP5gAE2CACTABJsAAE2ACTIABJsAEmAADTIAJMAkwASbAABNgAkyAASbABJgAA0yACTABBpgAE2CACTABJsAAE2ACTIABJsAEmP5sA9V2M2TFwZ3JAAAAAElFTkSuQmCC";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfFacadeOptions FixedOptions() =>
        PdfFacadeOptions.Default.WithFixedIdentity(Moment, DocumentId);

    /// <summary>A merge with a cover and logo matches the same merge written through the layered API byte for byte.</summary>
    [Fact]
    public async Task Merge_with_cover_and_logo_matches_the_layered_api()
    {
        using var folder = TestAssets.NewTemporaryFolder("facade-cover-parity");
        var first = WriteFixture(folder, "first.pdf", await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token));
        var second = WriteFixture(folder, "second.pdf", await File.ReadAllBytesAsync(TestAssets.Outlined, Token));
        var output = folder.File("facade.pdf");
        var logo = Convert.FromBase64String(LogoPng);
        var cover = new PdfCoverPage
        {
            Title = "Monthly report",
            Subtitle = "January 2027",
            Body = "Prepared for review",
            LogoBytes = logo,
            Author = "SharpCorePDF",
        };

        var result = await PdfTasks.MergeFilesAsync([first, second], output, cover, FixedOptions(), Token);

        var options = FixedOptions();
        var coverBytes = BuildCover(cover, options);
        var directPlan = MergePlan.Create(options.MergeOutput with { ModificationDate = Moment })
            .AddSource(PdfSource.Create(new PdfByteArraySource(coverBytes, "cover.pdf")))
            .AddFile(first)
            .AddFile(second);
        using var expected = new MemoryStream();
        var directOptions = options.EngineOptions;
        var directMerger = new PdfMergerService(new PdfDocumentReader(directOptions), new PdfMergeEngine(directOptions));
        var directResult = await directMerger.MergeAsync(directPlan, expected, Token);

        Assert.Equal(directResult.PageCount, result.PageCount);
        Assert.Equal(directResult.Warnings, result.Warnings);
        Assert.Equal(expected.ToArray(), await File.ReadAllBytesAsync(output, Token));

        var facadeAgain = await PdfTasks.MergeFilesToBytesAsync([first, second], cover, FixedOptions(), Token);
        Assert.Equal(expected.ToArray(), facadeAgain);
    }

    /// <summary>The documented 100-file default limit succeeds, and the 101st file is refused with a clear limit.</summary>
    [Fact]
    public async Task Merge_accepts_100_files_and_refuses_101()
    {
        using var folder = TestAssets.NewTemporaryFolder("facade-100-files");
        var onePage = PdfDocumentBuilder
            .Create(PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = DocumentId })
            .AddPage(PdfPageSize.A5, page => page.DrawText(
                "page",
                20,
                20,
                PdfTypeface.Standard(StandardFont.Helvetica),
                10))
            .ToArray();
        var paths = new List<string>(101);

        for (var index = 0; index < 101; index++)
        {
            var path = folder.File($"file-{index:000}.pdf");
            await File.WriteAllBytesAsync(path, onePage, Token);
            paths.Add(path);
        }

        var result = await PdfTasks.MergeFilesToBytesAsync(paths.Take(100), options: FixedOptions(), cancellationToken: Token);
        var info = await PdfTasks.InspectAsync(new PdfByteArraySource(result, "100-files.pdf"), options: FixedOptions(), cancellationToken: Token);

        Assert.Equal(100, info.PageCount);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.MergeFilesToBytesAsync(paths, options: FixedOptions(), cancellationToken: Token));

        Assert.Contains("MaxFiles limit of 100", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A merge whose sources exceed the explicit total page or byte limit is refused before output.</summary>
    [Fact]
    public async Task Merge_refuses_when_the_total_page_or_byte_limit_is_exceeded()
    {
        using var folder = TestAssets.NewTemporaryFolder("facade-limits");
        var first = WriteFixture(folder, "first.pdf", await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token));
        var second = WriteFixture(folder, "second.pdf", await File.ReadAllBytesAsync(TestAssets.Outlined, Token));

        using var pageOutput = new MemoryStream();
        var pageOptions = FixedOptions() with { MaxTotalPages = 2 };
        var pages = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.MergeSourcesAsync([PdfFileSource.From(first), PdfFileSource.From(second)], pageOutput, options: pageOptions, cancellationToken: Token));
        Assert.Contains("MaxTotalPages limit of 2", pages.Message, StringComparison.Ordinal);
        Assert.Equal(0, pageOutput.Length);

        using var byteOutput = new MemoryStream();
        var byteOptions = FixedOptions() with { MaxTotalInputBytes = 100 };
        var bytes = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.MergeSourcesAsync([PdfFileSource.From(first)], byteOutput, options: byteOptions, cancellationToken: Token));
        Assert.Contains("MaxTotalInputBytes limit of 100", bytes.Message, StringComparison.Ordinal);
        Assert.Equal(0, byteOutput.Length);
    }

    /// <summary>Inspect and selected-page text match the layered API, including the seek-based low-memory default.</summary>
    [Fact]
    public async Task Inspect_and_read_text_match_the_layered_api()
    {
        using var folder = TestAssets.NewTemporaryFolder("facade-read");
        var path = WriteFixture(folder, "text.pdf", PdfContentFixtures.TextPages());
        var options = FixedOptions();
        var lowMemory = options.EngineOptions with { UseSeekBasedRead = true };

        var facadeInfo = await PdfTasks.InspectAsync(path, options: options, cancellationToken: Token);
        var directInfo = await new PdfInspectorService(new PdfDocumentReader(lowMemory))
            .InspectAsync(PdfFileSource.From(path), cancellationToken: Token);
        Assert.Equal(directInfo.PageCount, facadeInfo.PageCount);
        Assert.Equal(directInfo.Version, facadeInfo.Version);
        Assert.Equal(directInfo.Metadata, facadeInfo.Metadata);
        Assert.Equal(directInfo.Pages, facadeInfo.Pages);
        Assert.Equal(directInfo.Warnings, facadeInfo.Warnings);
        Assert.Equal(directInfo.SourceLengthBytes, facadeInfo.SourceLengthBytes);

        var facadeText = await PdfTasks.ReadTextAsync(path, "2", options: options, cancellationToken: Token);
        var directText = await new PdfContentReaderService(new PdfPageContentReader(lowMemory))
            .ReadTextAsync(PdfFileSource.From(path), PageRange.Single(2), cancellationToken: Token);
        Assert.Equal(directText.Items.Select(block => block.Text), facadeText.Items.Select(block => block.Text));
        Assert.Equal(directText.Items.Select(block => block.BoundingBox), facadeText.Items.Select(block => block.BoundingBox));
        Assert.Equal(directText.Warnings, facadeText.Warnings);
        Assert.Equal("Page two", Assert.Single(facadeText.Items).Text);

        var sync = PdfTasks.ReadText(path, "1", options: options, cancellationToken: Token);
        Assert.Equal("Page one", Assert.Single(sync.Items).Text);
        Assert.Equal(directInfo.PageCount, PdfTasks.Inspect(path, options: options, cancellationToken: Token).PageCount);
    }

    /// <summary>An encrypted document falls back from the seek path when it is given its password.</summary>
    [Fact]
    public async Task Encrypted_document_reads_with_a_password_through_the_low_memory_default()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.Encrypted, Token);
        var options = FixedOptions();

        var locked = await PdfTasks.InspectAsync(new PdfByteArraySource(bytes, "Encrypted.pdf"), options: options, cancellationToken: Token);
        Assert.False(locked.IsReadable);

        var opened = await PdfTasks.InspectAsync(
            new PdfByteArraySource(bytes, "Encrypted.pdf"),
            password: TestAssets.EncryptedUserPassword,
            options: options,
            cancellationToken: Token);
        Assert.True(opened.IsReadable);

        var text = await PdfTasks.ReadTextAsync(
            new PdfByteArraySource(bytes, "Encrypted.pdf"),
            password: TestAssets.EncryptedUserPassword,
            options: options,
            cancellationToken: Token);
        var direct = await new PdfContentReaderService(new PdfPageContentReader())
            .ReadTextAsync(
                new PdfByteArraySource(bytes, "Encrypted.pdf"),
                PageRange.All,
                TestAssets.EncryptedUserPassword,
                Token);
        Assert.Equal(direct.Items, text.Items);
        Assert.Equal(direct.Warnings, text.Warnings);
    }

    /// <summary>Cancellation stays an <see cref="OperationCanceledException"/> through the facade.</summary>
    [Fact]
    public async Task Cancellation_surfaces_as_operation_cancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PdfTasks.MergeFilesToBytesAsync([TestAssets.SafeWebCore], options: FixedOptions(), cancellationToken: cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PdfTasks.InspectAsync(TestAssets.SafeWebCore, options: FixedOptions(), cancellationToken: cancelled.Token));
    }

    /// <summary>A cover needs content, and states one logo source at a time.</summary>
    [Fact]
    public async Task Cover_validation_rejects_empty_and_ambiguous_covers()
    {
        using var folder = TestAssets.NewTemporaryFolder("facade-cover-validation");
        var path = WriteFixture(folder, "input.pdf", PdfContentFixtures.TextPages());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            PdfTasks.MergeFilesToBytesAsync([path], new PdfCoverPage(), options: FixedOptions(), cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            PdfTasks.MergeFilesToBytesAsync(
                [path],
                new PdfCoverPage { Title = "x", LogoBytes = new byte[] { 1 }, LogoPath = path },
                options: FixedOptions(),
                cancellationToken: Token));
    }

    /// <summary>A streamed report written to a file matches the same report rendered to a stream.</summary>
    [Fact]
    public async Task Render_report_to_file_matches_stream_rendering()
    {
        using var folder = TestAssets.NewTemporaryFolder("facade-report");
        var destination = folder.File("report.pdf");
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(300, 200),
            Margins = PdfReportMargins.Uniform(10),
            Footer = PdfReportBand.Text(
                "{page} / {pages}",
                new PdfTextStyle(PdfTypeface.Standard(StandardFont.Helvetica), 10, leading: 10)),
        }).AddParagraph("Facade report", new PdfTextStyle(PdfTypeface.Standard(StandardFont.Helvetica), 10, leading: 12));
        var options = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = DocumentId },
            },
        };

        await PdfTasks.RenderReportToFileAsync(layout, destination, options, Token);

        using var stream = new MemoryStream();
        await layout.RenderAsync(stream, options with { WriterOptions = options.WriterOptions with { LeaveOpen = true } }, Token);
        Assert.Equal(stream.ToArray(), await File.ReadAllBytesAsync(destination, Token));
    }

    private static string WriteFixture(TestAssets.TemporaryFolder folder, string name, byte[] bytes)
    {
        var path = folder.File(name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] BuildCover(PdfCoverPage cover, PdfFacadeOptions options)
    {
        var title = PdfTypeface.Standard(StandardFont.HelveticaBold);
        var text = PdfTypeface.Standard(StandardFont.Helvetica);

        return PdfDocumentBuilder
            .Create(options.Authoring)
            .WithMetadata(new PdfMetadata
            {
                Title = cover.Title,
                Author = cover.Author,
                Subject = cover.Subject,
                Creator = "SharpCorePDF",
            })
            .AddPage(cover.PageSize, canvas =>
            {
                var y = 204d;
                canvas.DrawImage(cover.LogoBytes!.Value, cover.LogoX, cover.LogoY, cover.LogoWidth, cover.LogoHeight);
                canvas.DrawText(cover.Title!, 48, y, title, 26);
                y += 46;
                canvas.DrawText(cover.Subtitle!, 48, y, text, 14);
                y += 36;
                canvas.DrawText(cover.Body!, 48, y, text, 11);
            })
            .ToArray();
    }
}
