using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;
using DomainMatrix = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Infrastructure;

/// <summary>
/// The page half of <see cref="PdfEditEngine"/>: which pages survive, in which order, and with which
/// rotation.
/// </summary>
public sealed partial class PdfEditEngine
{
    /// <summary>Reads the rotation a page declares, before any edit is applied.</summary>
    /// <param name="reader">The document the page belongs to.</param>
    /// <param name="page">The page.</param>
    /// <returns>The normalised rotation.</returns>
    private static PageRotation ReadRotation(PdfFileReader reader, SourcePage page) =>
        Pdf.PdfDocumentInspection.ReadRotation(reader, page);

    private static void EnsurePage(List<EditedPage> layout, int pageNumber, int index, string sourceName)
    {
        if (pageNumber > layout.Count)
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: page {pageNumber} does not exist in '{sourceName}', which has {layout.Count} page(s) at that point.");
        }
    }

    /// <summary>Builds the edited page of one page of one of the documents of the edit.</summary>
    /// <param name="reader">The document the page comes from.</param>
    /// <param name="page">The page.</param>
    /// <param name="warnings">The list that receives the geometry remarks.</param>
    /// <returns>The page as the edit sees it.</returns>
    private static EditedPage CreatePage(PdfFileReader reader, SourcePage page, List<PdfWarning> warnings)
    {
        var mediaBox = ReadBox(reader, page, "MediaBox", out var mediaInverted);

        if (mediaBox is null)
        {
            warnings.Add(new(
                PdfWarningKind.PageSizeAssumed,
                $"'{reader.SourceName}': page {page.Index + 1} has no readable /MediaBox; it is treated as A4 while editing."));
            mediaBox = new PdfRectangle(0d, 0d, PdfPageSize.A4.WidthPoints, PdfPageSize.A4.HeightPoints);
        }
        else if (mediaInverted)
        {
            warnings.Add(new(
                PdfWarningKind.PageGeometryNormalized,
                $"'{reader.SourceName}': the /MediaBox of page {page.Index + 1} is inverted and was normalised to [{mediaBox.Left:0.##} {mediaBox.Bottom:0.##} {mediaBox.Right:0.##} {mediaBox.Top:0.##}]."));
        }

        var cropBox = ReadBox(reader, page, "CropBox", out var cropInverted);

        if (cropInverted)
        {
            warnings.Add(new(
                PdfWarningKind.PageGeometryNormalized,
                $"'{reader.SourceName}': the /CropBox of page {page.Index + 1} is inverted and was normalised to [{cropBox!.Left:0.##} {cropBox.Bottom:0.##} {cropBox.Right:0.##} {cropBox.Top:0.##}]."));
        }

        return new EditedPage(reader, page, mediaBox) { CropBox = cropBox };
    }

    /// <summary>Selects a page of another document of the edit.</summary>
    /// <param name="reader">The document to read from.</param>
    /// <param name="pageNumber">The one-based page number inside that document.</param>
    /// <param name="index">The position of the operation in the plan.</param>
    /// <returns>The page.</returns>
    /// <exception cref="PdfEditPlanValidationException">The document has no such page.</exception>
    private static SourcePage SelectPage(PdfFileReader reader, int pageNumber, int index)
    {
        if (pageNumber < 1 || pageNumber > reader.Pages.Count)
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: page {pageNumber} does not exist in '{reader.SourceName}', which has {reader.Pages.Count} page(s).");
        }

        return reader.Pages[pageNumber - 1];
    }

    /// <summary>Checks that a page can be inserted at a position of the pages produced so far.</summary>
    /// <param name="layout">The pages in output order so far.</param>
    /// <param name="position">The one-based position the new page takes.</param>
    /// <param name="index">The position of the operation in the plan.</param>
    /// <param name="sourceName">The name of the edited document, for diagnostics.</param>
    /// <exception cref="PdfEditPlanValidationException">The position is past the end.</exception>
    private static void EnsurePosition(List<EditedPage> layout, int position, int index, string sourceName)
    {
        if (position < 1 || position > layout.Count + 1)
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: insert position {position} is beyond the end of '{sourceName}', which has {layout.Count} page(s) at that point.");
        }
    }

    /// <summary>Rearranges the pages produced so far.</summary>
    /// <param name="layout">The pages in output order so far.</param>
    /// <param name="reorder">The operation.</param>
    /// <param name="index">The position of the operation in the plan.</param>
    /// <param name="sourceName">The name of the edited document, for diagnostics.</param>
    /// <returns>The pages in the requested order.</returns>
    /// <exception cref="PdfEditPlanValidationException">The order is not a permutation of the pages.</exception>
    private static List<EditedPage> Reorder(
        List<EditedPage> layout,
        PdfReorderPagesOperation reorder,
        int index,
        string sourceName)
    {
        var order = reorder.Order;

        if (order.Count != layout.Count)
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: the new page order lists {order.Count} page(s) but '{sourceName}' has {layout.Count} page(s) at that point.");
        }

        var seen = new HashSet<int>(layout.Count);

        foreach (var pageNumber in order)
        {
            if (pageNumber < 1 || pageNumber > layout.Count)
            {
                throw new PdfEditPlanValidationException(
                    $"operation {index}: page {pageNumber} of the new page order does not exist in '{sourceName}', which has {layout.Count} page(s) at that point.");
            }

            if (!seen.Add(pageNumber))
            {
                throw new PdfEditPlanValidationException(
                    $"operation {index}: page {pageNumber} is listed more than once in the new page order.");
            }
        }

        return [.. order.Select(pageNumber => layout[pageNumber - 1])];
    }

    /// <summary>Keeps only the pages an extraction selects.</summary>
    /// <param name="layout">The pages in output order so far.</param>
    /// <param name="extract">The operation.</param>
    /// <param name="index">The position of the operation in the plan.</param>
    /// <param name="sourceName">The name of the edited document, for diagnostics.</param>
    /// <returns>The selected pages, in their original order.</returns>
    /// <exception cref="PdfEditPlanValidationException">The range selects no page.</exception>
    private static List<EditedPage> Extract(
        List<EditedPage> layout,
        PdfExtractPagesOperation extract,
        int index,
        string sourceName)
    {
        var kept = new List<EditedPage>(layout.Count);

        for (var position = 0; position < layout.Count; position++)
        {
            if (extract.Pages.Contains(position + 1))
            {
                kept.Add(layout[position]);
            }
        }

        return kept.Count > 0
            ? kept
            : throw new PdfEditPlanValidationException(
                $"operation {index}: page range '{extract.Pages}' selects no page of '{sourceName}', which has {layout.Count} page(s) at that point.");
    }

    /// <summary>Reads an inherited page box, or <see langword="null"/> when it is missing or unreadable.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="page">The page whose box is read.</param>
    /// <param name="key">The name of the box, <c>MediaBox</c> or <c>CropBox</c>.</param>
    /// <param name="inverted">Receives whether the corners were written in the opposite order.</param>
    /// <returns>The box with its corners normalised, or <see langword="null"/>.</returns>
    private static PdfRectangle? ReadBox(
        PdfFileReader reader,
        SourcePage page,
        string key,
        out bool inverted)
    {
        inverted = false;

        var array = reader.ResolveArray(page.Dictionary.Get(key))
            ?? reader.ResolveArray(page.Inherited.Get(key));

        if (array is not { Count: >= 4 })
        {
            return null;
        }

        var numbers = new double[4];

        for (var index = 0; index < numbers.Length; index++)
        {
            if (ReadNumber(reader, array.Items[index]) is not { } number)
            {
                return null;
            }

            numbers[index] = number;
        }

        inverted = numbers[0] > numbers[2] || numbers[1] > numbers[3];
        return PdfRectangle.FromCorners(numbers[0], numbers[1], numbers[2], numbers[3]);
    }

    /// <summary>Reads one number, resolving an indirect reference.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The value to read.</param>
    /// <returns>The number, or <see langword="null"/> when the value is not a number.</returns>
    private static double? ReadNumber(PdfFileReader reader, PdfObject? value) => reader.Resolve(value) switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real when double.IsFinite(real.Value) => real.Value,
        _ => null,
    };

    /// <summary>Clamps a requested crop box to the media box and records what was changed.</summary>
    /// <param name="page">The page being cropped.</param>
    /// <param name="crop">The operation.</param>
    /// <param name="index">The position of the operation in the plan.</param>
    /// <param name="sourceName">The name of the source, for diagnostics.</param>
    /// <param name="warnings">The list that receives the normalisation remark.</param>
    /// <exception cref="PdfEditPlanValidationException">The crop box does not overlap the media box.</exception>
    private static void ApplyCrop(
        EditedPage page,
        PdfCropPageOperation crop,
        int index,
        string sourceName,
        List<PdfWarning> warnings)
    {
        var media = page.MediaBox;
        var requested = crop.CropBox;

        var left = Math.Max(media.Left, requested.Left);
        var bottom = Math.Max(media.Bottom, requested.Bottom);
        var right = Math.Min(media.Right, requested.Right);
        var top = Math.Min(media.Top, requested.Top);

        if (left >= right || bottom >= top)
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: the crop box of page {crop.PageNumber} does not overlap the media box of '{sourceName}'.");
        }

        var normalised = new PdfRectangle(left, bottom, right, top);

        if (normalised != requested)
        {
            warnings.Add(new(
                PdfWarningKind.PageGeometryNormalized,
                $"'{sourceName}': the crop box of page {crop.PageNumber} reaches outside the media box and was normalised to [{normalised.Left:0.##} {normalised.Bottom:0.##} {normalised.Right:0.##} {normalised.Top:0.##}]."));
        }

        page.CropBox = normalised;
    }

    /// <summary>Changes the page size and records the transform the original content needs.</summary>
    /// <param name="page">The page being resized.</param>
    /// <param name="resize">The operation.</param>
    private static void ApplyResize(EditedPage page, PdfResizePageOperation resize)
    {
        var media = page.MediaBox;
        var width = resize.Size.WidthPoints;
        var height = resize.Size.HeightPoints;

        DomainMatrix transform;

        if (resize.Mode == PdfPageResizeMode.Scale)
        {
            var scaleX = width / media.Width;
            var scaleY = height / media.Height;

            transform = new DomainMatrix(
                scaleX,
                0d,
                0d,
                scaleY,
                -media.Left * scaleX,
                -media.Bottom * scaleY);
        }
        else
        {
            transform = DomainMatrix.Translate(
                ((width - media.Width) / 2d) - media.Left,
                ((height - media.Height) / 2d) - media.Bottom);
        }

        if (page.CropBox is { } cropBox)
        {
            page.CropBox = TransformBox(cropBox, transform);
        }

        page.Transform = page.Transform.Multiply(transform);
        page.MediaBox = new PdfRectangle(0d, 0d, width, height);
    }

    /// <summary>Maps the corners of a box through a transform and normalises the result.</summary>
    /// <param name="box">The box to map.</param>
    /// <param name="transform">The transform to apply.</param>
    /// <returns>The mapped box.</returns>
    private static PdfRectangle TransformBox(PdfRectangle box, DomainMatrix transform)
    {
        var lowerLeft = transform.Transform(new PdfPoint(box.Left, box.Bottom));
        var upperRight = transform.Transform(new PdfPoint(box.Right, box.Top));

        return PdfRectangle.FromCorners(lowerLeft.X, lowerLeft.Y, upperRight.X, upperRight.Y);
    }

    /// <summary>Writes a page box as a PDF array.</summary>
    /// <param name="box">The box to write.</param>
    /// <returns>The array.</returns>
    private static PdfArray ToArray(PdfRectangle box) =>
        new(
        [
            new PdfReal(box.Left),
            new PdfReal(box.Bottom),
            new PdfReal(box.Right),
            new PdfReal(box.Top),
        ]);

    /// <summary>One page of the edited document while its layout is being resolved.</summary>
    private sealed class EditedPage(PdfFileReader reader, SourcePage source, PdfRectangle mediaBox)
    {
        /// <summary>Gets the document the page comes from.</summary>
        public PdfFileReader Reader { get; } = reader;

        public SourcePage Source { get; } = source;

        public PageRotation AddedRotation { get; set; } = PageRotation.None;

        public PdfRectangle MediaBox { get; set; } = mediaBox;

        public PdfRectangle? CropBox { get; set; }

        public DomainMatrix Transform { get; set; } = DomainMatrix.Identity;

        public List<OverlayLayer> Overlays { get; } = [];

        /// <summary>Gets the annotations the plan added, replaced or removed on this page.</summary>
        public List<AnnotationChange> AnnotationChanges { get; } = [];

        /// <summary>Gets or sets the annotations the page carries once its changes are applied.</summary>
        public List<AnnotationSlot>? AnnotationSlots { get; set; }

        /// <summary>
        /// Gets a value indicating whether the original content of the page has to be framed by a
        /// graphics state of its own.
        /// </summary>
        /// <remarks>
        /// A resized page needs the frame to be placed; a page that draws a layer needs it because the
        /// streams of one page reach a reader as a single stream, so a transform the page states outside
        /// a <c>q</c> would otherwise be still in force where the layer is drawn.
        /// </remarks>
        public bool HasContentFrame => Transform != DomainMatrix.Identity || HasLayer;

        /// <summary>
        /// Gets or sets the object number of the stream that draws the flattened fields of the page,
        /// or zero when no field of this page was flattened.
        /// </summary>
        public int FlattenStreamNumber { get; set; }

        /// <summary>Gets the appearances a flattened page draws, by the name its stream selects them by.</summary>
        public List<(string Name, int Number)> FlattenAppearances { get; } = [];

        /// <summary>Gets a value indicating whether the page draws anything on top of its own content.</summary>
        public bool HasLayer => Overlays.Count > 0 || FlattenStreamNumber != 0;

        public int PrefixNumber { get; set; }

        public int SuffixNumber { get; set; }

        public int TargetNumber { get; set; }

        public PageRotation EffectiveRotation =>
            PageRotationExtensions.Normalize(ReadRotation(Reader, Source).Degrees + AddedRotation.Degrees);

        public EditedPage Copy()
        {
            var copy = new EditedPage(Reader, Source, MediaBox)
            {
                AddedRotation = AddedRotation,
                CropBox = CropBox,
                Transform = Transform,
            };

            // A duplicate draws the same layers as the page it copies, so the layers themselves are
            // shared and the form of each is written once for both pages.
            copy.Overlays.AddRange(Overlays);

            // The annotations a page carried when it was copied travel with it the same way: a later
            // addition to the original page is not part of the copy the plan already made.
            copy.AnnotationChanges.AddRange(AnnotationChanges);
            return copy;
        }
    }
}
