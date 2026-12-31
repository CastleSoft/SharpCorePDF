namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>The table flow of the report planner.</summary>
internal sealed partial class PdfReportPlanner
{
    /// <summary>Plans one table, dispatching legacy text tables to the unchanged 1.13.0 path.</summary>
    /// <param name="element">The table element.</param>
    private ValueTask PlanTableAsync(PdfReportTableElement element) =>
        RequiresVisualTable(element.Table, element.Options)
            ? PlanVisualTableAsync(element)
            : PlanLegacyTableAsync(element);

    private static bool RequiresVisualTable(PdfReportTable table, PdfReportTableOptions options)
    {
        if (table.IsRichTable)
        {
            return true;
        }

        if (options.TableStyle is not null
            || options.FooterStyle is not null
            || options.RepeatFooter
            || options.BorderSpacing != 0d
            || options.MinRowHeight != 0d
            || options.BorderCollapse != PdfReportBorderCollapse.Collapse)
        {
            return true;
        }

        foreach (var column in table.Columns)
        {
            if (column.WidthMode != PdfReportColumnWidthMode.Weighted
                || column.FixedWidth is not null
                || column.MinWidth is not null
                || column.MaxWidth is not null
                || column.VerticalAlignment != PdfReportVerticalAlignment.Top
                || column.Style is not null)
            {
                return true;
            }
        }

        return false;
    }
}