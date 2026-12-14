using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Forms;

// The value grammar: what a field stores, the state a button is in, and the shape a document's field is rebuilt as.
internal sealed partial class AcroFormWriter
{
    /// <summary>Gets the value a field stores in its <c>/V</c> entry.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The value, or <see langword="null"/> for a field that holds none.</returns>
    private static PdfObject? ValueOf(PdfFormField field) => field.Kind switch
    {
        PdfFormFieldKind.Text or PdfFormFieldKind.Choice => field.Value is null ? null : PdfString.FromText(field.Value),
        PdfFormFieldKind.CheckBox or PdfFormFieldKind.RadioButton => new PdfName(
            field.IsChecked ? OnStateOf(field) : "Off"),
        _ => null,
    };

    /// <summary>Gets the state a button is in, as its widget states it.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The name of the state, or <see langword="null"/> for a field that has no states.</returns>
    private static string? StateOf(PdfFormField field)
    {
        if (field.Kind is not (PdfFormFieldKind.CheckBox or PdfFormFieldKind.RadioButton))
        {
            return null;
        }

        return field.IsChecked ? OnStateOf(field) : "Off";
    }

    /// <summary>Gets the position of the value of a choice field in its option list.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The index, or <c>-1</c> for a field whose value is not one of its options.</returns>
    private static int OptionIndexOf(PdfFormField field) => field.Kind == PdfFormFieldKind.Choice && field.Value is { } value
        ? field.Options.ToList().IndexOf(value)
        : -1;

    /// <summary>Gets the name a button is on under, never <c>Off</c>, which names the state that is not on.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The on state.</returns>
    private static string OnStateOf(PdfFormField field) =>
        string.IsNullOrWhiteSpace(field.OnState) || string.Equals(field.OnState, "Off", StringComparison.Ordinal)
            ? "Yes"
            : field.OnState;

    /// <summary>Builds a field from what the document states, so a reset can draw it again.</summary>
    /// <param name="entry">The field.</param>
    /// <param name="dictionary">The body of the field.</param>
    /// <param name="value">The value the document states, or <see langword="null"/>.</param>
    /// <returns>The field, as the appearance writer needs it.</returns>
    private PdfFormField ShapeOf(FormFieldEntry entry, PdfDictionary? dictionary, PdfObject? value)
    {
        var flags = entry.Flags;
        var kind = entry.FieldType switch
        {
            "Ch" => PdfFormFieldKind.Choice,
            "Btn" when (flags & (1 << 16)) != 0 => PdfFormFieldKind.PushButton,
            "Btn" when (flags & (1 << 15)) != 0 => PdfFormFieldKind.RadioButton,
            "Btn" => PdfFormFieldKind.CheckBox,
            _ => PdfFormFieldKind.Text,
        };

        var options = new List<string>();

        if (reader.ResolveArray(dictionary?.Get("Opt")) is { } declared)
        {
            options.AddRange(declared.Items
                .Select(item => reader.Resolve(item))
                .OfType<PdfString>()
                .Select(text => text.ToText()));
        }

        var widget = entry.Widgets.Count > 0 ? entry.Widgets[0] : null;
        var widgetDictionary = widget is null ? null : reader.ResolveDictionary(new PdfReference(widget.ObjectNumber, 0));

        return new PdfFormField
        {
            Name = entry.Name,
            Kind = kind,
            Rectangle = widget?.Rectangle ?? new PdfRectangle(0, 0, 1, 1),
            Value = value switch
            {
                PdfString text => text.ToText(),
                PdfName name => name.Value,
                _ => null,
            },
            IsChecked = value is PdfName state && !string.Equals(state.Value, "Off", StringComparison.Ordinal),
            OnState = OnStateOf(widgetDictionary ?? dictionary, options),
            Options = options,
            IsMultiline = (flags & (1 << 12)) != 0,
            IsPassword = (flags & (1 << 13)) != 0,
            IsCombo = (flags & (1 << 17)) != 0,
            IsEditable = (flags & (1 << 18)) != 0,
            AllowMultiSelect = (flags & (1 << 21)) != 0,
            MaxLength = (int?)dictionary?.GetInteger("MaxLen"),
        };
    }

    /// <summary>Reads the export value a check box or a radio button states in its widget.</summary>
    /// <param name="dictionary">The body of the widget, or of the field.</param>
    /// <param name="options">The options of the field, which are empty for a button.</param>
    /// <returns>The on state.</returns>
    private string OnStateOf(PdfDictionary? dictionary, List<string> options)
    {
        var normal = dictionary is null
            ? null
            : reader.ResolveDictionary(reader.ResolveDictionary(dictionary.Get("AP"))?.Get("N"));

        if (normal is not null)
        {
            var on = normal.Keys.FirstOrDefault(key => !string.Equals(key, "Off", StringComparison.Ordinal));

            if (on is not null)
            {
                return on;
            }
        }

        return options.Count > 0 ? options[0] : "Yes";
    }

}
