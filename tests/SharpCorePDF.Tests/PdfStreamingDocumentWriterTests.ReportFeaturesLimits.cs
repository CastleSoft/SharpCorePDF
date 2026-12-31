using System.Text;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>
/// Limits, validation, failure semantics, ownership and archival conversion of the streaming report
/// features: links, outlines and XMP.
/// </summary>
public sealed partial class PdfStreamingDocumentWriterTests
{
    /// <summary>A destination that blocks writes once armed, so completion alone can be gated.</summary>
    private sealed class CompletionGateStream : Stream
    {
        private readonly MemoryStream inner = new();
        private bool armed;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<int> WriteLengths { get; } = [];

        public byte[] Bytes => inner.ToArray();

        public void Arm() => armed = true;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new InvalidOperationException("The streaming writer must write asynchronously.");

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            WriteLengths.Add(buffer.Length);

            if (armed)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
    }

    private static PdfByteArraySource StreamedReport(byte[] bytes) => new(bytes, "streamed-report.pdf");

    private static Task<PdfReadResult<PdfAnnotationInfo>> StreamedAnnotationsAsync(byte[] bytes) =>
        new PdfContentReaderService(new PdfPageContentReader())
            .ReadAnnotationsAsync(StreamedReport(bytes), PageRange.All, cancellationToken: Token);

    private static Task<PdfReadResult<PdfOutlineItem>> StreamedOutlineAsync(byte[] bytes) =>
        new PdfContentReaderService(new PdfPageContentReader())
            .ReadOutlineAsync(StreamedReport(bytes), cancellationToken: Token);

    /// <summary>A link past the limit is refused while the page is drawn, and arguments are validated at the call.</summary>
    [Fact]
    public async Task Refuses_links_over_the_limit_and_validates_their_arguments()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        var page = writer.BeginPage(PdfPageSize.A4);
        var rectangle = new PdfRectangle(10, 10, 100, 30);

        Assert.Throws<ArgumentNullException>(() => page.AddLink(null!, "https://example.com"));
        Assert.Throws<ArgumentNullException>(() => page.AddLink(rectangle, (string)null!));
        Assert.Throws<ArgumentNullException>(() => page.AddLink(rectangle, (PdfDestination)null!));
        Assert.Throws<ArgumentException>(() => page.AddLink(new PdfRectangle(10, 10, 10, 30), "https://example.com"));
        Assert.Throws<ArgumentException>(() => page.AddLink(rectangle, " "));
        Assert.Throws<ArgumentException>(() => page.AddLink(rectangle, new PdfDestination()));
        Assert.Throws<ArgumentException>(() => page.AddLink(rectangle, new PdfDestination { Uri = "https://example.com", PageNumber = 1 }));
        Assert.Throws<ArgumentException>(() => page.AddLink(rectangle, new PdfDestination { Uri = " " }));
        Assert.Throws<ArgumentOutOfRangeException>(() => page.AddLink(rectangle, new PdfDestination { PageNumber = 0 }));
        Assert.Throws<PdfUnsupportedFeatureException>(() => page.AddLink(rectangle, new PdfDestination { FileName = "other.pdf" }));
        Assert.Throws<PdfUnsupportedFeatureException>(() => page.AddLink(rectangle, new PdfDestination { NamedDestination = "anchor" }));

        using var limitedDestination = new MemoryStream();
        await using var limited = PdfStreamingDocumentWriter.Create(
            limitedDestination,
            Options() with { MaxLinks = 1 });
        var limitedPage = limited.BeginPage(PdfPageSize.A4);
        limitedPage.AddLink(rectangle, "https://example.com/one");

        var limitError = Assert.Throws<InvalidOperationException>(
            () => limitedPage.AddLink(rectangle, "https://example.com/two"));
        Assert.Contains("MaxLinks", limitError.Message, StringComparison.Ordinal);

        using var noneDestination = new MemoryStream();
        await using var none = PdfStreamingDocumentWriter.Create(
            noneDestination,
            Options() with { MaxLinks = 0 });
        var nonePage = none.BeginPage(PdfPageSize.A4);

