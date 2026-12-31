using System.Text;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the report features of the streaming writer: forward-only link annotations, the bounded
/// outline and the optional XMP packet, plus their parity with the in-memory builder.
/// </summary>
public sealed partial class PdfStreamingDocumentWriterTests
{
    private const string ReportPacket = """
        <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
           <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Décompte annuel</rdf:li></rdf:Alt></dc:title>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        <?xpacket end="w"?>
        """;

    private static PdfContentReaderService ReportReader() => new(new PdfPageContentReader());

    private static PdfByteArraySource Streamed(byte[] bytes) => new(bytes, "streamed.pdf");

    private static async Task<IReadOnlyList<PdfAnnotationInfo>> AnnotationsAsync(byte[] bytes)
    {
        var result = await ReportReader().ReadAnnotationsAsync(Streamed(bytes), PageRange.All, cancellationToken: Token);
        return result.Items;
    }

    private static async Task<IReadOnlyList<PdfOutlineItem>> OutlineAsync(byte[] bytes)
    {
        var result = await ReportReader().ReadOutlineAsync(Streamed(bytes), cancellationToken: Token);
        return result.Items;
    }

    private static async Task<PdfXmpMetadata?> XmpAsync(byte[] bytes) =>
        (await ReportReader().ReadMetadataAsync(Streamed(bytes), cancellationToken: Token)).Metadata;

    /// <summary>
    /// A document that uses none of the report features keeps the exact bytes the in-memory builder
    /// writes, compressed or not, so the additions are backwards compatible.
    /// </summary>
    [Theory]
    [InlineData(PdfContentCompression.None)]
    [InlineData(PdfContentCompression.Flate)]
    public async Task Output_without_report_features_stays_byte_identical_to_the_builder(PdfContentCompression compression)
    {
        var metadata = new PdfMetadata
        {
            Title = "Legacy statement",
            Author = "Tests",
            Subject = "No new features",
            Keywords = "legacy",
            Creator = "SharpCorePDF.Tests",
        };

        var built = PdfDocumentBuilder.Create(Authoring(compression))
            .WithMetadata(metadata)
            .AddPage(PdfPageSize.A4, page => page
                .DrawText("Legacy page 1", 40, 60, Helvetica, 12)
                .DrawRectangle(new PdfRectangle(20, 80, 120, 100), new PdfPaint(PdfColor.Black), stroke: null))
            .AddPage(PdfPageSize.Letter, page => page.DrawText("Legacy page 2", 40, 60, Helvetica, 12))
            .ToArray();

        var streamed = await BuildAsync(Options(compression), async writer =>
        {
            writer.WithMetadata(metadata);
            writer.BeginPage(PdfPageSize.A4)
                .DrawText("Legacy page 1", 40, 60, Helvetica, 12)
                .DrawRectangle(new PdfRectangle(20, 80, 120, 100), new PdfPaint(PdfColor.Black), stroke: null);
            await writer.CompletePageAsync(Token);
            writer.BeginPage(PdfPageSize.Letter).DrawText("Legacy page 2", 40, 60, Helvetica, 12);
            await writer.CompletePageAsync(Token);
        });

        Assert.Equal(built, streamed);
    }

