using System.Globalization;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Annotations;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Forms;

/// <summary>
/// Reads the AcroForm of the source document and writes the form of the result: the fields the plan
/// fills, the ones it creates, the ones a reset puts back to their default, and the ones a flatten
/// draws into the page.
/// </summary>
/// <remarks>
/// <para>
/// A field the document already carries is filled where it stands: its body and the bodies of its
/// widgets are rewritten as they are copied, so every reference the document had — the page's
/// <c>/Annots</c>, the parent's <c>/Kids</c>, the catalog's <c>/Fields</c> — keeps pointing at the same
/// object. That is what "filled in place" means: the geometry, the ancestors and the widgets survive,
/// and only the value and the appearance change.
/// </para>
/// <para>
/// A name the document does not carry becomes a new field, with the appearance this class generates,
/// and a name that would sit inside an existing one — <c>a.b</c> beside an existing <c>a</c>, or the
/// other way round — is refused, because a document cannot have two field trees under one name.
/// </para>
/// </remarks>
internal sealed partial class AcroFormWriter
{
    /// <summary>The depth to which the field tree of the source is followed.</summary>
    private const int MaxDepth = 32;

    private readonly PdfFileReader reader;
    private readonly PdfObjectCopier copier;
    private readonly PdfWriter writer;
    private readonly List<FormFieldEntry> fields = [];
    private readonly List<long> roots = [];
    private readonly HashSet<string> names = new(StringComparer.Ordinal);
    private readonly Dictionary<long, long> parentOf = [];
    private readonly Dictionary<long, Action<PdfDictionary>> rewrites = [];
    private readonly Dictionary<long, Flattenable> appearances = [];
    private readonly Dictionary<StandardFont, int> fontObjects = [];
    private readonly Dictionary<StandardFont, string> fontNames = [];
    private readonly List<(long Root, long Leaf)> created = [];
    private readonly HashSet<long> removed = [];

    /// <summary>Initializes a new instance of the <see cref="AcroFormWriter"/> class.</summary>
    /// <param name="reader">The document being edited.</param>
    /// <param name="copier">The copier that writes that document's objects into the result.</param>
    /// <param name="writer">The writer of the result.</param>
    /// <exception cref="ArgumentNullException">One of the arguments is <see langword="null"/>.</exception>
    public AcroFormWriter(PdfFileReader reader, PdfObjectCopier copier, PdfWriter writer)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(copier);
        ArgumentNullException.ThrowIfNull(writer);

        this.reader = reader;
        this.copier = copier;
        this.writer = writer;

        var form = reader.ResolveDictionary(reader.Catalog?.Get("AcroForm"));
        HasXfa = reader.Resolve(form?.Get("XFA")) is not null;

        if (reader.ResolveArray(form?.Get("Fields")) is not { } declared)
        {
            return;
        }

