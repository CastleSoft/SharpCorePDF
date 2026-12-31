using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure;

// The link annotations a streamed page carries, which the writer resolves and writes at completion.
public sealed partial class PdfStreamingPage
{
    private List<PdfStreamingDocumentWriter.StreamingLink>? links;

    /// <summary>Gets the links added to the page, or <see langword="null"/> when it carries none.</summary>
    internal IReadOnlyList<PdfStreamingDocumentWriter.StreamingLink>? Links => links;

    /// <summary>Records a link whose rectangle is already converted to page space.</summary>
    /// <param name="link">The resolved link.</param>
    internal void AddLinkRecord(PdfStreamingDocumentWriter.StreamingLink link)
    {
        links ??= [];
        links.Add(link);
    }

    /// <summary>Adds a link annotation over a rectangle of the page.</summary>
    /// <param name="rectangle">
    /// The clickable area, in points from the top-left corner, in the same coordinate system as the
    /// drawing calls of the page.
    /// </param>
    /// <param name="destination">
    /// Where the link points: a URL or a one-based page of this document, optionally with an area in
    /// page space (origin at the lower left). The destination is resolved when the document completes,
    /// so a link may point at a page that has not started yet.
    /// </param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rectangle"/> or <paramref name="destination"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The rectangle encloses no area, the destination states neither or both of a URL and a page, or the URL is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The destination page number is not one-based.</exception>
    /// <exception cref="InvalidOperationException">The page is not active or the link limit is reached.</exception>
    /// <exception cref="SharpCorePDF.Domain.Exceptions.PdfUnsupportedFeatureException">The destination names an external file or a named destination.</exception>
    public PdfStreamingPage AddLink(PdfRectangle rectangle, PdfDestination destination)
    {
        ArgumentNullException.ThrowIfNull(rectangle);
        ArgumentNullException.ThrowIfNull(destination);
        owner.EnsurePageActive(this);
        owner.AddLink(this, rectangle, destination);
        return this;
    }

    /// <summary>Adds a link annotation that opens a URL.</summary>
    /// <param name="rectangle">The clickable area, in points from the top-left corner.</param>
    /// <param name="uri">The URL the link opens.</param>
    /// <returns>This page, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rectangle"/> or <paramref name="uri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The rectangle encloses no area or the URL is empty or whitespace.</exception>
    /// <exception cref="InvalidOperationException">The page is not active or the link limit is reached.</exception>
    public PdfStreamingPage AddLink(PdfRectangle rectangle, string uri)
    {
        ArgumentNullException.ThrowIfNull(rectangle);
        ArgumentNullException.ThrowIfNull(uri);

        if (string.IsNullOrWhiteSpace(uri))
        {
            throw new ArgumentException("A link URL must not be empty or whitespace.", nameof(uri));
        }

        return AddLink(rectangle, new PdfDestination { Uri = uri });
    }
}