        var noneError = Assert.Throws<InvalidOperationException>(
            () => nonePage.AddLink(rectangle, "https://example.com/one"));
        Assert.Contains("MaxLinks", noneError.Message, StringComparison.Ordinal);
    }

    /// <summary>A link that points past the last page is refused at completion and faults the writer.</summary>
    [Fact]
    public async Task Refuses_completion_when_a_link_points_past_the_last_page()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        var page = writer.BeginPage(PdfPageSize.A4);
        page.AddLink(new PdfRectangle(10, 10, 100, 30), new PdfDestination { PageNumber = 2 });
        await writer.CompletePageAsync(Token);

        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.CompleteAsync(Token));

        Assert.Contains("page 2", error.Message, StringComparison.Ordinal);
        Assert.Contains("1 page(s)", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(destination.ToArray()), StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
        Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
    }

    /// <summary>Outline structure, count and depth are bounded where the outline is stated or added.</summary>
    [Fact]
    public async Task Refuses_outline_limits_and_invalid_structure()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(
            destination,
            Options() with { MaxOutlines = 2, MaxOutlineDepth = 2 });

        Assert.Throws<ArgumentNullException>(() => writer.WithOutline(null!));
        Assert.Throws<ArgumentException>(() => writer.WithOutline([null!]));
        Assert.Throws<ArgumentException>(() => writer.WithOutline([new PdfOutlineItem { Title = " " }]));
        Assert.Throws<ArgumentException>(() => writer.WithOutline([new PdfOutlineItem { Title = "Bad", Children = null! }]));
        Assert.Throws<ArgumentNullException>(() => writer.AddOutlineItem(null!));
        Assert.Throws<ArgumentNullException>(() => writer.AddBookmark(null!));
        Assert.Throws<ArgumentException>(() => writer.AddBookmark(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.AddBookmark("Negative", level: -1));
        Assert.Throws<ArgumentException>(() => writer.AddBookmark("Skip", level: 1));

        var tooDeep = new PdfOutlineItem
        {
            Title = "Level 1",
            Children =
            [
                new PdfOutlineItem
                {
                    Title = "Level 2",
                    Children = [new PdfOutlineItem { Title = "Level 3" }],
                },
            ],
        };
        Assert.Throws<InvalidOperationException>(() => writer.WithOutline([tooDeep]));
        Assert.Throws<InvalidOperationException>(() => writer.AddOutlineItem(tooDeep));
        Assert.Throws<InvalidOperationException>(() => writer.AddBookmark("Level 3", level: 2));

        using var limitDestination = new MemoryStream();
        await using var limited = PdfStreamingDocumentWriter.Create(
            limitDestination,
            Options() with { MaxOutlines = 1 });
        limited.AddBookmark("Only one");
        var limitError = Assert.Throws<InvalidOperationException>(() => limited.AddBookmark("Too many"));
        Assert.Contains("MaxOutlines", limitError.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => limited.WithOutline(
        [
            new PdfOutlineItem { Title = "One" },
            new PdfOutlineItem { Title = "Two" },
        ]));

        using var noneDestination = new MemoryStream();
        await using var none = PdfStreamingDocumentWriter.Create(
            noneDestination,
            Options() with { MaxOutlines = 0 });
        Assert.Throws<InvalidOperationException>(() => none.AddBookmark("None allowed"));
    }

    /// <summary>A bookmark that names a missing page or an unsupported destination is refused at completion.</summary>
    [Fact]
    public async Task Refuses_invalid_outline_destinations_at_completion()
    {
        using var missingDestination = new MemoryStream();
        await using (var missing = PdfStreamingDocumentWriter.Create(missingDestination, Options()))
        {
            missing.WithOutline([new PdfOutlineItem { Title = "Past the end", Destination = new PdfDestination { PageNumber = 2 } }]);
            missing.BeginPage(PdfPageSize.A4);
            await missing.CompletePageAsync(Token);

            var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => missing.CompleteAsync(Token));
            Assert.Contains("Past the end", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(missingDestination.ToArray()), StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => missing.CompleteAsync(Token).GetAwaiter().GetResult());
        }

        using var fileDestination = new MemoryStream();
        await using (var file = PdfStreamingDocumentWriter.Create(fileDestination, Options()))
        {
            file.AddBookmark("External file", new PdfDestination { FileName = "other.pdf" });
            file.BeginPage(PdfPageSize.A4);
            await file.CompletePageAsync(Token);
            await Assert.ThrowsAsync<PdfUnsupportedFeatureException>(() => file.CompleteAsync(Token));
        }

        using var namedDestination = new MemoryStream();
        await using (var named = PdfStreamingDocumentWriter.Create(namedDestination, Options()))
        {
            named.AddBookmark("Named", new PdfDestination { NamedDestination = "anchor" });
            named.BeginPage(PdfPageSize.A4);
            await named.CompletePageAsync(Token);
            await Assert.ThrowsAsync<PdfUnsupportedFeatureException>(() => named.CompleteAsync(Token));
        }
    }

    /// <summary>XMP packets are validated, bounded, copied and refused after completion or disposal.</summary>
    [Fact]
    public async Task Validates_xmp_packet_limit_and_lifecycle()
    {
        var packet = Encoding.UTF8.GetBytes(ReportPacket);
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());

        Assert.Throws<ArgumentNullException>(() => writer.WithXmp((PdfXmpMetadata)null!));
        Assert.Throws<ArgumentException>(() => writer.WithXmp(ReadOnlyMemory<byte>.Empty));
        Assert.Throws<ArgumentException>(() => writer.WithXmp(Encoding.UTF8.GetBytes("<html>not metadata</html>")));

        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Copied packet", 72, 72, Helvetica, 12);
        var mutable = packet.ToArray();
        writer.WithXmp(mutable);
        mutable.AsSpan().Fill((byte)'x');
        await writer.CompletePageAsync(Token);
        await writer.CompleteAsync(Token);

        var metadata = Assert.IsType<PdfXmpMetadata>(
            (await new PdfContentReaderService(new PdfPageContentReader())
                .ReadMetadataAsync(StreamedReport(destination.ToArray()), cancellationToken: Token)).Metadata);
        Assert.Equal(packet, metadata.RawPacket.ToArray());

        Assert.Throws<InvalidOperationException>(() => writer.WithXmp(packet));

        await using var disposedWriter = PdfStreamingDocumentWriter.Create(new MemoryStream(), Options());
        await disposedWriter.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => disposedWriter.WithXmp(packet));

        using var limitedDestination = new MemoryStream();
        await using var limited = PdfStreamingDocumentWriter.Create(
            limitedDestination,
            Options() with { MaxXmpBytes = 64 });
        var limitError = Assert.Throws<InvalidOperationException>(() => limited.WithXmp(packet));
        Assert.Contains("MaxXmpBytes", limitError.Message, StringComparison.Ordinal);
    }

    private static async Task WriteReportPageAsync(
        PdfStreamingDocumentWriter writer,
        bool features,
        string text = "Report page")
    {
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText(text, 72, 72, Helvetica, 12);

        if (features)
        {
            page.AddLink(new PdfRectangle(72, 100, 200, 120), "https://example.com/report")
                .AddLink(new PdfRectangle(72, 140, 200, 160), new PdfDestination { PageNumber = 1, Area = new PdfRectangle(72, 600, 72, 600) });
        }

        await writer.CompletePageAsync(Token);
    }

    /// <summary>Cancelling while completion writes report feature objects faults the writer and leaves no trailer.</summary>
    [Fact]
    public async Task Cancellation_during_completion_features_faults_the_writer()
    {
        var destination = new CompletionGateStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        writer.WithMetadata(new PdfMetadata { Title = "Cancelled report" })
            .WithXmp(Encoding.UTF8.GetBytes(ReportPacket))
            .AddBookmark("Page", new PdfDestination { PageNumber = 1 });
        await WriteReportPageAsync(writer, features: true);

        using var cancellation = new CancellationTokenSource();
        destination.Arm();
        var pending = writer.CompleteAsync(cancellation.Token);
        await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await cancellation.CancelAsync();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            var partial = destination.Bytes;
            Assert.NotEmpty(partial);
            Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
            Assert.ThrowsAny<Exception>(() => new PdfFileReader(partial, "partial.pdf", PdfEngineOptions.Default));
            Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
        }
        finally
        {
            destination.Release.TrySetResult();
        }
    }

    /// <summary>A slow destination receives bounded writes throughout completion and yields a valid report once released.</summary>
    [Fact]
    public async Task Slow_destination_applies_backpressure_while_completing_features()
    {
        var destination = new CompletionGateStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options(bufferSize: 1024));
        writer.WithMetadata(new PdfMetadata { Title = "Backpressure report" })
            .WithXmp(Encoding.UTF8.GetBytes(ReportPacket))
            .AddBookmark("Page", new PdfDestination { PageNumber = 1 })
            .AddBookmark("Section", new PdfDestination { PageNumber = 1, Area = new PdfRectangle(72, 700, 72, 700) }, level: 1);
        await WriteReportPageAsync(writer, features: true);

        destination.Arm();
        var pending = writer.CompleteAsync(Token);
        await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.False(pending.IsCompleted);

        destination.Release.TrySetResult();
        await pending;

        Assert.All(destination.WriteLengths, length => Assert.InRange(length, 1, 1024));
        var bytes = destination.Bytes;
        Assert.EndsWith("%%EOF\n", Encoding.Latin1.GetString(bytes));
        Assert.Equal(2, (await StreamedAnnotationsAsync(bytes)).Count);
        Assert.Equal("Page", Assert.Single((await StreamedOutlineAsync(bytes)).Items).Title);
        Assert.Contains("Décompte annuel", TestAssets.ReadMetadata(bytes), StringComparison.Ordinal);
    }

    /// <summary>A destination failure during completion leaves partial output and faults the writer.</summary>
    [Fact]
    public async Task Mid_write_failure_during_completion_features_leaves_invalid_partial_output()
    {
        var pageOnly = await BuildAsync(Options(), async writer => await WriteReportPageAsync(writer, features: false));
        var destination = new FailingStream(acceptBytes: pageOnly.Length);
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options(leaveOpen: true));
        writer.WithMetadata(new PdfMetadata { Title = "Failing report" })
            .WithXmp(Encoding.UTF8.GetBytes(ReportPacket))
            .AddBookmark("Page", new PdfDestination { PageNumber = 1 });
        await WriteReportPageAsync(writer, features: true);
        Assert.True(destination.Length > 0);

        await Assert.ThrowsAsync<IOException>(() => writer.CompleteAsync(Token));

        var partial = destination.Bytes;
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => new PdfFileReader(partial, "partial.pdf", PdfEngineOptions.Default));
        Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
        Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
    }

    /// <summary>LeaveOpen controls the destination with report features too.</summary>
    [Fact]
    public async Task Respects_leave_open_with_report_features()
    {
        using var kept = new MemoryStream();
        var keptWriter = PdfStreamingDocumentWriter.Create(kept, Options(leaveOpen: true));
        keptWriter.WithXmp(Encoding.UTF8.GetBytes(ReportPacket)).AddBookmark("Page", new PdfDestination { PageNumber = 1 });
        await WriteReportPageAsync(keptWriter, features: true);
        await keptWriter.CompleteAsync(Token);
        await keptWriter.DisposeAsync();

        Assert.True(kept.CanWrite);
        Assert.Single((await StreamedOutlineAsync(kept.ToArray())).Items);

        using var owned = new MemoryStream();
        var ownedWriter = PdfStreamingDocumentWriter.Create(owned, Options(leaveOpen: false));
        ownedWriter.AddBookmark("Page", new PdfDestination { PageNumber = 1 });
        await WriteReportPageAsync(ownedWriter, features: true);
        await ownedWriter.CompleteAsync(Token);
        await ownedWriter.DisposeAsync();

        Assert.False(owned.CanWrite);
    }

    /// <summary>
    /// A streamed document with links, an outline and an XMP packet converts to PDF/A-2b; the archival
    /// packet replaces the caller's packet and the navigation remains readable.
    /// </summary>
    [Fact]
    public async Task Streamed_navigation_converts_to_pdf_a_two_b()
    {
        var face = EmbeddedFace;
        var streamed = await BuildAsync(Options(), async writer =>
        {
            writer.WithMetadata(new PdfMetadata { Title = "Archival streamed report", Author = "Tests" })
                .WithXmp(Encoding.UTF8.GetBytes(ReportPacket));
            var page = writer.BeginPage(PdfPageSize.A4);
            page.DrawText("Archival streamed report", 72, 72, face, 12)
                .AddLink(new PdfRectangle(72, 100, 250, 120), "https://example.com/archive")
                .AddLink(new PdfRectangle(72, 140, 250, 160), new PdfDestination { PageNumber = 1, Area = new PdfRectangle(72, 700, 72, 700) });
            await writer.CompletePageAsync(Token);
            writer.AddBookmark("Page", new PdfDestination { PageNumber = 1, Area = new PdfRectangle(72, 700, 72, 700) });
        });

        using var destination = new MemoryStream();
        var result = await new PdfAWriter().ConvertAsync(
            "streamed-report.pdf",
            new MemoryStream(streamed),
            destination,
            PdfAProfile.PdfA2B,
            new PdfAConversionOptions { ModificationDate = Moment, DocumentId = DocumentId },
            cancellationToken: Token);

        Assert.True(result.IsWritten, string.Join(" | ", result.UnsatisfiedRequirements));
        var converted = destination.ToArray();
        var metadata = Assert.IsType<PdfXmpMetadata>(
            (await new PdfContentReaderService(new PdfPageContentReader())
                .ReadMetadataAsync(StreamedReport(converted), cancellationToken: Token)).Metadata);
        Assert.Contains("<pdfaid:part>2</pdfaid:part>", Encoding.UTF8.GetString(metadata.RawPacket.Span), StringComparison.Ordinal);

        var annotations = (await StreamedAnnotationsAsync(converted)).Items;
        Assert.Equal(2, annotations.Count);
        Assert.Equal("https://example.com/archive", annotations[0].Target?.Uri);
        Assert.Equal(1, annotations[1].Target?.PageNumber);

        var outline = await StreamedOutlineAsync(converted);
        Assert.Equal("Page", Assert.Single(outline.Items).Title);
    }
}
