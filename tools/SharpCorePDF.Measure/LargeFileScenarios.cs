using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Runtime;
using System.Runtime.InteropServices;
using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Measure;

/// <summary>
/// Deterministic padded large-file fixtures and the stage-by-stage allocation profile of the lazy read path.
/// </summary>
/// <remarks>
/// The fixture is generated here instead of checked in: a 500 MiB or 560 MiB file does not belong in the
/// repository, and generating it from a fixed document makes its SHA-256 reproducible on every machine.
/// The 2-page document carries an embedded full Lato program and a first-page/last-page sentinel so both
/// SharpCorePDF and OpenNetPDF can open and extract it.
/// </remarks>
internal static class LargeFileScenarios
{
    private const int SentinelPages = 2;

    public static async Task ProfileLazyAsync()
    {
        var root = FindRoot();
        var scratch = Path.Combine(Path.GetTempPath(), "scpdf-assets");
        Directory.CreateDirectory(scratch);
        var source = Path.Combine(scratch, "large-sentinel-source.pdf");
        var sourceBytes = BuildSentinelDocument(root);
        File.WriteAllBytes(source, sourceBytes);
        Console.WriteLine(
            $"environment: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}, "
            + $"{Environment.ProcessorCount} logical cores, server GC {GCSettings.IsServerGC}");
        Console.WriteLine(
            $"fixture source: {sourceBytes.Length:N0} B, SHA-256 {Sha256(sourceBytes)}");
        Console.WriteLine();

        foreach (var megabytes in new[] { 500, 560 })
        {
            var path = Pad(source, Path.Combine(scratch, $"large-sentinel-{megabytes}mb.pdf"), megabytes * 1024 * 1024);
            var size = new FileInfo(path).Length;
            Console.WriteLine(
                $"fixture {megabytes} MiB: {size:N0} B, SHA-256 {Sha256(path)}");

            await ProfileFixtureAsync(path);
            Console.WriteLine();
        }
    }

    private static async Task ProfileFixtureAsync(string path)
    {
        var options = PdfEngineOptions.Default with { UseSeekBasedRead = true };
        var token = CancellationToken.None;

        // Warm every stage so tiered JIT and the shared array pool are not charged to the first sample.
        for (var warm = 0; warm < 2; warm++)
        {
            await using var stream = Open(path);
            var source = new PdfSeekSource(stream, path, options, token);
            using var buffer = new PdfDocumentBuffer(source, options.SeekCacheBytes);
            var reader = new PdfFileReader(buffer, path, options, null);
            _ = reader.Pages;
            _ = PdfDocumentInspection.ReadMetadata(reader);
            _ = PdfDocumentInspection.Describe(reader, reader.LengthBytes);
            var page = reader.Pages[0];
            var content = PdfPageContentReader.ReadPageContent(reader, page, [], 1);
            if (content is not null)
            {
                var glyphs = new PdfTextCollector(reader, 1, []).Collect(content, ResolveResources(reader, page));
                _ = glyphs.Count;
            }
        }

        await Stage("stream open (FileStream)", async () =>
        {
            await using var stream = Open(path);
            return (long)stream.Length;
        });

        await Stage("seek source + document buffer", () =>
        {
            var stream = Open(path);
            try
            {
                var source = new PdfSeekSource(stream, path, options, token);
                using var buffer = new PdfDocumentBuffer(source, options.SeekCacheBytes);
                return Task.FromResult((long)buffer.Length);
            }
            finally
            {
                stream.Dispose();
            }
        });

        await Stage("header + xref/trailer", () =>
        {
            var stream = Open(path);
            try
            {
                var source = new PdfSeekSource(stream, path, options, token);
                using var buffer = new PdfDocumentBuffer(source, options.SeekCacheBytes);
                var reader = new PdfFileReader(buffer, path, options, null);
                return Task.FromResult((long)reader.CrossReferenceTable.Count);
            }
            finally
            {
                stream.Dispose();
            }
        });

        await Stage("page tree walk", () =>
        {
            var stream = Open(path);
            try
            {
                var source = new PdfSeekSource(stream, path, options, token);
                using var buffer = new PdfDocumentBuffer(source, options.SeekCacheBytes);
                var reader = new PdfFileReader(buffer, path, options, null);
                return Task.FromResult((long)reader.Pages.Count);
            }
            finally
            {
                stream.Dispose();
            }
        });

        await Stage("inspect result (Describe)", async () =>
        {
            await using var stream = Open(path);
            var source = new PdfSeekSource(stream, path, options, token);
            using var buffer = new PdfDocumentBuffer(source, options.SeekCacheBytes);
            using var reader = new PdfFileReader(buffer, path, options, null);
            return PdfDocumentInspection.Describe(reader, reader.LengthBytes).PageCount;
        });

        await Stage("inspect (public API)", async () =>
        {
            var inspector = new PdfInspectorService(new PdfDocumentReader(options));
            var info = await inspector.InspectAsync(new PdfFileSource(path), cancellationToken: token);
            return info.PageCount;
        });

        await Stage("selected-page open", async () =>
        {
            await using var stream = Open(path);
            using var reader = await PdfDocumentOpener.OpenAsync(path, stream, options, null, token);
            return reader.LengthBytes;
        });

        await Stage("page content decode", async () =>
        {
            await using var stream = Open(path);
            using var reader = await PdfDocumentOpener.OpenAsync(path, stream, options, null, token);
            var page = reader.Pages[0];
            var content = PdfPageContentReader.ReadPageContent(reader, page, [], 1);
            return content?.LongLength ?? 0;
        });

        await Stage("glyph collection", async () =>
        {
            await using var stream = Open(path);
            using var reader = await PdfDocumentOpener.OpenAsync(path, stream, options, null, token);
            var page = reader.Pages[0];
            var content = PdfPageContentReader.ReadPageContent(reader, page, [], 1);
            var resources = ResolveResources(reader, page);
            var glyphs = new PdfTextCollector(reader, 1, []).Collect(content!, resources);
            return glyphs.Count;
        });

        await Stage("text page 1 (public API)", async () =>
        {
            var reader = new PdfContentReaderService(new PdfPageContentReader(options));
            var result = await reader.ReadTextAsync(new PdfFileSource(path), PageRange.Single(1), cancellationToken: token);
            return result.Items.Count;
        });

        await Stage("text last page (public API)", async () =>
        {
            var reader = new PdfContentReaderService(new PdfPageContentReader(options));
            var result = await reader.ReadTextAsync(new PdfFileSource(path), PageRange.Single(SentinelPages), cancellationToken: token);
            return result.Items.Count;
        });
    }

