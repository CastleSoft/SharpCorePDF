using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Forms;

// The appearance pass: the streams a field draws, the default appearance and the standard fonts it names.
internal sealed partial class AcroFormWriter
{
    /// <summary>Writes the normal appearance of one widget and returns what its <c>/AP</c> names.</summary>
    /// <param name="field">The field, with the rectangle of the widget it is drawn in.</param>
    /// <param name="style">The style the value is drawn in.</param>
    /// <param name="widgetNumber">The object number of the widget, which keys the appearance.</param>
    /// <returns>The value of <c>/N</c>: a stream, or the two states of a button.</returns>
    private PdfObject WriteNormalAppearance(PdfFormField field, PdfStandardTextStyle style, long widgetNumber)
    {
        var box = FieldAppearance.BoxOf(field);

        if (field.Kind is PdfFormFieldKind.CheckBox or PdfFormFieldKind.RadioButton)
        {
            var off = WriteAppearance(field, style, on: false);
            var on = WriteAppearance(field, style, on: true);
            var states = new PdfDictionary();
            states.Set("Off", new PdfReference(off, 0));
            states.Set(OnStateOf(field), new PdfReference(on, 0));
            appearances[widgetNumber] = new Flattenable
            {
                Rectangle = field.Rectangle,
                Box = box,
                StreamNumber = field.IsChecked ? on : off,
            };

            return states;
        }

        var number = WriteAppearance(field, style, on: true);
        appearances[widgetNumber] = new Flattenable
        {
            Rectangle = field.Rectangle,
            Box = box,
            StreamNumber = number,
        };

        return new PdfReference(number, 0);
    }

    /// <summary>Writes one appearance stream and returns its object number.</summary>
    /// <param name="field">The field, with the box the appearance is drawn in.</param>
    /// <param name="style">The style the value is drawn in.</param>
    /// <param name="on">Whether a button is drawn on.</param>
    /// <returns>The object number of the stream.</returns>
    private int WriteAppearance(PdfFormField field, PdfStandardTextStyle style, bool on)
    {
        var font = FieldAppearance.DrawsText(field) ? FontOf(style.Font) : 0;
        var number = writer.AllocateObject();
        writer.WriteObject(number, FieldAppearance.Build(field, style, on, font));
        return number;
    }

    /// <summary>Builds the default appearance of a field: the font and the colour its value is drawn in.</summary>
    /// <param name="style">The style.</param>
    /// <returns>The operators, as the string a <c>/DA</c> entry holds.</returns>
    private string DefaultAppearance(PdfStandardTextStyle style) => string.Create(
        CultureInfo.InvariantCulture,
        $"/{FontNameOf(style.Font)} {style.Size:0.###} Tf {style.Color.Red / 255.0:0.###} {style.Color.Green / 255.0:0.###} {style.Color.Blue / 255.0:0.###} rg");

    /// <summary>Gets the object number of a standard font, writing it the first time it is asked for.</summary>
    /// <param name="font">The font.</param>
    /// <returns>The object number.</returns>
    private int FontOf(StandardFont font)
    {
        if (fontObjects.TryGetValue(font, out var existing))
        {
            return existing;
        }

        var number = writer.AllocateObject();
        writer.WriteObject(
            number,
            new PdfDictionary()
                .SetName("Type", "Font")
                .SetName("Subtype", "Type1")
                .SetName("BaseFont", BaseFontOf(font))
                .SetName("Encoding", "WinAnsiEncoding"));

        fontObjects[font] = number;
        fontNames[font] = string.Create(CultureInfo.InvariantCulture, $"F{fontObjects.Count}");
        return number;
    }

    /// <summary>Gets the resource name a font is selected by in the default appearance of a field.</summary>
    /// <param name="font">The font.</param>
    /// <returns>The name, without the slash.</returns>
    private string FontNameOf(StandardFont font)
    {
        _ = FontOf(font);
        return fontNames[font];
    }

    /// <summary>Gets the name a standard font is written as.</summary>
    /// <param name="font">The font.</param>
    /// <returns>The base font name.</returns>
    private static string BaseFontOf(StandardFont font) => font switch
    {
        StandardFont.Helvetica => "Helvetica",
        StandardFont.HelveticaBold => "Helvetica-Bold",
        StandardFont.HelveticaOblique => "Helvetica-Oblique",
        StandardFont.HelveticaBoldOblique => "Helvetica-BoldOblique",
        StandardFont.TimesRoman => "Times-Roman",
        StandardFont.TimesBold => "Times-Bold",
        StandardFont.TimesItalic => "Times-Italic",
        StandardFont.TimesBoldItalic => "Times-BoldItalic",
        StandardFont.Courier => "Courier",
        StandardFont.CourierBold => "Courier-Bold",
        StandardFont.CourierOblique => "Courier-Oblique",
        StandardFont.CourierBoldOblique => "Courier-BoldOblique",
        _ => throw new ArgumentOutOfRangeException(nameof(font), font, "The font is not a standard font."),
    };

