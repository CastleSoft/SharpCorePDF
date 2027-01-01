using System.Globalization;
using System.Text;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;
using DomainMatrix = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Infrastructure;

// The layout pass: turns the plan's page operations into the ordered list of pages the result writes.
public sealed partial class PdfEditEngine
{
    /// <summary>Turns the page tree of the source into the ordered list of pages the plan produces.</summary>
    /// <param name="sources">The documents of the edit.</param>
    /// <param name="plan">The plan being applied.</param>
    /// <param name="form">The form state the operations of the plan fill in.</param>
    /// <param name="warnings">The list that receives normalisation remarks.</param>
    /// <param name="layoutChanged">Receives whether any operation changed the order or number of pages.</param>
    /// <returns>The pages in output order.</returns>
    /// <exception cref="PdfEditPlanValidationException">An operation names a page or position that does not exist at that point.</exception>
    private static List<EditedPage> BuildLayout(
        EditSources sources,
        PdfEditPlan plan,
        FormPlan form,
        List<PdfWarning> warnings,
        out bool layoutChanged)
    {
        var document = sources.Document;
        var layout = new List<EditedPage>(document.Pages.Count);

        foreach (var page in document.Pages)
        {
            layout.Add(CreatePage(document, page, warnings));
        }

        layoutChanged = false;

        for (var index = 0; index < plan.Operations.Count; index++)
        {
            var operation = plan.Operations[index];

            switch (operation)
            {
                case PdfRotatePageOperation:
                case PdfCropPageOperation:
                case PdfResizePageOperation:
                case PdfDeletePageOperation:
                case PdfMovePageOperation:
                case PdfDuplicatePageOperation:
                case PdfReorderPagesOperation:
                case PdfExtractPagesOperation:
                    ApplyPageMutation(ref layout, operation, index, document.SourceName, warnings, ref layoutChanged);
                    break;

                case PdfImportPageOperation:
                case PdfInsertPageOperation:
                case PdfAppendOperation:
                    layoutChanged |= ApplySourceOperation(layout, sources, operation, index, document.SourceName, warnings);
                    break;

                case PdfSetMetadataOperation:
                case PdfSetXmpOperation:
                case PdfSetOutlineOperation:
                case PdfSetPageLabelsOperation:
                case PdfSetViewerPreferencesOperation:
                    // These describe the document rather than its pages; they are written with the
                    // catalog, after the layout is known.
                    break;

                case PdfSetFormOperation:
                case PdfResetFormOperation:
                case PdfFlattenFormOperation:
                    ApplyFormOperation(operation, form, layout, index, document.SourceName);
                    break;

                case PdfOverlayOperation overlay:
                    ApplyOverlayOperation(sources, layout, overlay, index, document.SourceName);
                    break;

                case PdfStationeryOperation stationery:
                    ApplyStationery(sources, layout, stationery.Stationery, index, document.SourceName);
                    break;

                case PdfAddAnnotationOperation:
                case PdfUpdateAnnotationOperation:
                case PdfRemoveAnnotationOperation:
                    ApplyAnnotationOperation(layout, operation, index, document.SourceName);
                    break;

                case PdfSplitDocumentOperation:
                    // A split produces several documents, so the engine refuses such a plan in
                    // ApplyAsync; the operation itself changes nothing about the layout.
                    break;

                default:
                    throw new PdfEditPlanValidationException(
                        $"operation {index}: operation kind '{operation.Kind}' is not implemented by this engine.");
            }
        }

        return layout;
    }

    private static void ApplyPageMutation(
        ref List<EditedPage> layout,
        PdfEditOperation operation,
        int index,
        string sourceName,
        List<PdfWarning> warnings,
        ref bool layoutChanged)
    {
        switch (operation)
        {
            case PdfRotatePageOperation rotate:
                EnsurePage(layout, rotate.PageNumber, index, sourceName);

                var rotated = layout[rotate.PageNumber - 1];
                rotated.AddedRotation = PageRotationExtensions.Normalize(
                    rotated.AddedRotation.Degrees + rotate.Rotation.Degrees);
                break;

            case PdfCropPageOperation crop:
                EnsurePage(layout, crop.PageNumber, index, sourceName);
                ApplyCrop(layout[crop.PageNumber - 1], crop, index, sourceName, warnings);
                break;

            case PdfResizePageOperation resize:
                EnsurePage(layout, resize.PageNumber, index, sourceName);
                ApplyResize(layout[resize.PageNumber - 1], resize);
                break;

            case PdfDeletePageOperation delete:
                EnsurePage(layout, delete.PageNumber, index, sourceName);

                if (layout.Count == 1)
                {
                    throw new PdfEditPlanValidationException(
                        $"operation {index}: deleting page {delete.PageNumber} would leave '{sourceName}' without a page.");
                }

                layout.RemoveAt(delete.PageNumber - 1);
                layoutChanged = true;
                break;

            case PdfMovePageOperation move:
                EnsurePage(layout, move.From, index, sourceName);

                if (move.To > layout.Count)
                {
                    throw new PdfEditPlanValidationException(
                        $"operation {index}: position {move.To} does not exist in '{sourceName}', which has {layout.Count} page(s) at that point.");
                }

                var moved = layout[move.From - 1];
                layout.RemoveAt(move.From - 1);
                layout.Insert(move.To - 1, moved);
                layoutChanged = true;
                break;

            case PdfDuplicatePageOperation duplicate:
                EnsurePage(layout, duplicate.PageNumber, index, sourceName);

                if (duplicate.InsertAt > layout.Count + 1)
                {
                    throw new PdfEditPlanValidationException(
                        $"operation {index}: insert position {duplicate.InsertAt} is beyond the end of '{sourceName}', which has {layout.Count} page(s) at that point.");
                }

                var original = layout[duplicate.PageNumber - 1];
                layout.Insert(duplicate.InsertAt - 1, original.Copy());
                layoutChanged = true;
                break;

            case PdfReorderPagesOperation reorder:
                layout = Reorder(layout, reorder, index, sourceName);
                layoutChanged = true;
                break;

            case PdfExtractPagesOperation extract:
                layout = Extract(layout, extract, index, sourceName);
                layoutChanged = true;
                break;
        }
    }

