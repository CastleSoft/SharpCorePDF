namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>Horizontal alignment of report blocks such as images and boxes.</summary>
public enum PdfReportHorizontalAlignment
{
    /// <summary>Aligned to the left edge.</summary>
    Left = 0,

    /// <summary>Centred between the edges.</summary>
    Center = 1,

    /// <summary>Aligned to the right edge.</summary>
    Right = 2,
}

/// <summary>Vertical alignment of report blocks and cell content.</summary>
public enum PdfReportVerticalAlignment
{
    /// <summary>Aligned to the top edge.</summary>
    Top = 0,

    /// <summary>Centred between the top and bottom edges.</summary>
    Center = 1,

    /// <summary>Aligned to the bottom edge.</summary>
    Bottom = 2,
}
