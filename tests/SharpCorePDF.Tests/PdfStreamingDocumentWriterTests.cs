using System.Text;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;
using PdfMatrix = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Tests;

/// <summary>Tests of the forward-only, bounded-memory streaming authoring writer.</summary>
public sealed partial class PdfStreamingDocumentWriterTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfTypeface Helvetica => PdfTypeface.Standard(StandardFont.Helvetica);

    private static PdfTypeface EmbeddedFace =>
        PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));

    private static PdfAuthoringOptions Authoring(PdfContentCompression compression = PdfContentCompression.None) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static PdfStreamingWriterOptions Options(
        PdfContentCompression compression = PdfContentCompression.None,
        bool leaveOpen = true,
        int bufferSize = 64 * 1024,
        int maxPages = 100_000,
        int maxPageContentBytes = 16 * 1024 * 1024) =>
        new()
        {
            Authoring = Authoring(compression),
            LeaveOpen = leaveOpen,
            BufferSize = bufferSize,
            MaxPages = maxPages,
            MaxPageContentBytes = maxPageContentBytes,
        };

    private static async Task<PdfDocumentInfo> InspectAsync(byte[] bytes) =>
        await new PdfInspectorService(new PdfDocumentReader()).InspectAsync(
            new PdfByteArraySource(bytes, "streamed.pdf"),
            cancellationToken: Token);

    private static async Task<string> PlainTextAsync(byte[] bytes, PageRange range)
    {
        var result = await new PdfContentReaderService(new PdfPageContentReader()).ReadTextAsync(
            new PdfByteArraySource(bytes, "streamed.pdf"),
            range,
            cancellationToken: Token);

        return string.Join("\n", result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text));
    }

    private static PdfStream ContentStream(byte[] bytes, int pageIndex = 0)
    {
        var reader = new PdfFileReader(bytes, "streamed.pdf", PdfEngineOptions.Default);
        return Assert.IsType<PdfStream>(reader.Resolve(reader.Pages[pageIndex].Dictionary.Get("Contents")));
    }

    private static async Task<byte[]> BuildAsync(
        PdfStreamingWriterOptions options,
        Func<PdfStreamingDocumentWriter, Task> write)
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);
        await write(writer);
        await writer.CompleteAsync(Token);
        return destination.ToArray();
    }

    /// <summary>A single streamed page opens, has its geometry and text, and matches the builder's bytes.</summary>
    [Fact]
    public async Task Writes_a_page_that_reads_back_and_matches_the_in_memory_builder()
    {
        var streamed = await BuildAsync(Options(), async writer =>
        {
            var page = writer.BeginPage(PdfPageSize.A4);
            page.DrawText("Hello streamed world", 72, 72, Helvetica, 12);
            page.DrawRectangle(new PdfRectangle(10, 10, 60, 60), new PdfPaint(PdfColor.Black), stroke: null);
            await writer.CompletePageAsync(Token);
        });

        var built = PdfDocumentBuilder.Create(Authoring())
            .AddPage(PdfPageSize.A4, page => page
                .DrawText("Hello streamed world", 72, 72, Helvetica, 12)
                .DrawRectangle(new PdfRectangle(10, 10, 60, 60), new PdfPaint(PdfColor.Black), stroke: null))
            .ToArray();

        var info = await InspectAsync(streamed);

        Assert.True(info.IsReadable);
        Assert.Equal(1, info.PageCount);
        Assert.Equal(595.276, info.Pages[0].Size.WidthPoints, 0.001);
        Assert.Equal(841.89, info.Pages[0].Size.HeightPoints, 0.001);
        Assert.Equal("Hello streamed world", await PlainTextAsync(streamed, PageRange.All));
        Assert.Equal(built, streamed);
    }

    /// <summary>Every drawing call of the streaming page produces the same output as the canvas.</summary>
    [Fact]
    public async Task Streaming_page_drawing_surface_matches_the_builder()
    {
        var logo = TestPng.Rgba(24, 12, (x, y) => ((byte)(x * 10), (byte)(y * 20), (byte)120, x < 4 ? (byte)0 : (byte)255));
        var embedded = EmbeddedFace;
        var style = new PdfTextStyle(Helvetica, 11, PdfColor.Black, leading: 14, characterSpacing: 0.5, wordSpacing: 1, horizontalScale: 90, rise: 2);
        var layout = new PdfTextLayout(
            style,
            [new PdfTextLine("Layout line", new PdfPoint(0, 12), 60, 12)],
            new PdfRectangle(0, 0, 60, 20),
            14);
        var path = new PdfPath(
            [new PdfPathSegment.MoveTo(new PdfPoint(5, 5)), new PdfPathSegment.LineTo(new PdfPoint(30, 10))]);
        var fill = new PdfPaint(PdfColor.FromRgb(0x1F, 0x3A, 0x5F));
        var stroke = new PdfStroke(PdfPaint.Black, width: 1.5, dashArray: [4, 2]);

        var built = PdfDocumentBuilder.Create(Authoring())
            .AddPage(PdfPageSize.Letter, page => page
                .DrawText("Accented: é è à", 40, 40, embedded, 12)
                .DrawText("Colored line", 40, 50, embedded, 12, PdfColor.FromRgb(200, 30, 10))
                .DrawTextLayout(layout, new PdfPoint(40, 60))
                .DrawLine(new PdfPoint(10, 10), new PdfPoint(100, 10), stroke)
                .DrawRectangle(new PdfRectangle(10, 20, 80, 50), fill, stroke)
                .DrawEllipse(new PdfRectangle(20, 60, 90, 90), fill, stroke: null)
                .DrawPath(path, fill, stroke)
                .SaveState()
                .SetTransform(PdfMatrix.Translate(5, 5))
                .SetClip(path)
                .SetAlpha(0.5, PdfBlendMode.Multiply)
                .SetFillColor("DeviceCMYK", [0.1, 0.2, 0.3, 0.4])
                .FillPath(path)
                .SetStrokeColor("DeviceRGB", [1, 0, 0])
                .StrokePath(path)
                .DrawImage(logo, 120, 40, 48, 24)
                .DrawImage(logo, 180, 40)
                .DrawImage(PdfImage.Open(logo), 200, 40, 48, 24)
                .DrawImage(PdfImage.Open(logo), 260, 40)
                .RestoreState())
            .ToArray();

        var streamed = await BuildAsync(Options(), async writer =>
        {
            var page = writer.BeginPage(PdfPageSize.Letter);
            page.DrawText("Accented: é è à", 40, 40, embedded, 12)
                .DrawText("Colored line", 40, 50, embedded, 12, PdfColor.FromRgb(200, 30, 10))
                .DrawTextLayout(layout, new PdfPoint(40, 60))
                .DrawLine(new PdfPoint(10, 10), new PdfPoint(100, 10), stroke)
                .DrawRectangle(new PdfRectangle(10, 20, 80, 50), fill, stroke)
                .DrawEllipse(new PdfRectangle(20, 60, 90, 90), fill, stroke: null)
                .DrawPath(path, fill, stroke)
                .SaveState()
                .SetTransform(PdfMatrix.Translate(5, 5))
                .SetClip(path)
                .SetAlpha(0.5, PdfBlendMode.Multiply)
                .SetFillColor("DeviceCMYK", [0.1, 0.2, 0.3, 0.4])
                .FillPath(path)
                .SetStrokeColor("DeviceRGB", [1, 0, 0])
                .StrokePath(path)
                .DrawImage(logo, 120, 40, 48, 24)
                .DrawImage(logo, 180, 40)
                .DrawImage(PdfImage.Open(logo), 200, 40, 48, 24)
                .DrawImage(PdfImage.Open(logo), 260, 40)
                .RestoreState();
            await writer.CompletePageAsync(Token);
        });

        Assert.Equal(built, streamed);

        var info = await InspectAsync(streamed);
        Assert.Equal(1, info.PageCount);
        Assert.Contains("Accented", await PlainTextAsync(streamed, PageRange.All));
        Assert.Contains("Layout line", await PlainTextAsync(streamed, PageRange.All));
    }

    /// <summary>Flate content is emitted with the filter and decodes to the uncompressed operators.</summary>
    [Fact]
    public async Task Compresses_streamed_content_with_flate()
    {
        var uncompressed = await BuildAsync(Options(PdfContentCompression.None), async writer =>
        {
            var page = writer.BeginPage(PdfPageSize.A4);
            for (var line = 0; line < 20; line++)
            {
                page.DrawText($"Line {line} of the streamed report with enough repeated text to compress", 72, 72 + (line * 14), Helvetica, 12);
            }

            await writer.CompletePageAsync(Token);
        });

        var compressed = await BuildAsync(Options(PdfContentCompression.Flate), async writer =>
        {
            var page = writer.BeginPage(PdfPageSize.A4);
            for (var line = 0; line < 20; line++)
            {
                page.DrawText($"Line {line} of the streamed report with enough repeated text to compress", 72, 72 + (line * 14), Helvetica, 12);
            }

            await writer.CompletePageAsync(Token);
        });

        Assert.True(compressed.Length < uncompressed.Length);
        Assert.Null(ContentStream(uncompressed).Dictionary.Get("Filter"));
        Assert.Equal("FlateDecode", ContentStream(compressed).Dictionary.GetName("Filter"));
        Assert.Equal(
            ContentStream(uncompressed).Raw.ToArray(),
            PdfFilters.Decode(ContentStream(compressed), "streamed.pdf"));
        Assert.Contains("Line 19", await PlainTextAsync(compressed, PageRange.All));
    }

    /// <summary>Fixed identity metadata makes two streamed builds byte-identical, compressed or not.</summary>
    [Theory]
    [InlineData(PdfContentCompression.None)]
    [InlineData(PdfContentCompression.Flate)]
    public async Task Streamed_output_is_deterministic_with_fixed_identity(PdfContentCompression compression)
    {
        Task<byte[]> Build(PdfAuthoringOptions authoring) => BuildAsync(
            Options(compression) with { Authoring = authoring },
            async writer =>
            {
                writer.WithMetadata(new PdfMetadata { Title = "Statement", Author = "Tests" });
                var page = writer.BeginPage(PdfPageSize.A4);
                page.DrawText("Deterministic stream", 72, 72, Helvetica, 12);
                await writer.CompletePageAsync(Token);
            });

        var first = await Build(Authoring(compression));
        var second = await Build(Authoring(compression));

        Assert.Equal(first, second);
        Assert.NotEqual(first, await Build(Authoring(compression) with { CreationDate = Moment.AddMinutes(1) }));
    }

    /// <summary>Metadata is written once and read back from the streamed document.</summary>
    [Fact]
    public async Task Writes_the_document_metadata()
    {
        var bytes = await BuildAsync(Options(), async writer =>
        {
            writer.WithMetadata(new PdfMetadata
            {
                Title = "Streamed title",
                Author = "Streamed author",
                Subject = "Subject",
                Keywords = "one two",
                Creator = "Tests",
            });
            var page = writer.BeginPage(PdfPageSize.A4);
            page.DrawText("Metadata", 72, 72, Helvetica, 12);
            await writer.CompletePageAsync(Token);
        });

        var info = await InspectAsync(bytes);

        Assert.Equal("Streamed title", info.Metadata.Title);
        Assert.Equal("Streamed author", info.Metadata.Author);
        Assert.Equal("Subject", info.Metadata.Subject);
        Assert.Equal("one two", info.Metadata.Keywords);
        Assert.Equal("Tests", info.Metadata.Creator);
        Assert.Contains("SharpCorePDF", info.Metadata.Producer);
    }

    /// <summary>A thousand streamed pages read back with the expected text and reopen cleanly.</summary>
    [Fact]
    public async Task Writes_a_thousand_page_statement()
    {
        var body = EmbeddedFace;
        const int PageCount = 1000;

        var bytes = await BuildAsync(Options(PdfContentCompression.Flate), async writer =>
        {
            for (var index = 0; index < PageCount; index++)
            {
                var number = index + 1;
                var page = writer.BeginPage(PdfPageSize.Letter);
                page.DrawText($"Statement page {number} of {PageCount}", 40, 36, body, 10);

                for (var line = 1; line <= 40; line++)
                {
                    page.DrawText($"Line {line:00} of statement {number:0000} for account 1234567890", 40, 60 + (line * 14), body, 9);
                }

                page.DrawText("End of statement", 40, 660, body, 9);
                await writer.CompletePageAsync(Token);
            }
        });

        var info = await InspectAsync(bytes);

        Assert.True(info.IsReadable);
        Assert.Equal(PageCount, info.PageCount);
        Assert.Equal(612, info.Pages[0].Size.WidthPoints, 0.001);
        Assert.Equal(792, info.Pages[999].Size.HeightPoints, 0.001);
        Assert.Contains("Statement page 1 of 1000", await PlainTextAsync(bytes, PageRange.Single(1)));
        Assert.Contains("Line 40 of statement 0001", await PlainTextAsync(bytes, PageRange.Single(1)));
        Assert.Contains("Statement page 1000 of 1000", await PlainTextAsync(bytes, PageRange.Single(1000)));
        Assert.Contains("End of statement", await PlainTextAsync(bytes, PageRange.Single(1000)));
    }

    /// <summary>The writer enforces the page limit before starting another page.</summary>
    [Fact]
    public async Task Refuses_a_page_past_the_limit()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options(maxPages: 1));

        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Only page", 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);

        var error = Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
        Assert.Contains("limit of 1 pages", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A page whose content passes the byte limit is refused while it is drawn.</summary>
    [Fact]
    public async Task Refuses_a_page_past_the_content_limit()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options(maxPageContentBytes: 1024));
        var page = writer.BeginPage(PdfPageSize.A4);

        var error = Assert.Throws<InvalidOperationException>(() =>
            page.DrawText(new string('A', 2000), 72, 72, Helvetica, 12));

        Assert.Contains("MaxPageContentBytes", error.Message, StringComparison.Ordinal);
        await writer.DisposeAsync();
    }

    /// <summary>An active page must be completed before another starts, and a completed page cannot be drawn on.</summary>
    [Fact]
    public async Task Enforces_the_page_lifecycle()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());

        var first = writer.BeginPage(PdfPageSize.A4);
        Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
        Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());

        first.DrawText("First", 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);

        Assert.Throws<InvalidOperationException>(() => first.DrawText("After", 72, 72, Helvetica, 12));
        Assert.Throws<InvalidOperationException>(() => writer.CompletePageAsync(Token).GetAwaiter().GetResult());

        await writer.CompleteAsync(Token);
        await writer.CompleteAsync(Token);

        Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
    }

    /// <summary>Completing an empty document is refused and leaves the destination untouched.</summary>
    [Fact]
    public async Task Refuses_to_complete_an_empty_document()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync(Token));

        Assert.Contains("at least one page", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>The writer validates its arguments and options.</summary>
    [Fact]
    public void Validates_arguments_and_options()
    {
        Assert.Throws<ArgumentNullException>(() => PdfStreamingDocumentWriter.Create(null!));
        Assert.Throws<ArgumentException>(() => PdfStreamingDocumentWriter.Create(new MemoryStream(new byte[1], writable: false)));

        var bad = new PdfStreamingWriterOptions
        {
            BufferSize = 10,
            MaxPages = 0,
            MaxPageContentBytes = 100,
            Authoring = PdfAuthoringOptions.Default with { ContentCompression = (PdfContentCompression)99 },
        };
        var problems = bad.Validate();

        Assert.Contains(problems, problem => problem.Contains("BufferSize", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("MaxPages", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("MaxPageContentBytes", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("content compression", StringComparison.Ordinal));

        var nullAuthoring = new PdfStreamingWriterOptions { Authoring = null! };
        Assert.Contains(nullAuthoring.Validate(), problem => problem.Contains("authoring options", StringComparison.Ordinal));

        using var destination = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => PdfStreamingDocumentWriter.Create(destination, bad));
    }

    /// <summary>The streaming page refuses the same invalid arguments as the in-memory canvas.</summary>
    [Fact]
    public async Task Refuses_invalid_page_drawing_arguments()
    {
        Assert.False(PdfStreamingWriterOptions.Default.LeaveOpen);
        Assert.Equal(64 * 1024, PdfStreamingWriterOptions.Default.BufferSize);
        Assert.Equal(100_000, PdfStreamingWriterOptions.Default.MaxPages);
        Assert.Equal(16 * 1024 * 1024, PdfStreamingWriterOptions.Default.MaxPageContentBytes);

        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        Assert.Throws<ArgumentNullException>(() => writer.WithMetadata(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.BeginPage(default));

        var page = writer.BeginPage(PdfPageSize.A4);
        var embedded = EmbeddedFace;

        Assert.Throws<ArgumentNullException>(() => page.DrawText((string)null!, 0, 0, Helvetica, 12));
        Assert.Throws<ArgumentNullException>(() => page.DrawText("x", 0, 0, null!, 12));
        Assert.Throws<ArgumentNullException>(() => page.DrawText(ReadOnlySpan<char>.Empty, 0, 0, null!, 12, PdfColor.Black));
        Assert.Throws<ArgumentException>(() => page.DrawText("line\nbreak", 0, 0, Helvetica, 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.DrawText("x", double.NaN, 0, Helvetica, 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.DrawText("x", 0, 0, Helvetica, 0));
        Assert.Throws<ArgumentException>(() => page.DrawText("→", 0, 0, Helvetica, 12));
        Assert.Throws<ArgumentException>(() => page.DrawText("\u4E00", 0, 0, embedded, 12));
        Assert.Throws<ArgumentNullException>(() => page.DrawTextLayout(null!, new PdfPoint(0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.DrawTextLayout(
            new PdfTextLayout(new PdfTextStyle(Helvetica, 12), [new PdfTextLine("x", new PdfPoint(0, 12), 10, 12)], new PdfRectangle(0, 0, 10, 12), 12),
            new PdfPoint(double.NaN, 0)));
        Assert.Throws<ArgumentNullException>(() => page.DrawLine(new PdfPoint(0, 0), new PdfPoint(1, 1), null!));
        Assert.Throws<ArgumentNullException>(() => page.DrawRectangle(null!, null, null));
        Assert.Throws<ArgumentException>(() => page.DrawRectangle(new PdfRectangle(0, 0, 0, 0), new PdfPaint(PdfColor.Black), stroke: null));
        Assert.Throws<ArgumentException>(() => page.DrawRectangle(new PdfRectangle(0, 0, 10, 10), fill: null, stroke: null));
        Assert.Throws<ArgumentNullException>(() => page.DrawEllipse(null!, null, null));
        Assert.Throws<ArgumentException>(() => page.DrawEllipse(new PdfRectangle(0, 0, 0, 0), new PdfPaint(PdfColor.Black), stroke: null));
        Assert.Throws<ArgumentNullException>(() => page.DrawPath(null!, null, null));
        var smallPath = new PdfPath([new PdfPathSegment.MoveTo(new PdfPoint(0, 0))]);
        Assert.Throws<ArgumentException>(() => page.DrawPath(smallPath, null, null));
        Assert.Throws<InvalidOperationException>(() => page.RestoreState());
        Assert.Throws<ArgumentOutOfRangeException>(() => page.SetAlpha(-0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.SetAlpha(0.5, (PdfBlendMode)99));
        Assert.Throws<ArgumentNullException>(() => page.SetClip(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.SetClip(smallPath, (PdfFillRule)99));
        Assert.Throws<ArgumentNullException>(() => page.FillPath(null!));
        Assert.Throws<ArgumentNullException>(() => page.StrokePath(null!));
        Assert.Throws<ArgumentException>(() => page.SetFillColor("Bad Name", [0.5]));
        Assert.Throws<ArgumentException>(() => page.SetStrokeColor("DeviceRGB", []));
        Assert.Throws<ArgumentException>(() => page.DrawImage(ReadOnlyMemory<byte>.Empty, 0, 0, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.DrawImage(TestPng.Rgba(2, 2, (_, _) => (0, 0, 0, 255)), 0, 0, 0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.DrawImage(TestPng.Rgba(2, 2, (_, _) => (0, 0, 0, 255)), double.NaN, 0));
        Assert.Throws<ArgumentNullException>(() => page.DrawImage((PdfImage)null!, 0, 0, 10, 10));
        Assert.Throws<ArgumentNullException>(() => page.DrawImage((PdfImage)null!, 0, 0));
    }

    /// <summary>LeaveOpen controls whether disposing the writer disposes the caller's destination.</summary>
    [Fact]
    public async Task Respects_leave_open()
    {
        using var kept = new MemoryStream();
        var keptWriter = PdfStreamingDocumentWriter.Create(kept, Options(leaveOpen: true));
        var page = keptWriter.BeginPage(PdfPageSize.A4);
        page.DrawText("Kept", 72, 72, Helvetica, 12);
        await keptWriter.CompletePageAsync(Token);
        await keptWriter.CompleteAsync(Token);
        await keptWriter.DisposeAsync();

        Assert.True(kept.CanWrite);
        Assert.True(kept.Length > 0);

        using var owned = new MemoryStream();
        var ownedWriter = PdfStreamingDocumentWriter.Create(owned, Options(leaveOpen: false));
        var ownedPage = ownedWriter.BeginPage(PdfPageSize.A4);
        ownedPage.DrawText("Owned", 72, 72, Helvetica, 12);
        await ownedWriter.CompletePageAsync(Token);
        await ownedWriter.CompleteAsync(Token);
        await ownedWriter.DisposeAsync();

        Assert.False(owned.CanWrite);
    }

    /// <summary>Partial output is not a valid PDF; completion writes the trailer that makes it valid.</summary>
    [Fact]
    public async Task Output_is_valid_only_after_completion()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());

        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Partial", 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);
        Assert.Equal(1, writer.PageCount);
        Assert.True(writer.BytesWritten > 0);

        var partial = destination.ToArray();
        var partialText = Encoding.Latin1.GetString(partial);

        Assert.DoesNotContain("%%EOF", partialText, StringComparison.Ordinal);
        Assert.DoesNotContain("startxref", partialText, StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => new PdfFileReader(partial, "partial.pdf", PdfEngineOptions.Default));

        await writer.CompleteAsync(Token);
        var complete = destination.ToArray();

        Assert.EndsWith("%%EOF\n", Encoding.Latin1.GetString(complete));
        Assert.Equal(1, (await InspectAsync(complete)).PageCount);
    }
}
