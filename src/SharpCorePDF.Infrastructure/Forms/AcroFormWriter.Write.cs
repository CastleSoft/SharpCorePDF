using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Forms;

// Writing the form of the result, and removing the widgets a flatten drew.
internal sealed partial class AcroFormWriter
{
    /// <summary>Removes a widget from the form, which is what a flatten does to the fields it draws.</summary>
    /// <param name="widgetNumber">The object number of the widget in the source document.</param>
    public void Remove(long widgetNumber)
    {
        if (!removed.Add(widgetNumber))
        {
            return;
        }

        var widget = fields.SelectMany(field => field.Widgets).FirstOrDefault(entry => entry.ObjectNumber == widgetNumber);

        if (widget is null)
        {
            return;
        }

        // A field that is its own widget leaves the tree with the node its parent names; a widget that
        // is a kid of a field leaves the parent's /Kids array.
        var container = widget.ObjectNumber == widget.FieldNumber
            ? parentOf.GetValueOrDefault(widget.FieldNumber)
            : widget.FieldNumber;

        if (container == 0)
        {
            return;
        }

        var target = copier.Reserve(widgetNumber);

        Rewrite(container, dictionary =>
        {
            if (dictionary.Get("Kids") is PdfArray kids)
            {
                kids.Items.RemoveAll(item => item is PdfReference reference && reference.ObjectNumber == target);
            }
        });
    }

    /// <summary>Writes the form of the result.</summary>
    /// <returns>
    /// The object number of the <c>/AcroForm</c> dictionary, or zero when no field is left — a form
    /// whose last widget was flattened is removed rather than written empty.
    /// </returns>
    public int Write()
    {
        var declared = new PdfArray();

        foreach (var root in roots.Where(root => !IsGone(root)))
        {
            declared.Add(copier.Clone(new PdfReference(root, 0)));
        }

        foreach (var createdField in created.Where(entry => !removed.Contains(entry.Leaf)))
        {
            declared.Add(new PdfReference(createdField.Root, 0));
        }

        if (declared.Count == 0)
        {
            return 0;
        }

        var form = new PdfDictionary()
            .Set("Fields", declared)
            .Set("NeedAppearances", PdfBoolean.False);

        if (fontObjects.Count > 0)
        {
            var fonts = new PdfDictionary();

            foreach (var (font, objectNumber) in fontObjects)
            {
                fonts.Set(fontNames[font], new PdfReference(objectNumber, 0));
            }

            form.Set("DR", new PdfDictionary().Set("Font", fonts));
            form.Set("DA", PdfString.FromText(string.Create(CultureInfo.InvariantCulture, $"/{fontNames[fontObjects.Keys.First()]} 0 Tf 0 g")));
        }

        var number = writer.AllocateObject();
        writer.WriteObject(number, form);
        return number;
    }

    /// <summary>States whether a root field has no widget left on any page.</summary>
    /// <param name="root">The object number of the root field.</param>
    /// <returns><see langword="true"/> when every widget below it was flattened.</returns>
    private bool IsGone(long root)
    {
        var subtree = fields
            .Where(entry => entry.ObjectNumber == root || IsUnder(entry.ObjectNumber, root))
            .ToList();
        var widgets = subtree.SelectMany(entry => entry.Widgets).ToList();

        // A field that is drawn nowhere has no widget to flatten, so it survives a flatten even
        // though there is nothing of it on a page.
        return widgets.Count > 0 && widgets.All(widget => removed.Contains(widget.ObjectNumber));
    }

    /// <summary>States whether a field is a descendant of another one.</summary>
    /// <param name="number">The object number of the field.</param>
    /// <param name="root">The object number of the node it may sit under.</param>
    /// <returns><see langword="true"/> when the node is an ancestor.</returns>
    private bool IsUnder(long number, long root)
    {
        for (var depth = 0; depth < MaxDepth && parentOf.TryGetValue(number, out var parent); depth++)
        {
            if (parent == root)
            {
                return true;
            }

            number = parent;
        }

        return false;
    }

}
