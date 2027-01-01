using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Facade;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Examples;

/// <summary>
/// The task-focused quickstarts: low-memory reading with explicit budgets and a bounded-memory
/// streaming report with a two-pass <c>{pages}</c> footer.
/// </summary>
internal static class QuickstartExamples
{
    /// <summary>Reads a PDF with the seek-based low-memory path and explicit budgets.</summary>
    /// <param name="context">The documents and output folder.</param>
    /// <param name="cancellationToken">A token to cancel the work.</param>
    public static async Task ReadLargePdfAsync(ExampleContext context, CancellationToken cancellationToken)
    {
        // The facade enables the seek-based reader by default; the explicit engine options below show
        // how to raise its budgets (and the full-read fallback's MaxSourceBytes) for a large document.
        var options = PdfFacadeOptions.Default with
        {
            LowMemoryReads = true,
            EngineOptions = PdfEngineOptions.Default with
            {
                UseSeekBasedRead = true,
                MaxSourceBytes = 1024L * 1024 * 1024,
                MaxSeekReadBytes = 2L * 1024 * 1024 * 1024,
                SeekReadTimeout = TimeSpan.FromMinutes(2),
            },
        };

        var info = await PdfTasks.InspectAsync(context.RichContent, options: options, cancellationToken: cancellationToken);
        Report.Item("read", info);
        Report.Item("source bytes", info.SourceLengthBytes);
        Report.Item("pages", info.PageCount);
        Report.Item("seek path", "UseSeekBasedRead = true (facade LowMemoryReads default)");

        var text = await PdfTasks.ReadTextAsync(
            context.RichContent,
            "1",
            options: options,
            cancellationToken: cancellationToken);
        Report.Item("page 1 text blocks", text.Items.Count);
    }

    /// <summary>Streams a multi-page report to a file with bounded memory and a two-pass page footer.</summary>
    /// <param name="context">The documents and output folder.</param>
    /// <param name="cancellationToken">A token to cancel the work.</param>
    public static async Task StreamReportAsync(ExampleContext context, CancellationToken cancellationToken)
    {
        var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
        var body = new PdfTextStyle(helvetica, 9, leading: 12);
        var heading = new PdfTextStyle(helvetica, 14, leading: 18);

        var report = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.A4,
            Margins = PdfReportMargins.Uniform(36),
            Header = PdfReportBand.Text("Monthly statement", heading),
            Footer = PdfReportBand.Text("Page {page} of {pages}", body, PdfReportBandAlignment.Center),
        });

        for (var page = 1; page <= 120; page++)
        {
            report.AddParagraph($"Statement page {page}", heading);
            report.AddParagraph(
                string.Join(
                    "\n",
                    Enumerable.Range(1, 35).Select(line => $"Line {line:00} of account 1234567890 amount {line * 1.25:0.00}")),
                body);
        }

        var authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
            ContentCompression = PdfContentCompression.Flate,
        };

        var streaming = new PdfReportStreamingOptions
        {
            WriterOptions = new PdfStreamingWriterOptions
            {
                Authoring = authoring,
                MaxPages = 10_000,
                MaxPageContentBytes = 16 * 1024 * 1024,
            },

            // Auto uses two-pass counting and emission because the footer depends on {pages}.
            Mode = PdfReportStreamingMode.Auto,
            Metadata = new PdfMetadata { Title = "Streaming report quickstart", Author = "SharpCorePDF examples" },
            MaxPlanBytes = 16 * 1024 * 1024,
            MaxWork = 10_000_000,
            MaxResources = 1_024,
            Deadline = TimeSpan.FromSeconds(30),
        };

        var destination = context.OutputPath("quickstart-report.pdf");
        await PdfTasks.RenderReportToFileAsync(report, destination, streaming, cancellationToken);

        var info = await PdfTasks.InspectAsync(destination, cancellationToken: cancellationToken);
        Report.Item("wrote", destination);
        Report.Item("bytes", new FileInfo(destination).Length);
        Report.Item("pages", info.PageCount);
        Report.Item("mode", "Auto -> two-pass counting + emission ({pages} footer)");
    }
}
