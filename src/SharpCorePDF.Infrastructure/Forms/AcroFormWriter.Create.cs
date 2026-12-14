using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Forms;

// Creating a field the document does not carry: the dotted name becomes a tree and the leaf carries the widget.
internal sealed partial class AcroFormWriter
{
    /// <summary>Writes a field the document does not carry, as a node of a new or existing tree.</summary>
    /// <param name="field">The field to create.</param>
    /// <param name="style">The style its value is drawn in.</param>
    /// <param name="pageTarget">The object number of the page of the result that carries it.</param>
    /// <returns>The object number of the widget, which the page's <c>/Annots</c> names.</returns>
    /// <remarks>
    /// A dotted name becomes a tree: one node per segment, each stating its part of the name, with the
    /// widget on the last. That is how a PDF spells <c>a.b</c>, and it is why the name of a field is
    /// only unique once its ancestors are joined to it.
    /// </remarks>
    private int Create(PdfFormField field, PdfStandardTextStyle style, int pageTarget)
    {
        var segments = field.Name.Split('.');
        var numbers = new int[segments.Length];

        for (var index = 0; index < numbers.Length; index++)
        {
            numbers[index] = writer.AllocateObject();
        }

        var leaf = numbers[^1];

        for (var index = 0; index < numbers.Length; index++)
        {
            var dictionary = new PdfDictionary().Set("T", PdfString.FromText(segments[index]));

            if (index > 0)
            {
                dictionary.Set("Parent", new PdfReference(numbers[index - 1], 0));
            }

            if (index == numbers.Length - 1)
            {
                FillLeaf(dictionary, field, style, pageTarget, leaf);
            }
            else
            {
                dictionary.Set("Kids", new PdfArray([new PdfReference(numbers[index + 1], 0)]));
            }

            writer.WriteObject(numbers[index], dictionary);
        }

        created.Add((numbers[0], leaf));
        names.Add(field.Name);
        return leaf;
    }

    /// <summary>Fills the body of the node that carries both the field and its widget.</summary>
    /// <param name="dictionary">The body being built.</param>
    /// <param name="field">The field.</param>
    /// <param name="style">The style its value is drawn in.</param>
    /// <param name="pageTarget">The object number of the page that carries it.</param>
    /// <param name="widgetNumber">The object number the node is written as.</param>
    private void FillLeaf(
        PdfDictionary dictionary,
        PdfFormField field,
        PdfStandardTextStyle style,
        int pageTarget,
        int widgetNumber)
    {
        dictionary
            .SetName("Type", "Annot")
            .SetName("Subtype", "Widget")
            .SetName("FT", FieldTypeName(field.Kind))
            .Set("Rect", AppearanceStreams.ToArray(field.Rectangle))
            .Set("P", new PdfReference(pageTarget, 0))
            .SetInteger("F", 4)
            .SetInteger("Ff", field.Flags)
            .Set("DA", PdfString.FromText(DefaultAppearance(style)));

        if (ValueOf(field) is { } value)
        {
            dictionary.Set("V", value);
        }

        if (StateOf(field) is { } state)
        {
            dictionary.Set("AS", new PdfName(state));
        }

        if (field.Options.Count > 0)
        {
            dictionary.Set("Opt", new PdfArray(field.Options.Select(option => (PdfObject)PdfString.FromText(option))));
        }

        if (field.MaxLength is { } maximum)
        {
            dictionary.SetInteger("MaxLen", maximum);
        }

        if (field.ToolTip is { Length: > 0 } tip)
        {
            dictionary.Set("TU", PdfString.FromText(tip));
        }

        dictionary.Set("AP", new PdfDictionary().Set("N", WriteNormalAppearance(field, style, widgetNumber)));
    }

    /// <summary>Gets the field type as the document spells it.</summary>
    /// <param name="kind">The kind of the field.</param>
    /// <returns>The two-letter token.</returns>
    private static string FieldTypeName(PdfFormFieldKind kind) => kind switch
    {
        PdfFormFieldKind.Text => "Tx",
        PdfFormFieldKind.Choice => "Ch",
        _ => "Btn",
    };

}
