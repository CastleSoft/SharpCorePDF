using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Allocation and parity budgets of the lazy read path on the 500 MiB and 560 MiB fixtures.
/// </summary>
public sealed partial class PdfSeekBasedReaderTests
{
    private const int InspectBudgetBytes = 150 * 1024;
    private const int TextBudgetBytes = 250 * 1024;

    /// <summary>
    /// Inspecting a 500/560 MiB seekable document and extracting its first or last page stay within the
    /// budgets the lazy path is held to: 150 KiB for inspect and 250 KiB for selected-page text.
    /// </summary>
    /// <param name="megabytes">The size of the padded fixture in MiB.</param>
    [Theory]
    [InlineData(500)]
    [InlineData(560)]
    public async Task Lazy_inspect_and_selected_page_text_stay_within_the_allocation_budgets(int megabytes)
    {
        var bytes = PdfContentFixtures.TextPages();
        var padding = (long)megabytes * 1024 * 1024;
        var reader = new PdfDocumentReader(LazyOptions);
        var contentReader = new PdfPageContentReader(LazyOptions);

        // Warm JIT and the shared page pool; the measured rounds take the smallest allocation so a
        // transient rent by another test on the shared pool cannot turn the budget into a timing test.
        for (var warm = 0; warm < 2; warm++)
        {
            await using var warmStream = new PaddedPdfStream(bytes, padding);
            await reader.ReadAsync("large.pdf", warmStream, null, Token);

            await using var warmText = new PaddedPdfStream(bytes, padding);
            await contentReader.ReadTextAsync("large.pdf", warmText, PageRange.Single(1), null, Token);
        }

        var inspectAllocated = await MinimumAsync(rounds: 3, async () =>
        {
            await using var stream = new PaddedPdfStream(bytes, padding);
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var info = await reader.ReadAsync("large.pdf", stream, null, Token);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            Assert.Equal(2, info.PageCount);
            Assert.Equal(padding + bytes.Length, info.SourceLengthBytes);
            return allocated;
        });

        Assert.True(
            inspectAllocated <= InspectBudgetBytes,
            $"Lazy inspect of the {megabytes} MiB fixture allocated {inspectAllocated} B, past the {InspectBudgetBytes} B budget.");

        foreach (var page in new[] { 1, 2 })
        {
            var textAllocated = await MinimumAsync(rounds: 3, async () =>
            {
                await using var stream = new PaddedPdfStream(bytes, padding);
                var before = GC.GetTotalAllocatedBytes(precise: true);
                var text = await contentReader.ReadTextAsync(
                    "large.pdf",
                    stream,
                    PageRange.Single(page),
                    null,
                    Token);
                var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
                Assert.Equal(page == 1 ? "Page one" : "Page two", Assert.Single(text.Items).Text);
                return allocated;
            });

            Assert.True(
                textAllocated <= TextBudgetBytes,
                $"Lazy text of page {page} on the {megabytes} MiB fixture allocated {textAllocated} B, past the {TextBudgetBytes} B budget.");
        }
    }

    /// <summary>
    /// On the 500 MiB and 560 MiB fixtures the lazy path matches the full-read baseline for inspection,
    /// first and last page text, glyphs, geometry, metadata and warnings.
    /// </summary>
    /// <param name="megabytes">The size of the padded fixture in MiB.</param>
    [Theory]
    [InlineData(500)]
    [InlineData(560)]
    public async Task Lazy_large_fixture_matches_the_full_read_baseline(int megabytes)
    {
        var bytes = PdfContentFixtures.TextPages();
        var padding = (long)megabytes * 1024 * 1024;
        var baselineInfo = await new PdfDocumentReader().ReadAsync("large.pdf", new MemoryStream(bytes), null, Token);
        await using var large = new PaddedPdfStream(bytes, padding);
        var lazyInfo = await new PdfDocumentReader(LazyOptions).ReadAsync("large.pdf", large, null, Token);

        Assert.Equal(baselineInfo.Version, lazyInfo.Version);
        Assert.Equal(baselineInfo.Metadata, lazyInfo.Metadata);
        Assert.Equal(baselineInfo.Pages, lazyInfo.Pages);
        Assert.Equal(baselineInfo.Warnings, lazyInfo.Warnings);
        Assert.Equal(baselineInfo.PageCount, lazyInfo.PageCount);
        Assert.Equal(large.Length, lazyInfo.SourceLengthBytes);

        var fullReader = new PdfPageContentReader();
        var lazyReader = new PdfPageContentReader(LazyOptions);

        foreach (var (range, expected) in new[]
        {
            (PageRange.Single(1), "Page one"),
            (PageRange.Single(2), "Page two"),
        })
        {
            var baselineText = await fullReader.ReadTextAsync("large.pdf", new MemoryStream(bytes), range, null, Token);
            await using var largeText = new PaddedPdfStream(bytes, padding);
            var lazyText = await lazyReader.ReadTextAsync("large.pdf", largeText, range, null, Token);

            Assert.Equal(expected, Assert.Single(baselineText.Items).Text);
            Assert.Equal(baselineText.Warnings, lazyText.Warnings);
            Assert.Equal(
                baselineText.Items.Select(block => (block.Text, block.BoundingBox)),
                lazyText.Items.Select(block => (block.Text, block.BoundingBox)));

            var baselineGlyphs = await fullReader.ReadGlyphsAsync("large.pdf", new MemoryStream(bytes), range, null, Token);
            await using var largeGlyphs = new PaddedPdfStream(bytes, padding);
            var lazyGlyphs = await lazyReader.ReadGlyphsAsync("large.pdf", largeGlyphs, range, null, Token);

            Assert.NotEmpty(baselineGlyphs.Items);
            Assert.Equal(baselineGlyphs.Warnings, lazyGlyphs.Warnings);
            Assert.Equal(baselineGlyphs.Items, lazyGlyphs.Items);
        }
    }

    private static async Task<long> MinimumAsync(int rounds, Func<Task<long>> action)
    {
        var minimum = long.MaxValue;

        for (var round = 0; round < rounds; round++)
        {
            minimum = Math.Min(minimum, await action());
        }

        return minimum;
    }
}
