using System.Text;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Entities;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the uniform resource-limit metadata: contract, read boundaries, cancellation, facade limits
/// and unchanged exception compatibility.
/// </summary>
public sealed partial class PdfLimitMetadataTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly PdfEngineOptions LazyOptions = PdfEngineOptions.Default with { UseSeekBasedRead = true };

    /// <summary>The metadata contract attaches to any exception, exposes values and formats stably.</summary>
    [Fact]
    public void Contract_attaches_and_reads_limit_metadata()
    {
        var info = new PdfLimitInfo
        {
            LimitName = PdfLimitNames.MaxLinks,
            Stage = PdfLimitStages.StreamingWrite,
            Operation = "add link annotation",
            SourceName = "doc.pdf",
            ActualValue = 3,
            ConfiguredLimit = 2,
            Unit = "links",
            Remedy = "Raise the limit.",
        };
        var exception = new InvalidOperationException("refused");

        Assert.Same(exception, PdfLimitInfo.Attach(exception, info));
        Assert.Equal(info, PdfLimitInfo.Get(exception));
        Assert.True(PdfLimitInfo.TryGet(exception, out var retrieved));
        Assert.Equal(info, retrieved);
        Assert.Equal("MaxLinks (write.stream): actual 3 links, limit 2 links", info.ToString());
        Assert.Equal("MaxLinks (write.stream): limit 2 links", (info with { ActualValue = null }).ToString());
        Assert.Equal("MaxLinks (write.stream): actual 3 links", (info with { ConfiguredLimit = null }).ToString());
        Assert.Equal("MaxLinks (write.stream)", (info with { ActualValue = null, ConfiguredLimit = null }).ToString());

        Assert.Null(PdfLimitInfo.Get(new InvalidOperationException("ordinary")));
        Assert.Null(PdfLimitInfo.Get(null));
        Assert.False(PdfLimitInfo.TryGet(null, out var none));
        Assert.Null(none);
        Assert.Throws<ArgumentNullException>(() => PdfLimitInfo.Attach<Exception>(null!, info));
        Assert.Throws<ArgumentNullException>(() => PdfLimitInfo.Attach(new InvalidOperationException(), null!));
    }

    /// <summary>A source above MaxSourceBytes is refused with the existing type, message and new metadata.</summary>
    [Fact]
    public async Task MaxSourceBytes_refusal_preserves_type_message_and_metadata()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var exact = PdfEngineOptions.Default with { MaxSourceBytes = bytes.Length };
        var info = await new PdfDocumentReader(exact).ReadAsync(
            "safe.pdf",
            new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: false),
            null,
            Token);
        Assert.Equal(6, info.PageCount);

        var limit = bytes.Length - 1;
        var options = PdfEngineOptions.Default with { MaxSourceBytes = limit };
        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(options).ReadAsync(
                "safe.pdf",
                new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: false),
                null,
                Token));

        Assert.Equal(
            $"'safe.pdf' is not a readable PDF document: the document is {bytes.Length} bytes long, which exceeds the configured limit of {limit} bytes.",
            exception.Message);
        var metadata = Assert.IsType<PdfLimitInfo>(exception.Limit);
        Assert.Equal(metadata, PdfLimitInfo.Get(exception));
        Assert.Equal(PdfLimitNames.MaxSourceBytes, metadata.LimitName);
        Assert.Equal(PdfLimitStages.ReadSource, metadata.Stage);
        Assert.Equal("open document", metadata.Operation);
        Assert.Equal("safe.pdf", metadata.SourceName);
        Assert.Equal(bytes.Length, metadata.ActualValue);
        Assert.Equal(limit, metadata.ConfiguredLimit);
        Assert.Equal("bytes", metadata.Unit);
        Assert.False(string.IsNullOrWhiteSpace(metadata.Remedy));

        await using var ownedStream = await new PdfByteArraySource(bytes, "owned.pdf").OpenReadAsync(Token);
        var owned = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(options).ReadAsync("owned.pdf", ownedStream, null, Token));
        Assert.Equal(PdfLimitNames.MaxSourceBytes, owned.Limit!.LimitName);
        Assert.Equal(bytes.Length, owned.Limit.ActualValue);
        Assert.Equal(limit, owned.Limit.ConfiguredLimit);

        await using var unknown = new NonSeekableStream(bytes);
        var streamed = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(options).ReadAsync("stream.pdf", unknown, null, Token));
        Assert.Equal(PdfLimitNames.MaxSourceBytes, streamed.Limit!.LimitName);
        Assert.Equal("read document", streamed.Limit.Operation);
        Assert.True(streamed.Limit.ActualValue > limit);
        Assert.Equal(limit, streamed.Limit.ConfiguredLimit);
    }

    /// <summary>A stream that decodes past MaxDecodedStreamBytes reports the observed size and the limit.</summary>
    [Fact]
    public void MaxDecodedStreamBytes_refusal_reports_observed_actual_and_limit()
    {
        var raw = new byte[4_096];
        var compressed = PdfBuilder.Compress(raw);

        Assert.Equal(raw.Length, PdfFilters.Inflate(compressed, "decode.pdf", raw.Length).Length);

        var exception = Assert.Throws<PdfSourceFormatException>(() =>
            PdfFilters.Inflate(compressed, "decode.pdf", 1_024));

        Assert.Equal(
            "a Flate stream decodes to more than 1024 bytes, the limit PdfEngineOptions.MaxDecodedStreamBytes sets, so it was not decoded.",
            exception.Detail);
        var metadata = Assert.IsType<PdfLimitInfo>(exception.Limit);
        Assert.Equal(PdfLimitNames.MaxDecodedStreamBytes, metadata.LimitName);
        Assert.Equal(PdfLimitStages.ReadDecode, metadata.Stage);
        Assert.Equal("decode a Flate stream", metadata.Operation);
        Assert.True(metadata.ActualValue > 1_024);
        Assert.Equal(1_024, metadata.ConfiguredLimit);
        Assert.Equal("bytes", metadata.Unit);

        var runLength = Assert.Throws<PdfSourceFormatException>(() =>
            PdfFilters.DecodeRunLength(new byte[] { 129, 7 }, "run.pdf", 100));
        Assert.Equal(PdfLimitNames.MaxDecodedStreamBytes, runLength.Limit!.LimitName);
        Assert.Equal(128, runLength.Limit.ActualValue);
    }

    /// <summary>Object nesting past MaxNestingDepth reports the depth and keeps the existing type.</summary>
    [Fact]
    public void MaxNestingDepth_refusal_reports_depth_and_limit()
    {
        Assert.NotNull(new PdfObjectParser(Encoding.ASCII.GetBytes("[[[1]]]"), "nested.pdf", maxDepth: 3).ParseObject());

        var exception = Assert.Throws<PdfSourceFormatException>(() =>
            new PdfObjectParser(Encoding.ASCII.GetBytes("[[[1]]]"), "nested.pdf", maxDepth: 2).ParseObject());

        var metadata = Assert.IsType<PdfLimitInfo>(exception.Limit);
        Assert.Equal(PdfLimitNames.MaxNestingDepth, metadata.LimitName);
        Assert.Equal(PdfLimitStages.ReadParse, metadata.Stage);
        Assert.Equal("parse object", metadata.Operation);
        Assert.Equal("nested.pdf", metadata.SourceName);
        Assert.Equal(3, metadata.ActualValue);
        Assert.Equal(2, metadata.ConfiguredLimit);
        Assert.Equal("levels", metadata.Unit);
    }

    /// <summary>A document with more pages than MaxPagesPerSource allows is refused before inspection completes.</summary>
    [Fact]
    public async Task MaxPagesPerSource_refusal_reports_page_count_and_limit()
    {
        var bytes = PdfDocumentBuilder
            .Create()
            .AddPage(PdfPageSize.A5)
            .AddPage(PdfPageSize.A5)
            .AddPage(PdfPageSize.A5)
            .ToArray();

        var exact = await new PdfDocumentReader(PdfEngineOptions.Default with { MaxPagesPerSource = 3 })
            .ReadAsync("three.pdf", new MemoryStream(bytes), null, Token);
        Assert.Equal(3, exact.PageCount);

        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(PdfEngineOptions.Default with { MaxPagesPerSource = 2 })
                .ReadAsync("three.pdf", new MemoryStream(bytes), null, Token));

        var metadata = Assert.IsType<PdfLimitInfo>(exception.Limit);
        Assert.Equal(PdfLimitNames.MaxPagesPerSource, metadata.LimitName);
        Assert.Equal(PdfLimitStages.ReadPages, metadata.Stage);
        Assert.Equal("walk page tree", metadata.Operation);
        Assert.Equal("three.pdf", metadata.SourceName);
        Assert.Equal(3, metadata.ActualValue);
        Assert.Equal(2, metadata.ConfiguredLimit);
        Assert.Equal("pages", metadata.Unit);
        Assert.Contains("MaxPagesPerSource", exception.Detail, StringComparison.Ordinal);
    }

    /// <summary>The seek byte budget and deadline stay PdfReadLimitException with distinct limit metadata.</summary>
    [Fact]
    public async Task Seek_budget_and_deadline_report_metadata()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var budget = await Assert.ThrowsAsync<PdfReadLimitException>(() =>
            new PdfDocumentReader(LazyOptions with { MaxSeekReadBytes = 1_024 })
                .ReadAsync("budget.pdf", new MemoryStream(bytes), null, Token));

        Assert.Equal(PdfLimitNames.MaxSeekReadBytes, budget.Limit!.LimitName);
        Assert.Equal(PdfLimitStages.ReadSeek, budget.Limit.Stage);
        Assert.Equal("read positioned range", budget.Limit.Operation);
        Assert.Equal("budget.pdf", budget.Limit.SourceName);
        Assert.True(budget.Limit.ActualValue > 1_024);
        Assert.Equal(1_024, budget.Limit.ConfiguredLimit);
        Assert.Equal("bytes", budget.Limit.Unit);
        Assert.Contains("MaxSeekReadBytes", budget.Detail, StringComparison.Ordinal);

        var timeout = await Assert.ThrowsAsync<PdfReadLimitException>(() =>
            new PdfDocumentReader(LazyOptions with { SeekReadTimeout = TimeSpan.FromMilliseconds(10) })
                .ReadAsync("slow.pdf", new SlowStream(bytes), null, Token));

        Assert.Equal(PdfLimitNames.SeekReadTimeout, timeout.Limit!.LimitName);
        Assert.Equal(PdfLimitStages.ReadSeek, timeout.Limit.Stage);
        Assert.Equal(10, timeout.Limit.ConfiguredLimit);
        Assert.True(timeout.Limit.ActualValue >= 10);
        Assert.Equal("milliseconds", timeout.Limit.Unit);
        Assert.Contains("SeekReadTimeout", timeout.Detail, StringComparison.Ordinal);
    }

    /// <summary>A caller cancellation is OperationCanceledException without limit metadata.</summary>
    [Fact]
    public async Task Cancellation_has_no_limit_metadata()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new PdfDocumentReader(LazyOptions).ReadAsync("cancel.pdf", new MemoryStream(bytes), null, cancelled.Token));

        Assert.Null(PdfLimitInfo.Get(exception));
    }

    /// <summary>The facade's cumulative limits carry consistent metadata and keep InvalidOperationException.</summary>
    [Fact]
    public async Task Facade_limits_report_metadata()
    {
        var bytes = PdfContentFixtures.TextPages();
        var source = new PdfByteArraySource(bytes, "two-pages.pdf");

        var files = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.MergeSourcesToBytesAsync(
                [source, new PdfByteArraySource(bytes, "second.pdf")],
                options: PdfFacadeOptions.Default with { MaxFiles = 1 },
                cancellationToken: Token));
        AssertFacadeLimit(files, PdfLimitNames.MaxFiles, "merge files", 2, 1, "files");

        var pages = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.MergeSourcesToBytesAsync(
                [source],
                options: PdfFacadeOptions.Default with { MaxTotalPages = 1 },
                cancellationToken: Token));
        AssertFacadeLimit(pages, PdfLimitNames.MaxTotalPages, "merge sources", 2, 1, "pages");

        var inputBytes = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.MergeSourcesToBytesAsync(
                [source],
                options: PdfFacadeOptions.Default with { MaxTotalInputBytes = 10 },
                cancellationToken: Token));
        AssertFacadeLimit(inputBytes, PdfLimitNames.MaxTotalInputBytes, "merge sources", bytes.Length, 10, "bytes");

        var inspectPages = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.InspectAsync(
                source,
                options: PdfFacadeOptions.Default with { MaxTotalPages = 1 },
                cancellationToken: Token));
        AssertFacadeLimit(inspectPages, PdfLimitNames.MaxTotalPages, "inspect document", 2, 1, "pages");
        Assert.Equal("two-pages.pdf", PdfLimitInfo.Get(inspectPages)!.SourceName);

        var inspectBytes = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PdfTasks.InspectAsync(
                source,
                options: PdfFacadeOptions.Default with { MaxTotalInputBytes = 10 },
                cancellationToken: Token));
        AssertFacadeLimit(inspectBytes, PdfLimitNames.MaxTotalInputBytes, "inspect document", bytes.Length, 10, "bytes");
    }

    private static void AssertFacadeLimit(
        InvalidOperationException exception,
        string name,
        string operation,
        long actual,
        long limit,
        string unit)
    {
        var metadata = Assert.IsType<PdfLimitInfo>(PdfLimitInfo.Get(exception));
        Assert.Equal(name, metadata.LimitName);
        Assert.Equal(PdfLimitStages.Facade, metadata.Stage);
        Assert.Equal(operation, metadata.Operation);
        Assert.Equal(actual, metadata.ActualValue);
        Assert.Equal(limit, metadata.ConfiguredLimit);
        Assert.Equal(unit, metadata.Unit);
        Assert.False(string.IsNullOrWhiteSpace(metadata.Remedy));
    }

    private sealed class NonSeekableStream(byte[] content) : Stream
    {
        private int position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var take = Math.Min(buffer.Length, content.Length - position);

            if (take <= 0)
            {
                return 0;
            }

            content.AsSpan(position, take).CopyTo(buffer);
            position += take;
            return take;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var take = Math.Min(buffer.Length, content.Length - position);

            if (take <= 0)
            {
                return ValueTask.FromResult(0);
            }

            content.AsMemory(position, take).CopyTo(buffer);
            position += take;
            return ValueTask.FromResult(take);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }
    }

    private sealed class SlowStream(byte[] content) : Stream
    {
        private long position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => content.Length;

        public override long Position
        {
            get => position;
            set => position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            Thread.Sleep(50);
            var take = (int)Math.Min(buffer.Length, content.Length - position);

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

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }
    }
}
