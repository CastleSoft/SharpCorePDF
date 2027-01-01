using SharpCorePDF.Domain.Exceptions;

namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>One heading discovered in the report flow, with its deterministic anchor key.</summary>
/// <param name="Anchor">The explicit or generated anchor key.</param>
/// <param name="Title">The plain heading title.</param>
/// <param name="Level">The one-based heading level.</param>
/// <param name="IncludeInTableOfContents">Whether an automatic table of contents includes the heading.</param>
internal sealed record PdfReportHeadingInfo(string Anchor, string Title, int Level, bool IncludeInTableOfContents);

/// <summary>The validated flow facts of a report: anchors, headings, quotas and pass requirements.</summary>
/// <param name="headings">The headings in flow order.</param>
/// <param name="anchorNames">Every anchor name the report defines.</param>
/// <param name="referencedAnchors">Every anchor an inline link or table of contents refers to.</param>
/// <param name="hasTableOfContents">Whether the report contains a table of contents block.</param>
internal sealed class PdfReportPlanScan(
    IReadOnlyList<PdfReportHeadingInfo> headings,
    IReadOnlySet<string> anchorNames,
    IReadOnlySet<string> referencedAnchors,
    bool hasTableOfContents)
{
    public IReadOnlyList<PdfReportHeadingInfo> Headings { get; } = headings;

    public IReadOnlySet<string> AnchorNames { get; } = anchorNames;

    public IReadOnlySet<string> ReferencedAnchors { get; } = referencedAnchors;

    public bool HasTableOfContents { get; } = hasTableOfContents;

    public bool RequiresAnchorResolution => HasTableOfContents || ReferencedAnchors.Count > 0;
}

/// <summary>Scans and validates report flow elements before any page or destination is touched.</summary>
internal static class PdfReportFlowAnalysis
{
    public static PdfReportPlanScan Scan(IReadOnlyList<IPdfReportElement> elements, PdfReportLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(options);
        ValidateLimits(options);

        var state = new ScanState(options);
        state.Walk(elements, insideColumns: false, atTopLevel: true);
        state.ValidateTableOfContents();
        state.ValidateReferencedAnchors();
        return state.ToScan();
    }

    public static void ValidateLimits(PdfReportLayoutOptions options)
    {
        ValidatePositive(options.MaxNestingDepth, nameof(options.MaxNestingDepth), "MaxNestingDepth");
        ValidatePositive(options.MaxListItems, nameof(options.MaxListItems), "MaxListItems");
        ValidatePositive(options.MaxFootnotes, nameof(options.MaxFootnotes), "MaxFootnotes");
        ValidatePositive(options.MaxFootnotesPerPage, nameof(options.MaxFootnotesPerPage), "MaxFootnotesPerPage");
        ValidatePositive(options.MaxTocEntries, nameof(options.MaxTocEntries), "MaxTocEntries");
        ValidatePositive(options.MaxColumns, nameof(options.MaxColumns), "MaxColumns");
    }

