using System.Text;
using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Extensions;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the opt-in seek-based read path: bounded memory on a large padded document, parity with the
/// full-read baseline, and the limits that keep positioned reads honest.
/// </summary>
[Collection("LargeFileAllocation")]
public sealed partial class PdfSeekBasedReaderTests
{
    private const int PageSize = PdfDocumentBuffer.PageSize;

    private static readonly PdfEngineOptions LazyOptions = PdfEngineOptions.Default with { UseSeekBasedRead = true };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Inspecting a 600 MiB seekable document is not refused by the default 512 MiB MaxSourceBytes, reads
    /// only a few pages through positioned reads, and allocates a bounded amount instead of the file size.
    /// </summary>
    [Fact]
    public async Task Inspecting_a_600_megabyte_seekable_document_stays_bounded()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var reader = new PdfDocumentReader(LazyOptions);

        // Warm the code paths so JIT work is not charged to the measured read.
        await using (var warm = new PaddedPdfStream(bytes, 600 * 1024 * 1024))
        {
            await reader.ReadAsync("large.pdf", warm, null, Token);
        }

        await using var stream = new PaddedPdfStream(bytes, 600 * 1024 * 1024);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var info = await reader.ReadAsync("large.pdf", stream, null, Token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var baseline = await new PdfDocumentReader().ReadAsync("large.pdf", new MemoryStream(bytes), null, Token);

        Assert.True(stream.Length > 512L * 1024 * 1024);
        Assert.Equal(6, info.PageCount);
        Assert.Equal(baseline.Version, info.Version);
        Assert.Equal(baseline.Metadata, info.Metadata);
        Assert.Equal(baseline.Pages, info.Pages);
        Assert.Equal(baseline.Warnings, info.Warnings);
        Assert.Equal(stream.Length, info.SourceLengthBytes);
        Assert.True(stream.BytesRead < 4 * 1024 * 1024, $"Read {stream.BytesRead} bytes to inspect a padded document.");
        Assert.True(allocated < 4 * 1024 * 1024, $"Allocated {allocated} bytes to inspect a 600 MiB document.");
    }

    /// <summary>
    /// The text, glyphs and warnings of the first and the last page of the large padded fixture match the
    /// full-read baseline of the same document.
    /// </summary>
    [Fact]
    public async Task First_and_last_page_text_glyphs_and_warnings_match_the_full_read_baseline()
    {
        var bytes = PdfContentFixtures.TextPages();
        var fullReader = new PdfPageContentReader();
        var lazyReader = new PdfPageContentReader(LazyOptions);

        foreach (var (range, expected) in new[] { (PageRange.Single(1), "Page one"), (PageRange.Single(2), "Page two") })
        {
            var baselineText = await fullReader.ReadTextAsync("large.pdf", new MemoryStream(bytes), range, null, Token);
            await using var padded = new PaddedPdfStream(bytes, 600 * 1024 * 1024);
            var lazyText = await lazyReader.ReadTextAsync("large.pdf", padded, range, null, Token);

            Assert.Equal(expected, Assert.Single(baselineText.Items).Text);
            Assert.Equal(baselineText.Warnings, lazyText.Warnings);
            Assert.Equal(baselineText.Items.Select(block => block.Text), lazyText.Items.Select(block => block.Text));
            Assert.Equal(baselineText.Items.Select(block => block.BoundingBox), lazyText.Items.Select(block => block.BoundingBox));

            var baselineGlyphs = await fullReader.ReadGlyphsAsync("large.pdf", new MemoryStream(bytes), range, null, Token);
            await using var paddedGlyphs = new PaddedPdfStream(bytes, 600 * 1024 * 1024);
            var lazyGlyphs = await lazyReader.ReadGlyphsAsync("large.pdf", paddedGlyphs, range, null, Token);

            Assert.NotEmpty(baselineGlyphs.Items);
            Assert.Equal(baselineGlyphs.Warnings, lazyGlyphs.Warnings);
            Assert.Equal(baselineGlyphs.Items, lazyGlyphs.Items);
        }
    }