        foreach (var root in declared.Items)
        {
            if (root is PdfReference reference)
            {
                roots.Add(reference.ObjectNumber);
            }

            Walk(root, parentName: null, inheritedType: null, inheritedFlags: 0, parentNumber: 0, depth: 0);
        }
    }

    /// <summary>Gets a value indicating whether the source carries an XFA packet beside its fields.</summary>
    public bool HasXfa { get; }

    /// <summary>Gets the fields a fill or a reset can address, in the order the form states them.</summary>
    public IReadOnlyList<FormFieldEntry> Fields => fields;

    /// <summary>Finds the field a name states.</summary>
    /// <param name="name">The fully-qualified name.</param>
    /// <returns>The field, or <see langword="null"/> for a name the document does not carry.</returns>
    public FormFieldEntry? Find(string name) =>
        fields.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.Ordinal));

    /// <summary>States whether a name would collide with the field tree the document already has.</summary>
    /// <param name="name">The fully-qualified name of the field to create.</param>
    /// <returns>The conflicting name, or <see langword="null"/> when the tree has room for it.</returns>
    /// <remarks>
    /// A name that exists is filled rather than created, so it is not a conflict; what is refused is a
    /// name that would have to live inside an existing one, or an existing one inside it.
    /// </remarks>
    public string? ConflictOf(string name)
    {
        foreach (var existing in names)
        {
            if (!string.Equals(existing, name, StringComparison.Ordinal)
                && (existing.StartsWith($"{name}.", StringComparison.Ordinal)
                    || name.StartsWith($"{existing}.", StringComparison.Ordinal)))
            {
                return existing;
            }
        }

        return null;
    }

    /// <summary>Reads one node of the field tree.</summary>
    /// <param name="value">The value of the node.</param>
    /// <param name="parentName">The fully-qualified name of the parent, or <see langword="null"/>.</param>
    /// <param name="inheritedType">The field type the parent states, or <see langword="null"/>.</param>
    /// <param name="inheritedFlags">The field flags the parent states.</param>
    /// <param name="parentNumber">The object number of the parent field, or zero for a root.</param>
    /// <param name="depth">The depth of the node.</param>
    private void Walk(
        PdfObject? value,
        string? parentName,
        string? inheritedType,
        int inheritedFlags,
        long parentNumber,
        int depth)
    {
        if (depth > MaxDepth || reader.ResolveDictionary(value) is not { } dictionary)
        {
            return;
        }

        var number = value is PdfReference reference ? reference.ObjectNumber : 0;

        if (number != 0 && parentNumber != 0)
        {
            parentOf[number] = parentNumber;
        }

        var name = QualifiedName(parentName, dictionary.GetText("T"));
        var fieldType = dictionary.GetName("FT") ?? inheritedType;
        var flags = (int)(dictionary.GetInteger("Ff") ?? inheritedFlags);

        if (!string.IsNullOrEmpty(name))
        {
            names.Add(name);
        }

        var (widgets, fieldKids) = ReadKids(dictionary, name, fieldType, flags, number, parentNumber, depth);

        // A field that is its own widget — the usual shape for a single text box — carries the
        // rectangle itself and has no widget kids.
        if (widgets.Count == 0 && fieldKids == 0 && dictionary.ContainsKey("Rect") && number != 0)
        {
            widgets.Add(number);
        }

        // A node without a type is a group: it contributes its part of the name and nothing else.
        if (fieldType is null || fieldKids > 0 || number == 0)
        {
            return;
        }

        AddField(dictionary, name, fieldType, flags, number, widgets);
    }

    /// <summary>Joins the part of a name a node states to the name of its parent.</summary>
    /// <param name="parentName">The fully-qualified name of the parent, or <see langword="null"/>.</param>
    /// <param name="partial">The part of the name the node states.</param>
    /// <returns>The node's fully-qualified name.</returns>
    private static string? QualifiedName(string? parentName, string? partial)
    {
        if (string.IsNullOrEmpty(partial))
        {
            return parentName;
        }

        return parentName is null ? partial : string.Concat(parentName, ".", partial);
    }

    /// <summary>Reads the kids of a field node, recording widgets and descending into child fields.</summary>
    /// <param name="dictionary">The field dictionary.</param>
    /// <param name="name">The fully-qualified name of the field.</param>
    /// <param name="fieldType">The field type inherited by its children.</param>
    /// <param name="flags">The field flags inherited by its children.</param>
    /// <param name="number">The object number of the field, or zero when it is a direct object.</param>
    /// <param name="parentNumber">The object number of the parent field, or zero for a root.</param>
    /// <param name="depth">The depth of the node.</param>
    /// <returns>The widget object numbers and the number of child fields visited.</returns>
    private (List<long> Widgets, int FieldKids) ReadKids(
        PdfDictionary dictionary,
        string? name,
        string? fieldType,
        int flags,
        long number,
        long parentNumber,
        int depth)
    {
        var widgets = new List<long>();
        var fieldKids = 0;

        if (reader.ResolveArray(dictionary.Get("Kids")) is not { } kids)
        {
            return (widgets, fieldKids);
        }

        foreach (var kid in kids.Items)
        {
            var kidDictionary = reader.ResolveDictionary(kid);
            var isWidget = kidDictionary?.GetName("Subtype") == "Widget"
                && string.IsNullOrEmpty(kidDictionary.GetText("T"));

            if (isWidget)
            {
                if (kid is PdfReference widget)
                {
                    widgets.Add(widget.ObjectNumber);
                    parentOf[widget.ObjectNumber] = number;
                }

                continue;
            }

            fieldKids++;
            Walk(kid, name, fieldType, flags, number != 0 ? number : parentNumber, depth + 1);
        }

        return (widgets, fieldKids);
    }

    /// <summary>Adds one field to the fields a fill, reset or flatten can address.</summary>
    /// <param name="dictionary">The field dictionary.</param>
    /// <param name="name">The fully-qualified name of the field.</param>
    /// <param name="fieldType">The field type.</param>
    /// <param name="flags">The field flags.</param>
    /// <param name="number">The object number of the field.</param>
    /// <param name="widgets">The object numbers of the widgets of the field.</param>
    private void AddField(
        PdfDictionary dictionary,
        string? name,
        string fieldType,
        int flags,
        long number,
        List<long> widgets)
    {
        fields.Add(new FormFieldEntry
        {
            Name = name ?? string.Empty,
            FieldType = fieldType,
            Flags = flags,
            ObjectNumber = number,
            Widgets =
            [
                .. widgets.Select(widget => new FormWidgetEntry
                {
                    ObjectNumber = widget,
                    FieldNumber = number,
                    Rectangle = ReadRectangle(reader.ResolveDictionary(new PdfReference(widget, 0))?.Get("Rect")),
                }),
            ],
            HasActions = dictionary.ContainsKey("AA"),
        });
    }

    /// <summary>Fills a field the plan states, in place when the document already carries its name.</summary>
    /// <param name="index">The index of the operation, for diagnostics.</param>
    /// <param name="sourceName">The name of the document being edited.</param>
    /// <param name="field">The field to write.</param>
    /// <param name="style">The style the value is drawn in.</param>
    /// <param name="pageTargets">The object number of every page of the result, by one-based page number.</param>
    /// <returns>The object number of the widget a new field was written as, or zero for one filled in place.</returns>
    /// <exception cref="PdfEditPlanValidationException">The field is read-only, or its name would split an existing one.</exception>
    public int Fill(
        int index,
        string sourceName,
        PdfFormField field,
        PdfStandardTextStyle style,
        IReadOnlyDictionary<int, int> pageTargets)
    {
        if (Find(field.Name) is { } existing)
        {
            if (existing.FieldType == "Sig")
            {
                throw new PdfEditPlanValidationException(
                    $"operation {index}: {FieldAppearance.Describe(field)} of '{sourceName}' is a signature field, and this editor does not fill one: signing is a separate surface with its own contract.");
            }

            if (existing.IsReadOnly)
            {
                throw new PdfEditPlanValidationException(
                    $"operation {index}: {FieldAppearance.Describe(field)} is read-only in '{sourceName}', so its value cannot be written. A reset restores such a field; a fill does not change it.");
            }

            ApplyExisting(existing, field, style);
            return 0;
        }

        if (ConflictOf(field.Name) is { } conflict)
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: {FieldAppearance.Describe(field)} would sit inside the existing field '{conflict}' of '{sourceName}', and a document keeps one tree of field names.");
        }

        if (!pageTargets.TryGetValue(field.PageNumber, out var pageTarget))
        {
            throw new PdfEditPlanValidationException(
                $"operation {index}: {FieldAppearance.Describe(field)} names page {field.PageNumber}, which '{sourceName}' does not have.");
        }

        return Create(field, style, pageTarget);
    }

    /// <summary>Puts every field of the document back to the value it states as its default.</summary>
    /// <param name="style">The style the restored values are drawn in.</param>
    public void Reset(PdfStandardTextStyle style)
    {
        foreach (var entry in fields)
        {
            var dictionary = reader.ResolveDictionary(new PdfReference(entry.ObjectNumber, 0));
            var declared = reader.Resolve(dictionary?.Get("DV"));

            // A field with no default is emptied, which is what a viewer's own reset button does.
            var value = declared is PdfString or PdfName ? declared : null;
            ApplyExisting(entry, ShapeOf(entry, dictionary, value), style, value);
        }
    }

    /// <summary>Rewrites the body of an object of the source as it is copied.</summary>
    /// <param name="objectNumber">The object number in the source.</param>
    /// <param name="rewrite">The rewrite to apply to the copied body.</param>
    private void Rewrite(long objectNumber, Action<PdfDictionary> rewrite)
    {
        if (rewrites.TryGetValue(objectNumber, out var existing))
        {
            rewrites[objectNumber] = existing + rewrite;
            return;
        }

        rewrites[objectNumber] = rewrite;
        copier.Override(objectNumber, body =>
        {
            if (body is PdfDictionary dictionary && rewrites.TryGetValue(objectNumber, out var apply))
            {
                apply(dictionary);
            }

            return body;
        });
    }

    /// <summary>Writes the value and the appearances of a field the document already carries.</summary>
    /// <param name="entry">The field.</param>
    /// <param name="field">The field as the caller stated it, which supplies the kind and the value.</param>
    /// <param name="style">The style the value is drawn in.</param>
    /// <param name="stored">The value to store, or <see langword="null"/> to use the one the field carries.</param>
    private void ApplyExisting(
        FormFieldEntry entry,
        PdfFormField field,
        PdfStandardTextStyle style,
        PdfObject? stored = null)
    {
        var value = stored ?? ValueOf(field);
        var state = StateOf(field);
        var option = OptionIndexOf(field);

        foreach (var widget in entry.Widgets)
        {
            // The rectangle the document states wins: the field is filled where it stands, so the
            // caller's rectangle describes a placement that already exists.
            var view = field with { Rectangle = widget.Rectangle ?? field.Rectangle };
            var normal = WriteNormalAppearance(view, style, widget.ObjectNumber);

            Rewrite(widget.ObjectNumber, dictionary =>
            {
                dictionary.Set("AP", new PdfDictionary().Set("N", normal));

                if (state is not null)
                {
                    dictionary.Set("AS", new PdfName(state));
                }
            });
        }

        Rewrite(entry.ObjectNumber, dictionary =>
        {
            if (value is null)
            {
                dictionary.Remove("V");
                dictionary.Remove("I");
                return;
            }

            dictionary.Set("V", value);

            if (option >= 0)
            {
                dictionary.Set("I", new PdfArray([new PdfInteger(option)]));
            }
        });
    }

    /// <summary>Reads a rectangle the document states.</summary>
    /// <param name="value">The value of the entry.</param>
    /// <returns>The rectangle, or <see langword="null"/> when the entry is not one.</returns>
    private static PdfRectangle? ReadRectangle(PdfObject? value) => value is PdfArray { Count: 4 } array
        ? new PdfRectangle(
            ReadNumber(array.Items[0]),
            ReadNumber(array.Items[1]),
            ReadNumber(array.Items[2]),
            ReadNumber(array.Items[3]))
        : null;

    /// <summary>Reads one number of a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The number, or zero when the value is not one.</returns>
    private static double ReadNumber(PdfObject? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => 0.0,
    };
}

