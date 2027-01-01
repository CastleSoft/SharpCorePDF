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
/// Tests of bounded full-read materialization: one exact array for a known length, bounded chunks for an
/// unknown length, limit metadata, and lazy incremental updates of seekable sources.
/// </summary>
public sealed partial class PdfSeekBasedReaderTests
{
    private const string LimitNameKey = "LimitName";
    private const string LimitValueKey = "LimitValue";

    /// <summary>A known-length full read allocates its exact result array once, without a copied intermediate.</summary>
    [Fact]
    public async Task Known_length_full_read_allocates_one_exact_array()
    {
        var bytes = PdfContentFixtures.TextPages();
        var padding = 3_000_000L;
        var length = bytes.Length + padding;
        var reader = new PdfDocumentReader();

        // Warm JIT and parser paths on a small input so they are not charged to the measured read.
        await using (var warm = new PaddedPdfStream(bytes, 0))
        {
            _ = await reader.ReadAsync("warm.pdf", warm, null, Token);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await using var stream = new PaddedPdfStream(bytes, padding);
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var info = await reader.ReadAsync("full.pdf", stream, null, Token);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(2, info.PageCount);
        Assert.Equal(length, info.SourceLengthBytes);
        Assert.True(
            allocated >= length && allocated < length + (512 * 1024),
            $"A full read of {length} bytes allocated {allocated} B; expected one exact array plus parser overhead.");
    }

    /// <summary>A known-length full read asks the stream only for its exact remaining length, never a larger rented buffer.</summary>
    [Fact]
    public async Task Known_length_full_read_requests_only_its_exact_length()
    {
        var bytes = PdfContentFixtures.TextPages();
        await using var padded = new PaddedPdfStream(bytes, 10_000);
        await using var recording = new RequestRecordingStream(padded);

        var info = await new PdfDocumentReader().ReadAsync("full.pdf", recording, null, Token);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(padded.Length, info.SourceLengthBytes);
        Assert.InRange(recording.MaxRequested, 1, padded.Length);
    }

    /// <summary>A stream that ends before its announced length still yields exactly the bytes it held.</summary>
    [Fact]
    public async Task Known_length_full_read_tolerates_a_stream_shorter_than_its_length()
    {
        var bytes = PdfContentFixtures.TextPages();
        await using var stream = new ShortStream(bytes, announcedLength: bytes.Length + 4096);
        var info = await new PdfDocumentReader().ReadAsync("short.pdf", stream, null, Token);

        Assert.Equal(2, info.PageCount);
        Assert.Equal(bytes.Length, info.SourceLengthBytes);
    }

    /// <summary>Full-read refusals for 100, 500 and 560 MiB sources carry printable limit metadata.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(560)]
    public async Task Full_read_limit_refusal_carries_max_source_bytes_metadata(int megabytes)
    {
        const long Limit = 64L * 1024 * 1024;
        var bytes = PdfContentFixtures.TextPages();
        var padding = (long)megabytes * 1024 * 1024;
        var options = PdfEngineOptions.Default with { MaxSourceBytes = Limit };

        await using var stream = new PaddedPdfStream(bytes, padding);
        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(options).ReadAsync("large.pdf", stream, null, Token));

        Assert.Equal("MaxSourceBytes", exception.Data[LimitNameKey]);
        Assert.Equal(Limit, exception.Data[LimitValueKey]);
        Assert.Contains((padding + bytes.Length).ToString(System.Globalization.CultureInfo.InvariantCulture), exception.Detail, StringComparison.Ordinal);

        await using var bytesStream = new PaddedPdfStream(bytes, padding);
        var bytesException = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(options).ReadWithBytesAsync("large.pdf", bytesStream, null, Token));
        Assert.Equal("MaxSourceBytes", bytesException.Data[LimitNameKey]);
        Assert.Equal(Limit, bytesException.Data[LimitValueKey]);
    }

    /// <summary>An unknown-length non-seekable read stays bounded by MaxSourceBytes and reports the same metadata.</summary>
    [Fact]
    public async Task Unknown_length_full_read_refusal_carries_max_source_bytes_metadata()
    {
        const long Limit = 128 * 1024;
        var bytes = new byte[200_000];
        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(PdfEngineOptions.Default with { MaxSourceBytes = Limit })
                .ReadAsync("stream.pdf", new NonSeekableStream(bytes), null, Token));

        Assert.Equal("MaxSourceBytes", exception.Data[LimitNameKey]);
        Assert.Equal(Limit, exception.Data[LimitValueKey]);
    }

    /// <summary>Automatic selection bounds a 100 MiB seekable source while the full read refuses an explicit limit.</summary>
    [Fact]
    public async Task Automatic_selection_bounds_a_100_megabyte_seekable_source()
    {
        var bytes = PdfContentFixtures.TextPages();
        await using var stream = new PaddedPdfStream(bytes, 100L * 1024 * 1024);
        var options = PdfEngineOptions.Default with { UseAutomaticSeekBasedRead = true };
        var reader = new PdfDocumentReader(options);

        _ = await reader.ReadAsync("large.pdf", new PaddedPdfStream(bytes, 100L * 1024 * 1024), null, Token);
        _ = await reader.ReadAsync("large.pdf", new PaddedPdfStream(bytes, 100L * 1024 * 1024), null, Token);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var info = await reader.ReadAsync("large.pdf", stream, null, Token);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(2, info.PageCount);
        Assert.True(allocated < 512 * 1024, $"Automatic inspect of 100 MiB allocated {allocated} B.");
        Assert.True(stream.BytesRead < 4 * 1024 * 1024);
    }

    /// <summary>Incremental edits on a seek-based source write the same bytes as the full-read edit, including xref streams.</summary>
    [Theory]
    [InlineData("SafeWebCore")]
    [InlineData("Modern")]
    public async Task Incremental_edit_on_the_seek_path_matches_the_full_read_output(string fixture)
    {
        var path = fixture == "Modern" ? TestAssets.Modern : TestAssets.SafeWebCore;
        var options = PdfEditOutputOptions.Default with
        {
            UseIncrementalUpdate = true,
            ModificationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
            DocumentId = "incremental-seek",
        };
        var plan = PdfEditPlan.Create(options).RotatePage(1, PageRotation.Clockwise90);

        var full = await new PdfDocumentEditorService(new PdfDocumentReader(), new PdfEditEngine())
            .ApplyToArrayAsync(new PdfFileSource(path), plan, cancellationToken: Token);
        var lazy = await new PdfDocumentEditorService(
                new PdfDocumentReader(LazyOptions),
                new PdfEditEngine(LazyOptions))
            .ApplyToArrayAsync(new PdfFileSource(path), plan, cancellationToken: Token);
        var automatic = await new PdfDocumentEditorService(
                new PdfDocumentReader(AutomaticOptions()),
                new PdfEditEngine(AutomaticOptions()))
            .ApplyToArrayAsync(new PdfFileSource(path), plan, cancellationToken: Token);

        Assert.Equal(full, lazy);
        Assert.Equal(full, automatic);
    }

    /// <summary>An incremental edit of a large seekable file keeps the lazy path bounded.</summary>
    [Fact]
    public async Task Incremental_edit_of_a_large_seekable_file_stays_bounded()
    {
        using var folder = TestAssets.NewTemporaryFolder("incremental-lazy");
        var path = CreatePaddedFile(folder.File("large.pdf"), PdfContentFixtures.TextPages(), 8L * 1024 * 1024);
        var length = new FileInfo(path).Length;
        var options = AutomaticOptions(length);
        var plan = PdfEditPlan.Create(PdfEditOutputOptions.Default with
        {
            UseIncrementalUpdate = true,
            ModificationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
            DocumentId = "incremental-large",
        }).RotatePage(1, PageRotation.Clockwise90);
        var editor = new PdfDocumentEditorService(new PdfDocumentReader(options), new PdfEditEngine(options));

        // Warm code paths and the shared page pool.
        using (var warmDestination = new MemoryStream())
        {
            await editor.ApplyAsync(new PdfFileSource(path), plan, warmDestination, cancellationToken: Token);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        await editor.ApplyAsync(new PdfFileSource(path), plan, Stream.Null, cancellationToken: Token);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.True(length > 8L * 1024 * 1024 - 8192);
        Assert.True(allocated < 2 * 1024 * 1024, $"Incremental edit allocated {allocated} B for an {length} B source.");
    }

    /// <summary>An incremental encrypted edit keeps its existing plan-validation refusal under explicit and automatic seek options.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Incremental_encrypted_edit_keeps_the_plan_validation_refusal(bool automatic)
    {
        var options = automatic ? AutomaticOptions() : LazyOptions;
        var plan = PdfEditPlan.Create(PdfEditOutputOptions.Default with { UseIncrementalUpdate = true })
            .RotatePage(1, PageRotation.Clockwise90);
        await using var content = File.OpenRead(TestAssets.Encrypted);

        await Assert.ThrowsAsync<PdfEditPlanValidationException>(() =>
            new PdfEditEngine(options).ApplyAsync(
                "Encrypted.pdf",
                content,
                plan,
                password: TestAssets.EncryptedUserPassword,
                Stream.Null,
                cancellationToken: Token));
    }

    /// <summary>An incremental edit of a damaged table still reports that its table was rebuilt.</summary>
    [Fact]
    public async Task Incremental_damaged_xref_keeps_the_rebuilt_table_refusal()
    {
        using var folder = TestAssets.NewTemporaryFolder("incremental-damaged");
        var bytes = WithBrokenStartXref(await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token));
        var path = Path.Combine(folder.Path, "damaged.pdf");
        File.WriteAllBytes(path, bytes);
        var options = AutomaticOptions();
        var plan = PdfEditPlan.Create(PdfEditOutputOptions.Default with { UseIncrementalUpdate = true })
            .RotatePage(1, PageRotation.Clockwise90);

        await Assert.ThrowsAsync<PdfEditPlanValidationException>(() =>
            new PdfDocumentEditorService(new PdfDocumentReader(options), new PdfEditEngine(options))
                .ApplyAsync(new PdfFileSource(path), plan, Stream.Null, cancellationToken: Token));
    }

    private sealed class RequestRecordingStream(Stream inner) : Stream
    {
        public int MaxRequested { get; private set; }

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            MaxRequested = Math.Max(MaxRequested, buffer.Length);
            return inner.Read(buffer);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            MaxRequested = Math.Max(MaxRequested, buffer.Length);
            return ValueTask.FromResult(inner.Read(buffer.Span));
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void Flush() => inner.Flush();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ShortStream(byte[] content, int announcedLength) : Stream
    {
        private long position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => announcedLength;

        public override long Position
        {
            get => position;
            set => position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var take = (int)Math.Min(Math.Min(buffer.Length, content.Length - position), announcedLength - position);

            if (take <= 0)
            {
                return 0;
            }

            content.AsSpan((int)position, take).CopyTo(buffer);
            position += take;
            return take;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                _ => content.Length + offset,
            };

            return position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
