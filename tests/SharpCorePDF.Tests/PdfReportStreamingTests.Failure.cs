using System.Diagnostics;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>Backpressure, cancellation, deadline and failure-contract tests of streaming report rendering.</summary>
public sealed partial class PdfReportStreamingTests
{
    /// <summary>A destination that blocks every write until released and records each write size.</summary>
    private sealed class GatedReportStream : Stream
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
    private sealed class FailingReportStream : Stream
    {
        private readonly MemoryStream inner = new();
        private int remaining;

        public FailingReportStream(int acceptBytes) => remaining = acceptBytes;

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

    /// <summary>Cancellation before the render starts leaves the destination empty.</summary>
    [Fact]
    public async Task Cancellation_before_the_render_leaves_the_destination_untouched()
    {
        var layout = StatementLayout();
        using var destination = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            layout.RenderAsync(destination, StreamingOptions(), cancellation.Token));

        Assert.Equal(0, destination.Length);
    }

    /// <summary>Cancellation from a band callback stops emission between pages with discardable partial output.</summary>
    [Fact]
    public async Task Cancellation_during_pages_stops_before_completion()
    {
        using var cancellation = new CancellationTokenSource();
        var header = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            if (context.PageNumber == 2)
            {
                cancellation.Cancel();
            }

            surface.DrawText($"H {context.PageNumber}/{context.PageCount}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));
        layout.AddParagraph(Lines("L", 30), Style(10, 10));
        using var destination = new MemoryStream();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            layout.RenderAsync(destination, StreamingOptions(), cancellation.Token));

        var partial = destination.ToArray();
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => new PdfFileReader(partial, "partial.pdf", PdfEngineOptions.Default));
    }

    /// <summary>Cancelling while a slow destination blocks faults the render and leaves partial output.</summary>
    [Fact]
    public async Task Cancellation_during_a_slow_write_faults_the_render()
    {
        var destination = new GatedReportStream { WritesBeforeBlocking = 1 };
        var layout = StatementLayout("{page}");
        using var cancellation = new CancellationTokenSource();

        var pending = layout.RenderAsync(destination, StreamingOptions(bufferSize: 1_024), cancellation.Token);
        await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await cancellation.CancelAsync();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.NotEmpty(destination.Bytes);
            Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(destination.Bytes), StringComparison.Ordinal);
            Assert.ThrowsAny<Exception>(() => new PdfFileReader(destination.Bytes, "partial.pdf", PdfEngineOptions.Default));
        }
        finally
        {
            destination.Release.TrySetResult();
        }
    }

    /// <summary>A slow destination applies backpressure with bounded writes and completes when released.</summary>
    [Fact]
    public async Task Slow_destination_applies_backpressure_with_bounded_writes()
    {
        var destination = new GatedReportStream { WritesBeforeBlocking = 1 };
        var layout = StatementLayout("{page}");

        var pending = layout.RenderAsync(destination, StreamingOptions(bufferSize: 1_024), Token);
        await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.False(pending.IsCompleted);
        var partial = destination.Bytes;
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);

        destination.Release.TrySetResult();
        await pending;

        Assert.All(destination.WriteLengths, length => Assert.InRange(length, 1, 1_024));
        Assert.True(destination.WriteLengths.Count > 1);
        var bytes = destination.Bytes;
        var info = await InspectAsync(bytes);
        Assert.Equal((await InspectAsync(await RenderStreamAsync(layout))).PageCount, info.PageCount);
        Assert.Contains("Statement line 1", await PageTextAsync(bytes, 1));
    }

    /// <summary>A destination that fails mid-write leaves discardable partial bytes and the stream open when asked.</summary>
    [Fact]
    public async Task Mid_write_failure_leaves_partial_output_without_a_valid_pdf()
    {
        var destination = new FailingReportStream(acceptBytes: 200);
        var layout = StatementLayout();

        await Assert.ThrowsAsync<IOException>(() =>
            layout.RenderAsync(destination, StreamingOptions(leaveOpen: true), Token));

        var partial = destination.Bytes;
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
        Assert.ThrowsAny<Exception>(() => new PdfFileReader(partial, "partial.pdf", PdfEngineOptions.Default));
        Assert.True(destination.CanWrite);
    }

    /// <summary>A step past the wall-clock deadline throws TimeoutException instead of hanging.</summary>
    [Fact]
    public async Task Deadline_elapsed_during_a_callback_throws_timeout()
    {
        var started = Stopwatch.GetTimestamp();
        var header = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            SpinWait.SpinUntil(() => Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(80));
            surface.DrawText($"H {context.PageNumber}/{context.PageCount}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));
        layout.AddParagraph(Lines("L", 10), Style(10, 10));
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            layout.RenderAsync(destination, StreamingOptions(deadline: TimeSpan.FromMilliseconds(20)), Token));

        Assert.Contains("Deadline", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>A blocked destination is interrupted by the deadline and mapped to TimeoutException.</summary>
    [Fact]
    public async Task Deadline_elapsed_during_a_slow_write_throws_timeout()
    {
        var destination = new GatedReportStream { WritesBeforeBlocking = 1 };
        var layout = StatementLayout("{page}");
        _ = await RenderStreamAsync(layout);

        try
        {
            var pending = layout.RenderAsync(
                destination,
                StreamingOptions(bufferSize: 1_024, deadline: TimeSpan.FromMilliseconds(150)),
                Token);
            await destination.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

            await Assert.ThrowsAsync<TimeoutException>(() => pending);
            Assert.NotEmpty(destination.Bytes);
            Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(destination.Bytes), StringComparison.Ordinal);
        }
        finally
        {
            destination.Release.TrySetResult();
        }
    }
}
