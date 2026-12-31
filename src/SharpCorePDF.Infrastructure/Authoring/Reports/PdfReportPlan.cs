using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One ordered item of a planned report page.</summary>
internal interface IPdfReportPageItem;

/// <summary>One text line placed on a planned report page, ready to be drawn through the canvas.</summary>
/// <param name="Style">The style the line is drawn with.</param>
/// <param name="Line">The laid-out line, whose runs carry their positions relative to its own baseline.</param>
/// <param name="Origin">The point the line's runs are offset from on the canvas.</param>
internal readonly record struct PdfReportTextOperation(PdfTextStyle Style, PdfTextLine Line, PdfPoint Origin) : IPdfReportPageItem;

/// <summary>One page of content the planner has placed, before it is emitted through the target.</summary>
internal sealed class PdfReportPlannedPage
{
    private List<IPdfReportPageItem>? items;

    /// <summary>Gets the page metadata and resolved template.</summary>
    public PdfReportPageInfo Info { get; set; } = null!;

    /// <summary>Gets the text lines of a legacy page in drawing order.</summary>
    public List<PdfReportTextOperation> Text { get; } = [];

    /// <summary>Gets the rich, shape, image and annotation operations of the page in drawing order.</summary>
    public List<IPdfReportPageOperation> Operations { get; } = [];

    /// <summary>Gets the ordered composition drawing operations for the page, when it has any.</summary>
    public List<PdfReportPageOperation>? Drawings { get; private set; }

    /// <summary>Gets the ordered visual drawing operations, or <see langword="null"/> for a legacy text-only page.</summary>
    public List<IPdfReportVisualOperation>? Visual { get; private set; }

    /// <summary>Gets a value indicating whether the page draws visual operations as well as text.</summary>
    public bool HasVisual => Visual is not null;

    /// <summary>Gets every drawing item of the page in emission order, or <see langword="null"/> for a legacy text-only page.</summary>
    public IReadOnlyList<IPdfReportPageItem>? Items => items;

    /// <summary>Gets a value indicating whether the page carries ordered rich, visual or composition drawing items.</summary>
    public bool HasItems => items is not null;

    /// <summary>Adds a placed text line, preserving order once the page has drawing items.</summary>
    /// <param name="operation">The placed text line.</param>
    public void AddText(PdfReportTextOperation operation)
    {
        if (Visual is not null)
        {
            var visualText = new PdfReportVisualTextOperation(operation);
            Visual.Add(visualText);
            items!.Add(visualText);
            return;
        }

        if (Drawings is not null)
        {
            Drawings.Add(PdfReportPageOperation.FromText(operation));
            items!.Add(operation);
            return;
        }

        Text.Add(operation);

        if (items is not null)
        {
            items.Add(operation);
        }
    }

    /// <summary>Adds a rich, shape, image or annotation operation, preserving order with text and visual items.</summary>
    /// <param name="operation">The operation.</param>
    public void AddOperation(IPdfReportPageOperation operation)
    {
        EnsureItems();
        Operations.Add(operation);
        items!.Add(operation);
    }

    /// <summary>Adds a visual drawing operation, moving existing text lines into the ordered visual list first.</summary>
    /// <param name="operation">The visual operation.</param>
    public void AddVisual(IPdfReportVisualOperation operation)
    {
        EnsureItems();

        if (Visual is null)
        {
            Visual = new List<IPdfReportVisualOperation>(Text.Count + 1);

            foreach (var text in Text)
            {
                Visual.Add(new PdfReportVisualTextOperation(text));
            }

            Text.Clear();
        }

        Visual.Add(operation);
        items!.Add(operation);
    }

    /// <summary>Adds a composition drawing operation, moving existing text lines into the ordered drawing list first.</summary>
    /// <param name="operation">The drawing operation.</param>
    public void AddDrawing(PdfReportPageOperation operation)
    {
        EnsureItems();

        if (Drawings is null)
        {
            Drawings = new List<PdfReportPageOperation>(Text.Count + 1);

            foreach (var text in Text)
            {
                Drawings.Add(PdfReportPageOperation.FromText(text));
            }

            if (Visual is null)
            {
                Text.Clear();
            }
        }

        Drawings.Add(operation);
        items!.Add(operation);
    }

    private void EnsureItems()
    {
        if (items is not null)
        {
            return;
        }

        items = new List<IPdfReportPageItem>(Text.Count + 1);

        foreach (var text in Text)
        {
            items.Add(text);
        }
    }
}
