using System.Globalization;
using System.Security.Cryptography;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Bounded-memory acceptance tests for mixed rich flow streaming.</summary>
public sealed partial class PdfReportFlowTests
{
    private const long MixedFlowAllocationBudget = 10L * 1024 * 1024;

    private static PdfReportLayout MixedFlowReport(int pages)
    {
        var face = PdfTypeface.Standard(StandardFont.Helvetica);
        var bodyText = new PdfTextStyle(face, 9, leading: 11);
        var body = new PdfReportTextStyle(bodyText);
        var bold = new PdfReportTextStyle(new PdfTextStyle(PdfTypeface.Standard(StandardFont.HelveticaBold), 9, leading: 11));
        var accent = new PdfReportTextStyle(bodyText, new PdfColor(40, 90, 150), underline: true);
        var heading = new PdfTextStyle(face, 10, leading: 13);
        var marker = new PdfReportTextStyle(new PdfTextStyle(face, 9, leading: 11));
        var image = SampleImage(24, 12);
        var childOptions = new PdfReportListOptions(PdfReportListKind.Bullet, bulletGlyph: "-", markerStyle: marker, indentPerLevel: 14, markerGap: 3);
        var layout = new PdfReportLayout(Page(
            width: 360,
            height: 230,
            margin: 16,
            header: PdfReportBand.Text("Mixed rich flow report", Style(8, 10, face), PdfReportBandAlignment.Left),
            footer: PdfReportBand.Text("Page {page} of {pages}", Style(8, 10, face), PdfReportBandAlignment.Right),
            maxFootnotes: pages));

        for (var index = 1; index <= pages; index++)
        {
            var page = index;
            layout
                .AddHeading(
                    string.Create(CultureInfo.InvariantCulture, $"Group {page}"),
                    heading,
                    level: 1,
                    options: new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether))
                .AddRichParagraph(
                    [
                        PdfReportInline.Text(string.Create(CultureInfo.InvariantCulture, $"Group {page} "), body),
                        PdfReportInline.Text("rich", bold),
                        PdfReportInline.Text(" runs", body),
                        PdfReportInline.LineBreak,
                        PdfReportInline.Text("Line two wraps mixed styles with a link", body),
                        PdfReportInline.Text(" anchor", accent),
                        PdfReportInline.LineBreak,
                        PdfReportInline.Image(image, 24, 12, altText: "badge"),
                        PdfReportInline.Text(" inline image line", body),
                        PdfReportInline.LineBreak,
                        PdfReportInline.Text("Final line with a footnote", body),
                        PdfReportInline.Footnote(
                            string.Create(CultureInfo.InvariantCulture, $"Footnote body for group {page}."),
                            new PdfReportTextStyle(new PdfTextStyle(face, 8, leading: 10))),
                    ],
                    new PdfReportParagraphOptions(breakPolicy: PdfReportParagraphBreakPolicy.KeepTogether))
                .AddList(
                    [
                        new PdfReportListItem(
                            [PdfReportInline.Text(string.Create(CultureInfo.InvariantCulture, $"Ordered item {page}"), body)],
                            children: [PdfReportListItem.Text("Child item", body)],
                            childOptions: childOptions),
                        PdfReportListItem.Text("Second item", body),
                    ],
                    new PdfReportListOptions(PdfReportListKind.Numeric, markerStyle: marker, indentPerLevel: 14, markerGap: 3))
                .AddRichCallout(
                    "Note",
                    [PdfReportInline.Text(string.Create(CultureInfo.InvariantCulture, $"Callout for group {page}."), body)],
                    new PdfReportBlockStyle
                    {
                        Background = PdfReportBlockStyle.Callout.Background,
                        AccentBar = PdfReportBlockStyle.Callout.AccentBar,
                        Padding = PdfReportThickness.Symmetric(8d, 4d),
                        SpaceAfter = 4d,
                    });
        }

        return layout;
    }

    [Fact]
    public async Task Thousand_page_mixed_flow_report_streams_with_bounded_allocation_and_reads_back()
    {
        const int Pages = 1_000;
        var options = StreamingOptions(compression: PdfContentCompression.Flate);
        await MixedFlowReport(20).RenderAsync(Stream.Null, options, Token);

        var layout = MixedFlowReport(Pages);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        await layout.RenderAsync(Stream.Null, options, Token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(
            allocated <= MixedFlowAllocationBudget,
            $"the {Pages}-page mixed flow report allocated {allocated} bytes, above the {MixedFlowAllocationBudget}-byte handler budget.");

        var first = await RenderStreamAsync(layout, options);
        var second = await RenderStreamAsync(layout, options);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(first)), Convert.ToHexString(SHA256.HashData(second)));

        var info = await InspectAsync(first);
        Assert.Equal(Pages, info.PageCount);
        var firstPage = await PageTextAsync(first, 1);
        var middlePage = await PageTextAsync(first, 500);
        var lastPage = await PageTextAsync(first, Pages);
        Assert.Contains("Group 1", firstPage);
        Assert.Contains("Footnote body for group 1.", firstPage);
        Assert.Contains("Page 1 of 1000", firstPage);
        Assert.Contains("Group 500", middlePage);
        Assert.Contains("Footnote body for group 500.", middlePage);
        Assert.Contains("Page 500 of 1000", middlePage);
        Assert.Contains("Group 1000", lastPage);
        Assert.Contains("Footnote body for group 1000.", lastPage);
        Assert.Contains("Page 1000 of 1000", lastPage);
    }

    [Fact]
    public async Task Two_thousand_page_mixed_flow_report_scales_linearly_within_budget()
    {
        const int Pages = 2_000;
        var options = StreamingOptions(compression: PdfContentCompression.Flate);
        await MixedFlowReport(20).RenderAsync(Stream.Null, options, Token);

        var layout = MixedFlowReport(Pages);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        await layout.RenderAsync(Stream.Null, options, Token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(
            allocated <= MixedFlowAllocationBudget * 2,
            $"the {Pages}-page mixed flow report allocated {allocated} bytes, above the {MixedFlowAllocationBudget * 2}-byte handler budget.");

        var first = await RenderStreamAsync(layout, options);
        var second = await RenderStreamAsync(layout, options);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(first)), Convert.ToHexString(SHA256.HashData(second)));

        var info = await InspectAsync(first);
        Assert.Equal(Pages, info.PageCount);
        var firstPage = await PageTextAsync(first, 1);
        var middlePage = await PageTextAsync(first, 1_000);
        var lastPage = await PageTextAsync(first, Pages);
        Assert.Contains("Group 1", firstPage);
        Assert.Contains("Footnote body for group 1.", firstPage);
        Assert.Contains("Page 1 of 2000", firstPage);
        Assert.Contains("Group 1000", middlePage);
        Assert.Contains("Footnote body for group 1000.", middlePage);
        Assert.Contains("Page 1000 of 2000", middlePage);
        Assert.Contains("Group 2000", lastPage);
        Assert.Contains("Footnote body for group 2000.", lastPage);
        Assert.Contains("Page 2000 of 2000", lastPage);
    }
}