/// <summary>One field of the form of the document being edited.</summary>
internal sealed record FormFieldEntry
{
    /// <summary>Gets the fully-qualified name of the field.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the field type as the document spells it: <c>Tx</c>, <c>Btn</c>, <c>Ch</c> or <c>Sig</c>.</summary>
    public required string FieldType { get; init; }

    /// <summary>Gets the field flags the document states.</summary>
    public int Flags { get; init; }

    /// <summary>Gets the object number of the field.</summary>
    public long ObjectNumber { get; init; }

    /// <summary>Gets the widgets that display the field.</summary>
    public IReadOnlyList<FormWidgetEntry> Widgets { get; init; } = [];

    /// <summary>Gets a value indicating whether the field carries an action of its own.</summary>
    public bool HasActions { get; init; }

    /// <summary>Gets a value indicating whether the document states the field as read-only.</summary>
    public bool IsReadOnly => (Flags & 1) != 0;
}

/// <summary>One occurrence of a field, as the document states it.</summary>
internal sealed record FormWidgetEntry
{
    /// <summary>Gets the object number of the widget.</summary>
    public long ObjectNumber { get; init; }

    /// <summary>Gets the object number of the field the widget displays.</summary>
    public long FieldNumber { get; init; }

    /// <summary>Gets the rectangle the widget occupies, or <see langword="null"/> when it states none.</summary>
    public PdfRectangle? Rectangle { get; init; }
}

/// <summary>The appearance a flattened page draws where a widget stood.</summary>
internal sealed record Flattenable
{
    /// <summary>Gets the rectangle the widget occupies in page space.</summary>
    public required PdfRectangle Rectangle { get; init; }

    /// <summary>Gets the box the appearance is drawn in, which the rectangle is mapped onto.</summary>
    public required PdfRectangle Box { get; init; }

    /// <summary>Gets the object number of the appearance stream in the result.</summary>
    public int StreamNumber { get; init; }
}