    /// <summary>Object streams and a cross-reference stream are read through the seek path with parity.</summary>
    [Fact]
    public async Task Object_streams_and_xref_streams_match_the_full_read_baseline()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.Modern, Token);
        var baseline = await new PdfDocumentReader().ReadAsync("Modern.pdf", new MemoryStream(bytes), null, Token);
        var lazy = await new PdfDocumentReader(LazyOptions).ReadAsync("Modern.pdf", new TrackingSeekableStream(bytes), null, Token);

        Assert.Equal(baseline.PageCount, lazy.PageCount);
        Assert.Equal(baseline.Metadata, lazy.Metadata);
        Assert.Equal(baseline.Pages, lazy.Pages);
        Assert.Equal(baseline.Warnings, lazy.Warnings);

        var baselineText = await new PdfPageContentReader().ReadTextAsync("Modern.pdf", new MemoryStream(bytes), PageRange.All, null, Token);
        var lazyText = await new PdfPageContentReader(LazyOptions).ReadTextAsync("Modern.pdf", new TrackingSeekableStream(bytes), PageRange.All, null, Token);

        Assert.Equal(baselineText.Warnings, lazyText.Warnings);
        Assert.Equal(baselineText.Items.Select(block => block.Text), lazyText.Items.Select(block => block.Text));
    }

    /// <summary>An encrypted document is refused by the seek path instead of being read through it.</summary>
    [Fact]
    public async Task Refuses_an_encrypted_document_on_the_seek_path()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.Encrypted, Token);

        var exception = await Assert.ThrowsAsync<PdfUnsupportedFeatureException>(() =>
            new PdfDocumentReader(LazyOptions).ReadAsync("Encrypted.pdf", new MemoryStream(bytes), null, Token));

        Assert.Equal("Encrypted.pdf", exception.SourceName);
        Assert.Equal("seek-based read of encrypted documents", exception.Feature);
    }

    /// <summary>A damaged table falls back to the full-read recovery path when the source fits the limit.</summary>
    [Fact]
    public async Task Falls_back_to_full_read_for_a_damaged_cross_reference_table()
    {
        var bytes = WithBrokenStartXref(await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token));
        var baseline = await new PdfDocumentReader().ReadAsync("damaged.pdf", new MemoryStream(bytes), null, Token);
        var lazy = await new PdfDocumentReader(LazyOptions).ReadAsync("damaged.pdf", new TrackingSeekableStream(bytes), null, Token);

        Assert.Equal(baseline.PageCount, lazy.PageCount);
        Assert.Equal(baseline.Warnings.Select(warning => warning.Kind), lazy.Warnings.Select(warning => warning.Kind));
        Assert.Contains(lazy.Warnings, warning => warning.Kind == PdfWarningKind.CrossReferenceRebuilt);
    }

    /// <summary>A damaged table that cannot fall back because of MaxSourceBytes is refused with that reason.</summary>
    [Fact]
    public async Task Reports_a_damaged_table_over_max_source_bytes_as_a_format_error()
    {
        var bytes = WithBrokenStartXref(await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token));
        var options = LazyOptions with { MaxSourceBytes = 64 * 1024 };

        var exception = await Assert.ThrowsAsync<PdfSourceFormatException>(() =>
            new PdfDocumentReader(options).ReadAsync("damaged.pdf", new TrackingSeekableStream(bytes), null, Token));

        Assert.Contains("MaxSourceBytes", exception.Detail, StringComparison.Ordinal);
    }

    /// <summary>A truncated stream object is read the same way by both paths.</summary>
    [Fact]
    public async Task Reads_a_truncated_object_matching_full_read()
    {
        var objects = new PdfBuilder();
        var catalog = objects.Reserve();
        var pages = objects.Reserve();
        var page = objects.Reserve();
        var content = objects.Reserve();

        objects.Set(
            content,
            Encoding.Latin1.GetBytes("<< /Filter /FlateDecode /Length 999 >>\nstream\n").Concat(new byte[] { 0x78, 0x9C, 0x01 }).ToArray());
        objects.Set(
            page,
            $"<< /Type /Page /Parent {pages} 0 R /MediaBox [0 0 595 842] /Contents {content} 0 R >>");
        objects.Set(pages, $"<< /Type /Pages /Kids [{page} 0 R] /Count 1 /MediaBox [0 0 595 842] >>");
        objects.Set(catalog, $"<< /Type /Catalog /Pages {pages} 0 R >>");
        var bytes = objects.Build(catalog);

        var baseline = await new PdfPageContentReader().ReadTextAsync("truncated.pdf", new MemoryStream(bytes), PageRange.All, null, Token);
        var lazy = await new PdfPageContentReader(LazyOptions).ReadTextAsync("truncated.pdf", new TrackingSeekableStream(bytes), PageRange.All, null, Token);

        Assert.Equal(baseline.Warnings.Select(warning => warning.Kind), lazy.Warnings.Select(warning => warning.Kind));
        Assert.Equal(baseline.Items.Select(block => block.Text), lazy.Items.Select(block => block.Text));
        Assert.Contains(lazy.Warnings, warning => warning.Kind == PdfWarningKind.ContentStreamUnreadable);
    }

    /// <summary>Replaces the startxref offset with zeros, so the table has to be rebuilt by scanning.</summary>
    /// <param name="document">The document bytes.</param>
    /// <returns>A copy whose <c>startxref</c> points at offset zero.</returns>
    private static byte[] WithBrokenStartXref(byte[] document)
    {
        var text = Encoding.Latin1.GetString(document);
        var position = text.LastIndexOf("startxref", StringComparison.Ordinal) + "startxref".Length;

        while (position < text.Length && text[position] is '\r' or '\n' or ' ' or '\t')
        {
            position++;
        }

        var end = position;

        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        var copy = document.ToArray();

        for (var index = position; index < end; index++)
        {
            copy[index] = (byte)'0';
        }

        return copy;
    }

    /// <summary>Cancelling before or during a positioned read stops it with an operation-cancelled exception.</summary>
    [Fact]
    public async Task Honours_cancellation_on_positioned_reads()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var reader = new PdfDocumentReader(LazyOptions);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reader.ReadAsync("cancelled.pdf", new MemoryStream(bytes), null, cancelled.Token));

        using var duringRead = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reader.ReadAsync("cancelled.pdf", new CancelingStream(bytes, duringRead), null, duringRead.Token));
    }

    /// <summary>The wall-clock deadline is enforced on a positioned read that outlives it.</summary>
    [Fact]
    public async Task Honours_the_seek_read_deadline()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var options = LazyOptions with { SeekReadTimeout = TimeSpan.FromMilliseconds(10) };

        var exception = await Assert.ThrowsAsync<PdfReadLimitException>(() =>
            new PdfDocumentReader(options).ReadAsync("slow.pdf", new SlowStream(bytes), null, Token));

        Assert.Contains("SeekReadTimeout", exception.Detail, StringComparison.Ordinal);
    }

    /// <summary>The byte budget stops positioned reads before the document is materialised.</summary>
    [Fact]
    public async Task Honours_the_seek_read_byte_budget()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var options = LazyOptions with { MaxSeekReadBytes = PageSize };

        var exception = await Assert.ThrowsAsync<PdfReadLimitException>(() =>
            new PdfDocumentReader(options).ReadAsync("budget.pdf", new MemoryStream(bytes), null, Token));

        Assert.Contains("MaxSeekReadBytes", exception.Detail, StringComparison.Ordinal);
    }

    /// <summary>A non-seekable source keeps the byte-array path even when the option is switched on.</summary>
    [Fact]
    public async Task Non_seekable_stream_keeps_the_full_read_fallback()
    {
        var bytes = await File.ReadAllBytesAsync(TestAssets.SafeWebCore, Token);
        var baseline = await new PdfDocumentReader().ReadAsync("SafeWebCore.pdf", new MemoryStream(bytes), null, Token);
        var lazy = await new PdfDocumentReader(LazyOptions).ReadAsync("SafeWebCore.pdf", new NonSeekableStream(bytes), null, Token);

        Assert.Equal(baseline.PageCount, lazy.PageCount);
        Assert.Equal(baseline.Pages, lazy.Pages);
        Assert.Equal(baseline.Warnings, lazy.Warnings);
    }

    /// <summary>Selecting pages to merge and to edit works through the seek path and writes the same bytes.</summary>
    [Fact]
    public async Task Selected_page_merge_and_edit_work_through_the_seek_path()
    {
        var path = TestAssets.SafeWebCore;
        var mergeOutput = MergeOutputOptions.Default with
        {
            ModificationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var mergePlan = MergePlan.Create().AddFile(path, pages: "1,6").WithOutput(mergeOutput);
        var fullMerge = new PdfMergerService(new PdfDocumentReader(), new PdfMergeEngine());
        var lazyMerge = new PdfMergerService(new PdfDocumentReader(LazyOptions), new PdfMergeEngine(LazyOptions));

        Assert.Equal(
            await fullMerge.MergeToBytesAsync(mergePlan, Token),
            await lazyMerge.MergeToBytesAsync(mergePlan, Token));

        var editOutput = PdfEditOutputOptions.Default with
        {
            ModificationDate = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
            DocumentId = "seek-edit",
        };
        var editPlan = PdfEditPlan.Create(editOutput).RotatePage(1, PageRotation.Clockwise90);
        var fullEdit = new PdfDocumentEditorService(new PdfDocumentReader(), new PdfEditEngine());
        var lazyEdit = new PdfDocumentEditorService(new PdfDocumentReader(LazyOptions), new PdfEditEngine(LazyOptions));

        Assert.Equal(
            await fullEdit.ApplyToArrayAsync(new SharpCorePDF.Infrastructure.Sources.PdfFileSource(path), editPlan, cancellationToken: Token),
            await lazyEdit.ApplyToArrayAsync(new SharpCorePDF.Infrastructure.Sources.PdfFileSource(path), editPlan, cancellationToken: Token));
    }

    /// <summary>A stream that presents a small document as a much larger padded PDF without holding the padding.</summary>
    private sealed class PaddedPdfStream : Stream
    {
        private readonly byte[] prefix;
        private readonly byte[] suffix;
        private readonly long padding;
        private readonly long commentRegion;
        private long position;

        public PaddedPdfStream(byte[] document, long padding)
        {
            this.padding = padding;
            commentRegion = padding / 81 * 81;

            var text = Encoding.Latin1.GetString(document);
            var split = text.LastIndexOf("startxref", StringComparison.Ordinal);
            prefix = document[..split];
            suffix = document[split..];
        }

        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => prefix.Length + padding + suffix.Length;

        public override long Position
        {
            get => position;
            set => position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var written = 0;

            while (written < buffer.Length && position < Length)
            {
                if (position < prefix.Length)
                {
                    var take = (int)Math.Min(buffer.Length - written, prefix.Length - position);
                    prefix.AsSpan((int)position, take).CopyTo(buffer[written..]);
                    written += take;
                    position += take;
                }
                else if (position < prefix.Length + padding)
                {
                    var offset = position - prefix.Length;
                    var take = (int)Math.Min(buffer.Length - written, padding - offset);
                    var destination = buffer.Slice(written, take);

                    for (var index = 0; index < take; index++)
                    {
                        var at = offset + index;
                        destination[index] = at >= commentRegion
                            ? (byte)' '
                            : (byte)(at % 81 == 0 ? '%' : at % 81 == 80 ? '\n' : 'p');
                    }

                    written += take;
                    position += take;
                }
                else
                {
                    var suffixOffset = (int)(position - prefix.Length - padding);
                    var take = Math.Min(buffer.Length - written, suffix.Length - suffixOffset);
                    suffix.AsSpan(suffixOffset, take).CopyTo(buffer[written..]);
                    written += take;
                    position += take;
                }
            }

            BytesRead += written;
            return written;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                _ => Length + offset,
            };

            return position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A seekable stream over bytes that counts what it was asked to read.</summary>
    private sealed class TrackingSeekableStream(byte[] content) : Stream
    {
        private long position;

        public long BytesRead { get; private set; }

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
            var take = (int)Math.Min(buffer.Length, content.Length - position);

            if (take <= 0)
            {
                return 0;
            }

            content.AsSpan((int)position, take).CopyTo(buffer);
            position += take;
            BytesRead += take;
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

    /// <summary>A seekable stream that cancels its token after the first read.</summary>
    private sealed class CancelingStream(byte[] content, CancellationTokenSource source) : Stream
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
            var take = (int)Math.Min(buffer.Length, content.Length - position);

            if (take <= 0)
            {
                return 0;
            }

            content.AsSpan((int)position, take).CopyTo(buffer);
            position += take;
            source.Cancel();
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

    /// <summary>A seekable stream whose reads are slow, so the deadline can be observed deterministically.</summary>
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

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A non-seekable stream over bytes.</summary>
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

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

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

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
