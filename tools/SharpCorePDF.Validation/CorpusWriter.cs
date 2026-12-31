using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpCorePDF.Application.Extensions;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Entities;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Validation;

/// <summary>
/// Writes the documents the independent validators read, and a manifest of what each one has to say.
/// </summary>
/// <remarks>
/// <para>
/// A validator that only reports "no problems" proves the file is well formed, not that it says what was
/// written into it. The manifest is the other half: the text every page carries (for the text round trip),
/// the algorithm, revision, passwords and permissions of every encrypted file (for the encryption matrix),
/// the revisions of every incrementally updated file and the identifier its source started with (for the
/// update invariants), and the signer and expected coverage of every signed file (for pyHanko).
/// </para>
/// <para>
/// Passwords and the signing key are made for the run and written only into the corpus directory, which is
/// an artefact of the run and never committed, so no credential lives in the repository.
/// </para>
/// </remarks>
internal static class CorpusWriter
{
    private const string SourceId = "00112233445566778899AABBCCDDEEFF";

    private static readonly DateTimeOffset Moment = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>The lines of the standard-font document, page by page, in the order they are drawn.</summary>
    private static readonly string[][] StandardText =
    [
        [
            "The quick brown fox jumps over the lazy dog",
            "Façade, café, naïve, résumé, Ångström, Øre",
            "Price: 12,50 € – “quoted” and ‘single’ … done",
        ],
        [
            "Times-Roman 0123456789 (parentheses) and a \\ backslash",
            "Courier: [brackets] {braces} <angles> & % # $",
        ],
    ];

    /// <summary>The lines of the embedded-font document, which the subset of the face covers.</summary>
    private static readonly string[][] EmbeddedText =
    [
        [
            "Veuillez trouver ci-joint le décompte pour l'immeuble 12345.",
            "Référence : é è à ç ô ï ' / |",
            "Total : 1 234,56 EUR",
        ],
    ];

    /// <summary>The lines of the report-flow document: three pages of a table with a repeating header and page numbers.</summary>
    private static readonly string[][] ReportText = BuildReportText();

    /// <summary>The lines of the streamed report with links, an outline and XMP metadata.</summary>
    private static readonly string[][] StreamingNavigationText =
    [
        ["Streaming report navigation", "Page 1 of 2"],
        ["Streaming report destination", "Page 2 of 2"],
    ];

    /// <summary>The lines of the styled visual table document: two pages with fills, borders, spans and images.</summary>
    private static readonly string[][] StyledReportText = BuildStyledReportText();

    private const string StyledLogoPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAASElEQVR4nJXCQRFAAAAAwYsggggiiCCCCJ73FEEEEUQQQQQRRJDhdhYwHmwZbZlsmW1ZbFlt2WzZbTlsOW25bLlteWx5bflMfwjC8AFiUcCcAAAAAElFTkSuQmCC";

    private static string[][] BuildStyledReportText()
    {
        var first = new List<string>
        {
            "Styled report validation", "Code", "Description", "Qty", "Amount", "Logo",
        };

        for (var row = 1; row <= 9; row++)
        {
            first.Add($"R{row:D2}");
            first.Add($"Statement item {row:D2}");
            first.Add(row.ToString(System.Globalization.CultureInfo.InvariantCulture));
            first.Add($"{row}.00");
        }

        first.Add("Total");
        first.Add("Grand total footer");
        first.Add("328.00");
        first.Add("Page 1 of 2");
        var second = new List<string>
        {
            "Styled report validation", "Code", "Description", "Qty", "Amount", "Logo",
        };

        for (var row = 10; row <= 12; row++)
        {
            second.Add($"R{row:D2}");
            second.Add($"Statement item {row:D2}");
            second.Add(row.ToString(System.Globalization.CultureInfo.InvariantCulture));
            second.Add($"{row}.00");
        }

        second.Add("SPAN");
        second.Add("Merged note across three columns");
        second.Add("Alpha");
        second.Add("Bravo");
        second.Add("Charlie");
        second.Add("Total");
        second.Add("Grand total footer");
        second.Add("328.00");
        second.Add("Page 2 of 2");
        return [[.. first], [.. second]];
    }

    /// <summary>The lines of the templated composition report: three pages with templates, blocks and a closing panel.</summary>
    private static readonly string[][] CompositionText =
    [
        [
            "ACME INVOICE - Summary",
            "Invoice INV-100",
            "Service fee 10.00",
            "Thank you for your business.",
            "Page 1 of 3",
        ],
        [
            "ACME running - Invoice INV-100",
            "Details",
            "Figure 1 - logo",
            "Page 2 of 3",
        ],
        [
            "ACME running - Notes",
            "Notes",
            "Delivered on time.",
            "Totals",
            "Total due: 12.00",
            "Page 3 of 3",
        ],
    ];

