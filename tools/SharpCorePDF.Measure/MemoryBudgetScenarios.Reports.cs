using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Measure;

/// <summary>Visual-table, rich-flow, composition and in-memory memory-budget scenarios.</summary>
internal static partial class MemoryBudgetScenarios
{
    internal static async Task AddReportAndInMemoryScenariosAsync(
        List<MemoryBudgetScenarioResult> results,
        MemoryBudgetEnvironment environment)
    {
        var embedded = LoadEmbeddedFace();
        var tableStyle = new PdfTextStyle(embedded, 8, leading: 10);
        var logo = ReportVisualScenarios.Logo();

        foreach (var pages in new[] { 100, 1_000, 2_000 })
        {
            var layout = ReportVisualScenarios.StyledTable(pages, embedded, tableStyle, logo);
            var options = new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = FixedAuthoring(PdfContentCompression.Flate),
                    LeaveOpen = true,
                },
            };
            var lastRow = pages * 21;
            var tokens = new (int Page, string Token)[]
            {
                (1, "Styled statement"),
                (1, "R0001"),
                (1, $"Page 1 of {pages}"),
                (pages, $"R{lastRow:D4}"),
                (pages, $"Page {pages} of {pages}"),
            };
            results.Add(
                await MeasureStreamingAsync(
                    $"visual-table-{pages}",
                    $"styled visual table ({pages:N0} pages, Flate)",
                    "two-pass 5-column styled table, 21 rows/page, borders/fills/images",
                    pages,
                    "Flate",
                    environment,
                    destination => layout.RenderAsync(destination, options, CancellationToken.None),
                    bytes => ValidatePdfAsync(bytes, pages, tokens, expectedImages: 1)).ConfigureAwait(false));
        }

        var helm = PdfTypeface.Standard(StandardFont.Helvetica);

        foreach (var pages in new[] { 1_000, 2_000 })
        {
            var layout = FlowReportScenarios.MixedReport(pages, helm, maxFootnotes: pages);
            var options = new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = FixedAuthoring(PdfContentCompression.Flate),
                    LeaveOpen = true,
                },
                Metadata = new PdfMetadata { Title = "Mixed rich flow report" },
            };
            var tokens = new (int Page, string Token)[]
            {
                (1, "Group 1"),
                (1, "Footnote body for group 1."),
                (1, $"Page 1 of {pages}"),
                (pages, $"Group {pages}"),
                (pages, $"Footnote body for group {pages}."),
                (pages, $"Page {pages} of {pages}"),
            };
            results.Add(
                await MeasureStreamingAsync(
                    $"rich-flow-{pages}",
                    $"mixed rich-flow report streaming ({pages:N0} pages, Flate)",
                    "two-pass headings, inline runs/image/footnote, nested lists and callouts",
                    pages,
                    "Flate",
                    environment,
                    destination => layout.RenderAsync(destination, options, CancellationToken.None),
                    bytes => ValidatePdfAsync(bytes, pages, tokens, expectedOutlines: pages)).ConfigureAwait(false));
        }

        foreach (var (id, compression) in new[]
        {
            ("in-memory-statement-none-1000", PdfContentCompression.None),
            ("in-memory-statement-flate-1000", PdfContentCompression.Flate),
        })
        {
            var authoring = FixedAuthoring(compression);
            var tokens = new (int Page, string Token)[]
            {
                (1, "Statement page 1 of 1000"),
                (1, "Line 01 of statement 0001 for account 1234567890"),
                (1_000, "Statement page 1000 of 1000"),
                (1_000, "End of statement"),
            };
            results.Add(
                await MeasureInMemoryAsync(
                    id,
                    $"1,000-page in-memory statement ({compression}; not bounded)",
                    "PdfDocumentBuilder statement, 1,000 pages x 40 lines, ToArray",
                    1_000,
                    compression.ToString(),
                    environment,
                    () => AuthoringScenarios.Statement(authoring, embedded),
                    bytes => ValidatePdfAsync(bytes, 1_000, tokens)).ConfigureAwait(false));
        }

        var reportText = BuildReportStatementText();
        var reportTokens = new (int Page, string Token)[]
        {
            (1, "Monthly statement"),
            (1, "Statement line 00001"),
            (1, "Page 1 of 1000"),
            (1_000, "Statement line 42000"),
            (1_000, "Page 1000 of 1000"),
        };
        results.Add(
            await MeasureInMemoryAsync(
                "in-memory-report-layout-1000",
                "1,000-page in-memory report layout (42 lines/page; not bounded)",
                "PdfReportLayout.Render(PdfDocumentBuilder) + ToArray, 42,000 lines",
                1_000,
                "None",
                environment,
                () => RenderReportLayout(reportText),
                bytes => ValidatePdfAsync(bytes, 1_000, reportTokens)).ConfigureAwait(false));

        var saveBuilder = CreateStatementBuilder(embedded, FixedAuthoring(PdfContentCompression.None));
        var saveTokens = new (int Page, string Token)[]
        {
            (1, "Statement page 1 of 1000"),
            (1, "Line 01 of statement 0001 for account 1234567890"),
            (1_000, "Statement page 1000 of 1000"),
            (1_000, "End of statement"),
        };
        results.Add(
            await MeasureStreamingAsync(
                "in-memory-saveasync-1000",
                "SaveAsync prebuilt 1,000-page in-memory statement",
                "PdfDocumentBuilder.SaveAsync to a counting/hashing destination without the final array",
                1_000,
                "None",
                environment,
                destination => saveBuilder.SaveAsync(destination, CancellationToken.None),
                bytes => ValidatePdfAsync(bytes, 1_000, saveTokens)).ConfigureAwait(false));
    }

    private static string BuildReportStatementText()
    {
        var statement = new StringBuilder(1_000 * 42 * 60);
        const int lines = 1_000 * 42;

        for (var line = 1; line <= lines; line++)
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

    private static byte[] RenderReportLayout(string statementText)
    {
        var bodyStyle = new PdfTextStyle(PdfTypeface.Standard(StandardFont.Helvetica), 10, leading: 14);
        var options = new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(595, 712),
            Margins = PdfReportMargins.Uniform(48),
            Header = PdfReportBand.Text("Monthly statement", bodyStyle),
            Footer = PdfReportBand.Text("Page {page} of {pages}", bodyStyle, PdfReportBandAlignment.Right),
        };
        return new PdfReportLayout(options)
            .AddParagraph(statementText, bodyStyle)
            .Render(PdfDocumentBuilder.Create(FixedAuthoring(PdfContentCompression.None)))
            .ToArray();
    }

    private static PdfDocumentBuilder CreateStatementBuilder(PdfTypeface body, PdfAuthoringOptions authoring)
    {
        var builder = PdfDocumentBuilder.Create(authoring);

        for (var index = 0; index < 1_000; index++)
        {
            var number = index + 1;
            builder.AddPage(PdfPageSize.Letter, page =>
            {
                page.DrawText(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number} of 1000"),
                    40,
                    36,
                    body,
                    10);

                for (var line = 1; line <= 40; line++)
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