    private static void ValidatePositive(int value, string name, string label)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(name, value, $"{label} must be greater than zero.");
        }
    }

    private sealed class ScanState(PdfReportLayoutOptions options)
    {
        private readonly List<PdfReportHeadingInfo> headings = [];
        private readonly HashSet<string> anchors = new(StringComparer.Ordinal);
        private readonly HashSet<string> referencedAnchors = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PdfReportHeadingInfo> headingsByAnchor = new(StringComparer.Ordinal);
        private readonly List<PdfReportTableOfContentsOptions> tocBlocks = [];
        private int autoHeadingOrdinal;
        private int totalListItems;
        private int totalFootnotes;
        private bool hasToc;

        public PdfReportPlanScan ToScan() => new(
            headings.AsReadOnly(),
            anchors,
            referencedAnchors,
            hasToc);

        public void Walk(IReadOnlyList<IPdfReportElement> elements, bool insideColumns, bool atTopLevel)
        {
            foreach (var element in elements)
            {
                switch (element)
                {
                    case PdfReportParagraphElement:
                    case PdfReportTableElement:
                        break;

                    case PdfReportRichParagraphElement rich:
                        ScanInlines(rich.Inlines, insideColumns);
                        break;

                    case PdfReportHeadingElement heading:
                        ScanHeading(heading, insideColumns);
                        break;

                    case PdfReportAnchorElement anchor:
                        AddAnchor(anchor.Name);
                        break;

                    case PdfReportListElement list:
                        ScanList(list, insideColumns);
                        break;

                    case PdfReportColumnsElement columns:
                        if (!atTopLevel)
                        {
                            throw new InvalidOperationException("Nested column sections are not supported.");
                        }

                        ScanColumns(columns.Columns);
                        break;

                    case PdfReportCalloutElement callout:
                        ScanInlines(callout.Body, insideColumns);
                        ValidateTitleStyle(callout.Title, callout.Style, callout.Body);
                        break;

                    case PdfReportBlockQuoteElement quote:
                        ScanInlines(quote.Body, insideColumns);
                        break;

                    case PdfReportFigureElement figure:
                        if (figure.Options.Anchor is { } figureAnchor)
                        {
                            AddAnchor(figureAnchor);
                        }

                        break;

                    case PdfReportSummaryPanelElement:
                        break;

                    case PdfReportRuleElement:
                        break;

                    case PdfReportTableOfContentsElement toc:
                        ScanTableOfContents(toc.Options);
                        break;

                    case PdfReportBlockElement:
                    case PdfReportSectionElement:
                    case PdfReportPageBreakElement:
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"The report element type '{element.GetType().Name}' is not one the flow analyzer knows.");
                }
            }
        }

        private void ScanColumns(PdfReportColumns columns)
        {
            if (columns.ColumnCount > options.MaxColumns)
            {
                throw PdfLimitInfo.Attach(
                    new InvalidOperationException(
                        $"The column section has {columns.ColumnCount} column(s), more than the MaxColumns limit of {options.MaxColumns}."),
                    new PdfLimitInfo
                    {
                        LimitName = PdfLimitNames.MaxColumns,
                        Stage = PdfLimitStages.ReportScan,
                        Operation = "scan column section",
                        ActualValue = columns.ColumnCount,
                        ConfiguredLimit = options.MaxColumns,
                        Unit = "columns",
                        Remedy = "Raise PdfReportLayoutOptions.MaxColumns or split the columns into several sections.",
                    });
            }

            var contentWidth = options.PageSize.WidthPoints - options.Margins.Left - options.Margins.Right;
            var innerWidth = (contentWidth - (columns.Gap * (columns.ColumnCount - 1))) / columns.ColumnCount;

            if (!double.IsFinite(innerWidth) || innerWidth <= 0d)
            {
                throw new InvalidOperationException(
                    $"The {columns.ColumnCount} column(s) and {columns.Gap:0.###} point gap leave no positive column width in the {contentWidth:0.###} point content area.");
            }

            Walk(columns.Elements, insideColumns: true, atTopLevel: false);
        }

        private void ScanHeading(PdfReportHeadingElement heading, bool insideColumns)
        {
            _ = insideColumns;
            var anchor = heading.Anchor ?? $"heading-{++autoHeadingOrdinal}";
            AddAnchor(anchor);
            var info = new PdfReportHeadingInfo(anchor, heading.Title, heading.Level, heading.IncludeInTableOfContents);
            headings.Add(info);
            headingsByAnchor[anchor] = info;
            ScanInlines(heading.Inlines, insideColumns);
        }

        private void ScanList(PdfReportListElement list, bool insideColumns)
        {
            var stack = new Stack<(PdfReportListItem Item, int Depth)>();

            for (var index = list.Items.Count - 1; index >= 0; index--)
            {
                stack.Push((list.Items[index], 1));
            }

            while (stack.Count > 0)
            {
                var (item, depth) = stack.Pop();

                if (depth > options.MaxNestingDepth)
                {
                    throw PdfLimitInfo.Attach(
                        new InvalidOperationException(
                            $"The list is nested deeper than the MaxNestingDepth limit of {options.MaxNestingDepth} level(s)."),
                        new PdfLimitInfo
                        {
                            LimitName = PdfLimitNames.MaxNestingDepth,
                            Stage = PdfLimitStages.ReportScan,
                            Operation = "scan list",
                            ActualValue = depth,
                            ConfiguredLimit = options.MaxNestingDepth,
                            Unit = "levels",
                            Remedy = "Raise PdfReportLayoutOptions.MaxNestingDepth or flatten the list.",
                        });
                }

                totalListItems++;

                if (totalListItems > options.MaxListItems)
                {
                    throw PdfLimitInfo.Attach(
                        new InvalidOperationException(
                            $"The report has more than the MaxListItems limit of {options.MaxListItems} list item(s)."),
                        new PdfLimitInfo
                        {
                            LimitName = PdfLimitNames.MaxListItems,
                            Stage = PdfLimitStages.ReportScan,
                            Operation = "scan list",
                            ActualValue = totalListItems,
                            ConfiguredLimit = options.MaxListItems,
                            Unit = "items",
                            Remedy = "Raise PdfReportLayoutOptions.MaxListItems or split the list.",
                        });
                }

                ScanInlines(item.Inlines, insideColumns);

                for (var index = item.Children.Count - 1; index >= 0; index--)
                {
                    stack.Push((item.Children[index], depth + 1));
                }
            }
        }

        private void ScanTableOfContents(PdfReportTableOfContentsOptions tocOptions)
        {
            hasToc = true;
            tocBlocks.Add(tocOptions);
            var entries = tocOptions.Entries;

            if (entries is not null)
            {
                if (entries.Count > options.MaxTocEntries)
                {
                    throw PdfLimitInfo.Attach(
                        new InvalidOperationException(
                            $"The table of contents has {entries.Count} entries, more than the MaxTocEntries limit of {options.MaxTocEntries}."),
                        new PdfLimitInfo
                        {
                            LimitName = PdfLimitNames.MaxTocEntries,
                            Stage = PdfLimitStages.ReportScan,
                            Operation = "scan table of contents",
                            ActualValue = entries.Count,
                            ConfiguredLimit = options.MaxTocEntries,
                            Unit = "entries",
                            Remedy = "Raise PdfReportLayoutOptions.MaxTocEntries or reduce the table of contents.",
                        });
                }

                foreach (var entry in entries)
                {
                    referencedAnchors.Add(entry.Anchor);
                }
            }
        }

        private void ScanInlines(IReadOnlyList<PdfReportInline> inlines, bool insideColumns)
        {
            foreach (var inline in inlines)
            {
                switch (inline.Kind)
                {
                    case PdfReportInlineKind.Text:
                    case PdfReportInlineKind.Image:
                        if (inline.Anchor is { } anchor)
                        {
                            referencedAnchors.Add(anchor);
                        }

                        break;

                    case PdfReportInlineKind.Footnote:
                        if (insideColumns)
                        {
                            throw new InvalidOperationException(
                                "Footnote references are not supported inside a column section; place the footnote in top-level flow content instead.");
                        }

                        totalFootnotes++;

                        if (totalFootnotes > options.MaxFootnotes)
                        {
                            throw PdfLimitInfo.Attach(
                                new InvalidOperationException(
                                    $"The report has more than the MaxFootnotes limit of {options.MaxFootnotes} footnote reference(s)."),
                                new PdfLimitInfo
                                {
                                    LimitName = PdfLimitNames.MaxFootnotes,
                                    Stage = PdfLimitStages.ReportScan,
                                    Operation = "scan footnotes",
                                    ActualValue = totalFootnotes,
                                    ConfiguredLimit = options.MaxFootnotes,
                                    Unit = "footnotes",
                                    Remedy = "Raise PdfReportLayoutOptions.MaxFootnotes or reduce the footnote references.",
                                });
                        }

                        break;
                }
            }
        }

        private void AddAnchor(string name)
        {
            if (!anchors.Add(name))
            {
                throw new ArgumentException($"The report defines the anchor '{name}' more than once.");
            }
        }

        private static void ValidateTitleStyle(string? title, PdfReportBlockStyle style, IReadOnlyList<PdfReportInline> body)
        {
            if (title is null || style.TitleStyle is not null)
            {
                return;
            }

            if (!body.Any(inline => inline.Style is not null))
            {
                throw new ArgumentException(
                    $"The callout title '{title}' needs PdfReportBlockStyle.TitleStyle because its body has no text style to inherit.");
            }
        }

        public void ValidateReferencedAnchors()
        {
            var missingAnchor = referencedAnchors.FirstOrDefault(anchor => !anchors.Contains(anchor));

            if (missingAnchor is not null)
            {
                throw new InvalidOperationException(
                    $"The report links to the anchor '{missingAnchor}', which no heading, figure or anchor block defines.");
            }
        }

        public void ValidateTableOfContents()
        {
            foreach (var toc in tocBlocks)
            {
                if (toc.Entries is { } entries)
                {
                    var untitled = entries.FirstOrDefault(entry => entry.Title is null && !headingsByAnchor.ContainsKey(entry.Anchor));

                    if (untitled is not null)
                    {
                        throw new InvalidOperationException(
                            $"The table of contents entry for anchor '{untitled.Anchor}' needs a title because the anchor is not a heading.");
                    }
                }
                else
                {
                    var count = headings.Count(heading => heading.IncludeInTableOfContents && heading.Level <= toc.MaxLevel);

                    if (count > options.MaxTocEntries)
                    {
                        throw PdfLimitInfo.Attach(
                            new InvalidOperationException(
                                $"The automatic table of contents expands to {count} entries, more than the MaxTocEntries limit of {options.MaxTocEntries}."),
                            new PdfLimitInfo
                            {
                                LimitName = PdfLimitNames.MaxTocEntries,
                                Stage = PdfLimitStages.ReportScan,
                                Operation = "scan table of contents",
                                ActualValue = count,
                                ConfiguredLimit = options.MaxTocEntries,
                                Unit = "entries",
                                Remedy = "Raise PdfReportLayoutOptions.MaxTocEntries or reduce the headings included in the table of contents.",
                            });
                    }
                }
            }
        }
    }
}