    /// <summary>Gets the appearance a flattened page draws for a widget.</summary>
    /// <param name="widgetNumber">The object number of the widget in the source document.</param>
    /// <param name="style">The style an appearance is generated in when the widget states none.</param>
    /// <returns>The appearance, or <see langword="null"/> for a widget with nothing to draw.</returns>
    public Flattenable? TryDraw(long widgetNumber, PdfStandardTextStyle style)
    {
        if (appearances.TryGetValue(widgetNumber, out var generated))
        {
            return generated;
        }

        var widget = fields.SelectMany(field => field.Widgets).FirstOrDefault(entry => entry.ObjectNumber == widgetNumber);

        if (widget?.Rectangle is not { } rectangle)
        {
            return null;
        }

        var normal = reader.ResolveDictionary(reader.ResolveDictionary(new PdfReference(widgetNumber, 0))?.Get("AP"))?.Get("N");

        // A widget states its appearance either as one stream or as the dictionary of its states, and
        // a flatten draws the state the field is in — which is what the reader saw before the flatten.
        if (normal is PdfReference stream && reader.Resolve(stream) is PdfStream)
        {
            return Of(rectangle, stream.ObjectNumber);
        }

        if (reader.ResolveDictionary(normal) is { } states)
        {
            var value = reader.ResolveDictionary(new PdfReference(widget.FieldNumber, 0))?.GetName("V") ?? "Off";
            var chosen = states.Get(value) ?? states.Get("Off");

            if (chosen is PdfReference state && reader.Resolve(state) is PdfStream)
            {
                return Of(rectangle, state.ObjectNumber);
            }
        }

        return Generate(widget, style);
    }

    /// <summary>
    /// Draws the appearance of a widget that states none, from the value its field carries.
    /// </summary>
    /// <param name="widget">The widget.</param>
    /// <param name="style">The style the appearance is drawn in.</param>
    /// <returns>The appearance, or <see langword="null"/> for a kind this writer cannot draw.</returns>
    /// <remarks>
    /// A form in the wild often states no appearance at all and relies on the viewer to build one —
    /// which is what <c>/NeedAppearances</c> asks for. Flattening such a form has to draw the value,
    /// because there is no stream to copy, so the appearance is generated here before the field is
    /// taken off the page.
    /// </remarks>
    private Flattenable? Generate(FormWidgetEntry widget, PdfStandardTextStyle style)
    {
        var entry = fields.FirstOrDefault(field => field.ObjectNumber == widget.FieldNumber);
        var dictionary = reader.ResolveDictionary(new PdfReference(widget.FieldNumber, 0));

        if (entry is null || dictionary is null || entry.FieldType is not ("Tx" or "Btn" or "Ch"))
        {
            return null;
        }

        var value = reader.Resolve(dictionary.Get("V"));
        var shape = ShapeOf(entry, dictionary, value is PdfString or PdfName ? value : null);
        var number = WriteAppearance(shape, style, shape.IsChecked);
        var appearance = new Flattenable
        {
            Rectangle = widget.Rectangle ?? shape.Rectangle,
            Box = FieldAppearance.BoxOf(shape),
            StreamNumber = number,
        };

        appearances[widget.ObjectNumber] = appearance;
        return appearance;
    }

    /// <summary>Describes the appearance of a widget, reserving the stream in the result.</summary>
    /// <param name="rectangle">The rectangle the widget occupies.</param>
    /// <param name="streamNumber">The object number of the appearance in the source.</param>
    /// <returns>The appearance to draw.</returns>
    private Flattenable Of(PdfRectangle rectangle, long streamNumber)
    {
        var dictionary = reader.ResolveDictionary(new PdfReference(streamNumber, 0));

        return new Flattenable
        {
            Rectangle = rectangle,
            Box = ReadRectangle(dictionary?.Get("BBox")) ?? new PdfRectangle(0, 0, rectangle.Width, rectangle.Height),
            StreamNumber = copier.Reserve(streamNumber),
        };
    }

}