    private static string[][] BuildReportText()
    {
        var pages = new List<string[]>();

        for (var page = 1; page <= 3; page++)
        {
            var lines = new List<string> { "Report validation", "Code", "Item", "Amount", $"Page {page} of 3" };

            for (var row = ((page - 1) * 6) + 1; row <= page * 6; row++)
            {
                lines.Add($"R{row:D2}");
                lines.Add($"Item {row}");
                lines.Add($"{row}.00");
            }

            pages.Add([.. lines]);
        }

        return [.. pages];
    }

    /// <summary>Writes the corpus.</summary>
    /// <param name="directory">The directory the documents and the manifest are written to.</param>
    /// <returns>0 when the corpus was written.</returns>
    public static async Task<int> WriteAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var services = Probe.Services;
        var manifest = new Dictionary<string, object>(StringComparer.Ordinal) { ["generator"] = "SharpCorePDF.Validation corpus" };

        var standard = StandardDocument();
        var embedded = await EmbeddedDocumentAsync().ConfigureAwait(false);
        var compressed = await EmbeddedDocumentAsync(PdfContentCompression.Flate).ConfigureAwait(false);
        var streaming = await StreamingDocumentAsync().ConfigureAwait(false);
        var reportStreaming = await ReportStreamingDocumentAsync().ConfigureAwait(false);
        var navigation = await StreamingNavigationDocumentAsync().ConfigureAwait(false);
        var flow = await FlowReportCorpus.BuildAsync().ConfigureAwait(false);
        await SaveAsync(directory, "report-flow-builder.pdf", flow.Builder).ConfigureAwait(false);
        await SaveAsync(directory, "report-flow-streaming.pdf", flow.Streaming).ConfigureAwait(false);
        var compositionFace = PdfTypeface.FromTrueType(await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Assets", "DejaVuSans-subset.ttf")).ConfigureAwait(false));
        var composition = CompositionDocument(compositionFace);
        var compositionStreaming = await CompositionStreamingDocumentAsync(compositionFace).ConfigureAwait(false);
        await SaveAsync(directory, "text-standard.pdf", standard).ConfigureAwait(false);
        await SaveAsync(directory, "text-embedded.pdf", embedded).ConfigureAwait(false);
        await SaveAsync(directory, "text-compressed.pdf", compressed).ConfigureAwait(false);
        await SaveAsync(directory, "text-streaming.pdf", streaming).ConfigureAwait(false);
        await SaveAsync(directory, "report-layout.pdf", ReportDocument()).ConfigureAwait(false);
        await SaveAsync(directory, "report-streaming.pdf", reportStreaming).ConfigureAwait(false);
        await SaveAsync(directory, "report-streaming-navigation.pdf", navigation).ConfigureAwait(false);
        var styledStreaming = await StyledReportStreamingDocumentAsync().ConfigureAwait(false);
        await SaveAsync(directory, "report-visual-table.pdf", StyledReportDocument()).ConfigureAwait(false);
        await SaveAsync(directory, "report-visual-table-streaming.pdf", styledStreaming).ConfigureAwait(false);
        await SaveAsync(directory, "report-composition.pdf", composition).ConfigureAwait(false);
        await SaveAsync(directory, "report-composition-streaming.pdf", compositionStreaming).ConfigureAwait(false);
        // The merge copies pages it did not write, so the text has to survive the copier as well as the writer.
        var merged = await services.GetRequiredService<IPdfMerger>().MergeToBytesAsync(
            MergePlan.Create()
                .AddSource(PdfSource.Create(new PdfByteArraySource(standard, "text-standard.pdf")))
                .AddSource(PdfSource.Create(new PdfByteArraySource(embedded, "text-embedded.pdf")))
                .WithOutput(output => output with { ModificationDate = Moment }),
            CancellationToken.None).ConfigureAwait(false);

        await SaveAsync(directory, "text-merged.pdf", merged).ConfigureAwait(false);

        manifest["text"] = new object[]
        {
            new { file = "text-standard.pdf", pages = StandardText },
            new { file = "text-embedded.pdf", pages = EmbeddedText },
            new { file = "text-compressed.pdf", pages = EmbeddedText },
            new { file = "text-streaming.pdf", pages = EmbeddedText },
            new { file = "text-merged.pdf", pages = StandardText.Concat(EmbeddedText).ToArray() },
            new { file = "report-layout.pdf", pages = ReportText },
            new { file = "report-streaming.pdf", pages = ReportText },
            new { file = "report-streaming-navigation.pdf", pages = StreamingNavigationText },
            new { file = "report-visual-table.pdf", pages = StyledReportText },
            new { file = "report-composition.pdf", pages = CompositionText },
            new { file = "report-composition-streaming.pdf", pages = CompositionText },
        };

        manifest["fonts"] = new[]
        {
            "text-standard.pdf", "text-embedded.pdf", "text-compressed.pdf", "text-streaming.pdf", "text-merged.pdf",
            "report-streaming-navigation.pdf", "report-flow-builder.pdf", "report-flow-streaming.pdf",
        };
        manifest["flow"] = flow.Manifest;
        manifest["navigation"] = new[]
        {
            new
            {
                file = "report-streaming-navigation.pdf",
                pages = 2,
                links = new object[]
                {
                    new { page = 1, uri = "https://example.com/report" },
                    new { page = 1, targetPage = 2, area = new[] { 20d, 500d, 220d, 600d } },
                    new { page = 2, targetPage = 1, area = (double[]?)null },
                },
                outline = new object[]
                {
                    new
                    {
                        title = "Report",
                        targetPage = 1,
                        open = false,
                        children = new object[]
                        {
                            new { title = "Details", targetPage = 2, open = true },
                        },
                    },
                    new { title = "Website", uri = "https://example.com/", open = true },
                },
                xmp = new[] { "Validation corpus: streamed report navigation" },
            },
        };
        manifest["encryption"] = await WriteEncryptedAsync(directory, services, standard).ConfigureAwait(false);
        manifest["incremental"] = await WriteIncrementalAsync(directory, services).ConfigureAwait(false);
        manifest["signatures"] = await WriteSignedAsync(directory, services, standard).ConfigureAwait(false);

        await File.WriteAllTextAsync(
            Path.Combine(directory, "manifest.json"),
            JsonSerializer.Serialize(manifest, Json)).ConfigureAwait(false);

        Console.WriteLine($"corpus written to {Path.GetFullPath(directory)}");
        return 0;
    }