    /// <summary>
    /// Links written while pages stream are resolved at completion; rectangles convert from the
    /// page's top-left coordinates and destinations keep page space, including Fit, FitR and XYZ.
    /// </summary>
    [Fact]
    public async Task Writes_uri_and_internal_links_and_reads_them_back()
    {
        var bytes = await BuildAsync(Options(), async writer =>
        {
            var first = writer.BeginPage(PdfPageSize.FromPoints(200, 300));
            first.DrawText("Links", 10, 20, Helvetica, 10)
                .AddLink(new PdfRectangle(20, 30, 80, 50), "https://example.com/report")
                .AddLink(new PdfRectangle(10, 60, 50, 80), new PdfDestination { PageNumber = 2 })
                .AddLink(
                    new PdfRectangle(100, 10, 150, 30),
                    new PdfDestination { PageNumber = 2, Area = new PdfRectangle(12, 34, 112, 134) })
                .AddLink(
                    new PdfRectangle(100, 40, 150, 60),
                    new PdfDestination { PageNumber = 2, Area = new PdfRectangle(10, 20, 10, 20) });
            await writer.CompletePageAsync(Token);

            var second = writer.BeginPage(PdfPageSize.FromPoints(200, 300));
            second.DrawText("Target", 10, 20, Helvetica, 10);
            await writer.CompletePageAsync(Token);
        });

        var annotations = await AnnotationsAsync(bytes);

        Assert.Equal(4, annotations.Count);
        Assert.All(annotations, annotation =>
        {
            Assert.Equal(1, annotation.PageNumber);
            Assert.Equal("Link", annotation.Subtype);
            Assert.True(annotation.IsLink);
            Assert.Equal(4, annotation.Flags);
            Assert.False(annotation.HasAppearance);
        });

        Assert.Equal("https://example.com/report", annotations[0].Target?.Uri);
        AssertLinkRectangle(annotations[0].Rectangle, 20, 250, 80, 270);

        Assert.Equal(2, annotations[1].Target?.PageNumber);
        Assert.Null(annotations[1].Target?.Area);
        AssertLinkRectangle(annotations[1].Rectangle, 10, 220, 50, 240);

        Assert.Equal(2, annotations[2].Target?.PageNumber);
        Assert.Equal(new PdfRectangle(12, 34, 112, 134), annotations[2].Target?.Area);

        Assert.Equal(2, annotations[3].Target?.PageNumber);
        Assert.Equal(new PdfRectangle(10, 20, 10, 20), annotations[3].Target?.Area);
        Assert.True(annotations[3].Target!.Area!.IsEmpty);
        AssertLinkRectangle(annotations[3].Rectangle, 100, 240, 150, 260);

        var info = await InspectAsync(bytes);
        Assert.Equal(2, info.PageCount);
        Assert.Equal("Links", await PlainTextAsync(bytes, PageRange.Single(1)));
        Assert.Equal("Target", await PlainTextAsync(bytes, PageRange.Single(2)));
    }

    /// <summary>An outline built from a tree, appended items and streamed level headings reads back nested and ordered.</summary>
    [Fact]
    public async Task Writes_a_nested_outline_collected_while_streaming()
    {
        var bytes = await BuildAsync(Options(), async writer =>
        {
            writer.WithOutline(
            [
                new PdfOutlineItem
                {
                    Title = "Chapter 1",
                    Destination = new PdfDestination { PageNumber = 1 },
                    Children =
                    [
                        new PdfOutlineItem
                        {
                            Title = "Section 1.1",
                            Destination = new PdfDestination { PageNumber = 2, Area = new PdfRectangle(72, 700, 72, 700) },
                        },
                    ],
                },
            ]);

            for (var number = 1; number <= 3; number++)
            {
                var page = writer.BeginPage(PdfPageSize.A4);
                page.DrawText($"Page {number}", 72, 72, Helvetica, 12);
                await writer.CompletePageAsync(Token);

                if (number == 2)
                {
                    writer.AddOutlineItem(new PdfOutlineItem
                    {
                        Title = "Chapter 2",
                        Destination = new PdfDestination { Uri = "https://example.com/chapter-2" },
                        IsOpen = false,
                        Children =
                        [
                            new PdfOutlineItem
                            {
                                Title = "Section 2.1",
                                Destination = new PdfDestination { PageNumber = 3 },
                            },
                        ],
                    });
                }

                if (number == 3)
                {
                    writer.AddBookmark(
                        "Appendix",
                        new PdfDestination { PageNumber = 3, Area = new PdfRectangle(10, 20, 10, 20) },
                        level: 0,
                        isOpen: false);
                    writer.AddBookmark("Table A1", new PdfDestination { PageNumber = 3 }, level: 1);
                }
            }
        });

        var outline = await OutlineAsync(bytes);

        Assert.Equal(["Chapter 1", "Chapter 2", "Appendix"], outline.Select(item => item.Title));
        Assert.Equal(1, outline[0].Destination?.PageNumber);
        Assert.True(outline[0].IsOpen);
        Assert.Equal("Section 1.1", Assert.Single(outline[0].Children).Title);
        Assert.Equal(2, outline[0].Children[0].Destination?.PageNumber);
        Assert.Equal(new PdfRectangle(72, 700, 72, 700), outline[0].Children[0].Destination?.Area);

        Assert.Equal("https://example.com/chapter-2", outline[1].Destination?.Uri);
        Assert.False(outline[1].IsOpen);
        Assert.Equal("Section 2.1", Assert.Single(outline[1].Children).Title);
        Assert.Equal(3, outline[1].Children[0].Destination?.PageNumber);

        Assert.Equal(3, outline[2].Destination?.PageNumber);
        Assert.Equal(new PdfRectangle(10, 20, 10, 20), outline[2].Destination?.Area);
        Assert.False(outline[2].IsOpen);
        Assert.Equal("Table A1", Assert.Single(outline[2].Children).Title);
    }

