namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>Registers a face as a page resource without writing a content operation.</summary>
/// <param name="Typeface">The face.</param>
internal sealed record FontResourceOperation(PdfTypeface Typeface) : IPageOperation;

/// <summary>Registers an image as a page resource without writing a content operation.</summary>
/// <param name="Image">The prepared image.</param>
internal sealed record ImageResourceOperation(IEmbeddedImage Image) : IPageOperation;
