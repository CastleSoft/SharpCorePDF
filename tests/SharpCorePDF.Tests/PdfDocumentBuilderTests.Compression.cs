using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>Tests of content-stream compression on authored documents.</summary>
public sealed partial class PdfDocumentBuilderTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";

    private static PdfAuthoringOptions CompressionOptions(PdfContentCompression compression) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static PdfStream ContentStream(byte[] bytes)
    {
        var reader = new PdfFileReader(bytes, "authored.pdf", PdfEngineOptions.Default);
        return Assert.IsType<PdfStream>(reader.Resolve(reader.Pages[0].Dictionary.Get("Contents")));
    }

    /// <summary>The default stays uncompressed, so existing documents keep their exact bytes.</summary>
    [Fact]
    public void Content_compression_defaults_to_none_and_keeps_identical_bytes()
    {
        Assert.Equal(PdfContentCompression.None, PdfAuthoringOptions.Default.ContentCompression);

        byte[] Build(PdfAuthoringOptions options) => PdfDocumentBuilder.Create(options)
            .AddPage(PdfPageSize.A4, page => page
                .DrawText("Deterministic", 72, 72, Helvetica, 12)
                .DrawRectangle(new PdfRectangle(10, 10, 60, 60), new PdfPaint(PdfColor.Black), stroke: null))
            .ToArray();

        var implicitNone = Build(PdfAuthoringOptions.Default with { CreationDate = Moment, DocumentId = DocumentId });
        var explicitNone = Build(CompressionOptions(PdfContentCompression.None));

        Assert.Equal(implicitNone, explicitNone);

        var stream = ContentStream(explicitNone);
        Assert.Null(stream.Dictionary.Get("Filter"));
        Assert.Equal(stream.Raw.ToArray(), PdfFilters.Decode(stream, "authored.pdf"));
    }

    /// <summary>Flate compresses the page content, emits the filter, and round-trips text and graphics.</summary>
    [Fact]
    public async Task Compresses_a_drawn_page_with_flate_and_reads_it_back()
    {
        const string Text = "Veuillez trouver ci-joint le décompte pour l'immeuble 12345";

        byte[] Build(PdfAuthoringOptions options) => PdfDocumentBuilder.Create(options)
            .AddPage(PdfPageSize.A4, page =>
            {
                for (var line = 0; line < 20; line++)
                {
                    page.DrawText($"{Text} {line}", 72, 72 + (line * 14), EmbeddedFace, 12);
                }

                page.DrawRectangle(new PdfRectangle(10, 10, 60, 60), new PdfPaint(PdfColor.Black), stroke: null);
            })
            .ToArray();

        var uncompressed = Build(CompressionOptions(PdfContentCompression.None));
        var compressed = Build(CompressionOptions(PdfContentCompression.Flate));

        Assert.True(compressed.Length < uncompressed.Length, $"{compressed.Length} is not smaller than {uncompressed.Length}");

        var rawStream = ContentStream(uncompressed);
        var flateStream = ContentStream(compressed);

        Assert.Null(rawStream.Dictionary.Get("Filter"));
        Assert.Equal("FlateDecode", flateStream.Dictionary.GetName("Filter"));
        Assert.NotEqual(rawStream.Raw.ToArray(), flateStream.Raw.ToArray());
        Assert.Equal(rawStream.Raw.ToArray(), PdfFilters.Decode(flateStream, "authored.pdf"));

        var info = await InspectAsync(compressed);
        Assert.True(info.IsReadable);
        Assert.Equal(1, info.PageCount);

        var text = PlainText(await TextAsync(compressed));
        Assert.Contains($"{Text} 0", text);
        Assert.Contains($"{Text} 19", text);
    }

    /// <summary>XMP is written as the caller stated it, uncompressed, even when content is compressed.</summary>
    [Fact]
    public void Keeps_the_xmp_packet_uncompressed()
    {
        const string Packet = """
            <?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
             <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
              <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
               <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Décompte annuel</rdf:li></rdf:Alt></dc:title>
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            <?xpacket end="w"?>
            """;
        var packet = Encoding.UTF8.GetBytes(Packet);

        var bytes = PdfDocumentBuilder.Create(CompressionOptions(PdfContentCompression.Flate))
            .WithXmp(packet)
            .AddPage(PdfPageSize.A4, page => page.DrawText("Compressed page", 72, 72, Helvetica, 12))
            .ToArray();

        var reader = new PdfFileReader(bytes, "authored.pdf", PdfEngineOptions.Default);
        var metadata = Assert.IsType<PdfStream>(
            reader.Resolve(Assert.IsType<PdfReference>(reader.Catalog!.Get("Metadata"))));

        Assert.Null(metadata.Dictionary.Get("Filter"));
        Assert.Equal(packet, metadata.Raw.ToArray());
        Assert.Equal("FlateDecode", ContentStream(bytes).Dictionary.GetName("Filter"));
    }

    /// <summary>Pages copied from another document keep their own streams, compressed or not.</summary>
    [Fact]
    public async Task Keeps_imported_page_streams_unchanged_when_compressing()
    {
        var source = PdfDocumentBuilder.Create(CompressionOptions(PdfContentCompression.None))
            .AddPage(PdfPageSize.A4, page => page.DrawText("Imported page", 72, 72, Helvetica, 12))
            .ToArray();
        var sourceContent = ContentStream(source).Raw.ToArray();

        var bytes = PdfDocumentBuilder.Create(CompressionOptions(PdfContentCompression.Flate))
            .AddPage(PdfPageSize.A4, page => page.DrawText("Drawn page", 72, 72, Helvetica, 12))
            .ImportPage(new PdfByteArraySource(source, "source.pdf"), 1)
            .ToArray();

        var reader = new PdfFileReader(bytes, "authored.pdf", PdfEngineOptions.Default);
        var drawn = Assert.IsType<PdfStream>(reader.Resolve(reader.Pages[0].Dictionary.Get("Contents")));
        var imported = Assert.IsType<PdfStream>(reader.Resolve(reader.Pages[1].Dictionary.Get("Contents")));

        Assert.Equal("FlateDecode", drawn.Dictionary.GetName("Filter"));
        Assert.Null(imported.Dictionary.Get("Filter"));
        Assert.Equal(sourceContent, imported.Raw.ToArray());

        var text = PlainText(await TextAsync(bytes));
        Assert.Contains("Drawn page", text);
        Assert.Contains("Imported page", text);
    }

    /// <summary>An undefined compression value is refused by validation and by the writer.</summary>
    [Fact]
    public void Refuses_an_undefined_content_compression()
    {
        var invalid = PdfAuthoringOptions.Default with { ContentCompression = (PdfContentCompression)99 };

        Assert.Contains(invalid.Validate(), problem => problem.Contains("content compression", StringComparison.Ordinal));
        Assert.Throws<InvalidOperationException>(() =>
            PdfDocumentBuilder.Create(invalid).AddPage(PdfPageSize.A4).ToArray());
    }

    /// <summary>Flate content is accepted by every PDF/A profile the engine writes.</summary>
    [Theory]
    [InlineData(PdfAProfile.PdfA1B)]
    [InlineData(PdfAProfile.PdfA2B)]
    [InlineData(PdfAProfile.PdfA2U)]
    [InlineData(PdfAProfile.PdfA3B)]
    [InlineData(PdfAProfile.PdfA3U)]
    [InlineData(PdfAProfile.PdfA4)]
    public async Task Flate_content_converts_to_every_pdf_a_profile(PdfAProfile profile)
    {
        var authored = PdfDocumentBuilder.Create(CompressionOptions(PdfContentCompression.Flate))
            .WithMetadata(new PdfMetadata
            {
                Title = "Décompte 12345",
                Author = "Décomptes SPRL",
                Creator = "SharpCorePDF tests",
            })
            .AddPage(PdfPageSize.A4, page => page.DrawText("Archival master", 60, 760, EmbeddedFace, 14))
            .ToArray();

        Assert.Equal("FlateDecode", ContentStream(authored).Dictionary.GetName("Filter"));

        using var destination = new MemoryStream();
        var result = await new PdfAWriter()
            .ConvertAsync(
                "authored.pdf",
                new MemoryStream(authored),
                destination,
                profile,
                new PdfAConversionOptions
                {
                    ModificationDate = Moment,
                    DocumentId = DocumentId,
                },
                cancellationToken: Token);

        Assert.True(result.IsWritten, string.Join(" | ", result.UnsatisfiedRequirements));
        Assert.Empty(result.UnsatisfiedRequirements);

        var converted = destination.ToArray();
        var info = await InspectAsync(converted);

        Assert.True(info.IsReadable);
        Assert.Equal(1, info.PageCount);
        Assert.Equal("Archival master", PlainText(await TextAsync(converted)));
    }
}
