using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Signatures;

/// <summary>Keeps a new signature field from taking the name of a field the document already has.</summary>
internal static class SignatureFieldNames
{
    /// <summary>Refuses a field name that is already in use.</summary>
    /// <param name="reader">The opened source document.</param>
    /// <param name="catalog">The catalog of the source document.</param>
    /// <param name="options">The signature that names the field.</param>
    /// <exception cref="ArgumentException">A field of the document has the name.</exception>
    public static void EnsureFree(PdfFileReader reader, PdfDictionary catalog, PdfSignatureOptions options)
    {
        var form = reader.ResolveDictionary(catalog.Get("AcroForm"));

        if (form is not null && IsTaken(reader, reader.ResolveArray(form.Get("Fields")), options.FieldName))
        {
            throw new ArgumentException(
                $"The document '{reader.SourceName}' already has a field named '{options.FieldName}'; a signature needs a name of its own.",
                nameof(options));
        }
    }

    /// <summary>Looks for a name among some fields and the fields below them.</summary>
    /// <param name="reader">The opened source document.</param>
    /// <param name="fields">The fields of one level.</param>
    /// <param name="name">The name to look for, relative to that level.</param>
    /// <returns><see langword="true"/> when a field has the name.</returns>
    /// <remarks>
    /// A level is entered only when its own name begins the name looked for, and what is left gets shorter
    /// each time. The walk is therefore no deeper than the name, however deep or circular the form is.
    /// </remarks>
    private static bool IsTaken(PdfFileReader reader, PdfArray? fields, string name)
    {
        foreach (var item in fields?.Items ?? [])
        {
            if (reader.ResolveDictionary(item) is not { } field || field.GetText("T") is not { Length: > 0 } partial)
            {
                continue;
            }

            if (string.Equals(partial, name, StringComparison.Ordinal))
            {
                return true;
            }

            if (name.StartsWith($"{partial}.", StringComparison.Ordinal)
                && IsTaken(reader, reader.ResolveArray(field.Get("Kids")), name[(partial.Length + 1)..]))
            {
                return true;
            }
        }

        return false;
    }
}
