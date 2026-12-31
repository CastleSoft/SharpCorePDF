using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;

namespace SharpCorePDF.Tests;

/// <summary>Quota, validation and resource-reuse tests of streaming report rendering.</summary>
public sealed partial class PdfReportStreamingTests
{
    /// <summary>The layout's MaxPages limit fails in the counting pass before the destination is touched.</summary>
    [Fact]
    public async Task Layout_MaxPages_fails_during_counting_before_touching_the_destination()
    {
        var layout = StatementLayout(maxPages: 2);
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(), Token));

        Assert.Contains("MaxPages", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>The writer's MaxPages limit is applied to the counting pass before any byte is written.</summary>
    [Fact]
    public async Task Writer_MaxPages_fails_during_counting_before_touching_the_destination()
    {
        var layout = StatementLayout();
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(maxPages: 2), Token));

        Assert.Contains("MaxPages", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>Single-pass respects MaxPages while emitting and leaves only discardable partial output.</summary>
    [Fact]
    public async Task Single_pass_MaxPages_fails_during_emission_with_partial_output_to_discard()
    {
        var layout = StatementLayout(footer: "{page}", maxPages: 2);
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(mode: PdfReportStreamingMode.SinglePass), Token));

        Assert.Contains("MaxPages", error.Message);
        var partial = destination.ToArray();
        Assert.NotEmpty(partial);
        Assert.DoesNotContain("%%EOF", Encoding.Latin1.GetString(partial), StringComparison.Ordinal);
    }

    /// <summary>The work quota fails the counting pass deterministically before touching the destination.</summary>
    [Fact]
    public async Task MaxWork_fails_during_counting_before_touching_the_destination()
    {
        var layout = StatementLayout();
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(maxWork: 5), Token));

        Assert.Contains("MaxWork", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>The plan-state byte quota refuses a large table layout before touching the destination.</summary>
    [Fact]
    public async Task MaxPlanBytes_fails_when_table_plan_state_exceeds_the_limit()
    {
        var table = new PdfReportTable(
            [new PdfReportTableColumn(new string('H', 400), 1)],
            [new string?[] { new string('C', 400) }]);
        var layout = new PdfReportLayout(Page(width: 400, height: 200, margin: 10));
        layout.AddTable(table, new PdfReportTableOptions(Style(8, 9), Style(8, 9), cellPadding: 2));
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(maxPlanBytes: 1_024), Token));

        Assert.Contains("MaxPlanBytes", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>A page whose uncompressed content stream passes MaxPageContentBytes is refused.</summary>
    [Fact]
    public async Task MaxPageContentBytes_fails_for_an_oversized_page()
    {
        var layout = new PdfReportLayout(Page(width: 400, height: 200, margin: 10));
        layout.AddParagraph(new string('A', 2_000), Style(10, 10));
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(maxPageContentBytes: 1_024), Token));

        Assert.Contains("MaxPageContentBytes", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>The resource quota refuses a second distinct font during emission.</summary>
    [Fact]
    public async Task MaxResources_refuses_a_second_distinct_font()
    {
        var layout = new PdfReportLayout(Page(
            width: 300,
            height: 160,
            margin: 10,
            header: PdfReportBand.Text("Header", Style(10, 12))));
        layout.AddParagraph("Body in another face", Style(10, 12, Courier));
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(maxResources: 1), Token));

        Assert.Contains("MaxResources", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>One embedded font is registered once and reused across every streamed page.</summary>
    [Fact]
    public async Task Same_font_is_reused_across_pages_under_a_one_resource_limit()
    {
        var face = PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));
        var style = Style(10, 12, face);
        var layout = new PdfReportLayout(Page(
            width: 300,
            height: 160,
            margin: 10,
            header: PdfReportBand.Text("Header", style)));
        layout.AddParagraph(Lines("Embedded ", 40), style);

        var bytes = await RenderStreamAsync(layout, StreamingOptions(maxResources: 1));
        var info = await InspectAsync(bytes);

        Assert.True(info.PageCount > 1);
        Assert.Contains("Embedded 40", await PageTextAsync(bytes, info.PageCount));
    }

    /// <summary>A band that draws the same font and image on every page reuses both resources.</summary>
    [Fact]
    public async Task Same_font_and_image_are_reused_across_pages()
    {
        var png = TestPng.Rgba(16, 8, (x, y) => ((byte)(x * 10), (byte)(y * 20), (byte)80, (byte)255));
        var image = PdfImage.Open(png);
        var header = PdfReportBand.CustomSurface(20, (surface, context) =>
        {
            surface.DrawImage(image, context.Left, context.Top, 16, 8);
            surface.DrawText($"Page {context.PageNumber} of {context.PageCount}", context.Left + 20, context.Top + 10, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 140, margin: 10, header: header));
        layout.AddParagraph(Lines("L", 30), Style(10, 12));

        var bytes = await RenderStreamAsync(layout, StreamingOptions(maxResources: 2));
        var info = await InspectAsync(bytes);
        var text = Encoding.Latin1.GetString(bytes);

        Assert.True(info.PageCount > 1);
        Assert.Equal(2, CountOccurrences(text, "/Subtype /Image"));
        Assert.Contains("Page 2", await PageTextAsync(bytes, 2));
    }

    /// <summary>An image and font past the MaxResources limit fail in the band callback.</summary>
    [Fact]
    public async Task MaxResources_refuses_a_band_image_when_the_limit_is_reached()
    {
        var png = TestPng.Rgba(8, 8, (_, _) => (10, 20, 30, 255));
        var image = PdfImage.Open(png);
        var header = PdfReportBand.CustomSurface(20, (surface, context) =>
        {
            surface.DrawImage(image, context.Left, context.Top, 8, 8);
            surface.DrawText("Header", context.Left + 12, context.Top + 10, Helvetica, 8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 120, margin: 10, header: header));
        layout.AddParagraph("Body", Style(10, 12));
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            layout.RenderAsync(destination, StreamingOptions(maxResources: 1, mode: PdfReportStreamingMode.TwoPass), Token));

        Assert.Contains("MaxResources", error.Message);
        Assert.Equal(0, destination.Length);
    }

    /// <summary>Invalid streaming options are listed and refused before the destination is touched.</summary>
    [Fact]
    public async Task Invalid_streaming_options_are_refused_before_touching_the_destination()
    {
        var layout = StatementLayout("{page}");
        PdfReportStreamingOptions[] invalid =
        [
            new() { Mode = (PdfReportStreamingMode)99 },
            new() { MaxPlanBytes = 0 },
            new() { MaxWork = 0 },
            new() { MaxResources = 0 },
            new() { Deadline = TimeSpan.Zero },
            new() { WriterOptions = null! },
            new() { WriterOptions = new PdfStreamingWriterOptions { MaxPages = 0 } },
        ];

        foreach (var options in invalid)
        {
            Assert.NotEmpty(options.Validate());
            using var destination = new MemoryStream();

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                layout.RenderAsync(destination, options, Token));

            Assert.Contains("not usable", error.Message);
            Assert.Equal(0, destination.Length);
        }

        Assert.Empty(PdfReportStreamingOptions.Default.Validate());
    }

    /// <summary>Every quota and the deadline can be removed explicitly for unlimited streaming.</summary>
    [Fact]
    public async Task Unlimited_quotas_can_be_selected()
    {
        var layout = StatementLayout();
        var options = StreamingOptions(maxPlanBytes: null, maxWork: null, maxResources: null, deadline: null);

        var bytes = await RenderStreamAsync(layout, options);

        Assert.True((await InspectAsync(bytes)).PageCount > 1);
        Assert.Empty(options.Validate());
    }

    /// <summary>Null destinations, writers and null layout arguments are rejected.</summary>
    [Fact]
    public async Task Streaming_arguments_are_validated()
    {
        var layout = StatementLayout();

        await Assert.ThrowsAsync<ArgumentNullException>(() => layout.RenderAsync((Stream)null!, StreamingOptions(), Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => layout.RenderToWriterAsync(null!, StreamingOptions(), Token));

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new PdfReportPlanner(new PdfReportLayoutOptions { MaxPages = 0 }));
        Assert.Equal("options", error.ParamName);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
