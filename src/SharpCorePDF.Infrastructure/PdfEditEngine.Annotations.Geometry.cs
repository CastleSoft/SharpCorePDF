using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

// The helpers a written annotation uses: opacity, box intersection, subtype, colour and quad points.
public sealed partial class PdfEditEngine
{
    /// <summary>Writes the graphics state that applies an annotation's opacity.</summary>
    /// <param name="writer">The writer of the result.</param>
    /// <param name="opacity">The opacity, from zero to one.</param>
    /// <returns>The object number of the graphics state.</returns>
    private static int WriteOpacity(PdfWriter writer, double opacity)
    {
        var number = writer.AllocateObject();
        writer.WriteObject(
            number,
            new PdfDictionary()
                .SetName("Type", "ExtGState")
                .Set("ca", new PdfReal(opacity))
                .Set("CA", new PdfReal(opacity)));
        return number;
    }

    /// <summary>Gets the part of a rectangle that lies inside the visible area of a page.</summary>
    /// <param name="rectangle">The rectangle, in page space.</param>
    /// <param name="area">The visible area, in page space.</param>
    /// <returns>The intersection, or <see langword="null"/> when the two do not overlap.</returns>
    private static PdfRectangle? Intersect(PdfRectangle rectangle, PdfRectangle area)
    {
        var left = Math.Max(rectangle.Left, area.Left);
        var bottom = Math.Max(rectangle.Bottom, area.Bottom);
        var right = Math.Min(rectangle.Right, area.Right);
        var top = Math.Min(rectangle.Top, area.Top);

        return right <= left || top <= bottom ? null : new PdfRectangle(left, bottom, right, top);
    }

    /// <summary>Tells whether a rectangle covers the whole of another.</summary>
    /// <param name="outer">The rectangle that may cover.</param>
    /// <param name="inner">The rectangle that may be covered.</param>
    /// <returns><see langword="true"/> when no part of <paramref name="inner"/> lies outside.</returns>
    private static bool Covers(PdfRectangle outer, PdfRectangle inner) =>
        outer.Left <= inner.Left && outer.Bottom <= inner.Bottom
        && outer.Right >= inner.Right && outer.Top >= inner.Top;

    /// <summary>Gets the PDF subtype name of an annotation kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The name, as the document spells it.</returns>
    private static string SubtypeName(PdfAnnotationKind kind) => kind switch
    {
        PdfAnnotationKind.Text => "Text",
        PdfAnnotationKind.Link => "Link",
        PdfAnnotationKind.FreeText => "FreeText",
        PdfAnnotationKind.Stamp => "Stamp",
        PdfAnnotationKind.Highlight => "Highlight",
        PdfAnnotationKind.Underline => "Underline",
        PdfAnnotationKind.StrikeOut => "StrikeOut",
        PdfAnnotationKind.Square => "Square",
        PdfAnnotationKind.Circle => "Circle",
        PdfAnnotationKind.Line => "Line",
        PdfAnnotationKind.Ink => "Ink",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The annotation kind has no PDF subtype."),
    };

    /// <summary>Tells whether an appearance draws text and therefore names a font.</summary>
    /// <param name="annotation">The annotation.</param>
    /// <returns><see langword="true"/> when the appearance names a font.</returns>
    private static bool UsesFont(PdfAnnotation annotation) =>
        annotation.Appearance?.Font is not null
        || (annotation.Appearance is null && annotation.Kind is PdfAnnotationKind.FreeText or PdfAnnotationKind.Stamp);

    /// <summary>Writes a colour as the three components PDF states.</summary>
    /// <param name="color">The colour.</param>
    /// <returns>The array.</returns>
    private static PdfArray ColorArray(PdfColor color) => new(
    [
        new PdfReal(color.Red / 255.0),
        new PdfReal(color.Green / 255.0),
        new PdfReal(color.Blue / 255.0),
    ]);

    /// <summary>Writes the quads of a markup annotation as the eight numbers per quad PDF states.</summary>
    /// <param name="quads">The quads, in page space.</param>
    /// <returns>The array.</returns>
    /// <remarks>
    /// Each quad is written as its upper-left, upper-right, lower-left and lower-right corner, which is
    /// the order the specification states and the order a reader that highlights the text expects.
    /// </remarks>
    private static PdfArray QuadPoints(IReadOnlyList<PdfRectangle> quads)
    {
        var array = new PdfArray();

        foreach (var quad in quads)
        {
            array
                .Add(new PdfReal(quad.Left)).Add(new PdfReal(quad.Top))
                .Add(new PdfReal(quad.Right)).Add(new PdfReal(quad.Top))
                .Add(new PdfReal(quad.Left)).Add(new PdfReal(quad.Bottom))
                .Add(new PdfReal(quad.Right)).Add(new PdfReal(quad.Bottom));
        }

        return array;
    }

    /// <summary>What a plan does to one annotation of a page.</summary>
    private enum AnnotationChangeKind
    {
        /// <summary>An annotation is written on the page.</summary>
        Add,

        /// <summary>An annotation of the page is replaced.</summary>
        Update,

        /// <summary>An annotation leaves the page.</summary>
        Remove,
    }

}