    /// <summary>Adding a heading by level nests under the previous headings and can close a branch.</summary>
    [Fact]
    public async Task AddBookmark_nests_by_level_and_preserves_destination_coordinates()
    {
        var bytes = await BuildAsync(Options(), async writer =>
        {
            writer.AddBookmark("Contents", new PdfDestination { PageNumber = 1 });
            writer.AddBookmark("Tables", new PdfDestination { PageNumber = 2, Area = new PdfRectangle(50, 400, 50, 400) }, level: 1, isOpen: false);
            writer.AddBookmark("Detailed tables", new PdfDestination { PageNumber = 2 }, level: 2);
            writer.AddBookmark("Figures", new PdfDestination { PageNumber = 3 }, level: 1);

            for (var number = 1; number <= 3; number++)
            {
                writer.BeginPage(PdfPageSize.A4).DrawText($"Page {number}", 72, 72, Helvetica, 12);
                await writer.CompletePageAsync(Token);
            }
        });

        var outline = await OutlineAsync(bytes);

        var contents = Assert.Single(outline);
        Assert.Equal("Contents", contents.Title);
        Assert.Equal(["Tables", "Figures"], contents.Children.Select(item => item.Title));
        Assert.False(contents.Children[0].IsOpen);
        var detailed = Assert.Single(contents.Children[0].Children);
        Assert.Equal("Detailed tables", detailed.Title);
        Assert.Equal(new PdfRectangle(50, 400, 50, 400), contents.Children[0].Destination?.Area);
    }