    private static bool ApplySourceOperation(
        List<EditedPage> layout,
        EditSources sources,
        PdfEditOperation operation,
        int index,
        string sourceName,
        List<PdfWarning> warnings)
    {
        switch (operation)
        {
            case PdfImportPageOperation import:
            {
                var source = sources.SourceOf(import);
                var page = SelectPage(source, import.SourcePageNumber, index);
                EnsurePosition(layout, import.InsertAt, index, sourceName);
                layout.Insert(import.InsertAt - 1, CreatePage(source, page, warnings));
                return true;
            }

            case PdfInsertPageOperation insert:
            {
                var generated = sources.SourceOf(insert);
                EnsurePosition(layout, insert.InsertAt, index, sourceName);
                layout.Insert(insert.InsertAt - 1, CreatePage(generated, generated.Pages[0], warnings));
                return true;
            }

            case PdfAppendOperation append:
            {
                var appended = sources.SourceOf(append);
                var count = appended.Pages.Count;

                if (append.Pages.From > count)
                {
                    throw new PdfEditPlanValidationException(
                        $"operation {index}: page range '{append.Pages}' starts at page {append.Pages.From} but '{appended.SourceName}' only has {count} page(s).");
                }

                // A range that reaches past the last page of the appended document simply stops
                // there, which is the same rule an extraction follows inside the edited document.
                var last = Math.Min(append.Pages.IsOpenEnded ? count : append.Pages.To, count);

                for (var number = append.Pages.From; number <= last; number++)
                {
                    layout.Add(CreatePage(appended, appended.Pages[number - 1], warnings));
                }

                return true;
            }

            default:
                return false;
        }
    }

    private static void ApplyFormOperation(
        PdfEditOperation operation,
        FormPlan form,
        List<EditedPage> layout,
        int index,
        string sourceName)
    {
        switch (operation)
        {
            case PdfSetFormOperation setForm:
            {
                form.Touched = true;

                if (setForm.Form?.DefaultTextStyle is { } style)
                {
                    form.DefaultStyle = style;
                }

                foreach (var field in setForm.Form?.Fields ?? [])
                {
                    if (field is null)
                    {
                        continue;
                    }

                    EnsurePage(layout, field.PageNumber, index, sourceName);
                    form.Fields.Add((index, field));
                }

                break;
            }

            case PdfResetFormOperation:
                form.Touched = true;
                form.Reset = true;
                break;

            case PdfFlattenFormOperation flatten:
            {
                form.Touched = true;

                if (flatten.PageNumber is { } pageNumber)
                {
                    EnsurePage(layout, pageNumber, index, sourceName);
                    form.FlattenPages.Add(pageNumber);
                }
                else
                {
                    form.FlattenAll = true;
                }

                break;
            }
        }
    }

    private static void ApplyOverlayOperation(
        EditSources sources,
        List<EditedPage> layout,
        PdfOverlayOperation overlay,
        int index,
        string sourceName)
    {
        EnsurePage(layout, overlay.PageNumber, index, sourceName);

        // The operation names a document of exactly one page, so the layer is that page.
        // It travels with the page it was applied to: a duplicate keeps it, a deletion
        // removes it, and a move carries it along.
        var layer = sources.SourceOf(overlay);
        layout[overlay.PageNumber - 1].Overlays.Add(
            new OverlayLayer(layer, layer.Pages[0], overlay.Options, overlay.Layer));
    }

    private static void ApplyAnnotationOperation(
        List<EditedPage> layout,
        PdfEditOperation operation,
        int index,
        string sourceName)
    {
        switch (operation)
        {
            case PdfAddAnnotationOperation add:
                ApplyAnnotation(
                    layout,
                    add.PageNumber,
                    new AnnotationChange
                    {
                        Kind = AnnotationChangeKind.Add,
                        Annotation = add.Annotation,
                        Name = add.Annotation.Name ?? string.Create(CultureInfo.InvariantCulture, $"scpdf-{index + 1}"),
                    },
                    index,
                    sourceName);
                break;

            case PdfUpdateAnnotationOperation update:
                ApplyAnnotation(
                    layout,
                    update.PageNumber,
                    new AnnotationChange
                    {
                        Kind = AnnotationChangeKind.Update,
                        Annotation = update.Annotation,
                        Id = update.AnnotationId,
                        Name = update.AnnotationId,
                    },
                    index,
                    sourceName);
                break;

            case PdfRemoveAnnotationOperation remove:
                ApplyAnnotation(
                    layout,
                    remove.PageNumber,
                    new AnnotationChange
                    {
                        Kind = AnnotationChangeKind.Remove,
                        Id = remove.AnnotationId,
                        Name = remove.AnnotationId,
                    },
                    index,
                    sourceName);
                break;
        }
    }

}
