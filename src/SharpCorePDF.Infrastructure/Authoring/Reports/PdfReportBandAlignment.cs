namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>How the text of a report header or footer band is aligned within the content width.</summary>
public enum PdfReportBandAlignment
{
    /// <summary>The text starts at the left edge of the band.</summary>
    Left = 0,

    /// <summary>The text is centred between the edges of the band.</summary>
    Center = 1,

    /// <summary>The text ends at the right edge of the band.</summary>
    Right = 2,
}