    private static byte[] StandardDocument(string? documentId = null)
    {
        var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
        var times = PdfTypeface.Standard(StandardFont.TimesRoman);
        var courier = PdfTypeface.Standard(StandardFont.Courier);

        return PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = documentId ?? SourceId })
            .WithMetadata(new PdfMetadata { Title = "Validation corpus: standard fonts" })
            .AddPage(PdfPageSize.A4, page => page
                .DrawText(StandardText[0][0], 72, 100, helvetica, 14)
                .DrawText(StandardText[0][1], 72, 130, helvetica, 14)
                .DrawText(StandardText[0][2], 72, 160, helvetica, 14))
            .AddPage(PdfPageSize.Letter, page => page
                .DrawText(StandardText[1][0], 72, 100, times, 14)
                .DrawText(StandardText[1][1], 72, 130, courier, 12))
            .ToArray();
    }

    private static async Task<byte[]> EmbeddedDocumentAsync(PdfContentCompression compression = PdfContentCompression.None)
    {
        var face = PdfTypeface.FromTrueType(await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Assets", "DejaVuSans-subset.ttf")).ConfigureAwait(false));

        return PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = SourceId,
            ContentCompression = compression,
        })
            .WithMetadata(new PdfMetadata { Title = "Validation corpus: embedded subset" })
            .AddPage(PdfPageSize.A4, page => page
                .DrawText(EmbeddedText[0][0], 72, 100, face, 12)
                .DrawText(EmbeddedText[0][1], 72, 130, face, 12)
                .DrawText(EmbeddedText[0][2], 72, 160, face, 12))
            .ToArray();
    }

    private static async Task<byte[]> StreamingDocumentAsync()
    {
        var face = PdfTypeface.FromTrueType(await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Assets", "DejaVuSans-subset.ttf")).ConfigureAwait(false));

        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(
            destination,
            new PdfStreamingWriterOptions
            {
                Authoring = PdfAuthoringOptions.Default with
                {
                    CreationDate = Moment,
                    DocumentId = SourceId,
                    ContentCompression = PdfContentCompression.Flate,
                },
                LeaveOpen = true,
            });

        writer.WithMetadata(new PdfMetadata { Title = "Validation corpus: streamed embedded subset" });
        var page = writer.BeginPage(PdfPageSize.A4);
        page.DrawText(EmbeddedText[0][0], 72, 100, face, 12)
            .DrawText(EmbeddedText[0][1], 72, 130, face, 12)
            .DrawText(EmbeddedText[0][2], 72, 160, face, 12);
        await writer.CompletePageAsync().ConfigureAwait(false);
        await writer.CompleteAsync().ConfigureAwait(false);
        return destination.ToArray();
    }

    /// <summary>Writes the streamed report with links, an outline and an XMP packet for the navigation validators.</summary>
    private static async Task<byte[]> StreamingNavigationDocumentAsync()
    {
        var face = PdfTypeface.FromTrueType(await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Assets", "DejaVuSans-subset.ttf")).ConfigureAwait(false));
        const string Packet = """
            <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
             <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
              <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
               <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Validation corpus: streamed report navigation</rdf:li></rdf:Alt></dc:title>
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            <?xpacket end="w"?>
            """;

        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(
            destination,
            new PdfStreamingWriterOptions
            {
                Authoring = PdfAuthoringOptions.Default with
                {
                    CreationDate = Moment,
                    DocumentId = SourceId,
                    ContentCompression = PdfContentCompression.Flate,
                },
                LeaveOpen = true,
            });

        writer.WithMetadata(new PdfMetadata { Title = "Validation corpus: streamed report navigation" })
            .WithXmp(System.Text.Encoding.UTF8.GetBytes(Packet))
            .WithOutline(
            [
                new()
                {
                    Title = "Report",
                    Destination = new PdfDestination { PageNumber = 1 },
                    IsOpen = false,
                    Children =
                    [
                        new()
                        {
                            Title = "Details",
                            Destination = new PdfDestination { PageNumber = 2, Area = new PdfRectangle(20, 600, 20, 600) },
                        },
                    ],
                },
                new()
                {
                    Title = "Website",
                    Destination = new PdfDestination { Uri = "https://example.com/" },
                },
            ]);

        var first = writer.BeginPage(PdfPageSize.A4);
        first.DrawText(StreamingNavigationText[0][0], 72, 100, face, 12)
            .DrawText(StreamingNavigationText[0][1], 72, 120, face, 12)
            .AddLink(new PdfRectangle(72, 140, 300, 160), "https://example.com/report")
            .AddLink(
                new PdfRectangle(72, 180, 300, 200),
                new PdfDestination { PageNumber = 2, Area = new PdfRectangle(20, 500, 220, 600) });
        await writer.CompletePageAsync().ConfigureAwait(false);

        var second = writer.BeginPage(PdfPageSize.A4);
        second.DrawText(StreamingNavigationText[1][0], 72, 100, face, 12)
            .DrawText(StreamingNavigationText[1][1], 72, 120, face, 12)
            .AddLink(new PdfRectangle(72, 140, 300, 160), new PdfDestination { PageNumber = 1 });
        await writer.CompletePageAsync().ConfigureAwait(false);
        await writer.CompleteAsync().ConfigureAwait(false);
        return destination.ToArray();
    }

    /// <summary>
    /// Writes the report-flow document: three pages of a simple table with a repeating header row and a footer
    /// carrying the page number and page count, so the independent text extractors read the layout's output too.
    /// </summary>
    private static byte[] ReportDocument()
    {
        var layout = ReportLayout();
        return layout
            .Render(PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = SourceId }))
            .ToArray();
    }

    private static async Task<byte[]> ReportStreamingDocumentAsync()
    {
        var layout = ReportLayout();
        using var destination = new MemoryStream();
        await layout.RenderAsync(
            destination,
            new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = SourceId },
                    LeaveOpen = true,
                },
            },
            CancellationToken.None).ConfigureAwait(false);
        return destination.ToArray();
    }

    private static PdfReportLayout ReportLayout()
    {
        var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
        var headerStyle = new PdfTextStyle(helvetica, 8, leading: 12);
        var cellStyle = new PdfTextStyle(helvetica, 8, leading: 10);
        var table = new PdfReportTable(
            [
                new("Code", 1),
                new("Item", 2),
                new("Amount", 1, PdfTextAlignment.Right),
            ],
            Enumerable.Range(1, 18).Select(index => new string?[] { $"R{index:D2}", $"Item {index}", $"{index}.00" }));
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(400, 150),
            Margins = PdfReportMargins.Uniform(10),
            Header = PdfReportBand.Text("Report validation", headerStyle),
            Footer = PdfReportBand.Text("Page {page} of {pages}", headerStyle, PdfReportBandAlignment.Right),
        });
        layout.AddTable(table, new PdfReportTableOptions(headerStyle, cellStyle, cellPadding: 2));
        return layout;
    }

    private static byte[] StyledReportDocument() =>
        StyledReportLayout()
            .Render(PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = SourceId }))
            .ToArray();

    private static async Task<byte[]> StyledReportStreamingDocumentAsync()
    {
        var layout = StyledReportLayout();
        using var destination = new MemoryStream();
        await layout.RenderAsync(
            destination,
            new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = SourceId },
                    LeaveOpen = true,
                },
            },
            CancellationToken.None).ConfigureAwait(false);
        return destination.ToArray();
    }

    private static PdfReportLayout StyledReportLayout()
    {
        var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
        var headerStyle = new PdfTextStyle(helvetica, 9, PdfColor.White, 12);
        var cellStyle = new PdfTextStyle(helvetica, 9, PdfColor.Black, 10);
        var footerStyle = new PdfTextStyle(helvetica, 9, PdfColor.Black, 10);
        var image = PdfImage.Open(Convert.FromBase64String(StyledLogoPngBase64));
        var imageStyle = new PdfReportImageStyle(
            fit: PdfReportImageFit.Contain,
            horizontalAlignment: PdfReportHorizontalAlignment.Center,
            verticalAlignment: PdfReportVerticalAlignment.Center,
            maxWidth: 8d,
            maxHeight: 8d);
        var dark = PdfReportFill.Solid(PdfColor.FromRgb(30, 60, 110));
        var stripe = PdfReportFill.Solid(PdfColor.FromRgb(242, 244, 248));
        var green = PdfReportFill.Solid(PdfColor.FromRgb(225, 245, 225));
        var columns = new[]
        {
            new PdfReportTableColumn("Code", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 50d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Description", 2) { MinWidth = 70d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Qty", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 40d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Amount", 1, PdfTextAlignment.Right) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 55d, VerticalAlignment = PdfReportVerticalAlignment.Center },
            new PdfReportTableColumn("Logo", 1) { WidthMode = PdfReportColumnWidthMode.Fixed, FixedWidth = 40d, VerticalAlignment = PdfReportVerticalAlignment.Center },
        };
        var rows = new List<PdfReportTableRow>
        {
            PdfReportTableRow.Header(
                [
                    PdfReportTableCell.Text("Code"),
                    PdfReportTableCell.Text("Description"),
                    PdfReportTableCell.Text("Qty"),
                    PdfReportTableCell.Text("Amount"),
                    PdfReportTableCell.Text("Logo"),
                ],
                style: new PdfReportStyleOverride(background: dark, border: PdfReportBorder.Uniform(1, PdfColor.Black))),
        };

        for (var row = 1; row <= 12; row++)
        {
            rows.Add(PdfReportTableRow.Body(
                [
                    PdfReportTableCell.Text($"R{row:D2}"),
                    PdfReportTableCell.Text($"Statement item {row:D2}"),
                    PdfReportTableCell.Text(row.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    PdfReportTableCell.Text($"{row}.00"),
                    PdfReportTableCell.Image(image, "Company logo", imageStyle),
                ],
                style: row % 2 == 0 ? new PdfReportStyleOverride(background: stripe) : null));
        }

        var spanFill = PdfReportFill.Solid(PdfColor.FromRgb(220, 230, 255));
        var mergeFill = PdfReportFill.Solid(PdfColor.FromRgb(255, 245, 200));
        rows.Add(PdfReportTableRow.Body(
            [
                PdfReportTableCell.Text("SPAN", rowSpan: 2, style: new PdfReportStyleOverride(background: spanFill)),
                PdfReportTableCell.Text("Merged note across three columns", columnSpan: 3, style: new PdfReportStyleOverride(background: mergeFill)),
                PdfReportTableCell.Image(image, "Company logo", imageStyle),
            ]));
        rows.Add(PdfReportTableRow.Body(
            [
                PdfReportTableCell.Text("Alpha"),
                PdfReportTableCell.Text("Bravo"),
                PdfReportTableCell.Text("Charlie"),
                PdfReportTableCell.Image(image, "Company logo", imageStyle),
            ]));
        rows.Add(PdfReportTableRow.Footer(
            [
                PdfReportTableCell.Text("Total"),
                PdfReportTableCell.Text("Grand total footer", columnSpan: 3),
                PdfReportTableCell.Text("328.00", horizontalAlignment: PdfTextAlignment.Right),
            ],
            style: new PdfReportStyleOverride(background: green, border: PdfReportBorder.Uniform(1, PdfColor.Black))));
        var table = PdfReportTable.FromRows(columns, rows);
        var options = new PdfReportTableOptions(headerStyle, cellStyle, cellPadding: 2)
        {
            FooterStyle = footerStyle,
            RepeatFooter = true,
            TableStyle = new PdfReportStyleOverride(
                background: PdfReportFill.Solid(PdfColor.White),
                border: PdfReportBorder.Uniform(0.75, PdfColor.Black),
                padding: new PdfReportThickness(2, 3, 2, 3),
                cornerRadius: PdfReportCornerRadius.Uniform(2)),
        };
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(360, 220),
            Margins = PdfReportMargins.Uniform(16),
            Header = PdfReportBand.Text("Styled report validation", new PdfTextStyle(helvetica, 9, leading: 12)),
            Footer = PdfReportBand.Text(
                "Page {page} of {pages}",
                new PdfTextStyle(helvetica, 9, leading: 12),
                PdfReportBandAlignment.Right),
        });
        layout.AddTable(table, options);
        return layout;
    }

    private static byte[] CompositionDocument(PdfTypeface face)
    {
        var layout = CompositionLayout(face);
        return layout
            .Render(PdfDocumentBuilder.Create(PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = SourceId }))
            .ToArray();
    }

    private static async Task<byte[]> CompositionStreamingDocumentAsync(PdfTypeface face)
    {
        var layout = CompositionLayout(face);
        using var destination = new MemoryStream();
        await layout.RenderAsync(
            destination,
            new PdfReportStreamingOptions
            {
                WriterOptions = new PdfStreamingWriterOptions
                {
                    Authoring = PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = SourceId },
                    LeaveOpen = true,
                },
            },
            CancellationToken.None).ConfigureAwait(false);
        return destination.ToArray();
    }

    private static PdfReportLayout CompositionLayout(PdfTypeface face)
    {
        var helvetica = PdfTypeface.Standard(StandardFont.Helvetica);
        var headerStyle = new PdfTextStyle(helvetica, 9, leading: 13);
        var headingStyle = new PdfTextStyle(helvetica, 14, leading: 18);
        var sectionStyle = new PdfTextStyle(helvetica, 11, leading: 14);
        var bodyStyle = new PdfTextStyle(face, 9, leading: 12);
        var panel = new PdfReportStyle(
            PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8)),
            PdfReportBorder.Uniform(0.75, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
            PdfReportThickness.Uniform(5));
        var template = new PdfReportPageTemplate
        {
            BackgroundPainter = (surface, context) => surface.DrawRectangle(
                new PdfRectangle(0, 0, context.PageSize.WidthPoints, context.PageSize.HeightPoints),
                new PdfPaint(PdfColor.FromRgb(0xF7, 0xF9, 0xFC)),
                stroke: null),
            WatermarkPainter = (surface, context) => surface.DrawEllipse(
                new PdfRectangle(
                    context.ContentLeft + context.ContentWidth - 70,
                    context.ContentTop + 10,
                    context.ContentLeft + context.ContentWidth - 10,
                    context.ContentTop + 40),
                new PdfPaint(PdfColor.FromRgb(0xDD, 0xE8, 0xF5), 0.5),
                stroke: null),
        };
        var layout = new PdfReportLayout(new PdfReportLayoutOptions
        {
            PageSize = PdfPageSize.FromPoints(400, 300),
            Margins = PdfReportMargins.Uniform(20),
            Title = "Invoice INV-100",
            Footer = PdfReportBand.Text("Page {page} of {pages}", headerStyle, PdfReportBandAlignment.Right),
            DefaultPageTemplate = template,
            FirstPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("ACME INVOICE - {section}", headerStyle, PdfReportBandAlignment.Center),
            },
            OddPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("ACME running - {section}", headerStyle),
            },
            EvenPageTemplate = new PdfReportPageTemplate
            {
                Header = PdfReportBand.Text("ACME running - {title}", headerStyle),
            },
            ClosingBlock = new PdfReportClosingBlock(
                new PdfReportHeading("Totals", 2, sectionStyle, new PdfReportBlockOptions(spaceBefore: 6, keepWithNext: true)),
                new PdfReportCallout("Total due: 12.00", new PdfReportTextStyle(bodyStyle), panel)),
        });

        layout
            .AddSection(new PdfReportSection("Summary"))
            .AddHeading("Invoice INV-100", 1, headingStyle, new PdfReportBlockOptions(spaceAfter: 4))
            .AddBlock(new PdfReportTextBlock("Service fee 10.00", bodyStyle))
            .AddCallout("Thank you for your business.", new PdfReportTextStyle(bodyStyle), panel)
            .AddPageBreak()
            .AddSection(new PdfReportSection("Details"))
            .AddHeading("Details", 2, sectionStyle, new PdfReportBlockOptions(spaceAfter: 4))
            .AddFigure(
                PdfImage.Open(BuildLogoBmp()),
                new PdfReportImageStyle(PdfReportImageFit.Contain, PdfReportHorizontalAlignment.Left),
                width: 40,
                caption: "Figure 1 - logo",
                captionStyle: bodyStyle)
            .AddPageBreak()
            .AddSection(new PdfReportSection("Notes"))
            .AddHeading("Notes", 2, sectionStyle, new PdfReportBlockOptions(spaceAfter: 4))
            .AddBlock(new PdfReportTextBlock("Delivered on time.", bodyStyle));
        return layout;
    }

    private static byte[] BuildLogoBmp()
    {
        const int width = 8;
        const int height = 4;
        const int header = 54;
        var stride = ((width * 3) + 3) & ~3;
        var bytes = new byte[header + (stride * height)];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), header);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), height);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(34), stride * height);

        for (var y = 0; y < height; y++)
        {
            var row = header + (y * stride);

            for (var x = 0; x < width; x++)
            {
                var offset = row + (x * 3);
                bytes[offset] = (byte)(40 + (x * 20));
                bytes[offset + 1] = (byte)(80 + (y * 30));
                bytes[offset + 2] = (byte)(180);
            }
        }

        return bytes;
    }

    /// <summary>Writes one document per algorithm and permission set, plus one that only has an owner password.</summary>
    private static async Task<object[]> WriteEncryptedAsync(string directory, IServiceProvider services, byte[] standard)
    {
        (PdfEncryptionAlgorithm Algorithm, string Name, int Version, int Revision, int Bits)[] algorithms =
        [
            (PdfEncryptionAlgorithm.Rc4With40BitKey, "rc4-40", 1, 2, 40),
            (PdfEncryptionAlgorithm.Rc4With128BitKey, "rc4-128", 2, 3, 128),
            (PdfEncryptionAlgorithm.AesWith128BitKey, "aes-128", 4, 4, 128),
            (PdfEncryptionAlgorithm.AesWith256BitKey, "aes-256", 5, 6, 256),
        ];
        (PdfPermissions Permissions, string Name)[] permissionSets =
        [
            (PdfPermissions.All, "all"),
            (PdfPermissions.PrintOnly, "print-only"),
        ];

        var entries = new List<object>();

        foreach (var (algorithm, name, version, revision, bits) in algorithms)
        {
            foreach (var (permissions, permissionName) in permissionSets)
            {
                var userPassword = MakePassword();
                var ownerPassword = MakePassword();
                var file = $"encrypted-{name}-{permissionName}.pdf";

                await WriteEncryptedAsync(directory, services, standard, file, algorithm, userPassword, ownerPassword, permissions)
                    .ConfigureAwait(false);
                entries.Add(Entry(file, name, version, revision, bits, userPassword, ownerPassword, permissions));
            }
        }

        // The case most producers write: anyone may open the document, and only the owner may change it.
        var owner = MakePassword();

        await WriteEncryptedAsync(directory, services, standard, "encrypted-aes-256-owner-only.pdf", PdfEncryptionAlgorithm.AesWith256BitKey, string.Empty, owner, PdfPermissions.PrintOnly)
            .ConfigureAwait(false);
        entries.Add(Entry("encrypted-aes-256-owner-only.pdf", "aes-256", 5, 6, 256, string.Empty, owner, PdfPermissions.PrintOnly));

        return [.. entries];

        object Entry(string file, string algorithm, int version, int revision, int bits, string user, string ownerPassword, PdfPermissions permissions) => new
        {
            file,
            algorithm,
            version,
            revision,
            keyBits = bits,
            userPassword = user,
            ownerPassword,
            permissions = new
            {
                print = permissions.HasFlag(PdfPermissions.Print),
                modify = permissions.HasFlag(PdfPermissions.ModifyContents),
                copy = permissions.HasFlag(PdfPermissions.CopyContent),
                annotate = permissions.HasFlag(PdfPermissions.Annotate),
            },
            pages = StandardText,
        };
    }

    private static async Task WriteEncryptedAsync(
        string directory,
        IServiceProvider services,
        byte[] standard,
        string file,
        PdfEncryptionAlgorithm algorithm,
        string userPassword,
        string ownerPassword,
        PdfPermissions permissions)
    {
        var bytes = await services.GetRequiredService<IPdfMerger>().MergeToBytesAsync(
            MergePlan.Create()
                .AddSource(PdfSource.Create(new PdfByteArraySource(standard, "text-standard.pdf")))
                .WithOutput(output => output with
                {
                    ModificationDate = Moment,
                    Encryption = new PdfEncryptionOptions
                    {
                        Algorithm = algorithm,
                        UserPassword = userPassword,
                        OwnerPassword = ownerPassword,
                        Permissions = permissions,
                    },
                }),
            CancellationToken.None).ConfigureAwait(false);

        await SaveAsync(directory, file, bytes).ConfigureAwait(false);
    }

    /// <summary>Writes a source and the same document after two appended revisions.</summary>
    private static async Task<object[]> WriteIncrementalAsync(string directory, IServiceProvider services)
    {
        var source = StandardDocument();
        var first = await AppendAsync(services, source, PdfEditPlan.Create().RotatePage(1, PageRotation.Clockwise90)).ConfigureAwait(false);
        var second = await AppendAsync(services, first, PdfEditPlan.Create().RotatePage(2, PageRotation.Clockwise180)).ConfigureAwait(false);

        await SaveAsync(directory, "incremental-source.pdf", source).ConfigureAwait(false);
        await SaveAsync(directory, "incremental.pdf", second).ConfigureAwait(false);

        return
        [
            new
            {
                file = "incremental.pdf",
                source = "incremental-source.pdf",
                revisions = 3,
                sourceId = SourceId,
                rotations = new[] { new[] { 0, 0 }, new[] { 90, 0 }, new[] { 90, 180 } },
            },
        ];
    }

    private static async Task<byte[]> AppendAsync(IServiceProvider services, byte[] source, PdfEditPlan plan) =>
        await services.GetRequiredService<IPdfDocumentEditor>().ApplyToArrayAsync(
            new PdfByteArraySource(source, "source.pdf"),
            plan.WithOutput(options => options with { UseIncrementalUpdate = true, ModificationDate = Moment }),
            password: null,
            CancellationToken.None).ConfigureAwait(false);

    /// <summary>Signs a document once, twice, and once followed by an appended edit.</summary>
    private static async Task<object> WriteSignedAsync(string directory, IServiceProvider services, byte[] standard)
    {
        using var certificate = CreateCertificate();
        await File.WriteAllTextAsync(Path.Combine(directory, "signer.pem"), certificate.ExportCertificatePem()).ConfigureAwait(false);

        var signer = services.GetRequiredService<IPdfSigner>();
        var once = await SignAsync(signer, standard, certificate, "FirstSignature").ConfigureAwait(false);
        var twice = await SignAsync(signer, once, certificate, "SecondSignature").ConfigureAwait(false);
        var edited = await AppendAsync(services, once, PdfEditPlan.Create().RotatePage(1, PageRotation.Clockwise90)).ConfigureAwait(false);

        await SaveAsync(directory, "signed.pdf", once).ConfigureAwait(false);
        await SaveAsync(directory, "signed-twice.pdf", twice).ConfigureAwait(false);
        await SaveAsync(directory, "signed-then-edited.pdf", edited).ConfigureAwait(false);

        return new
        {
            anchor = "signer.pem",
            files = new object[]
            {
                new { file = "signed.pdf", signatures = new[] { new { field = "FirstSignature", coverage = "ENTIRE_FILE" } } },
                new
                {
                    file = "signed-twice.pdf",
                    signatures = new[]
                    {
                        new { field = "FirstSignature", coverage = "ENTIRE_REVISION" },
                        new { field = "SecondSignature", coverage = "ENTIRE_FILE" },
                    },
                },
                new { file = "signed-then-edited.pdf", signatures = new[] { new { field = "FirstSignature", coverage = "ENTIRE_REVISION" } } },
            },
        };
    }

    private static async Task<byte[]> SignAsync(IPdfSigner signer, byte[] document, X509Certificate2 certificate, string field)
    {
        using var destination = new MemoryStream();

        await signer.SignAsync(
            new PdfByteArraySource(document, "source.pdf"),
            destination,
            new PdfSignatureOptions
            {
                Certificate = certificate,
                FieldName = field,
                Reason = "Validation corpus",
                SigningTime = Moment,
            },
            password: null,
            CancellationToken.None).ConfigureAwait(false);

        return destination.ToArray();
    }

    /// <summary>A self-signed certificate that lives for the run, the shape the signing example uses.</summary>
    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest(
            "CN=SharpCorePDF Validation Signer, O=SharpCorePDF",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation | X509KeyUsageFlags.KeyCertSign, false));

        using var created = request.CreateSelfSigned(Moment.AddDays(-1), Moment.AddYears(10));

        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
    }

    private static string MakePassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8));

    private static Task SaveAsync(string directory, string file, byte[] bytes) =>
        File.WriteAllBytesAsync(Path.Combine(directory, file), bytes);
}
