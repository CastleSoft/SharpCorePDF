using System.Security.Cryptography;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// The fonts and images of one authored document, shared by its pages and written once.
/// </summary>
/// <remarks>
/// A font object and an image object belong to the document, not to a page: two pages that draw the
/// same logo share one image XObject, and the same face is one font object whose subset collects the
/// glyphs of every page. Resource names (<c>F1</c>, <c>Im1</c>) are therefore issued here, and each page
/// states only the ones it uses.
/// </remarks>
internal sealed class AuthoringResources
{
    private readonly IPdfObjectSink writer;
    private readonly Dictionary<PdfTypeface, FontResource> embedded = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StandardFont, FontResource> standard = [];
    private readonly Dictionary<string, ImageResource> images = new(StringComparer.Ordinal);
    private readonly Dictionary<IEmbeddedImage, ImageResource> imagesByContent = new(ReferenceEqualityComparer.Instance);
    private readonly List<FontResource> fontsInOrder = [];
    private readonly List<ImageResource> imagesInOrder = [];
    private int fontCount;
    private int imageCount;
    private int? resourceLimit;

    /// <summary>Gets the number of distinct fonts and images registered for the document.</summary>
    public int Count => fontsInOrder.Count + imagesInOrder.Count;

    /// <summary>Sets the largest number of distinct resources the document may register.</summary>
    /// <param name="limit">The limit, or <see langword="null"/> for none.</param>
    public void SetResourceLimit(int? limit) => resourceLimit = limit;

    /// <summary>Initializes a new instance of the <see cref="AuthoringResources"/> class.</summary>
    /// <param name="writer">The object sink of the document.</param>
    public AuthoringResources(IPdfObjectSink writer) => this.writer = writer ?? throw new ArgumentNullException(nameof(writer));

    /// <summary>Starts the resource set of one page.</summary>
    /// <returns>The resource set.</returns>
    public PageResources BeginPage() => new(this);

    /// <summary>Gets the resource of a face, creating it when it is used for the first time.</summary>
    /// <param name="typeface">The face.</param>
    /// <returns>The resource.</returns>
    public FontResource UseFont(PdfTypeface typeface)
    {
        if (typeface.IsEmbedded)
        {
            if (!embedded.TryGetValue(typeface, out var resource))
            {
                EnsureCapacity();
                resource = new FontResource(writer, typeface, $"F{++fontCount}");
                embedded[typeface] = resource;
                fontsInOrder.Add(resource);
            }

            return resource;
        }

        var family = typeface.Family!.Value;

        if (!standard.TryGetValue(family, out var standardResource))
        {
            EnsureCapacity();
            standardResource = new FontResource(writer, typeface, $"F{++fontCount}");
            standard[family] = standardResource;
            fontsInOrder.Add(standardResource);
        }

        return standardResource;
    }

    /// <summary>Gets the resource of an image, creating it when it is used for the first time.</summary>
    /// <param name="image">The image.</param>
    /// <returns>The resource.</returns>
    public ImageResource UseImage(IEmbeddedImage image)
    {
        if (imagesByContent.TryGetValue(image, out var cached))
        {
            return cached;
        }

        var key = EmbeddedImage.KeyFor(image);

        if (!images.TryGetValue(key, out var resource))
        {
            EnsureCapacity();
            resource = new ImageResource(writer, image, key, $"Im{++imageCount}");
            images[key] = resource;
            imagesInOrder.Add(resource);
        }

        imagesByContent[image] = resource;
        return resource;
    }

    private void EnsureCapacity()
    {
        if (resourceLimit is { } limit && Count >= limit)
        {
            throw PdfLimitInfo.Attach(
                new InvalidOperationException(
                    $"The document has reached the limit of {limit} distinct font and image resources set by PdfReportStreamingOptions.MaxResources."),
                new PdfLimitInfo
                {
                    LimitName = PdfLimitNames.MaxResources,
                    Stage = PdfLimitStages.ReportStream,
                    Operation = "register font or image resource",
                    ActualValue = Count + 1L,
                    ConfiguredLimit = limit,
                    Unit = "resources",
                    Remedy = "Raise PdfReportStreamingOptions.MaxResources or reuse fonts and images.",
                });
        }
    }

    /// <summary>Writes every font and image object of the document.</summary>
    /// <param name="hash">The digest that identifies the document, which receives the resource bytes.</param>
    public void WriteObjects(IncrementalHash? hash)
    {
        foreach (var image in imagesInOrder)
        {
            image.Write(writer);
            hash?.AppendData(Convert.FromHexString(image.Key));
        }

        foreach (var font in fontsInOrder)
        {
            font.Write(writer);
            hash?.AppendData(font.Fingerprint);
        }
    }
}
