using System.Text;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

// The optional XMP packet of a streaming document, written uncompressed at completion in the same
// shape PdfDocumentBuilder.WithXmp writes.
public sealed partial class PdfStreamingDocumentWriter
{
    private byte[]? xmpPacket;

    /// <summary>Sets the XMP packet the document carries.</summary>
    /// <param name="xmp">The packet, as the document that stated it holds it.</param>
    /// <returns>This writer, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="xmp"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The packet is empty or is not an XMP packet.</exception>
    /// <exception cref="InvalidOperationException">The writer is not active or the packet exceeds <see cref="PdfStreamingWriterOptions.MaxXmpBytes"/>.</exception>
    /// <remarks>
    /// The packet is written as it is, byte for byte and uncompressed, as the catalog's
    /// <c>/Metadata</c> stream — which is what lets a caller carry a PDF/A profile or a schema the
    /// library does not build itself. The document information dictionary is still written from
    /// <see cref="WithMetadata"/>; this writer does not derive one from the other.
    /// </remarks>
    public PdfStreamingDocumentWriter WithXmp(PdfXmpMetadata xmp)
    {
        ArgumentNullException.ThrowIfNull(xmp);
        return WithXmp(xmp.RawPacket);
    }

    /// <summary>Sets the XMP packet the document carries.</summary>
    /// <param name="packet">The bytes of the packet, UTF-8, as a producer writes them.</param>
    /// <returns>This writer, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The packet is empty or is not an XMP packet.</exception>
    /// <exception cref="InvalidOperationException">The writer is not active or the packet exceeds <see cref="PdfStreamingWriterOptions.MaxXmpBytes"/>.</exception>
    public PdfStreamingDocumentWriter WithXmp(ReadOnlyMemory<byte> packet)
    {
        EnsureActiveState();

        if (packet.IsEmpty)
        {
            throw new ArgumentException("The XMP packet is empty.", nameof(packet));
        }

        if (packet.Length > options.MaxXmpBytes)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The XMP packet is {packet.Length} bytes, which exceeds the limit of {options.MaxXmpBytes} bytes set by PdfStreamingWriterOptions.MaxXmpBytes."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxXmpBytes,
                    Stage = PdfLimitStages.StreamingWrite,
                    Operation = "set XMP packet",
                    ActualValue = packet.Length,
                    ConfiguredLimit = options.MaxXmpBytes,
                    Unit = "bytes",
                    Remedy = "Raise PdfStreamingWriterOptions.MaxXmpBytes or trim the XMP packet.",
                });
        }

        var text = Encoding.UTF8.GetString(packet.Span);

        if (!text.Contains("<x:xmpmeta", StringComparison.Ordinal)
            && !text.Contains("<rdf:RDF", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The bytes are not an XMP packet: they contain neither an x:xmpmeta nor an rdf:RDF element.",
                nameof(packet));
        }

        xmpPacket = packet.ToArray();
        return this;
    }

    /// <summary>Queues the metadata stream object for writing at completion.</summary>
    /// <returns>The object number of the metadata stream, or <see langword="null"/> when there is no packet.</returns>
    private int? QueueXmpObject()
    {
        if (xmpPacket is not { Length: > 0 } packet)
        {
            return null;
        }

        var number = sink.AllocateObject();
        sink.WriteObject(
            number,
            new PdfStream(
                new PdfDictionary().SetName("Type", "Metadata").SetName("Subtype", "XML"),
                packet));
        hash?.AppendData(packet);
        return number;
    }
}
