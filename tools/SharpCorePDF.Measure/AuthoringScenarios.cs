using System.Globalization;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.Measure;

/// <summary>
/// The authoring workloads the measurement harness runs for content compression and the streaming
/// writer: a two-page vector document and a thousand-page statement.
/// </summary>
internal static class AuthoringScenarios
{
    private const int StatementPages = 1000;
    private const int LinesPerPage = 40;
    private const int StatementColumns = 42;

    /// <summary>Builds the two-page vector document with one hundred stroked rectangles per page.</summary>
    /// <param name="options">The authoring options.</param>
    /// <returns>The bytes of the document.</returns>
    public static byte[] Vector(PdfAuthoringOptions options)
    {
        var stroke = new PdfStroke(PdfPaint.Black, width: 1);
        var builder = PdfDocumentBuilder.Create(options);

        for (var pageIndex = 0; pageIndex < 2; pageIndex++)
        {
            builder.AddPage(PdfPageSize.Letter, page =>
            {
                for (var index = 0; index < 100; index++)
                {
                    var column = index % 10;
                    var row = index / 10;
                    var left = 36 + (column * 52);
                    var bottom = 36 + (row * 52);
                    page.DrawRectangle(
                        new PdfRectangle(left, bottom, left + 32, bottom + 22),
                        fill: null,
                        stroke);
                }
            });
        }

        return builder.ToArray();
    }

