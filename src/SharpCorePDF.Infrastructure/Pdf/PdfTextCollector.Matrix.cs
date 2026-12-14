using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Pdf;

// The matrix arithmetic the walk and the show pass share: building, translating and advancing a transform.
internal sealed partial class PdfTextCollector
{
    /// <summary>Builds a transform from the six numbers an operator states.</summary>
    /// <param name="numbers">The numbers of the operator.</param>
    /// <param name="offset">The position of the first of the six.</param>
    /// <returns>The transform.</returns>
    private static PdfMatrix ToMatrix(List<double> numbers, int offset) => new(
        numbers[offset],
        numbers[offset + 1],
        numbers[offset + 2],
        numbers[offset + 3],
        numbers[offset + 4],
        numbers[offset + 5]);

    /// <summary>Reads a form's <c>/Matrix</c>.</summary>
    /// <param name="value">The value of the entry.</param>
    /// <returns>The transform, or the identity when the entry is absent or unreadable.</returns>
    private PdfMatrix ReadFormMatrix(PdfObject? value)
    {
        var array = reader.ResolveArray(value);

        if (array is null || array.Count < 6)
        {
            return PdfMatrix.Identity;
        }

        var numbers = new List<double>(6);

        for (var index = 0; index < 6; index++)
        {
            if (ReadNumber(array.Items[index]) is not { } number)
            {
                return PdfMatrix.Identity;
            }

            numbers.Add(number);
        }

        return ToMatrix(numbers, 0);
    }

    /// <summary>Reads a number that may be stored behind a reference.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The number, or <see langword="null"/>.</returns>
    private double? ReadNumber(PdfObject? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        PdfReference reference => ReadNumber(reader.Resolve(reference)),
        _ => null,
    };

    /// <summary>Applies a translation of the space a transform maps from.</summary>
    /// <param name="matrix">The transform.</param>
    /// <param name="x">The distance along the x axis.</param>
    /// <param name="y">The distance along the y axis.</param>
    /// <returns>The translated transform.</returns>
    private static PdfMatrix Translate(PdfMatrix matrix, double x, double y) => new(
        matrix.A,
        matrix.B,
        matrix.C,
        matrix.D,
        (x * matrix.A) + (y * matrix.C) + matrix.E,
        (x * matrix.B) + (y * matrix.D) + matrix.F);

    /// <summary>Moves a text matrix along its own x axis, the direction the text is written in.</summary>
    /// <param name="matrix">The text matrix.</param>
    /// <param name="distance">The distance to move, in text space.</param>
    /// <returns>The moved matrix.</returns>
    private static PdfMatrix Advance(PdfMatrix matrix, double distance) => new(
        matrix.A,
        matrix.B,
        matrix.C,
        matrix.D,
        (distance * matrix.A) + matrix.E,
        (distance * matrix.B) + matrix.F);

    /// <summary>Composes two transforms, the first applied before the second.</summary>
    /// <param name="first">The transform applied first.</param>
    /// <param name="second">The transform applied second.</param>
    /// <returns>The composed transform.</returns>
    /// <remarks>
    /// Written out rather than taken from the operator of <see cref="PdfMatrix"/> so that the order is
    /// stated where it is relied on: <c>cm</c> composes the new matrix before the state, and a form's
    /// <c>/Matrix</c> is applied before the transform in force where the form is painted.
    /// </remarks>
    private static PdfMatrix Combine(PdfMatrix first, PdfMatrix second) => new(
        (first.A * second.A) + (first.B * second.C),
        (first.A * second.B) + (first.B * second.D),
        (first.C * second.A) + (first.D * second.C),
        (first.C * second.B) + (first.D * second.D),
        (first.E * second.A) + (first.F * second.C) + second.E,
        (first.E * second.B) + (first.F * second.D) + second.F);

    /// <summary>Maps a point of text space to page space.</summary>
    /// <param name="pageTransform">The transform from user space to page space.</param>
    /// <param name="textMatrix">The text matrix in force.</param>
    /// <param name="x">The x coordinate in text space.</param>
    /// <param name="y">The y coordinate in text space.</param>
    /// <returns>The point in page space.</returns>
    private static (double X, double Y) ToPage(
        PdfMatrix pageTransform,
        PdfMatrix textMatrix,
        double x,
        double y)
    {
        var userX = (textMatrix.A * x) + (textMatrix.C * y) + textMatrix.E;
        var userY = (textMatrix.B * x) + (textMatrix.D * y) + textMatrix.F;

        return pageTransform.Transform(userX, userY);
    }

}