    /// <summary>
    /// Compares the bounded-backing options weighed for issue #75 on one deterministic 100 MiB fixture:
    /// windowed positioned reads (the product lazy path), segmented pooled streaming and a BCL
    /// memory-mapped view, beside the contiguous full-read paths.
    /// </summary>
    public static async Task FullReadBackingAsync()
    {
        const int Megabytes = 100;
        var root = FindRoot();
        var scratch = Path.Combine(Path.GetTempPath(), "scpdf-assets");
        Directory.CreateDirectory(scratch);
        var source = Path.Combine(scratch, "large-sentinel-source.pdf");
        var sourceBytes = BuildSentinelDocument(root);
        File.WriteAllBytes(source, sourceBytes);
        var path = Pad(source, Path.Combine(scratch, $"large-sentinel-{Megabytes}mb.pdf"), Megabytes * 1024 * 1024);
        var size = new FileInfo(path).Length;
        var token = CancellationToken.None;
        var lazyOptions = PdfEngineOptions.Default with { UseSeekBasedRead = true };

        Console.WriteLine(
            $"environment: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSArchitecture}, "
            + $"{Environment.ProcessorCount} logical cores, server GC {GCSettings.IsServerGC}");
        Console.WriteLine(
            $"fixture {Megabytes} MiB: {size:N0} B, SHA-256 {Sha256(path)}; fixture source SHA-256 {Sha256(sourceBytes)}");
        Console.WriteLine();

        // Warm code paths and the shared pools.
        _ = File.ReadAllBytes(path);
        await using (var warmFull = Open(path))
        {
            _ = await new PdfDocumentReader().ReadWithBytesAsync("full.pdf", warmFull, null, token);
        }

        await using (var warmLazy = Open(path))
        {
            _ = await new PdfDocumentReader(lazyOptions).ReadAsync("full.pdf", warmLazy, null, token);
        }

        _ = await SegmentedScanAsync(path, token);
        _ = MappedScan(path);

        await Stage("File.ReadAllBytes (contiguous baseline)", async () =>
        {
            await Task.CompletedTask;
            return File.ReadAllBytes(path).LongLength;
        });

        await Stage("default full-read inspect (byte[] path)", async () =>
        {
            await using var stream = Open(path);
            var info = await new PdfDocumentReader().ReadAsync("full.pdf", stream, null, token);
            return info.SourceLengthBytes ?? 0;
        });

        await Stage("ReadWithBytesAsync (byte[] contract)", async () =>
        {
            await using var stream = Open(path);
            var read = await new PdfDocumentReader().ReadWithBytesAsync("full.pdf", stream, null, token);
            return read.Bytes.Length;
        });

        await Stage("windowed inspect (seek-based cache)", async () =>
        {
            await using var stream = Open(path);
            var info = await new PdfDocumentReader(lazyOptions).ReadAsync("full.pdf", stream, null, token);
            return info.SourceLengthBytes ?? 0;
        });

        await Stage("segmented pooled scan (1 MiB chunks)", () => SegmentedScanAsync(path, token));
        await Stage("memory-mapped scan (BCL view)", () =>
        {
            var bytes = MappedScan(path);
            return Task.FromResult(bytes);
        });
    }

