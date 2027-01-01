using OpenNetPdf;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePdfBuilder = SharpCorePDF.Infrastructure.PdfDocumentBuilder;
using SharpCorePageSize = SharpCorePDF.Domain.ValueObjects.PdfPageSize;

namespace SharpCorePDF.Competitive;

/// <summary>
/// TrueType-profile fixtures for the OpenNetPdf comparison. The shared ContentFixtures documents use a
/// base-14 Type1 Helvetica that OpenNetPdf 0.1.0 refuses; these fixtures carry the same page shape with
/// an embedded TrueType program so every engine reads the same bytes. The extraction fixture keeps the
/// exact text of ContentFixtures.Text (200 pages, 16,400 words, 69,492 non-whitespace letters). The
/// merge sources are ten identical five-page documents authored with full Lato embedding because
/// OpenNetPdf ImportPages rejects subset fonts from other writers and caps one import at 10,000,000
/// AggregateWork units, which a ten-page source exceeds.
/// </summary>
internal static class TruetypeFixtures
{
    private const string Line = "The quick brown fox jumps over the lazy dog and keeps running south.";

    public static byte[] Text(int pages, byte[] fontBytes)
    {
        var typeface = PdfTypeface.FromTrueType(fontBytes);
        var builder = SharpCorePdfBuilder.Create(PdfAuthoringOptions.Default with
        {
            CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DocumentId = "00112233445566778899AABBCCDDEEFF",
        });

        for (var pageNumber = 1; pageNumber <= pages; pageNumber++)
        {
            var number = pageNumber;
            var total = pages;
            builder.AddPage(SharpCorePageSize.A4, canvas =>
            {
                canvas.DrawText($"Page {number} of {total}", 40, 40, typeface, 11);
                for (var line = 0; line < 6; line++)
                {
                    canvas.DrawText(Line, 40, 60 + (line * 14), typeface, 11);
                }
            });
        }

        return builder.ToArray();
    }

    public static byte[] MergeSource(byte[] fontBytes, int pages = 5, int linesPerPage = 20)
    {
        using var builder = OpenNetPdf.PdfDocumentBuilder.Create(OpenNetPdfAdapter.CreateBuildOptions());
        using var fontStream = new MemoryStream(fontBytes, writable: false);
        var font = builder.EmbedTrueTypeFont(fontStream, new PdfFontOptions(), CancellationToken.None);

        for (var pageNumber = 1; pageNumber <= pages; pageNumber++)
        {
            var page = builder.AddPage(OpenNetPdf.PdfPageSize.A4);
            for (var line = 1; line <= linesPerPage; line++)
            {
                page.DrawText(
                    font,
                    SharpCorePdfAdapter.CreationText(pageNumber, line),
                    40,
                    800 - ((line - 1) * 14),
                    12,
                    CancellationToken.None);
            }
        }

        using var output = new MemoryStream();
        builder.Save(output, OpenNetPdfAdapter.CreateSaveOptions(), CancellationToken.None);
        return output.ToArray();
    }
}
