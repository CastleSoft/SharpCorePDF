using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Validation;

/// <summary>
/// Builds the rich flow corpus document through both report backends and states what independent readers
/// and renderers have to find in it.
/// </summary>
internal static class FlowReportCorpus
{
    private const string SourceId = "00112233445566778899AABBCCDDEEFF";
    private const string SamplePngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAABgAAAAMCAYAAAB4MH11AAAAKUlEQVR4nGNkYJj2n4uBgYFWmIVBhIGmgGXUAkJgNIgIgtEgIghoHkQAddMDhf4wDO4AAAAASUVORK5CYII=";

    private static readonly DateTimeOffset Moment = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static async Task<(byte[] Builder, byte[] Streaming, object Manifest)> BuildAsync()
    {
        var layout = CreateLayout();
        var authoring = PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = SourceId,
            ContentCompression = PdfContentCompression.Flate,
        };
        var metadata = new PdfMetadata { Title = "Rich flow report", Author = "SharpCorePDF validation" };
        var builderBytes = layout
            .Render(PdfDocumentBuilder.Create(authoring).WithMetadata(metadata))
            .ToArray();
        using var destination = new MemoryStream();
        await layout.RenderAsync(
            destination,
            new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions { Authoring = authoring, LeaveOpen = true },
                Metadata = metadata,
            },
            CancellationToken.None).ConfigureAwait(false);
        var streamingBytes = destination.ToArray();

        var manifest = new
        {
            files = new[] { "report-flow-builder.pdf", "report-flow-streaming.pdf" },
            outline = new object[]
            {
                new
                {
                    title = "Rich flow report",
                    level = 0,
                    children = new object[]
                    {
                        new { title = "Inline runs and links", level = 1 },
                        new { title = "Two column section", level = 1 },
                        new { title = "Closing notes", level = 1 },
                    },
                },
            },
            externalUris = new[] { "https://example.com/rich" },
            minimumInternalLinks = 5,
            tocTitles = new[] { "Rich flow report", "Inline runs and links", "Two column section", "Closing notes" },
            tokens = new[]
            {
                "Rich flow report", "Inline runs and links", "highlighted", "website", "columns",
                "Nested alpha", "Callout title", "Figure 1: rich sample", "Two column section",
                "Column callout", "inside the table", "A quoted sentence", "Author", "Ada Lovelace",
                "Validated", "Closing notes", "Footnote on the inline page", "Footnote on the closing page",
                "Page 1 of",
            },
        };
        return (builderBytes, streamingBytes, manifest);
    }

    private static PdfReportLayout CreateLayout()
    {
        var face = PdfTypeface.FromTrueType(
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "DejaVuSans-subset.ttf")));
        var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
        var bold = PdfTypeface.Standard(StandardFont.HelveticaBold);
        var bodyText = new PdfTextStyle(face, 9.5, leading: 13);
        var body = new PdfReportTextStyle(bodyText);
        var boldStyle = new PdfReportTextStyle(new PdfTextStyle(bold, 9.5, leading: 13));
        var heading = new PdfTextStyle(helvetica, 14, leading: 19);
        var subheading = new PdfTextStyle(helvetica, 11, leading: 15);
        var small = new PdfReportTextStyle(new PdfTextStyle(helvetica, 9, leading: 12));
        var accent = new PdfColor(40, 90, 150);
        var image = Convert.FromBase64String(SamplePngBase64);
        var tableColumns = new PdfReportTableColumn[] { new("Key", 1), new("Value", 1) };
        var tableRows = new string?[][] { new[] { "Key", "inside the table" }, new[] { "Count", "2" } };
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(420, 520),
            Margins = PdfReportMargins.Uniform(28),
            Header = PdfReportBand.Text("Rich flow corpus", new PdfTextStyle(helvetica, 9, leading: 12)),
            Footer = PdfReportBand.Text("Page {page} of {pages}", new PdfTextStyle(helvetica, 9, leading: 12), PdfReportBandAlignment.Right),
        });

        layout
            .AddTableOfContents(body)
            .AddHeading("Rich flow report", heading, level: 1, anchor: "intro")
            .AddHeading("Inline runs and links", subheading, level: 2, anchor: "inline")
            .AddRichParagraph(
            [
                PdfReportInline.Text("Normal ", body),
                PdfReportInline.Text("bold", boldStyle),
                PdfReportInline.Text(" accent", Rich(face, 9.5, accent), PdfReportTextScript.Normal),
                PdfReportInline.Text(" sup", Rich(face, 8, accent), PdfReportTextScript.Superscript),
                PdfReportInline.Text(" sub", Rich(face, 8, accent), PdfReportTextScript.Subscript),
                PdfReportInline.Text(
                    " highlighted",
                    new PdfReportTextStyle(bodyText, null, PdfReportFill.Solid(new PdfColor(255, 244, 180)), underline: true, strikeThrough: true)),
                PdfReportInline.LineBreak,
                PdfReportInline.Image(image, 33, 16, altText: "sample badge"),
                PdfReportInline.Text(" external ", body),
                PdfReportInline.UrlLink("website", new PdfReportTextStyle(bodyText, accent, underline: true), "https://example.com/rich"),
                PdfReportInline.Text(" internal ", body),
                PdfReportInline.AnchorLink("columns", new PdfReportTextStyle(bodyText, accent, underline: true), "columns"),
                PdfReportInline.Text(" with a footnote", body),
                PdfReportInline.Footnote("Footnote on the inline page.", small),
            ])
            .AddList(
            [
                new PdfReportListItem(
                    [PdfReportInline.Text("First ordered item", body)],
                    children:
                    [
                        PdfReportListItem.Text("Nested alpha", body),
                        PdfReportListItem.Text("Nested beta", body),
                    ],
                    childOptions: new PdfReportListOptions(PdfReportListKind.Bullet, bulletGlyph: "-", indentPerLevel: 16, markerStyle: small)),
                PdfReportListItem.Text("Second ordered item with enough words to wrap across more than one line in the narrow content width", body),
                PdfReportListItem.Text("Third ordered item", body),
            ],
            new PdfReportListOptions(PdfReportListKind.Numeric, markerStyle: small))
            .AddRichCallout(
                "Callout title",
                [PdfReportInline.Text("Callout body with ", body), PdfReportInline.Text("bold", boldStyle), PdfReportInline.Text(" words.", body)])
            .AddFigure(image, "Figure 1: rich sample", small, new PdfReportFigureOptions { Anchor = "figure" })
            .AddHeading("Two column section", subheading, level: 2, anchor: "columns")
            .AddColumns(
                new PdfReportColumns(2, gap: 14, PdfReportColumnFill.Balanced)
                    .AddRichParagraph([PdfReportInline.Text("Balanced columns flow rich paragraphs, callouts and tables across two columns and spill onto the next page when needed.", body)])
                    .AddCallout("Column callout", "A callout inside a column.", body)
                    .AddTable(
                        new PdfReportTable(tableColumns, tableRows),
                        new PdfReportTableOptions(bodyText, bodyText, cellPadding: 2)))
            .AddRichBlockQuote([PdfReportInline.Text("A quoted sentence closes the rich section.", body)])
            .AddSummaryPanel(
                "Summary",
                [new PdfReportSummaryField("Author", "Ada Lovelace"), new PdfReportSummaryField("State", "Validated")],
                boldStyle,
                body)
            .AddHorizontalRule()
            .AddHeading("Closing notes", subheading, level: 2, anchor: "closing")
            .AddRichParagraph(
            [
                PdfReportInline.Text("Closing paragraph with a second footnote and some words that flow to another page if needed.", body),
                PdfReportInline.Footnote("Footnote on the closing page.", small),
            ]);

        return layout;
    }

    private static PdfReportTextStyle Rich(PdfTypeface face, double size, PdfColor color) =>
        new(new PdfTextStyle(face, size, color, leading: size + 3));
}
