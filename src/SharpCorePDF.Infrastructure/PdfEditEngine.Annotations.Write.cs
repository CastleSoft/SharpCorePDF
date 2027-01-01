using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

// The annotation write pass: one annotation's dictionary, its appearance and its destination.
public sealed partial class PdfEditEngine
{
    /// <summary>The writer and the edit-wide state shared by every annotation of one page.</summary>
    /// <param name="Writer">The writer of the result.</param>
    /// <param name="Context">The annotations of the whole edit.</param>
    /// <param name="Layout">The pages in output order.</param>
    /// <param name="Warnings">The list that receives the remarks made while writing.</param>
    private readonly record struct AnnotationWriteSession(
        PdfWriter Writer,
        AnnotationContext Context,
        List<EditedPage> Layout,
        List<PdfWarning> Warnings);

    /// <summary>Writes one annotation and its appearance stream.</summary>
    /// <param name="page">The page the annotation belongs to.</param>
    /// <param name="change">The change that created or replaced the annotation.</param>
    /// <param name="pageNumber">The one-based number of the page in the result.</param>
    /// <param name="regenerated">Set when an appearance was drawn by the engine.</param>
    /// <param name="session">The writer and edit-wide state shared by the page.</param>
    /// <returns>The object number of the annotation, or zero when it cannot be written.</returns>
    private static int WriteAnnotation(
        EditedPage page,
        AnnotationChange change,
        int pageNumber,
        ref bool regenerated,
        AnnotationWriteSession session)
    {
        var writer = session.Writer;

        if (change.Annotation is not { } annotation)
        {
            return 0;
        }

        var area = page.CropBox ?? page.MediaBox;
        var rectangle = Intersect(annotation.Rectangle, area);

        if (rectangle is null)
        {
            session.Warnings.Add(new(
                PdfWarningKind.AnnotationClipped,
                $"the {annotation.Kind} annotation '{change.Name}' lies outside page {pageNumber} and was not written."));
            return 0;
        }

        if (!Covers(rectangle, annotation.Rectangle))
        {
            session.Warnings.Add(new(
                PdfWarningKind.AnnotationClipped,
                $"the {annotation.Kind} annotation '{change.Name}' reached outside page {pageNumber} and was clipped to {rectangle}."));
        }

        var destination = annotation.Kind == PdfAnnotationKind.Link ? ResolveDestination(annotation, session.Layout) : null;

        if (annotation.Kind == PdfAnnotationKind.Link && destination is null)
        {
            session.Warnings.Add(new(
                PdfWarningKind.AnnotationDestinationUnresolved,
                $"the link annotation '{change.Name}' on page {pageNumber} points at a page the edit removed, so the link was not written."));
            return 0;
        }

        var clipped = annotation with { Rectangle = rectangle };

        // A caller-supplied appearance names its own face, and that is the face written as /Helv; the text
        // style is what the engine's own appearance draws with.
        var font = UsesFont(clipped)
            ? session.Context.FontOf(clipped.Appearance?.Font ?? clipped.TextStyle?.Font ?? StandardFont.Helvetica)
            : 0;
        var state = clipped.Opacity < 1.0 ? WriteOpacity(writer, clipped.Opacity) : 0;
        var appearance = AppearanceStreams.Build(clipped, font, state);
        var appearanceNumber = 0;

        if (appearance is not null)
        {
            if (clipped.Appearance is null)
            {
                regenerated = true;
            }

            appearanceNumber = writer.AllocateObject();
            writer.WriteObject(appearanceNumber, appearance);
        }

        var number = writer.AllocateObject();
        writer.WriteObject(
            number,
            BuildAnnotationDictionary(clipped, change.Name, appearanceNumber, destination, session.Context));
        return number;
    }

    /// <summary>Builds the dictionary of one annotation.</summary>
    /// <param name="annotation">The annotation.</param>
    /// <param name="name">The identifier it is written with.</param>
    /// <param name="appearanceNumber">The object number of its appearance, or zero.</param>
    /// <param name="destination">The action of a link, or <see langword="null"/>.</param>
    /// <param name="context">The annotations of the whole edit.</param>
    /// <returns>The dictionary.</returns>
    private static PdfDictionary BuildAnnotationDictionary(
        PdfAnnotation annotation,
        string name,
        int appearanceNumber,
        PdfDictionary? destination,
        AnnotationContext context)
    {
        var flags = annotation.Flags | PdfAnnotationFlags.Print;
        var dictionary = new PdfDictionary()
            .SetName("Type", "Annot")
            .SetName("Subtype", SubtypeName(annotation.Kind))
            .Set("Rect", AppearanceStreams.ToArray(annotation.Rectangle))
            .SetInteger("F", (int)flags)
            .Set("NM", PdfString.FromText(name))
            .Set("M", PdfString.FromText(PdfDate.Format(context.Modified)));

        if (annotation.Contents is { } contents)
        {
            dictionary.Set("Contents", PdfString.FromText(contents));
        }

        ApplyFreeTextAppearance(dictionary, annotation);

        if (annotation.Color is { } color)
        {
            dictionary.Set("C", ColorArray(color));
        }

        if (annotation.Opacity < 1.0)
        {
            dictionary.Set("CA", new PdfReal(annotation.Opacity));
        }

        ApplyBorder(dictionary, annotation.Border);

        if (appearanceNumber != 0)
        {
            dictionary.Set("AP", new PdfDictionary().Set("N", new PdfReference(appearanceNumber, 0)));
        }

        if (destination is { } action)
        {
            dictionary.Set("A", action);
        }

        if (annotation.IconName is { Length: > 0 } icon)
        {
            dictionary.Set("Name", new PdfName(icon));
        }

        ApplyGeometry(dictionary, annotation);
        return dictionary;
    }

