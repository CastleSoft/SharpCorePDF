namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A placed heading's outline/bookmark hint.</summary>
/// <param name="Title">The outline title: the heading's <see cref="PdfReportHeading.OutlineTitle"/> or its text.</param>
/// <param name="Level">The heading level from 1 to 6.</param>
/// <param name="PageNumber">The one-based physical report page the heading was placed on.</param>
/// <param name="X">The x coordinate of the heading's left edge, in points from the left of the page.</param>
/// <param name="Y">The y coordinate of the heading's top edge, in points from the top of the page.</param>
public readonly record struct PdfReportOutlineHint(
    string Title,
    int Level,
    int PageNumber,
    double X,
    double Y);
