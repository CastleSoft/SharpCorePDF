using SharpCorePDF.Domain.ValueObjects;
using PdfAffine = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Infrastructure.Authoring;

internal sealed partial class GraphicsState
{
    /// <summary>Sets the dash pattern and writes <c>d</c>.</summary>
    /// <param name="dashArray">The pattern; null or empty means a solid line.</param>
    /// <param name="phase">The phase.</param>
    public void SetDash(IReadOnlyList<double>? dashArray, double phase)
    {
        if (!double.IsFinite(phase))
        {
            throw new ArgumentOutOfRangeException(nameof(phase), phase, "A dash phase must be finite.");
        }

        if (dashArray is null || dashArray.Count == 0)
        {
            builder.Write("[ ] ");
            builder.WriteNumber(phase);
            builder.Write(" d\n");
            return;
        }

        var anyNonZero = false;
        builder.Write("[");
        for (var index = 0; index < dashArray.Count; index++)
        {
            var value = dashArray[index];
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentException("Every dash length must be finite and non-negative.", nameof(dashArray));
            }

            anyNonZero |= value > 0.0;
            if (index > 0)
            {
                builder.Write(" ");
            }

            builder.WriteNumber(value);
        }

        if (!anyNonZero)
        {
            throw new ArgumentException("A dash array cannot contain only zeroes.", nameof(dashArray));
        }

        builder.Write("] ");
        builder.WriteNumber(phase);
        builder.Write(" d\n");
    }

    /// <summary>Sets both alpha values and writes an <c>/ExtGState</c> selection.</summary>
    /// <param name="alpha">The alpha, from 0 to 1.</param>
    /// <param name="blendMode">The blend mode.</param>
    public void SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal)
    {
        if (!double.IsFinite(alpha) || alpha is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(alpha), alpha, "An alpha must be finite and between 0 and 1.");
        }

        if (!Enum.IsDefined(blendMode))
        {
            throw new ArgumentOutOfRangeException(nameof(blendMode), blendMode, "The blend mode is not one the engine defines.");
        }

        var changed = Differs(fillAlpha, alpha)
            || Differs(strokeAlpha, alpha)
            || publicBlendMode != blendMode;

        fillAlpha = alpha;
        strokeAlpha = alpha;
        publicBlendMode = blendMode;
        publicAlpha = alpha;

        if (changed)
        {
            WriteTransparency();
        }
    }

    /// <summary>Sets the clipping path and writes <c>W</c>/<c>W*</c> followed by <c>n</c>.</summary>
    /// <param name="path">The path.</param>
    /// <param name="fillRule">The rule that decides what is inside.</param>
    public void SetClip(PdfPath path, PdfFillRule fillRule)
    {
        ArgumentNullException.ThrowIfNull(path);

        new PathWriter(builder).Append(path).Clip(fillRule);
        clipPath = path;
        clipRectangle = null;
        clipFillRule = fillRule;
    }

    /// <summary>Refuses a stream that still has a saved state.</summary>
    /// <exception cref="InvalidOperationException">At least one save has no matching restore.</exception>
    public void EnsureBalanced()
    {
        if (saved.Count != 0)
        {
            throw new InvalidOperationException(
                $"The content stream ends with {saved.Count} graphics state save(s) that were not restored.");
        }
    }

    private void WriteTransparency()
    {
        var name = builder.Resources.Register(
            fillAlpha,
            strokeAlpha,
            publicBlendMode,
            strokeAdjustment);
        builder.WriteNameOperator("gs", name);
    }

    private readonly struct StateSnapshot(
        PdfAffine transform,
        PdfPaint fill,
        PdfStroke? stroke,
        double publicAlpha,
        PdfBlendMode publicBlendMode,
        PdfPath? clipPath,
        ClipRectangle? clipRectangle,
        PdfFillRule clipFillRule,
        double fillAlpha,
        double strokeAlpha,
        PdfStrokeAdjustment? strokeAdjustment)
    {
        public PdfAffine Transform { get; } = transform;

        public PdfPaint Fill { get; } = fill;

        public PdfStroke? Stroke { get; } = stroke;

        public double PublicAlpha { get; } = publicAlpha;

        public PdfBlendMode PublicBlendMode { get; } = publicBlendMode;

        public PdfPath? ClipPath { get; } = clipPath;

        public ClipRectangle? ClipRectangle { get; } = clipRectangle;

        public PdfFillRule ClipFillRule { get; } = clipFillRule;

        public double FillAlpha { get; } = fillAlpha;

        public double StrokeAlpha { get; } = strokeAlpha;

        public PdfStrokeAdjustment? StrokeAdjustment { get; } = strokeAdjustment;
    }
}