    /// <summary>The packet is stored byte-exact and uncompressed, and metadata and outline read back the same as the builder's.</summary>
    [Fact]
    public async Task Writes_xmp_and_outline_with_parity_to_the_builder()
    {
        var packet = Encoding.UTF8.GetBytes(ReportPacket);
        var metadata = new PdfMetadata
        {
            Title = "Décompte annuel",
            Author = "Tests",
            Subject = "Parity",
            Keywords = "xmp, report",
            Creator = "SharpCorePDF.Tests",
        };
        PdfOutlineItem[] outline =
        [
            new()
            {
                Title = "Cover",
                Destination = new PdfDestination { PageNumber = 1 },
                Children = [new PdfOutlineItem { Title = "Details", Destination = new PdfDestination { PageNumber = 2 } }],
            },
        ];

        var streamed = await BuildAsync(Options(), async writer =>
        {
            writer.WithMetadata(metadata).WithXmp(packet).WithOutline(outline);
            for (var number = 1; number <= 2; number++)
            {
                writer.BeginPage(PdfPageSize.A4).DrawText($"Page {number}", 72, 72, Helvetica, 12);
                await writer.CompletePageAsync(Token);
            }
        });

        var built = PdfDocumentBuilder.Create(Authoring())
            .WithMetadata(metadata)
            .WithXmp(packet)
            .WithOutline(outline)
            .AddPage(PdfPageSize.A4, page => page.DrawText("Page 1", 72, 72, Helvetica, 12))
            .AddPage(PdfPageSize.A4, page => page.DrawText("Page 2", 72, 72, Helvetica, 12))
            .ToArray();

        var streamedXmp = Assert.IsType<PdfXmpMetadata>(await XmpAsync(streamed));
        var builtXmp = Assert.IsType<PdfXmpMetadata>(await XmpAsync(built));

        Assert.Equal(packet, streamedXmp.RawPacket.ToArray());
        Assert.Equal(builtXmp.RawPacket.ToArray(), streamedXmp.RawPacket.ToArray());
        Assert.Equal("Décompte annuel", streamedXmp.Title);
        Assert.Equal(TestAssets.ReadMetadata(streamed), TestAssets.ReadMetadata(built));
        Assert.Contains("<dc:title>", TestAssets.ReadMetadata(streamed), StringComparison.Ordinal);

        var reader = new PdfFileReader(streamed, "streamed.pdf", PdfEngineOptions.Default);
        var stream = Assert.IsType<PdfStream>(reader.Resolve(reader.Catalog?.Get("Metadata")));
        Assert.Null(stream.Dictionary.Get("Filter"));
        Assert.Equal(packet, stream.Raw.ToArray());

        Assert.Equal(SerializeOutline(await OutlineAsync(built)), SerializeOutline(await OutlineAsync(streamed)));

        var streamedInfo = await InspectAsync(streamed);
        var builtInfo = await InspectAsync(built);
        Assert.Equal(builtInfo.Metadata.Title, streamedInfo.Metadata.Title);
        Assert.Equal(builtInfo.Metadata.Author, streamedInfo.Metadata.Author);
        Assert.Equal(builtInfo.Metadata.Subject, streamedInfo.Metadata.Subject);
        Assert.Equal(builtInfo.Metadata.Keywords, streamedInfo.Metadata.Keywords);
        Assert.Equal(builtInfo.Metadata.Creator, streamedInfo.Metadata.Creator);
        Assert.Equal(builtInfo.Metadata.Producer, streamedInfo.Metadata.Producer);
        Assert.Equal(builtInfo.Metadata.CreationDate, streamedInfo.Metadata.CreationDate);
    }

    /// <summary>An XMP packet read from a builder document can be carried by a streamed document unchanged.</summary>
    [Fact]
    public async Task Carries_an_xmp_packet_read_from_another_document()
    {
        var source = PdfDocumentBuilder.Create()
            .WithXmp(Encoding.UTF8.GetBytes(ReportPacket))
            .AddPage(PdfPageSize.A4)
            .ToArray();
        var parsed = Assert.IsType<PdfXmpMetadata>(await XmpAsync(source));

        var bytes = await BuildAsync(Options(), async writer =>
        {
            writer.WithXmp(parsed);
            writer.BeginPage(PdfPageSize.A4);
            await writer.CompletePageAsync(Token);
        });

        var carried = Assert.IsType<PdfXmpMetadata>(await XmpAsync(bytes));
        Assert.Equal(parsed.RawPacket.ToArray(), carried.RawPacket.ToArray());
    }