    /// <summary>States the default appearance a free-text annotation requires.</summary>
    /// <param name="dictionary">The annotation dictionary being built.</param>
    /// <param name="annotation">The annotation.</param>
    /// <remarks>
    /// A free text annotation must state its default appearance (ISO 32000-1, table 174): the font, size
    /// and colour a reader regenerating the appearance draws with, which are the ones the appearance stream
    /// this writer draws already uses.
    /// </remarks>
    private static void ApplyFreeTextAppearance(PdfDictionary dictionary, PdfAnnotation annotation)
    {
        if (annotation.Kind != PdfAnnotationKind.FreeText)
        {
            return;
        }

        var style = annotation.TextStyle ?? PdfStandardTextStyle.Default;

        dictionary.Set("DA", PdfString.FromText(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"/{AppearanceStreams.FontName} {PdfNumberFormat.Format(style.Size)} Tf {PdfNumberFormat.Format(style.Color.Red / 255.0)} {PdfNumberFormat.Format(style.Color.Green / 255.0)} {PdfNumberFormat.Format(style.Color.Blue / 255.0)} rg")));
    }

    /// <summary>States the border and border style of an annotation that carries one.</summary>
    /// <param name="dictionary">The annotation dictionary being built.</param>
    /// <param name="border">The border, or <see langword="null"/>.</param>
    private static void ApplyBorder(PdfDictionary dictionary, PdfBorder? border)
    {
        if (border is null)
        {
            return;
        }

        dictionary.Set("Border", new PdfArray([new PdfInteger(0), new PdfInteger(0), new PdfReal(border.Width)]));

        if (border.Style == PdfBorderStyle.Solid && border.Dash.Count == 0)
        {
            return;
        }

        var style = new PdfDictionary()
            .Set("W", new PdfReal(border.Width))
            .SetName("S", border.Style switch
            {
                PdfBorderStyle.Dashed => "D",
                PdfBorderStyle.Beveled => "B",
                PdfBorderStyle.Inset => "I",
                PdfBorderStyle.Underline => "U",
                _ => "S",
            });

        if (border.Dash.Count > 0)
        {
            style.Set("D", new PdfArray(border.Dash.Select(length => (PdfObject)new PdfReal(length))));
        }

        dictionary.Set("BS", style);
    }

    /// <summary>States the kind-specific geometry of an annotation.</summary>
    /// <param name="dictionary">The annotation dictionary being built.</param>
    /// <param name="annotation">The annotation.</param>
    private static void ApplyGeometry(PdfDictionary dictionary, PdfAnnotation annotation)
    {
        if (annotation.Quads.Count > 0)
        {
            dictionary.Set("QuadPoints", QuadPoints(annotation.Quads));
        }

        if (annotation.LineFrom is { } from && annotation.LineTo is { } to)
        {
            dictionary.Set("L", new PdfArray(
            [
                new PdfReal(from.X),
                new PdfReal(from.Y),
                new PdfReal(to.X),
                new PdfReal(to.Y),
            ]));
        }

        if (annotation.Strokes.Count > 0)
        {
            dictionary.Set(
                "InkList",
                new PdfArray(annotation.Strokes.Select(stroke => (PdfObject)new PdfArray(
                    stroke.SelectMany(point => new PdfObject[] { new PdfReal(point.X), new PdfReal(point.Y) })))));
        }
    }

    /// <summary>Builds the action a link annotation carries.</summary>
    /// <param name="annotation">The link annotation.</param>
    /// <param name="layout">The pages in output order.</param>
    /// <returns>The action, or <see langword="null"/> when the destination no longer exists.</returns>
    private static PdfDictionary? ResolveDestination(PdfAnnotation annotation, List<EditedPage> layout)
    {
        if (annotation.Destination is not { } destination)
        {
            return null;
        }

        if (destination.Uri is { Length: > 0 } uri)
        {
            return new PdfDictionary()
                .SetName("S", "URI")
                .Set("URI", PdfString.FromText(uri));
        }

        if (destination.PageNumber is not { } page || page < 1 || page > layout.Count)
        {
            return null;
        }

        var target = new PdfReference(layout[page - 1].TargetNumber, 0);
        PdfArray viewer;

        if (destination.Area is { } area && area.Width > 0 && area.Height > 0)
        {
            viewer = new PdfArray(
            [
                target,
                new PdfName("FitR"),
                new PdfReal(area.Left),
                new PdfReal(area.Bottom),
                new PdfReal(area.Right),
                new PdfReal(area.Top),
            ]);
        }
        else if (destination.Area is { } corner)
        {
            viewer = new PdfArray(
            [
                target,
                new PdfName("XYZ"),
                new PdfReal(corner.Left),
                new PdfReal(corner.Top),
                PdfNull.Instance,
            ]);
        }
        else
        {
            viewer = new PdfArray([target, new PdfName("Fit")]);
        }

        return new PdfDictionary().SetName("S", "GoTo").Set("D", viewer);
    }

}
