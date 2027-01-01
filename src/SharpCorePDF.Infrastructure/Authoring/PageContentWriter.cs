using System.Security.Cryptography;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// Turns the drawing operations of one page into a content stream.
/// </summary>
/// <remarks>
/// The stream is written as PDF operators, in page space, with the top-left origin the public canvas
/// states converted here: a text baseline at <c>y</c> from the top becomes <c>pageHeight - y</c>, and an
/// image whose top edge is at <c>y</c> becomes <c>pageHeight - y - height</c>. Text is written in the
/// font's own codes — bytes of <c>WinAnsiEncoding</c> for a standard font, two byte glyph ids for an
/// embedded one — and an embedded font's string is written in hexadecimal form, which is half the size
/// of escaping every high byte as an octal sequence.
/// </remarks>
internal static class PageContentWriter
{
    /// <summary>Writes the content stream of a page.</summary>
    /// <param name="page">The page.</param>
    /// <param name="resources">The resources the page selects, which receive every face and image it uses.</param>
    /// <param name="hash">The digest of the document, which receives the bytes.</param>
    /// <returns>The content stream.</returns>
    public static byte[] Write(PdfPageCanvas page, PageResources resources, IncrementalHash hash)
    {
        var content = new ContentStreamBuilder();
        Write(page, resources, hash, content);
        return content.WrittenSpan.ToArray();
    }

    /// <summary>Writes the content stream of a page into a reusable builder and appends it to the digest.</summary>
    /// <param name="page">The page.</param>
    /// <param name="resources">The resources the page selects, which receive every face and image it uses.</param>
    /// <param name="hash">The digest of the document, which receives the bytes.</param>
    /// <param name="content">The builder to reset and fill; its capacity is kept for the next page.</param>
    public static void Write(
        PdfPageCanvas page,
        PageResources resources,
        IncrementalHash hash,
        ContentStreamBuilder content)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(content);
        content.Reset();

        foreach (var operation in page.Operations)
        {
            switch (operation)
            {
                case TextOperation text:
                    WriteText(content, page, text, resources);
                    break;

                case ImageOperation image:
                    WriteImage(
                        content,
                        page.Height,
                        image.Image,
                        image.X,
                        image.Y,
                        image.Width,
                        image.Height,
                        resources);
                    break;

                case PathOperation path:
                    WritePath(content, page.Height, path.Path, path.Fill, path.Stroke);
                    break;

                case SaveStateOperation:
                    content.SaveState();
                    break;

                case RestoreStateOperation:
                    content.RestoreState();
                    break;

                case AlphaOperation alpha:
                    content.SetAlpha(alpha.Alpha, alpha.BlendMode);
                    break;

                case ClipOperation clip:
                    content.GraphicsState.SetCanvasClip(clip.Path, page.Height, clip.FillRule);
                    break;

                case TransformOperation transform:
                    content.Transform(PageDrawing.ToPdfMatrix(transform.Matrix, page.Height));
                    break;

                case ColorSpaceOperation colorSpace:
                    var state = new GraphicsState(content);
                    state.SetColorSpaceName(colorSpace.Name, fill: !colorSpace.Stroke);
                    state.SetColorComponents(colorSpace.Components, fill: !colorSpace.Stroke);
                    break;

                case SelectedColourPathOperation selected:
                    // No colour operator: the path is painted with whatever the last selection stated.
                    content.AppendCanvasPath(selected.Path, page.Height);
                    content.WriteOperator(selected.Stroke ? "S" : "f");
                    break;

                case FontResourceOperation font:
                    resources.Font(font.Typeface);
                    break;

                case ImageResourceOperation imageResource:
                    resources.Image(imageResource.Image);
                    break;
            }
        }

        resources.AddGraphicsStates(content.Resources);
        content.EnsureBalanced();
        hash.AppendData(content.WrittenSpan);
    }

    /// <summary>Writes one text operation.</summary>
    /// <param name="destination">The content stream.</param>
    /// <param name="page">The page, which states the height the baseline is measured from.</param>
    /// <param name="text">The operation.</param>
    /// <param name="resources">The resources of the page.</param>
    private static void WriteText(
        ContentStreamBuilder destination,
        PdfPageCanvas page,
        TextOperation text,
        PageResources resources) =>
        TextLayoutWriter.Write(destination, page, text, resources);

    /// <summary>Writes one image operation.</summary>
    /// <param name="destination">The content stream.</param>
    /// <param name="pageHeight">The height of the page.</param>
    /// <param name="image">The image.</param>
    /// <param name="x">The x coordinate of the top-left corner.</param>
    /// <param name="y">The y coordinate of the top-left corner.</param>
    /// <param name="width">The width of the image in points.</param>
    /// <param name="height">The height of the image in points.</param>
    /// <param name="resources">The resources of the page.</param>
    internal static void WriteImage( // NOSONAR S107: internal streaming writer contract shared with PdfStreamingPage; grouping would change that call site
        ContentStreamBuilder destination,
        double pageHeight,
        IEmbeddedImage image,
        double x,
        double y,
        double width,
        double height,
        PageResources resources)
    {
        var resource = resources.Image(image);

        destination.Write("q\n");
        destination.WriteNumber(width);
        destination.Write(" 0 0 ");
        destination.WriteNumber(height);
        destination.Write(" ");
        destination.WriteNumber(x);
        destination.Write(" ");
        destination.WriteNumber(pageHeight - y - height);
        destination.Write(" cm\n/");
        destination.Write(resource.Name);
        destination.Write(" Do\nQ\n");
    }

    /// <summary>Writes one path operation.</summary>
    /// <param name="destination">The content stream.</param>
    /// <param name="pageHeight">The height of the page.</param>
    /// <param name="path">The path.</param>
    /// <param name="fill">The fill, or null.</param>
    /// <param name="stroke">The stroke, or null.</param>
    internal static void WritePath(
        ContentStreamBuilder destination,
        double pageHeight,
        PdfPath path,
        PdfPaint? fill,
        PdfStroke? stroke) =>
        destination.DrawCanvasPath(path, pageHeight, fill, stroke);
}
