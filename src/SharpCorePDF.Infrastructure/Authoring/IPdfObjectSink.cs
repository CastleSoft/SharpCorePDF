using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// The object-writing surface the authored document builders share: a <see cref="PdfWriter"/> for the
/// in-memory builder and the bounded forward-only writer for streaming.
/// </summary>
internal interface IPdfObjectSink
{
    /// <summary>Reserves the next object number.</summary>
    /// <returns>The reserved object number.</returns>
    int AllocateObject();

    /// <summary>Writes an indirect object.</summary>
    /// <param name="objectNumber">The object number.</param>
    /// <param name="body">The body of the object.</param>
    void WriteObject(int objectNumber, PdfObject body);
}
