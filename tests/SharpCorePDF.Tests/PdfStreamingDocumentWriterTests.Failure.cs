using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>Failure, cancellation, backpressure and ownership tests of the streaming writer.</summary>
public sealed partial class PdfStreamingDocumentWriterTests
{
    /// <summary>A destination that blocks every write until released and records each write size.</summary>
    private sealed class GatedStream : Stream
    {
        private readonly MemoryStream inner = new();
        private int accepted;

        public int WritesBeforeBlocking { get; init; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<int> WriteLengths { get; } = [];

        public byte[] Bytes => inner.ToArray();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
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

            if (accepted < WritesBeforeBlocking)
            {
                accepted++;
                await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
                return;
            }

            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A destination that fails after accepting a fixed number of bytes.</summary>
    private sealed class FailingStream : Stream
    {
        private readonly MemoryStream inner = new();
        private int remaining;

        public FailingStream(int acceptBytes) => remaining = acceptBytes;

        public byte[] Bytes => inner.ToArray();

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

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (remaining <= 0)
            {
                throw new IOException("The destination failed.");
            }

            var accepted = Math.Min(remaining, buffer.Length);
            inner.Write(buffer.Span[..accepted]);
            remaining -= accepted;

            if (accepted < buffer.Length)
            {
                throw new IOException("The destination failed mid-write.");
            }

            return ValueTask.CompletedTask;
        }
    }

    private static async Task WriteLargePageAsync(PdfStreamingDocumentWriter writer)
    {
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText(new string('A', 3000), 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);
    }

    /// <summary>Cancelling before the first write leaves the destination untouched and the writer faulted.</summary>
    [Fact]
    public async Task Cancellation_before_writing_faults_the_writer()
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Cancelled", 72, 72, Helvetica, 12);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.CompletePageAsync(cancellation.Token));

        Assert.Equal(0, destination.Length);
        Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
        Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));
    }

    /// <summary>Cancelling while a slow destination blocks leaves partial output that is not publishable.</summary>
    [Fact]
    public async Task Cancellation_during_a_slow_write_faults_the_writer()
    {
        var destination = new GatedStream { WritesBeforeBlocking = 1 };
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText(new string('B', 5000), 72, 72, Helvetica, 12);
        using var cancellation = new CancellationTokenSource();

        var pending = writer.CompletePageAsync(cancellation.Token);
        await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await cancellation.CancelAsync();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.NotEmpty(destination.Bytes);
            Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(destination.Bytes), StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
        }
        finally
        {
            destination.Release.TrySetResult();
        }
    }

    /// <summary>A slow destination suspends the writer, receives bounded writes, and produces a valid file once released.</summary>
    [Fact]
    public async Task Slow_destination_applies_backpressure_with_bounded_writes()
    {
        var destination = new GatedStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options(bufferSize: 1024));
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText(new string('C', 5000), 72, 72, Helvetica, 12);

        var pending = writer.CompletePageAsync(Token);
        await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.False(pending.IsCompleted);

        destination.Release.TrySetResult();
        await pending;
        await writer.CompleteAsync(Token);

        Assert.All(destination.WriteLengths, length => Assert.InRange(length, 1, 1024));
        Assert.True(destination.WriteLengths.Count > 1);
        var bytes = destination.Bytes;
        Assert.Equal(1, (await InspectAsync(bytes)).PageCount);
        Assert.Contains("C", await PlainTextAsync(bytes, PageRange.All));
    }

    /// <summary>A destination that throws mid-write leaves partial bytes, and the writer cannot complete them.</summary>
    [Fact]
    public async Task Mid_write_failure_leaves_partial_output_and_faults_the_writer()
    {
        var destination = new FailingStream(acceptBytes: 200);
        var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText(new string('D', 2000), 72, 72, Helvetica, 12);

        await Assert.ThrowsAsync<IOException>(() => writer.CompletePageAsync(Token));

        var partial = destination.Bytes;
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => new PdfFileReader(partial, "partial.pdf", PdfEngineOptions.Default));
        Assert.Throws<InvalidOperationException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
        Assert.Throws<InvalidOperationException>(() => writer.BeginPage(PdfPageSize.A4));

        await writer.DisposeAsync();
        Assert.True(destination.CanWrite);
    }

    /// <summary>Disposing without completing leaves partial output behind and never writes a trailer.</summary>
    [Fact]
    public async Task Disposing_without_completion_never_completes_the_pdf()
    {
        using var destination = new MemoryStream();
        var writer = PdfStreamingDocumentWriter.Create(destination, Options(leaveOpen: true));
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Never completed", 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);

        var beforeDispose = destination.ToArray();
        await writer.DisposeAsync();
        var afterDispose = destination.ToArray();

        Assert.Equal(beforeDispose, afterDispose);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(afterDispose), StringComparison.Ordinal);
        Assert.Throws<ObjectDisposedException>(() => writer.BeginPage(PdfPageSize.A4));
        Assert.Throws<ObjectDisposedException>(() => writer.CompleteAsync(Token).GetAwaiter().GetResult());
    }

    /// <summary>A completed writer flushes the destination before CompleteAsync returns.</summary>
    [Fact]
    public async Task Completion_flushes_the_destination()
    {
        var destination = new FlushTrackingStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, Options());
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText("Flush", 72, 72, Helvetica, 12);
        await writer.CompletePageAsync(Token);
        await writer.CompleteAsync(Token);

        Assert.True(destination.FlushCount > 0);
        Assert.Equal(destination.Length, writer.BytesWritten);
    }

    private sealed class FlushTrackingStream : Stream
    {
        private readonly MemoryStream inner = new();

        public int FlushCount { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() => FlushCount++;

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            FlushCount++;
            return Task.CompletedTask;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            inner.Write(buffer.Span);
            return ValueTask.CompletedTask;
        }
    }
}
