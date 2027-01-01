using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Tests;

/// <summary>
/// Compact navigation state: allocation budgets, high-count read-back and byte compatibility of
/// streaming links, outlines and XMP with the 1.14.0 output.
/// </summary>
public sealed partial class PdfStreamingDocumentWriterTests
{
    private const string NavigationPacket = """
        <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
           <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Statement with report navigation</rdf:li></rdf:Alt></dc:title>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        <?xpacket end="w"?>
        """;

    private const string NavigationFixturePacket = """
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

    private const long NavigationAllocationCeiling = 1_536_000;
    private const long NavigationStateCeiling = 512L * 1024;

    private static async Task RenderNavigationStatementAsync(Stream destination, PdfTypeface face, bool navigation)
    {
        var options = Options();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, options);

        if (navigation)
        {
            writer.WithMetadata(new PdfMetadata { Title = "Statement with report navigation" })
                .WithXmp(Encoding.UTF8.GetBytes(NavigationPacket.ReplaceLineEndings("\n")));
        }

        const string Line = "Statement line 00000 | account 0000 | amount 123.45";

        for (var number = 1; number <= 1_000; number++)
        {
            var page = writer.BeginPage(PdfPageSize.Letter);
            page.DrawText("Statement page", 40, 36, face, 10);

            for (var line = 0; line < 42; line++)
            {
                page.DrawText(Line, 40, 60 + (line * 14), face, 9);
            }

            if (navigation)
            {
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
            }

            await writer.CompletePageAsync(Token);
        }

        await writer.CompleteAsync(Token);
    }

    private static async Task<long> MeasureNavigationAllocationAsync(PdfTypeface face, bool navigation)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        await RenderNavigationStatementAsync(Stream.Null, face, navigation);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>
    /// The 1,000-page navigation statement stays inside the compact-state budget and the navigation
    /// state added on top of the plain statement stays under 512 KiB.
    /// </summary>
    [Fact]
    public async Task Thousand_page_navigation_streams_within_compact_state_budget()
    {
        var face = EmbeddedFace;
        await RenderNavigationStatementAsync(Stream.Null, face, navigation: true);

        var baseline = await MeasureNavigationAllocationAsync(face, navigation: false);
        var withNavigation = await MeasureNavigationAllocationAsync(face, navigation: true);

        Assert.True(
            withNavigation <= NavigationAllocationCeiling,
            $"the 1,000-page navigation statement allocated {withNavigation} bytes in the handler; ceiling is {NavigationAllocationCeiling} bytes.");
        Assert.True(
            withNavigation - baseline <= NavigationStateCeiling,
            $"navigation added {withNavigation - baseline} bytes over the {baseline}-byte plain statement; ceiling is {NavigationStateCeiling} bytes.");
    }

    /// <summary>
    /// High link counts, duplicate links and a deeply nested outline with duplicate titles and destinations
    /// all read back in order, and repeated renders are byte-identical.
    /// </summary>
    [Fact]
    public async Task High_count_duplicate_links_and_nested_outline_read_back()
    {
        Task<byte[]> Build() => BuildAsync(Options(), async writer =>
        {
            writer.WithXmp(Encoding.UTF8.GetBytes(NavigationPacket.ReplaceLineEndings("\n")));

            for (var pageNumber = 1; pageNumber <= 4; pageNumber++)
            {
                var page = writer.BeginPage(PdfPageSize.A4);
                page.DrawText($"Page {pageNumber}", 72, 72, Helvetica, 12);

                for (var index = 0; index < 250; index++)
                {
                    if (index % 2 == 0)
                    {
                        page.AddLink(new PdfRectangle(10, 100, 80, 120), "https://example.com/duplicate");
                    }
                    else
                    {
                        page.AddLink(
                            new PdfRectangle(10, 100, 80, 120),
                            new PdfDestination { PageNumber = 1, Area = new PdfRectangle(5, 5, 25, 25) });
                    }
                }

                await writer.CompletePageAsync(Token);
            }

            for (var index = 0; index < 210; index++)
            {
                var level = (index % 6) switch
                {
                    0 => 0,
                    1 => 1,
                    2 => 2,
                    3 => 3,
                    4 => 2,
                    _ => 1,
                };
                writer.AddBookmark(
                    "Duplicate title",
                    new PdfDestination { PageNumber = 1, Area = new PdfRectangle(10, 20, 10, 20) },
                    level: level,
                    isOpen: index % 2 == 0);
            }
        });

        var first = await Build();
        var second = await Build();
        Assert.Equal(first, second);

        var annotations = await AnnotationsAsync(first);
        Assert.Equal(1_000, annotations.Count);
        Assert.Equal(500, annotations.Count(annotation => annotation.Target?.Uri == "https://example.com/duplicate"));
        Assert.Equal(500, annotations.Count(annotation => annotation.Target?.PageNumber == 1));

        var outline = await OutlineAsync(first);
        Assert.Equal(35, outline.Count);
        Assert.All(outline, item => Assert.Equal("Duplicate title", item.Title));
        Assert.Equal(210, FlattenOutline(outline).Count);
        Assert.Equal(3, FlattenOutline(outline).Max(item => item.Depth));
        Assert.All(FlattenOutline(outline), item => Assert.Equal(1, item.Destination?.PageNumber));
        Assert.All(FlattenOutline(outline), item => Assert.Equal(new PdfRectangle(10, 20, 10, 20), item.Destination?.Area));
    }

    /// <summary>
    /// Fixed identity navigation documents keep the exact bytes the 1.14.0 writer produced, including
    /// UTF-16 outline titles and escaped URIs. The 1.14.0 producer is pinned explicitly because the
    /// default producer string follows the release version.
    /// </summary>
    [Theory]
    [InlineData(PdfContentCompression.None, "EC134CA91EC8C478B87CF480C485B381765D155599AD2E7E98F0F48BCD8E23A2", 5811)]
    [InlineData(PdfContentCompression.Flate, "6A7877C023FE84547418972CDD7D270A8EC09779F0AC53C06FF6DE657D2B6635", 5720)]
    public async Task Fixed_identity_navigation_fixture_bytes_match_the_1_14_baseline(
        PdfContentCompression compression,
        string expectedHash,
        int expectedLength)
    {
        var options = Options(compression);
        var baselined = options with
        {
            Authoring = options.Authoring with { Producer = "SharpCorePDF 1.14.0" },
        };
        var bytes = await BuildAsync(baselined, async writer =>
        {
            writer.WithMetadata(new PdfMetadata { Title = "Deterministic report", Author = "Tests", Subject = "S", Keywords = "k", Creator = "C" })
                .WithXmp(Encoding.UTF8.GetBytes(NavigationFixturePacket.ReplaceLineEndings("\n")))
                .WithOutline(
                [
                    new PdfOutlineItem
                    {
                        Title = "Café — 章节",
                        Destination = new PdfDestination { PageNumber = 1, Area = new PdfRectangle(72, 700, 72, 700) },
                        IsOpen = false,
                        Children =
                        [
                            new PdfOutlineItem { Title = "Child (one) \\ slash", Destination = new PdfDestination { Uri = "https://example.com/a(b)\\c?q=é" }, IsOpen = true },
                            new PdfOutlineItem { Title = "Child two", Destination = new PdfDestination { PageNumber = 2 }, IsOpen = false },
                        ],
                    },
                    new PdfOutlineItem { Title = "Second root", Destination = null },
                ]);

            for (var number = 1; number <= 3; number++)
            {
                var page = writer.BeginPage(PdfPageSize.A4);
                page.DrawText($"Page {number}", 72, 72, Helvetica, 12)
                    .AddLink(new PdfRectangle(20, 30, 80, 50), $"https://example.com/report/{number}?x=é")
                    .AddLink(new PdfRectangle(10, 60, 50, 80), new PdfDestination { PageNumber = number })
                    .AddLink(new PdfRectangle(100, 10, 150, 30), new PdfDestination { PageNumber = 2, Area = new PdfRectangle(12, 34, 112, 134) })
                    .AddLink(new PdfRectangle(100, 40, 150, 60), new PdfDestination { PageNumber = 2, Area = new PdfRectangle(10, 20, 10, 20) })
                    .AddLink(new PdfRectangle(100, 70, 150, 90), new PdfDestination { PageNumber = 1, Area = new PdfRectangle(10, 20, 30, 40) });
                await writer.CompletePageAsync(Token);
            }

            if (compression == PdfContentCompression.None)
            {
                writer.AddBookmark("Late bookmark", new PdfDestination { PageNumber = 3, Area = new PdfRectangle(1, 2, 3, 4) }, level: 1, isOpen: false);
            }
        });

        Assert.Equal(expectedLength, bytes.Length);
        Assert.Equal(expectedHash, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    /// <summary>
    /// A full navigation statement with fixed identity is deterministic and reads back its links,
    /// outline entries and packet.
    /// </summary>
    [Fact]
    public async Task Navigation_statement_is_deterministic_and_reads_back_navigation()
    {
        var face = EmbeddedFace;
        using var firstStream = new MemoryStream();
        await RenderNavigationStatementAsync(firstStream, face, navigation: true);
        using var secondStream = new MemoryStream();
        await RenderNavigationStatementAsync(secondStream, face, navigation: true);

        var first = firstStream.ToArray();
        var second = secondStream.ToArray();
        Assert.Equal(first, second);

        var annotations = await AnnotationsAsync(first);
        Assert.Equal(1_001, annotations.Count);
        Assert.Equal(1_000, annotations.Count(annotation => annotation.Target?.Uri?.StartsWith("https://example.com/statement/", StringComparison.Ordinal) == true));
        Assert.Equal(1, annotations.Count(annotation => annotation.Target?.Uri is null && annotation.Target?.PageNumber == 500));

        var outline = await OutlineAsync(first);
        Assert.Equal(11, outline.Count);
        Assert.Equal("Statement page 1", outline[0].Title);
        Assert.Equal("Statement page 1000", outline[^1].Title);

        var xmp = Assert.IsType<PdfXmpMetadata>(await XmpAsync(first));
        Assert.Equal(Encoding.UTF8.GetBytes(NavigationPacket.ReplaceLineEndings("\n")), xmp.RawPacket.ToArray());
    }

    private static List<(string Title, int Depth, PdfDestination? Destination)> FlattenOutline(
        IReadOnlyList<PdfOutlineItem> items,
        int depth = 0)
    {
        var result = new List<(string Title, int Depth, PdfDestination? Destination)>();

        foreach (var item in items)
        {
            result.Add((item.Title, depth, item.Destination));
            result.AddRange(FlattenOutline(item.Children, depth + 1));
        }

        return result;
    }
}
