using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Authoring.Reports;
using SharpCorePDF.Infrastructure.Pdf;
using PdfMatrix = SharpCorePDF.Domain.ValueObjects.PdfMatrix;

namespace SharpCorePDF.Tests;

/// <summary>Tests of the backend-neutral report page surface, planning separation and custom callbacks.</summary>
public sealed class PdfReportPageSurfaceTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private const string DocumentId = "0123456789ABCDEF0123456789ABCDEF";
    private static readonly PdfTypeface Helvetica = PdfTypeface.Standard(StandardFont.Helvetica);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PdfAuthoringOptions Authoring(PdfContentCompression compression = PdfContentCompression.None) =>
        PdfAuthoringOptions.Default with
        {
            CreationDate = Moment,
            DocumentId = DocumentId,
            ContentCompression = compression,
        };

    private static PdfStreamingWriterOptions StreamingOptions(PdfContentCompression compression = PdfContentCompression.None) =>
        new() { Authoring = Authoring(compression), LeaveOpen = true };

    private static PdfTextStyle Style(double size = 10, double leading = 14) => new(Helvetica, size, leading: leading);

    private static PdfReportLayoutOptions Page(
        double width = 300,
        double height = 200,
        double margin = 10,
        PdfReportBand? header = null,
        PdfReportBand? footer = null,
        int? maxPages = null) =>
        new()
        {
            PageSize = PdfPageSize.FromPoints(width, height),
            Margins = PdfReportMargins.Uniform(margin),
            Header = header,
            Footer = footer,
            MaxPages = maxPages,
        };

    private static async Task<string> PlainTextAsync(byte[] bytes, PageRange range)
    {
        var result = await new SharpCorePDF.Application.Services.PdfContentReaderService(
            new SharpCorePDF.Infrastructure.PdfPageContentReader()).ReadTextAsync(
            new SharpCorePDF.Infrastructure.Sources.PdfByteArraySource(bytes, "report.pdf"),
            range,
            cancellationToken: Token);

        return string.Join(" ", result.Items.OrderBy(block => block.ReadingOrder).Select(block => block.Text))
            .Replace("\n", " ", StringComparison.Ordinal);
    }

    private static void PaintFullSurface(
        PdfReportPageSurface surface,
        byte[] logo,
        PdfImage image,
        PdfTypeface embedded,
        PdfTextStyle style,
        PdfTextLayout layout,
        PdfPath path,
        PdfPaint fill,
        PdfStroke stroke,
        PdfMatrix matrix)
    {
        var styledLine = new PdfTextLine("Styled line", new PdfPoint(2, 12), 42, 12);

        surface.DrawText("Plain text", 20, 20, Helvetica, 11)
            .DrawText("Full style text", 20, 34, style)
            .DrawTextLine(style, styledLine, new PdfPoint(20, 40))
            .DrawTextLayout(layout, new PdfPoint(20, 60))
            .DrawLine(new PdfPoint(10, 80), new PdfPoint(80, 80), stroke)
            .DrawRectangle(new PdfRectangle(10, 90, 90, 120), fill, stroke)
            .DrawEllipse(new PdfRectangle(100, 90, 150, 120), fill, stroke: null)
            .DrawPath(path, fill, stroke)
            .SaveState()
            .SetTransform(matrix)
            .SetClip(path)
            .SetAlpha(0.5, PdfBlendMode.Multiply)
            .SetFillColor("DeviceCMYK", [0.1, 0.2, 0.3, 0.4])
            .FillPath(path)
            .SetStrokeColor("DeviceRGB", [1, 0, 0])
            .StrokePath(path)
            .RestoreState()
            .RegisterFont(embedded)
            .RegisterImage(image)
            .DrawImage(logo, 170, 20, 32, 16)
            .DrawImage(logo, 210, 20)
            .DrawImage(image, 170, 50, 32, 16)
            .DrawImage(image, 210, 50)
            .DrawText("After resources", 220, 30, embedded, 9);
    }

    private static async Task<byte[]> BuildWithSurfaceAsync(PdfAuthoringOptions options, Action<PdfReportPageSurface> paint)
    {
        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, new PdfStreamingWriterOptions { Authoring = options, LeaveOpen = true });
        var page = writer.BeginPage(PdfPageSize.Letter);
        paint(new PdfReportStreamingPageSurface(page));
        await writer.CompletePageAsync(Token);
        await writer.CompleteAsync(Token);
        return destination.ToArray();
    }

    /// <summary>Every drawing call of the shared report surface produces the same output through both backend adapters.</summary>
    [Fact]
    public async Task Builder_and_streaming_adapters_paint_identical_pages()
    {
        var logo = TestPng.Rgba(12, 8, (x, y) => ((byte)(x * 10), (byte)(y * 20), (byte)120, x < 3 ? (byte)0 : (byte)255));
        var image = PdfImage.Open(logo);
        var embedded = PdfTypeface.FromTrueType(File.ReadAllBytes(TestAssets.EmbeddedFont));
        var style = new PdfTextStyle(embedded, 10, PdfColor.Black, leading: 13, characterSpacing: 0.5, wordSpacing: 1, horizontalScale: 90, rise: 2);
        var layout = new PdfTextLayout(
            style,
            [new PdfTextLine("Layout line", new PdfPoint(0, 13), 55, 13)],
            new PdfRectangle(0, 0, 55, 18),
            13);
        var path = new PdfPath([new PdfPathSegment.MoveTo(new PdfPoint(5, 5)), new PdfPathSegment.LineTo(new PdfPoint(30, 10))]);
        var fill = new PdfPaint(PdfColor.FromRgb(0x1F, 0x3A, 0x5F));
        var stroke = new PdfStroke(PdfPaint.Black, width: 1.5, dashArray: [4, 2]);
        var matrix = PdfMatrix.Translate(3, 4);
        var options = Authoring();

        var built = PdfDocumentBuilder.Create(options)
            .AddPage(PdfPageSize.Letter, canvas => PaintFullSurface(
                new PdfReportBuilderPageSurface(canvas), logo, image, embedded, style, layout, path, fill, stroke, matrix))
            .ToArray();
        var streamed = await BuildWithSurfaceAsync(options, surface =>
            PaintFullSurface(surface, logo, image, embedded, style, layout, path, fill, stroke, matrix));

        Assert.Equal(built, streamed);
        Assert.Contains("Plain text", await PlainTextAsync(built, PageRange.Single(1)));
        Assert.Contains("After resources", await PlainTextAsync(built, PageRange.Single(1)));
    }

    /// <summary>A styled box fragment built from the style primitives paints identically through both surface adapters.</summary>
    [Fact]
    public async Task Styled_box_fragment_paints_identically_through_both_adapters()
    {
        var fill = PdfReportFill.Solid(PdfColor.FromRgb(0xEE, 0xF3, 0xF8), 0.8);
        var border = new PdfReportBorder(
            PdfReportBorderSide.Solid(1.5, PdfColor.FromRgb(0x1F, 0x3A, 0x5F)),
            PdfReportBorderSide.Dashed(1, PdfColor.FromRgb(0x88, 0x88, 0x88)),
            PdfReportBorderSide.Dotted(2, PdfColor.FromRgb(0x22, 0x22, 0x22)),
            PdfReportBorderSide.None);
        var style = new PdfReportStyle(
            fill,
            border,
            PdfReportThickness.Uniform(6),
            PdfReportCornerRadius.Uniform(4));
        var textStyle = new PdfReportTextStyle(Style(10, 12), foregroundColor: PdfColor.FromRgb(0x1F, 0x3A, 0x5F), underline: true);
        var options = Authoring();

        void Paint(PdfReportPageSurface surface)
        {
            var box = new PdfRectangle(20, 20, 180, 70);
            surface.DrawRectangle(box, style.Background.ToPaint(), stroke: null);
            foreach (var edge in PdfReportBorder.PaintingOrder)
            {
                var side = style.Border.Get(edge);
                var stroke = side.ToStroke();
                if (stroke is null)
                {
                    continue;
                }

                var points = edge switch
                {
                    PdfReportBorderEdge.Top => (new PdfPoint(20, 20), new PdfPoint(180, 20)),
                    PdfReportBorderEdge.Right => (new PdfPoint(180, 20), new PdfPoint(180, 70)),
                    PdfReportBorderEdge.Bottom => (new PdfPoint(180, 70), new PdfPoint(20, 70)),
                    _ => (new PdfPoint(20, 70), new PdfPoint(20, 20)),
                };
                surface.DrawLine(points.Item1, points.Item2, stroke);
            }

            var content = new PdfRectangle(
                box.Left + style.Padding.Left,
                box.Bottom + style.Padding.Top,
                box.Right - style.Padding.Right,
                box.Top - style.Padding.Bottom);
            var layout = PdfTextLayouter.Layout("Styled cell", textStyle.ResolveTextStyle(), new PdfTextLayoutOptions(
                content.Width,
                textStyle.HorizontalAlignment,
                lineHeight: 12));
            surface.DrawTextLayout(layout, new PdfPoint(content.Left, content.Bottom));
        }

        var built = PdfDocumentBuilder.Create(options)
            .AddPage(PdfPageSize.Letter, canvas => Paint(new PdfReportBuilderPageSurface(canvas)))
            .ToArray();
        var streamed = await BuildWithSurfaceAsync(options, Paint);

        Assert.Equal(built, streamed);
        Assert.Contains("Styled cell", await PlainTextAsync(built, PageRange.Single(1)));
        Assert.NotNull(fill.ToPaint());
        Assert.NotNull(textStyle.ResolveTextStyle());
    }

    /// <summary>Registering the same font and image repeatedly produces one resource each and deterministic output.</summary>
    [Fact]
    public async Task Resource_registration_deduplicates_and_orders_deterministically()
    {
        var logo = TestPng.Rgba(8, 8, (x, y) => ((byte)(x * 20), (byte)(y * 20), (byte)100, (byte)255));
        var image = PdfImage.Open(logo);
        var options = Authoring();

        void Paint(PdfReportPageSurface surface) =>
            surface.RegisterFont(Helvetica)
                .RegisterFont(Helvetica)
                .RegisterImage(image)
                .RegisterImage(image)
                .DrawText("Resource text", 20, 20, Helvetica, 10)
                .DrawImage(image, 20, 30, 24, 24);

        var builder = PdfDocumentBuilder.Create(options);
        builder.AddPage(PdfPageSize.Letter, canvas => Paint(new PdfReportBuilderPageSurface(canvas)));
        var built = builder.ToArray();
        var streamed = await BuildWithSurfaceAsync(options, Paint);
        var streamedAgain = await BuildWithSurfaceAsync(options, Paint);

        Assert.Equal(built, streamed);
        Assert.Equal(streamed, streamedAgain);

        var reader = new PdfFileReader(streamed, "report.pdf", PdfEngineOptions.Default);
        var resources = Assert.IsType<PdfDictionary>(reader.Resolve(reader.Pages[0].Dictionary.Get("Resources")));
        var fonts = Assert.IsType<PdfDictionary>(reader.Resolve(resources.Get("Font")));
        var xObjects = Assert.IsType<PdfDictionary>(reader.Resolve(resources.Get("XObject")));

        Assert.Single(fonts.Entries);
        Assert.Single(xObjects.Entries);
        Assert.Equal("F1", fonts.Entries.Single().Key);
        Assert.Equal("Im1", xObjects.Entries.Single().Key);
    }

    /// <summary>The planner produces the same pages and placed lines when forwarding to a target as when collecting.</summary>
    [Fact]
    public void Planner_collects_and_streams_identical_pages()
    {
        var options = Page(width: 300, height: 120, margin: 10);
        var table = new PdfReportTable(
            [new("Code", 1), new("Description", 2)],
            Enumerable.Range(1, 12).Select(index => new string?[] { $"R{index:D2}", $"Row number {index}" }));
        IPdfReportElement[] elements =
        [
            new PdfReportParagraphElement("Lead paragraph", Style(9, 11), new PdfReportParagraphOptions()),
            new PdfReportTableElement(table, new PdfReportTableOptions(Style(8, 9), Style(8, 9), cellPadding: 2)),
        ];

        var planned = new PdfReportPlanner(options).Plan(elements);
        var collector = new PdfReportCollectingTarget();
        new PdfReportPlanner(options).PlanTo(elements, collector);

        Assert.True(planned.Count > 1);
        Assert.Equal(planned.Count, collector.Pages.Count);

        for (var index = 0; index < planned.Count; index++)
        {
            var expected = planned[index].Text;
            var actual = collector.Pages[index].Text;
            Assert.Equal(expected.Count, actual.Count);

            for (var lineIndex = 0; lineIndex < expected.Count; lineIndex++)
            {
                Assert.Equal(expected[lineIndex].Style, actual[lineIndex].Style);
                Assert.Equal(expected[lineIndex].Origin, actual[lineIndex].Origin);
                Assert.Equal(expected[lineIndex].Line.Text, actual[lineIndex].Line.Text);
                Assert.Equal(expected[lineIndex].Line.Start, actual[lineIndex].Line.Start);
                Assert.Equal(expected[lineIndex].Line.Width, actual[lineIndex].Line.Width);
                Assert.Equal(expected[lineIndex].Line.Baseline, actual[lineIndex].Line.Baseline);
            }
        }
    }

    /// <summary>Planning a report invokes no band callback and leaves a target builder untouched until emission.</summary>
    [Fact]
    public void Planning_is_pure_and_does_not_invoke_callbacks_or_mutate_the_builder()
    {
        var calls = 0;
        var header = PdfReportBand.CustomSurface(12, (surface, context) =>
        {
            calls++;
            surface.DrawText($"H {context.PageNumber}", context.Left, context.Top + 8, Helvetica, 8);
        });
        var options = Page(width: 300, height: 100, margin: 10, header: header);
        var elements = new IPdfReportElement[]
        {
            new PdfReportParagraphElement(
                string.Join("\n", Enumerable.Range(1, 12).Select(index => $"L{index}")),
                Style(10, 10),
                new PdfReportParagraphOptions()),
        };

        var pages = new PdfReportPlanner(options).Plan(elements);
        var builder = PdfDocumentBuilder.Create();

        Assert.True(pages.Count > 1);
        Assert.Equal(0, calls);
        Assert.Equal(0, builder.PageCount);

        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            builder.AddPage(options.PageSize, canvas => PdfReportPainter.PaintPage(
                options,
                new PdfReportBuilderPageSurface(canvas),
                page.Text,
                index + 1,
                pages.Count));
        }

        Assert.Equal(pages.Count, calls);
        Assert.Equal(pages.Count, builder.PageCount);
    }

    /// <summary>A custom surface band works through the builder backend and receives the final page count.</summary>
    [Fact]
    public async Task Custom_surface_band_draws_through_the_shared_surface()
    {
        var calls = new List<PdfReportBandContext>();
        var header = PdfReportBand.CustomSurface(14, (surface, context) =>
        {
            calls.Add(context);
            surface.DrawText(
                $"Band {context.PageNumber}/{context.PageCount}",
                context.Left,
                context.Top + 10,
                Helvetica,
                8);
        });
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));
        layout.AddParagraph(string.Join("\n", Enumerable.Range(1, 12).Select(index => $"L{index}")), Style(10, 10));

        var bytes = layout.Render(PdfDocumentBuilder.Create()).ToArray();

        Assert.Equal(2, calls.Count);
        Assert.Equal(1, calls[0].PageNumber);
        Assert.Equal(2, calls[0].PageCount);
        var first = await PlainTextAsync(bytes, PageRange.Single(1));
        var second = await PlainTextAsync(bytes, PageRange.Single(2));
        Assert.Contains("Band 1/2", first);
        Assert.Contains("Band 2/2", second);
    }

    /// <summary>A legacy canvas band is replayed onto a backend-neutral surface with its drawing order preserved.</summary>
    [Fact]
    public void Legacy_canvas_band_is_replayed_onto_a_shared_surface()
    {
        var header = PdfReportBand.Custom(14, (canvas, context) => canvas
            .DrawText($"Legacy {context.PageNumber}", context.Left, context.Top + 10, Helvetica, 8)
            .DrawLine(new PdfPoint(1, 2), new PdfPoint(30, 2), new PdfStroke(PdfPaint.Black))
            .DrawRectangle(new PdfRectangle(1, 3, 20, 10), new PdfPaint(PdfColor.Black), stroke: null));
        var options = Page(width: 300, height: 100, margin: 10, header: header);
        var elements = new IPdfReportElement[]
        {
            new PdfReportParagraphElement("Body", Style(), new PdfReportParagraphOptions()),
        };
        var pages = new PdfReportPlanner(options).Plan(elements);
        var recording = new RecordingSurface(PdfPageSize.FromPoints(300, 100));

        PdfReportPainter.PaintPage(options, recording, pages[0].Text, 1, pages.Count);

        Assert.Equal(4, recording.Calls.Count);
        Assert.Equal("textline:Legacy 1", recording.Calls[0]);
        Assert.Equal("path", recording.Calls[1]);
        Assert.Equal("path", recording.Calls[2]);
        Assert.Equal("textline:Body", recording.Calls[3]);
    }

    /// <summary>An exception thrown by a custom surface callback propagates out of the render.</summary>
    [Fact]
    public void Exception_from_a_custom_surface_callback_propagates()
    {
        var header = PdfReportBand.CustomSurface(12, (_, _) => throw new InvalidOperationException("callback failed"));
        var layout = new PdfReportLayout(Page(width: 300, height: 100, margin: 10, header: header));

        var thrown = Assert.Throws<InvalidOperationException>(() => layout.Render(PdfDocumentBuilder.Create()));

        Assert.Contains("callback failed", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>The shared surface contract names no builder, canvas or streaming writer type.</summary>
    [Fact]
    public void Surface_contract_is_backend_neutral()
    {
        var type = typeof(PdfReportPageSurface);
        var references = type.GetProperties().Select(property => property.PropertyType)
            .Concat(type.GetMethods().SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType)));
        var text = string.Join("\n", references.Select(reference => reference.ToString()));

        Assert.DoesNotContain("PdfDocumentBuilder", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PdfPageCanvas", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PdfStreamingDocumentWriter", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PdfStreamingPage", text, StringComparison.Ordinal);
        Assert.NotNull(typeof(PdfReportBand).GetMethod(nameof(PdfReportBand.CustomSurface)));
    }

    /// <summary>Both adapters accept link annotations and refuse other annotation kinds with a clear message.</summary>
    [Fact]
    public async Task Adapters_accept_link_annotations_and_refuse_other_kinds()
    {
        var annotation = PdfAnnotations.Link(new PdfRectangle(10, 10, 50, 50), "https://example.com");
        var builderCanvas = new PdfPageCanvas(PdfPageSize.Letter);
        var builderSurface = new PdfReportBuilderPageSurface(builderCanvas);
        Assert.Same(builderSurface, builderSurface.AddAnnotation(annotation));
        var recorded = Assert.Single(builderCanvas.ReportAnnotations!);
        Assert.Same(annotation, recorded);

        using var destination = new MemoryStream();
        await using var writer = PdfStreamingDocumentWriter.Create(destination, StreamingOptions());
        var page = writer.BeginPage(PdfPageSize.Letter);
        var surface = new PdfReportStreamingPageSurface(page);
        Assert.Same(surface, surface.AddAnnotation(annotation));
        var recordedStreamingLink = Assert.Single(page.Links!);
        Assert.Equal("https://example.com", recordedStreamingLink.Destination.Uri);
        Assert.Equal(new PdfRectangle(10, 10, 50, 50), recordedStreamingLink.Rectangle);
        await writer.DisposeAsync();

        var nonLink = PdfAnnotations.Text(new PdfRectangle(10, 10, 40, 30), "note");
        var builderException = Assert.Throws<NotSupportedException>(() => builderSurface.AddAnnotation(nonLink));
        Assert.Contains("link annotations", builderException.Message, StringComparison.OrdinalIgnoreCase);

        using var secondDestination = new MemoryStream();
        await using var secondWriter = PdfStreamingDocumentWriter.Create(secondDestination, StreamingOptions());
        var secondPage = secondWriter.BeginPage(PdfPageSize.Letter);
        var secondSurface = new PdfReportStreamingPageSurface(secondPage);
        var streamingException = Assert.Throws<NotSupportedException>(() => secondSurface.AddAnnotation(nonLink));
        Assert.Contains("link annotations", streamingException.Message, StringComparison.OrdinalIgnoreCase);
        await secondWriter.DisposeAsync();

        Assert.Throws<ArgumentNullException>(() => builderSurface.AddAnnotation(null!));
        Assert.Throws<ArgumentNullException>(() => secondSurface.AddAnnotation(null!));
        Assert.Throws<ArgumentNullException>(() => builderSurface.AddLink(null!, "https://example.com"));
    }

    /// <summary>Records report surface calls in order for assertions.</summary>
    private sealed class RecordingSurface : PdfReportPageSurface
    {
        public RecordingSurface(PdfPageSize size) => Size = size;

        public override PdfPageSize Size { get; }

        public List<string> Calls { get; } = [];

        public override PdfReportPageSurface DrawText(string text, double x, double y, PdfTypeface typeface, double fontSize, PdfColor? color = null)
        {
            Calls.Add($"text:{text}");
            return this;
        }

        public override PdfReportPageSurface DrawTextLine(PdfTextStyle style, PdfTextLine line, PdfPoint origin)
        {
            Calls.Add($"textline:{line.Text}");
            return this;
        }

        public override PdfReportPageSurface DrawTextLayout(PdfTextLayout layout, PdfPoint origin)
        {
            Calls.Add("layout");
            return this;
        }

        public override PdfReportPageSurface DrawLine(PdfPoint from, PdfPoint toPoint, PdfStroke stroke)
        {
            Calls.Add("line");
            return this;
        }

        public override PdfReportPageSurface DrawRectangle(PdfRectangle rectangle, PdfPaint? fill, PdfStroke? stroke)
        {
            Calls.Add("rectangle");
            return this;
        }

        public override PdfReportPageSurface DrawEllipse(PdfRectangle bounds, PdfPaint? fill, PdfStroke? stroke)
        {
            Calls.Add("ellipse");
            return this;
        }

        public override PdfReportPageSurface DrawPath(PdfPath path, PdfPaint? fill, PdfStroke? stroke)
        {
            Calls.Add("path");
            return this;
        }

        public override PdfReportPageSurface SaveState()
        {
            Calls.Add("save");
            return this;
        }

        public override PdfReportPageSurface RestoreState()
        {
            Calls.Add("restore");
            return this;
        }

        public override PdfReportPageSurface SetAlpha(double alpha, PdfBlendMode blendMode = PdfBlendMode.Normal)
        {
            Calls.Add("alpha");
            return this;
        }

        public override PdfReportPageSurface SetClip(PdfPath path, PdfFillRule fillRule = PdfFillRule.NonZero)
        {
            Calls.Add("clip");
            return this;
        }

        public override PdfReportPageSurface SetTransform(PdfMatrix matrix)
        {
            Calls.Add("transform");
            return this;
        }

        public override PdfReportPageSurface FillPath(PdfPath path)
        {
            Calls.Add("fill");
            return this;
        }

        public override PdfReportPageSurface StrokePath(PdfPath path)
        {
            Calls.Add("stroke");
            return this;
        }

        public override PdfReportPageSurface SetFillColor(string colorSpaceName, IReadOnlyList<double> components)
        {
            Calls.Add("fillcolor");
            return this;
        }

        public override PdfReportPageSurface SetStrokeColor(string colorSpaceName, IReadOnlyList<double> components)
        {
            Calls.Add("strokecolor");
            return this;
        }

        public override PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y, double width, double height)
        {
            Calls.Add("image");
            return this;
        }

        public override PdfReportPageSurface DrawImage(ReadOnlyMemory<byte> image, double x, double y)
        {
            Calls.Add("image");
            return this;
        }

        public override PdfReportPageSurface DrawImage(PdfImage image, double x, double y, double width, double height)
        {
            Calls.Add("image");
            return this;
        }

        public override PdfReportPageSurface DrawImage(PdfImage image, double x, double y)
        {
            Calls.Add("image");
            return this;
        }

        public override PdfReportPageSurface RegisterFont(PdfTypeface typeface)
        {
            Calls.Add("font");
            return this;
        }

        public override PdfReportPageSurface RegisterImage(PdfImage image)
        {
            Calls.Add("image-resource");
            return this;
        }

        public override PdfReportPageSurface AddAnnotation(PdfAnnotation annotation)
        {
            Calls.Add("annotation");
            return this;
        }
    }
}