    /// <summary>Streamed links, outlines and XMP are deterministic and valid with and without compression.</summary>
    [Theory]
    [InlineData(PdfContentCompression.None)]
    [InlineData(PdfContentCompression.Flate)]
    public async Task Report_features_are_deterministic_and_compressible(PdfContentCompression compression)
    {
        Task<byte[]> Build() => BuildAsync(Options(compression), async writer =>
        {
            writer.WithMetadata(new PdfMetadata { Title = "Deterministic report", Author = "Tests" })
                .WithXmp(Encoding.UTF8.GetBytes(ReportPacket));
            var first = writer.BeginPage(PdfPageSize.A4);
            first.DrawText("First streamed page", 72, 72, Helvetica, 12)
                .AddLink(new PdfRectangle(72, 100, 200, 120), "https://example.com/first")
                .AddLink(new PdfRectangle(72, 140, 200, 160), new PdfDestination { PageNumber = 2, Area = new PdfRectangle(72, 600, 72, 600) });
            await writer.CompletePageAsync(Token);
            writer.AddBookmark("First", new PdfDestination { PageNumber = 1 }, isOpen: false);
            writer.AddBookmark("Second", new PdfDestination { PageNumber = 2 }, level: 1);

            var second = writer.BeginPage(PdfPageSize.A4);
            second.DrawText("Second streamed page", 72, 72, Helvetica, 12);
            await writer.CompletePageAsync(Token);
        });

        var firstRun = await Build();
        var secondRun = await Build();

        Assert.Equal(firstRun, secondRun);
        Assert.Equal(PdfContentCompression.Flate == compression ? "FlateDecode" : null, ContentStream(firstRun).Dictionary.GetName("Filter"));

        var annotations = await AnnotationsAsync(firstRun);
        Assert.Equal(2, annotations.Count);
        Assert.Equal("https://example.com/first", annotations[0].Target?.Uri);
        Assert.Equal(2, annotations[1].Target?.PageNumber);

        var outline = await OutlineAsync(firstRun);
        var root = Assert.Single(outline);
        Assert.Equal("First", root.Title);
        Assert.False(root.IsOpen);
        Assert.Equal("Second", Assert.Single(root.Children).Title);
        Assert.True(root.Children[0].IsOpen);
        Assert.Equal(Encoding.UTF8.GetBytes(ReportPacket), Assert.IsType<PdfXmpMetadata>(await XmpAsync(firstRun)).RawPacket.ToArray());
    }

    /// <summary>The new options carry safe defaults and reject unusable limits.</summary>
    [Fact]
    public void Report_feature_options_have_safe_defaults_and_validate()
    {
        Assert.Equal(100_000, PdfStreamingWriterOptions.Default.MaxLinks);
        Assert.Equal(10_000, PdfStreamingWriterOptions.Default.MaxOutlines);
        Assert.Equal(8, PdfStreamingWriterOptions.Default.MaxOutlineDepth);
        Assert.Equal(16 * 1024 * 1024, PdfStreamingWriterOptions.Default.MaxXmpBytes);

        var bad = new PdfStreamingWriterOptions
        {
            MaxLinks = -1,
            MaxOutlines = -1,
            MaxOutlineDepth = 0,
            MaxXmpBytes = -1,
        };
        var problems = bad.Validate();

        Assert.Contains(problems, problem => problem.Contains("MaxLinks", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("MaxOutlines", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("MaxOutlineDepth", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("MaxXmpBytes", StringComparison.Ordinal));

        Assert.Contains(
            new PdfStreamingWriterOptions { MaxOutlineDepth = 33 }.Validate(),
            problem => problem.Contains("MaxOutlineDepth", StringComparison.Ordinal));
        Assert.Contains(
            new PdfStreamingWriterOptions { MaxXmpBytes = Array.MaxLength + 1 }.Validate(),
            problem => problem.Contains("MaxXmpBytes", StringComparison.Ordinal));

        using var destination = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => PdfStreamingDocumentWriter.Create(destination, bad));
    }

    private static void AssertLinkRectangle(PdfRectangle? rectangle, double left, double bottom, double right, double top)
    {
        var actual = Assert.IsType<PdfRectangle>(rectangle);
        Assert.Equal(left, actual.Left, 0.001d);
        Assert.Equal(bottom, actual.Bottom, 0.001d);
        Assert.Equal(right, actual.Right, 0.001d);
        Assert.Equal(top, actual.Top, 0.001d);
    }

    private static List<string> SerializeOutline(IReadOnlyList<PdfOutlineItem> items, int depth = 0)
    {
        var lines = new List<string>();

        foreach (var item in items)
        {
            var destination = item.Destination;
            lines.Add(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{new string(' ', depth * 2)}{item.Title}|{destination?.PageNumber}|{destination?.Uri}|{destination?.Area}|{item.IsOpen}"));
            lines.AddRange(SerializeOutline(item.Children, depth + 1));
        }

        return lines;
    }
}