    private static async Task<long> SegmentedScanAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = Open(path);
        var chunk = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        var total = 0L;

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(chunk, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        return total;
    }

    private static long MappedScan(string path)
    {
        var length = new FileInfo(path).Length;
        var chunk = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        var total = 0L;

        try
        {
            using var mapping = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            using var view = mapping.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
            var count = 0;

            while (total < length)
            {
                var take = (int)Math.Min(chunk.Length, length - total);
                view.ReadArray(total, chunk, 0, take);
                total += take;
                count++;
            }

            if (count == 0)
            {
                return 0;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        return total;
    }

    private static PdfDictionary? ResolveResources(PdfFileReader reader, SourcePage page) =>
        reader.ResolveDictionary(page.Dictionary.Get("Resources"))
        ?? reader.ResolveDictionary(page.Inherited.Get("Resources"));

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);

    private static async Task Stage(string label, Func<Task<long>> action)
    {
        const int Rounds = 3;
        var allocated = new List<long>(Rounds);
        var elapsed = new List<double>(Rounds);
        var completed = 0L;

        for (var round = 0; round < Rounds; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            completed = await action();
            watch.Stop();
            allocated.Add(GC.GetTotalAllocatedBytes(precise: true) - before);
            elapsed.Add(watch.Elapsed.TotalMilliseconds);
        }

        allocated.Sort();
        elapsed.Sort();
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"  {label,-38} {allocated[Rounds / 2],10:N0} B allocated  {elapsed[Rounds / 2],8:N3} ms  units {completed:N0}"));
    }

    private static byte[] BuildSentinelDocument(string root)
    {
        var fontBytes = File.ReadAllBytes(
            Path.Combine(root, "examples", "SharpCorePDF.XlsxFontAdapter", "Assets", "Lato-Regular.ttf"));
        var typeface = PdfTypeface.FromTrueType(fontBytes);
        var builder = PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
        });

        foreach (var pageNumber in Enumerable.Range(1, SentinelPages))
        {
            var sentinel = pageNumber == 1 ? "FIRST-PAGE-SENTINEL" : "LAST-PAGE-SENTINEL";
            builder.AddPage(PdfPageSize.A4, page =>
            {
                page.DrawText("SharpCorePDF large-file sentinel fixture", 40, 800, typeface, 12);
                page.DrawText(sentinel, 40, 780, typeface, 12);
                page.DrawText($"Page {pageNumber} of {SentinelPages}", 40, 40, typeface, 10);
            });
        }

        return builder.ToArray();
    }

    public static string Pad(string source, string destination, int size)
    {
        var bytes = File.ReadAllBytes(source);

        if (bytes.Length >= size)
        {
            File.WriteAllBytes(destination, bytes);
            return destination;
        }

        var at = bytes.AsSpan().LastIndexOf("startxref"u8);

        if (at < 0)
        {
            at = bytes.Length;
        }

        var extra = size - bytes.Length;
        var line = new byte[81];
        line[0] = (byte)'%';
        line.AsSpan(1, 79).Fill((byte)'p');
        line[80] = (byte)'\n';
        var spaces = new byte[128];
        spaces.AsSpan().Fill((byte)' ');
        var directory = Path.GetDirectoryName(destination);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var output = File.Create(destination);
        output.Write(bytes.AsSpan(0, at));

        var remaining = extra;

        while (remaining >= line.Length)
        {
            output.Write(line);
            remaining -= line.Length;
        }

        while (remaining > 0)
        {
            var take = Math.Min(remaining, spaces.Length);
            output.Write(spaces.AsSpan(0, take));
            remaining -= take;
        }

        output.Write(bytes.AsSpan(at));
        return destination;
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    private static string Sha256(string path) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "tests", "SharpCorePDF.Tests", "Assets", "SafeWebCore.pdf")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"The repository root was not found above {AppContext.BaseDirectory}.");
    }
}
