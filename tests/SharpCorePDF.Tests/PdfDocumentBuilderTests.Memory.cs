using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Allocation budgets and deterministic output checks for the in-memory authoring builder.</summary>
public sealed partial class PdfDocumentBuilderTests
{
    private const int MemoryStatementPages = 1_000;
    private const int MemoryStatementLinesPerPage = 40;
    private const int MemoryReportLinesPerPage = 42;
    private const long UncompressedStatementBudget = 40L * 1024 * 1024;
    private const long FlateStatementBudget = 24L * 1024 * 1024;
    private const long SaveStatementBudget = 16L * 1024 * 1024;
    private const long ReportLayoutBudget = 48L * 1024 * 1024;

    private static PdfAuthoringOptions MemoryOptions(PdfContentCompression compression) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = compression,
        };

    private static byte[] BuildMemoryStatement(PdfTypeface body, int pages, PdfContentCompression compression)
    {
        var builder = PdfDocumentBuilder.Create(MemoryOptions(compression));

        for (var index = 0; index < pages; index++)
        {
            var number = index + 1;
            builder.AddPage(PdfPageSize.Letter, page =>
            {
                page.DrawText(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number} of {pages}"),
                    40,
                    36,
                    body,
                    10);

                for (var line = 1; line <= MemoryStatementLinesPerPage; line++)
                {
                    page.DrawText(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Line {line:00} of statement {number:0000} for account 1234567890"),
                        40,
                        60 + (line * 14),
                        body,
                        9);
                }

                page.DrawText("End of statement", 40, 660, body, 9);
            });
        }

        return builder.ToArray();
    }

    private static string MemoryReportText(int pages)
    {
        var statement = new StringBuilder(pages * 260);
        var lineCount = pages * MemoryReportLinesPerPage;

        for (var line = 1; line <= lineCount; line++)
        {
            if (line > 1)
            {
                statement.Append('\n');
            }

            statement.Append(
                CultureInfo.InvariantCulture,
                $"Statement line {line:D5} | account 0000 | amount 123.45");
        }

        return statement.ToString();
    }

    private static byte[] BuildMemoryReport(string statementText)
    {
        var style = new PdfTextStyle(PdfTypeface.Standard(StandardFont.Helvetica), 10, leading: 14);
        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(595, 712),
            Margins = PdfReportMargins.Uniform(48),
            Header = PdfReportBand.Text("Monthly statement", style),
            Footer = PdfReportBand.Text("Page {page} of {pages}", style, PdfReportBandAlignment.Right),
        };
        return new PdfReportLayout(options)
            .AddParagraph(statementText, style)
            .Render(PdfDocumentBuilder.Create(MemoryOptions(PdfContentCompression.None)))
            .ToArray();
    }

    private static long MeasureAllocated(Action action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static async Task<long> MeasureAllocatedAsync(Func<Task> action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        await action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>The 1,000-page in-memory statement stays within its allocation budget and stays deterministic.</summary>
    /// <param name="compression">The page content compression mode.</param>
    [Theory]
    [InlineData(PdfContentCompression.None)]
    [InlineData(PdfContentCompression.Flate)]
    public async Task Thousand_page_in_memory_statement_stays_within_budget(PdfContentCompression compression)
    {
        var body = EmbeddedFace;
        _ = BuildMemoryStatement(body, 10, compression);
        var budget = compression == PdfContentCompression.Flate ? FlateStatementBudget : UncompressedStatementBudget;
        long allocated = 0;
        var first = BuildMemoryStatement(body, MemoryStatementPages, compression);
        // The first render warms tiered JIT paths; measure a fresh build after it.
        allocated = MeasureAllocated(() => BuildMemoryStatement(body, MemoryStatementPages, compression));
        var second = BuildMemoryStatement(body, MemoryStatementPages, compression);

        Assert.True(first.Length > 100_000);
        Assert.Equal(first, second);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(first)),
            Convert.ToHexString(SHA256.HashData(second)));
        Assert.True(
            allocated <= budget,
            $"the in-memory 1,000-page statement ({compression}) allocated {allocated} bytes; budget is {budget} bytes.");

        var info = await InspectAsync(first);
        Assert.Equal(MemoryStatementPages, info.PageCount);
        var firstText = PlainText(await TextAsync(first, PageRange.Single(1)));
        var lastText = PlainText(await TextAsync(first, PageRange.Single(MemoryStatementPages)));
        Assert.Contains("Statement page 1 of 1000", firstText);
        Assert.Contains("Statement page 1000 of 1000", lastText);
        Assert.Contains("End of statement", lastText);
    }

    /// <summary>A 1,000-page report layout stays within its in-memory allocation budget and stays deterministic.</summary>
    [Fact]
    public async Task Thousand_page_in_memory_report_layout_stays_within_budget()
    {
        var warmupText = MemoryReportText(100);
        _ = BuildMemoryReport(warmupText);
        var statementText = MemoryReportText(MemoryStatementPages);
        var first = BuildMemoryReport(statementText);
        var allocated = MeasureAllocated(() => BuildMemoryReport(statementText));
        var second = BuildMemoryReport(statementText);

        Assert.Equal(first, second);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(first)),
            Convert.ToHexString(SHA256.HashData(second)));
        Assert.True(
            allocated <= ReportLayoutBudget,
            $"the in-memory 1,000-page report layout allocated {allocated} bytes; budget is {ReportLayoutBudget} bytes.");

        var info = await InspectAsync(first);
        Assert.Equal(MemoryStatementPages, info.PageCount);
        var firstText = PlainText(await TextAsync(first, PageRange.Single(1)));
        var lastText = PlainText(await TextAsync(first, PageRange.Single(MemoryStatementPages)));
        Assert.Contains("Monthly statement", firstText);
        Assert.Contains("Statement line 00001", firstText);
        Assert.Contains("Page 1 of 1000", firstText);
        Assert.Contains("Statement line 42000", lastText);
        Assert.Contains("Page 1000 of 1000", lastText);
    }

    /// <summary>SaveAsync streams the same bytes without materializing the full output array and preserves failure semantics.</summary>
    [Fact]
    public async Task SaveAsync_streams_the_in_memory_statement_within_budget_and_keeps_failures_side_effect_free()
    {
        var body = EmbeddedFace;
        _ = BuildMemoryStatement(body, 10, PdfContentCompression.None);
        var builder = CreateStatementBuilder(body, MemoryStatementPages);
        var allocated = await MeasureAllocatedAsync(() => builder.SaveAsync(Stream.Null, Token));

        Assert.True(
            allocated <= SaveStatementBudget,
            $"SaveAsync of the in-memory 1,000-page statement allocated {allocated} bytes; budget is {SaveStatementBudget} bytes.");

        using var destination = new MemoryStream();
        await builder.SaveAsync(destination, Token);
        Assert.Equal(builder.ToArray(), destination.ToArray());

        using var invalidDestination = new MemoryStream();
        var invalid = PdfDocumentBuilder.Create(MemoryOptions((PdfContentCompression)99))
            .AddPage(PdfPageSize.Letter, page => page.DrawText("Invalid", 40, 40, body, 10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => invalid.SaveAsync(invalidDestination, Token));
        Assert.Equal(0, invalidDestination.Length);

        using var cancelledDestination = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => builder.SaveAsync(cancelledDestination, cancellation.Token));
        Assert.Equal(0, cancelledDestination.Length);
    }

    private static PdfDocumentBuilder CreateStatementBuilder(PdfTypeface body, int pages)
    {
        var builder = PdfDocumentBuilder.Create(MemoryOptions(PdfContentCompression.None));

        for (var index = 0; index < pages; index++)
        {
            var number = index + 1;
            builder.AddPage(PdfPageSize.Letter, page =>
            {
                page.DrawText(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number} of {pages}"),
                    40,
                    36,
                    body,
                    10);

                for (var line = 1; line <= MemoryStatementLinesPerPage; line++)
                {
                    page.DrawText(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Line {line:00} of statement {number:0000} for account 1234567890"),
                        40,
                        60 + (line * 14),
                        body,
                        9);
                }

                page.DrawText("End of statement", 40, 660, body, 9);
            });
        }

        return builder;
    }
}
