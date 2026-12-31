namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The line style of one edge of a report border.</summary>
public enum PdfReportBorderStyle
{
    /// <summary>The edge is not painted.</summary>
    None = 0,

    /// <summary>The edge is a solid line.</summary>
    Solid = 1,

    /// <summary>The edge is dashed with a three-to-two pattern scaled by the border width.</summary>
    Dashed = 2,

    /// <summary>The edge is dotted with a one-to-two pattern scaled by the border width.</summary>
    Dotted = 3,
}

/// <summary>One edge of a box or cell that may be painted.</summary>
public enum PdfReportBorderEdge
{
    /// <summary>The top edge.</summary>
    Top = 0,

    /// <summary>The right edge.</summary>
    Right = 1,

    /// <summary>The bottom edge.</summary>
    Bottom = 2,

    /// <summary>The left edge.</summary>
    Left = 3,
}