    /// <summary>Builds the thousand-page statement with the in-memory builder.</summary>
    /// <param name="options">The authoring options.</param>
    /// <param name="body">The embedded face.</param>
    /// <returns>The bytes of the document.</returns>
    public static byte[] Statement(PdfAuthoringOptions options, PdfTypeface body)
    {
        var builder = PdfDocumentBuilder.Create(options);

        for (var index = 0; index < StatementPages; index++)
        {
            var number = index + 1;
            builder.AddPage(PdfPageSize.Letter, page =>
            {
                page.DrawText(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number} of {StatementPages}"),
                    40,
                    36,
                    body,
                    10);

                for (var line = 1; line <= LinesPerPage; line++)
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

    /// <summary>
    /// Streams the thousand-page statement to a counting destination without formatting a string per
    /// line, so the measured allocation is the writer's work and not the harness's text formatting.
    /// </summary>
    /// <param name="options">The streaming writer options.</param>
    /// <param name="body">The embedded face.</param>
    /// <returns>The number of bytes written.</returns>
    public static Task<long> StatementStreamingAsync(
        PdfStreamingWriterOptions options,
        PdfTypeface body) =>
        StatementStreamingCoreAsync(options, body, xmpPacket: null);

    /// <summary>
    /// Streams the same statement with one URL link and one outline bookmark per page, plus an XMP
    /// packet, so the report features' added allocation and output are measured beside the baseline.
    /// </summary>
    /// <param name="options">The streaming writer options.</param>
    /// <param name="body">The embedded face.</param>
    /// <param name="xmpPacket">The XMP packet.</param>
    /// <returns>The number of bytes written.</returns>
    public static Task<long> StatementStreamingWithReportFeaturesAsync(
        PdfStreamingWriterOptions options,
        PdfTypeface body,
        string xmpPacket) =>
        StatementStreamingCoreAsync(options, body, xmpPacket);

    /// <summary>
    /// Streams the statement with the compact navigation workload: one URL link per page, one internal
    /// link on page 1, 11 bookmarks (page 1 and every 100th page) and one XMP packet.
    /// </summary>
    /// <param name="options">The streaming writer options.</param>
    /// <param name="body">The embedded face.</param>
    /// <param name="xmpPacket">The XMP packet.</param>
    /// <returns>The number of bytes written.</returns>
    public static async Task<long> StatementStreamingNavigationBudgetAsync(
        PdfStreamingWriterOptions options,
        PdfTypeface body,
        string xmpPacket)
    {
        using var destination = new CountingStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);
        writer.WithMetadata(new PdfMetadata { Title = "Statement with report navigation" })
            .WithXmp(System.Text.Encoding.UTF8.GetBytes(xmpPacket));

        var header = new char[64];
        var line = new char[64];

        for (var index = 0; index < StatementPages; index++)
        {
            var number = index + 1;
            var page = writer.BeginPage(PdfPageSize.Letter);
            var headerLength = FormatHeader(header, number);
            page.DrawText(header.AsSpan(0, headerLength), 40, 36, body, 10, PdfColor.Black);

            for (var lineNumber = 1; lineNumber <= LinesPerPage; lineNumber++)
            {
                var lineLength = FormatLine(line, lineNumber, number);
                page.DrawText(line.AsSpan(0, lineLength), 40, 60 + (lineNumber * 14), body, 9, PdfColor.Black);
            }

            page.DrawText("End of statement", 40, 660, body, 9, PdfColor.Black);
            page.AddLink(
                new PdfRectangle(360, 28, 572, 44),
                string.Create(CultureInfo.InvariantCulture, $"https://example.com/statement/{number}"));

            if (number == 1)
            {
                page.AddLink(new PdfRectangle(360, 40, 572, 52), new PdfDestination { PageNumber = 500 });
            }

            if (number == 1 || number % 100 == 0)
            {
                writer.AddBookmark(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number}"),
                    new PdfDestination { PageNumber = number, Area = new PdfRectangle(40, 40, 40, 40) });
            }

            await writer.CompletePageAsync().ConfigureAwait(false);
        }

        await writer.CompleteAsync().ConfigureAwait(false);
        return destination.Written;
    }

    private static async Task<long> StatementStreamingCoreAsync(
        PdfStreamingWriterOptions options,
        PdfTypeface body,
        string? xmpPacket)
    {
        using var destination = new CountingStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);

        if (xmpPacket is not null)
        {
            writer.WithMetadata(new PdfMetadata { Title = "Statement with report navigation" })
                .WithXmp(System.Text.Encoding.UTF8.GetBytes(xmpPacket));
        }

        var header = new char[64];
        var line = new char[64];

        for (var index = 0; index < StatementPages; index++)
        {
            var number = index + 1;
            var page = writer.BeginPage(PdfPageSize.Letter);
            var headerLength = FormatHeader(header, number);
            page.DrawText(header.AsSpan(0, headerLength), 40, 36, body, 10, PdfColor.Black);

            for (var lineNumber = 1; lineNumber <= LinesPerPage; lineNumber++)
            {
                var lineLength = FormatLine(line, lineNumber, number);
                page.DrawText(line.AsSpan(0, lineLength), 40, 60 + (lineNumber * 14), body, 9, PdfColor.Black);
            }

            page.DrawText("End of statement", 40, 660, body, 9, PdfColor.Black);

            if (xmpPacket is not null)
            {
                page.AddLink(
                    new PdfRectangle(360, 28, 572, 44),
                    string.Create(CultureInfo.InvariantCulture, $"https://example.com/statement/{number}"));
                writer.AddBookmark(
                    string.Create(CultureInfo.InvariantCulture, $"Statement page {number}"),
                    new PdfDestination { PageNumber = number, Area = new PdfRectangle(40, 40, 40, 40) });
            }

            await writer.CompletePageAsync().ConfigureAwait(false);
        }

        await writer.CompleteAsync().ConfigureAwait(false);
        return destination.Written;
    }

    private static int FormatHeader(Span<char> destination, int page)
    {
        const string Prefix = "Statement page ";
        const string Middle = " of 1000";
        Prefix.AsSpan().CopyTo(destination);
        var position = Prefix.Length;
        page.TryFormat(destination[position..], out var written, default, CultureInfo.InvariantCulture);
        position += written;
        Middle.AsSpan().CopyTo(destination[position..]);
        return position + Middle.Length;
    }

    private static int FormatLine(Span<char> destination, int line, int page)
    {
        const string Prefix = "Line ";
        const string Middle = " of statement ";
        const string Suffix = " for account 1234567890";
        Prefix.AsSpan().CopyTo(destination);
        var position = Prefix.Length;
        line.TryFormat(destination[position..], out var written, "00", CultureInfo.InvariantCulture);
        position += written;
        Middle.AsSpan().CopyTo(destination[position..]);
        position += Middle.Length;
        page.TryFormat(destination[position..], out written, "0000", CultureInfo.InvariantCulture);
        position += written;
        Suffix.AsSpan().CopyTo(destination[position..]);
        return position + Suffix.Length;
    }
}
