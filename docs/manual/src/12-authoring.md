# 12. Authoring a Page

SharpCorePDF can start a document from nothing: `PdfDocumentBuilder` adds pages, draws lines of text
with a standard or an embedded font, places PNG, JPEG, BMP and GIF images and draws shapes. It writes
the document in memory, and the result is an ordinary PDF, so it can be inspected and merged like any
other source. The use it was built for is a cover page: a logo, an address block and a few lines of text
in front of a document that already exists. Measuring those lines, and wrapping a paragraph into lines,
is Chapter 16; this chapter draws what a layouter hands it. The shape surface — paths, fill and stroke,
clipping and transforms — has its own chapter, Chapter 15, and the formats an image can be read from, and
what each one is refused for, are Chapter 17.

## A page from nothing

```csharp
var cover = PdfDocumentBuilder.Create()
    .AddPage(PdfPageSize.A4, page => page
        .DrawImage(logoPng, x: 40, y: 30, width: 152, height: 87)
        .DrawText("Veuillez trouver ci-joint le décompte", 150, 400,
            PdfTypeface.Standard(StandardFont.Helvetica), 12))
    .Build("cover.pdf");                    // a PdfByteArraySource, usable as a merge source

var plan = MergePlan.Create()
    .AddSource(PdfSource.Create(cover))
    .AddFile(@"C:\documents\statement.pdf");

await merger.MergeToFileAsync(plan, @"C:\documents\with-cover.pdf");
```

`Build()` writes the document and returns its bytes as a content source. `ToArray()` returns the same
bytes, and `SaveAsync(Stream)` writes them to a stream you supply. Nothing touches the file system, so a
cover can be produced, merged and discarded inside one request.

The builder collects pages and writes them when one of those three members is called. Adding a page
afterwards does not change bytes that were already returned, and a builder is not thread safe: build one
document on one thread. A typeface is immutable and may be shared by any number of builders.

## Coordinates

The page uses the coordinate system a layout is written in, not the one PDF stores:

* the origin is the **top-left** corner of the page;
* **x** grows to the right, **y** grows downwards, in points (1 point = 1/72 inch);
* `DrawText` places the **baseline** of the text at `y`, not its top edge;
* `DrawImage` places the **top-left** corner of the image at `(x, y)`.

For an A4 page, `page.Width` is 595.276 and `page.Height` is 841.89. A line at `y = 400` sits 400 points
below the top edge. The conversion to PDF's bottom-left origin is done for you, so nothing in an
authored document needs the `page.Height - y` arithmetic.

Every call is independent: five lines of text are five calls at five `y` values. A line break inside one
string is refused, because `DrawText` draws the baseline it is given and nothing else; a paragraph is laid
out into lines first — Chapter 16 — and those lines are drawn, either one at a time or with
`DrawTextLayout`.

## Text and fonts

```csharp
var heading = PdfTypeface.Standard(StandardFont.Helvetica);
var body = PdfTypeface.FromTrueType(File.ReadAllBytes("fonts/DejaVuSans.ttf"));

PdfDocumentBuilder.Create().AddPage(PdfPageSize.A4, page => page
    .DrawText("Décomptes SPRL", 330, 180, heading, 12, PdfColor.FromHex("#1F3A5F"))
    .DrawText("Veuillez trouver ci-joint le décompte pour l'immeuble 12345", 150, 400, body, 12)
    .DrawText("Sending 1/3", 150, 550, body, 12));
```

A **standard font** is one of the twelve faces every reader supplies: Helvetica, Times and Courier,
each in four styles. It is written as a `/Type1` font with `/WinAnsiEncoding`, which needs no font file
and keeps the document small. The encoding is Windows-1252: Latin-1 plus the typographic characters
(curly quotes, en and em dashes, the euro sign). A character outside it — an arrow, a CJK ideograph, a
ligature — is refused when the document is written, with the character and its code point in the
message. That refusal is deliberate: writing `?` would silently change the text.

An **embedded font** is a TrueType program you supply as bytes. `PdfTypeface.FromTrueType` copies and
parses it immediately, so a malformed program is reported where it is handed over rather than at the
first page that draws with it. The font is embedded as a subset: the outlines of the glyphs the document
draws are kept, the outlines of every other glyph are left out, and the glyph numbers of the source are
preserved. A cover that draws two lines of text with the full 738 KB DejaVu Sans is a 58 KB document:
the outlines of every other glyph are gone, and what remains is the per-glyph bookkeeping — glyph
locations, advance widths and the character map — which keeps its size because the numbering is
preserved. A `/ToUnicode` map travels beside it, so `é`, `è`, `à`, `ç`, `ô` and `ï` can be extracted
again by `pypdf`, `pdftotext` or `IPdfContentReader.ReadTextAsync`.

Nothing is looked up in the operating system's font folder. The bytes you pass are the only source of
the face, which is what makes an embedded font work in a container that has no fonts installed. The
program must use TrueType (`glyf`) outlines; an OpenType font with PostScript (`CFF`) outlines is
refused with an explanation.

Each rune of the text is mapped through the font's `cmap`. A code point the font does not cover is
refused, and the message names the character, so a missing glyph becomes a build error rather than a
blank space on a customer's statement.

The width of a line is not guessed: `PdfTypeface.Measure` returns it in points from the face's own data, and
`PdfTypeface.Metrics` states the ascent, descent and line gap the face recommends. Chapter 16 covers both,
together with `PdfTextLayouter`, which uses them to wrap a paragraph into lines that fit a column. The
example above keeps a fixed step of 14 points between baselines because a cover needs no more than that.

## Images

```csharp
// A file opened once and drawn wherever the document needs it.
var logo = PdfImage.Open(File.ReadAllBytes("logo.jpg"));

page.DrawImage(logo, x: 40, y: 30, width: 152, height: 87); // explicit size in points
page.DrawImage(logo, x: 40, y: 30);                         // natural size

// The same two calls take the bytes directly, which reads them on every draw.
page.DrawImage(pngBytes, x: 40, y: 30, width: 152, height: 87);
```

`PdfImage.Open` decides the format from the signature of the bytes, never from a file name. `FromPng`,
`FromJpeg`, `FromBmp` and `FromGif` do the same read with the format stated, and refuse a file whose
signature disagrees rather than guessing at it. `Format`, `WidthPixels`, `HeightPixels`, `ColorSpace`,
`BitsPerComponent`, `HasAlpha`, `NaturalWidth`, `NaturalHeight` and `FrameCount` report what the file
holds. Two images opened from the same bytes state the same `Key` and become one image object in the
document, so a logo drawn on forty pages is stored once.

Each format has its own policy — what is read, what is refused by name, and what the document stores —
and Chapter 17 is its reference. `1.2` embeds all four: the JPEG, BMP and GIF readers and the colour
profile a PNG may state arrived with this release, and `1.1.0` embedded PNG images only. In short: a PNG is
read at eight bits in its five colour types, where an alpha channel, a palette `tRNS` and a colour key each
become the mask PDF defines for it, and an `iCCP` profile is declared as `/ICCBased` rather than
dropped; a JPEG is passed through as its own bytes under `DCTDecode`; a BMP and a GIF are decoded,
because PDF has no filter for their pixels, and a GIF contributes its first frame. Interlaced and
sixteen bit PNGs, a JPEG whose EXIF orientation is not the identity, and the BMP compressions this reader
does not decode are refused with the name of what was found.

The natural size of a PNG comes from its `pHYs` chunk, of a JPEG from its JFIF density and of a BMP from
its pixels-per-metre fields, so a 300 dpi logo of 152 × 87 pixels is drawn 36.48 × 20.88 points. A file
that states no resolution, which every GIF does, is drawn at one point per pixel.

SVG is not read at all, and a caller with another format re-saves it as one of the four.

## Metadata, identity and reproducible output

```csharp
var options = PdfAuthoringOptions.Default with
{
    CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
    DocumentId = "00112233445566778899AABBCCDDEEFF",
    ContentCompression = PdfContentCompression.Flate,   // optional; None is the default
};

var document = PdfDocumentBuilder.Create(options)
    .WithMetadata(new PdfMetadata
    {
        Title = "Décompte 12345",
        Author = "Décomptes SPRL",
        Creator = "Billing service",
    })
    .AddPage(PdfPageSize.A4, page => ...);
```

`WithMetadata` writes the document information dictionary. `Producer` is an authoring option, like it is
an output option of a merge, and defaults to `SharpCorePDF 1.15.0`.

The document identifier is derived from the content and the creation date, so two builds of the same
pages at the same moment are the same file. Supplying both `CreationDate` and `DocumentId` removes the
last two sources of variation and makes the output reproducible byte for byte, which is what a test
that compares files needs. `DocumentId` must be 32 hexadecimal digits.

## Content-stream compression

`PdfAuthoringOptions.ContentCompression` controls the content streams of the drawn pages. The default is
`PdfContentCompression.None`: existing documents keep exactly the bytes they were written with before the
option existed. Setting `PdfContentCompression.Flate` writes each drawn page's content stream as a
zlib-wrapped DEFLATE stream with `/Filter /FlateDecode`, which cuts a text-heavy report several times over
and leaves a fixed-position vector page smaller as well. The measured ratios and costs are in
[`docs/measurements.md`](../measurements.md) section 14.

The option applies to page content only. Embedded font programs and image streams were already Flate
compressed; the XMP packet is deliberately left uncompressed because a validator compares the bytes a
producer signed and PDF/A-1 forbids compressing it, and pages imported with `ImportPage` keep their own
streams unchanged. Flate content is accepted by every PDF/A profile `PdfAWriter` writes (1b, 2b, 2u, 3b,
3u and 4), verified with veraPDF 1.30.4, and report pages emitted through `PdfDocumentBuilder` by
`PdfReportLayout` inherit the same option (Chapter 28). With fixed `CreationDate` and `DocumentId`,
compressed output is reproducible byte for byte too.

## Streaming a large report

`PdfStreamingDocumentWriter` is an opt-in, forward-only writer for large reports whose pages are fixed
position. It writes each completed page's content stream and page object to a caller-owned stream before
the next page starts, so it never retains the page canvases or their operations. The embedded font subset,
any images and the document information are written once when the document completes, followed by the
page tree, catalog, cross-reference table and trailer.

```csharp
var options = new PdfStreamingWriterOptions
{
    Authoring = PdfAuthoringOptions.Default with
    {
        CreationDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        DocumentId = "00112233445566778899AABBCCDDEEFF",
        ContentCompression = PdfContentCompression.Flate,
    },
    LeaveOpen = true,              // the destination is caller-owned
};

await using var writer = PdfStreamingDocumentWriter.Create(destination, options);
writer.WithMetadata(new PdfMetadata { Title = "Statement" });

for (var number = 1; number <= 1000; number++)
{
    var page = writer.BeginPage(PdfPageSize.Letter);
    page.DrawText($"Statement page {number}", 40, 36, body, 10);
    // ... the remaining fixed-position lines
    await writer.CompletePageAsync();
}

await writer.CompleteAsync();       // the PDF becomes valid here
```

`PdfStreamingPage` exposes the same fixed-position drawing surface as `PdfPageCanvas` — text and
`DrawTextLayout`, images, lines, rectangles, ellipses, paths, colour spaces, clipping, transforms, alpha,
saved state — plus a `ReadOnlySpan<char>` overload of `DrawText` for callers that format lines into a
reusable buffer and want no string allocation per line. Only one page is active at a time: call
`BeginPage`, draw, then `CompletePageAsync` before starting the next. After `CompleteAsync` succeeds the
writer is complete; the destination is never a publishable PDF before that call, and a caller that fails,
cancels or disposes the writer early must discard the partial output. A writer that failed or was cancelled
cannot be resumed, and any exception from the destination, cancellation or a resource limit leaves the
writer faulted.

Writes are asynchronous and await the destination, so a slow or backpressured stream slows the writer
instead of growing its buffers, and the cancellation token is observed on every write. The writer never
retains the pages or their content: only the page-number list, the object-offset table and the glyph
bookkeeping are kept, while the content buffer and write buffers are reused.
`PdfStreamingWriterOptions.BufferSize` caps each destination write (default 64 KiB), `MaxPages` caps the
page count (default 100,000) and `MaxPageContentBytes` caps one page's uncompressed content stream while it
is drawn (default 16 MiB). In the repository's measurement
of a 1,000-page statement the handler allocated 285 KB uncompressed and 512 KB with Flate compression,
against 34,686 KB and 14,931 KB for the in-memory builder after issue #80 (baseline 94,167 KB and
60,462 KB on this branch; `SaveAsync` avoids the final output array). In-memory mode is not bounded: it
retains every page canvas and its operations until the document is written, so use the streaming writer
for large reports; see `docs/measurements.md` section 14 update and ADR-0016. The allocation ceilings for
text streaming, two-pass report streaming, navigation, visual tables, rich flow, composition and the
in-memory baseline are enforced by the scheduled `perf.yml` gate via
`tools/SharpCorePDF.Measure -- --memory-budgets --json ...` and `docs/tools/check-memory-budgets.py`
(`docs/measurements.md` section 22).

`LeaveOpen` defaults to `false`, so disposing the writer disposes the destination unless the caller sets
it to `true`. The streaming writer writes fixed-position drawn pages, link annotations, bookmarks,
document information and an optional XMP packet; imported pages remain a `PdfDocumentBuilder` feature. The
paginated report layer (Chapter 28) can render to this writer directly: `PdfReportLayout.RenderAsync(destination, options)`
creates the writer, applies metadata and completes the document, while `RenderToWriterAsync(writer, options)`
appends report pages and leaves `CompleteAsync` to the caller. `PdfReportStreamingOptions` wraps
`PdfStreamingWriterOptions` and adds pass mode (`Auto`, `TwoPass`, `SinglePass`), `Metadata`, `MaxPlanBytes`,
`MaxWork`, `MaxResources` and `Deadline`; reports using `{pages}`, custom bands or template painters use
two-pass counting and emission by default, and single-pass refuses them before touching the destination. With a fixed
`CreationDate` and `DocumentId`, a streamed document is reproducible byte for byte.

### Links, outlines and XMP while streaming

Report navigation and metadata are collected while the pages stream and resolved when the document
completes, after every page object number and offset is known. A link may therefore point at a page that
does not exist yet when the link is added, and a bookmark may name any page the document will have:

```csharp
var xmp = Encoding.UTF8.GetBytes(xmpPacket);

await using var writer = PdfStreamingDocumentWriter.Create(destination, options);
writer.WithMetadata(new PdfMetadata { Title = "Annual statement" })
    .WithXmp(xmp)                                              // catalog /Metadata, byte for byte
    .AddBookmark("Cover", new PdfDestination { PageNumber = 1 });

for (var number = 1; number <= 1000; number++)
{
    var page = writer.BeginPage(PdfPageSize.Letter);
    page.DrawText($"Statement page {number}", 40, 36, body, 10)
        .AddLink(                                          // rectangle in the page's top-left coordinates
            new PdfRectangle(40, 700, 220, 718),
            $"https://example.com/statements/{number}")
        .AddLink(
            new PdfRectangle(240, 700, 400, 718),
            new PdfDestination { PageNumber = 1, Area = new PdfRectangle(40, 760, 40, 760) });

    writer.AddBookmark($"Page {number}", new PdfDestination { PageNumber = number }, level: 1);
    await writer.CompletePageAsync();
}

await writer.CompleteAsync();
```

`PdfStreamingPage.AddLink(rectangle, uri)` and `AddLink(rectangle, destination)` add a Link annotation to
the page. The rectangle is in the page's top-left coordinate system, like every drawing call; a
destination is the same `PdfDestination` model the builder uses, with page numbers one-based and an
`Area` in page space (origin at the lower left). An `Area` with a width and height becomes `/FitR`; a
zero-size corner becomes `/XYZ` at its top-left; no area becomes `/Fit`. External URLs become URI actions.
The destination is resolved at completion: a page number past the document's last page is refused there,
which faults the writer and leaves partial output that must be discarded. `AddLink` is forward-only and
the annotation dictionaries are allocated deterministically in page and add order, so a streamed report
never retains a page canvas for its links. `PdfDestination.FileName` and `NamedDestination` are refused
with `PdfUnsupportedFeatureException`, as they are for authored outlines.

`WithOutline(bookmarks)` sets the tree exactly as `PdfDocumentBuilder.WithOutline` does, including
hierarchical `Children`, `IsOpen`, URL bookmarks and destination `Area`s. `AddBookmark(title, destination,
level, isOpen)` adds a heading by zero-based nesting level (zero is top level; a level may be at most one
deeper than the previous bookmark), and `AddOutlineItem(item)` appends one top-level tree item; both allow
a report renderer to collect headings while it draws each page. A closed branch states a negative `/Count`
in the PDF exactly as the builder writes it; a leaf has no visible open/closed state. `WithOutline`
replaces an outline previously stated or collected on the writer.

`WithXmp(packet)` and `WithXmp(xmpMetadata)` mirror `PdfDocumentBuilder.WithXmp`: the packet is copied,
must contain an `x:xmpmeta` or `rdf:RDF` element, and is written at completion uncompressed as the
catalog's `/Metadata` stream. Document information still comes from `WithMetadata` and is written with the
same information dictionary as the builder; neither method derives one from the other.

`PdfStreamingWriterOptions` bounds the new features with safe defaults: `MaxLinks` (100,000 link
annotations across all pages), `MaxOutlines` (10,000 bookmarks), `MaxOutlineDepth` (8 levels, matching
`PdfOutline.MaximumDepth`) and `MaxXmpBytes` (16 MiB). A limit is checked when the link, bookmark or packet
is added, so a report fails at the offending page rather than after writing the document. The
`MaxPageContentBytes` and `MaxPages` limits and all cancellation, backpressure and partial-output rules
above apply unchanged while completion writes the XMP, outline and annotation objects. Links, page link
ranges and bookmarks are held in compact chunked structs (no per-entry destination/dictionary graph) and
completion serializes annotations, outline entries and the XMP stream directly into reusable buffers, so a
1,000-page report with 1,000 links, 11 bookmarks and XMP allocates about 541–769 KiB in total and adds
about 261–270 KiB of navigation state over the plain statement (`docs/measurements.md` section 17, issue
#77). Retained state still scales with the number of links/bookmarks and their string lengths; the quotas
above are the hard caps. Byte output is unchanged from 1.14.0 for the same fixed metadata.

The shared report page surface is wired to these writer-level methods. A report link annotation paint
on the surface becomes `PdfStreamingPage.AddLink` for the active page (a URI action or a `GoTo` action
to the resolved target page and top-left corner), and a heading bookmark becomes
`PdfStreamingDocumentWriter.AddBookmark` with its normalized nesting level and open state. The builder
adapter records the same link annotation on the page canvas for `PdfAuthoringWriter` to write in the
page's `/Annots`, and appends heading bookmarks to the builder outline, so one report model keeps one
navigation model across both backends without exposing streaming internals to layout code. The rich flow
report constructs of Chapter 28 (inline URL and anchor links, anchors/cross-references, heading
bookmarks and tables of contents) use this path; existing streamed documents that use none of these
methods keep byte-identical output.

## An XMP packet, bookmarks and imported pages

```csharp
var document = PdfDocumentBuilder.Create()
    .WithXmp(xmpPacket)                       // the catalog's /Metadata stream, byte for byte
    .WithOutline(
    [
        new PdfOutlineItem { Title = "Couverture", Destination = new PdfDestination { PageNumber = 1 } },
        new PdfOutlineItem
        {
            Title = "Sommaire",
            Destination = new PdfDestination { PageNumber = 2 },
            IsOpen = false,
            Children =
            [
                new PdfOutlineItem { Title = "Totaux", Destination = new PdfDestination { PageNumber = 2 } },
            ],
        },
        new PdfOutlineItem { Title = "Site", Destination = new PdfDestination { Uri = "https://example.com" } },
    ])
    .AddPage(PdfPageSize.A4, page => ...)
    .AddPage(PdfPageSize.A5, page => ...)
    .ImportPage(PdfFileSource.From("annexe.pdf"), 1);
```

`WithXmp` takes a packet as bytes, or as the `PdfXmpMetadata` a reader returned, and writes it to the
catalog's `/Metadata` stream exactly as it was given and uncompressed — a validator compares the bytes it
reads with the ones a producer signed, and PDF/A-1 forbids compressing them. Bytes that contain neither
an `x:xmpmeta` nor an `rdf:RDF` element are refused at the call rather than written as metadata. It is
how a caller carries a profile or a schema the library does not build itself. `PdfStreamingDocumentWriter`
has the same two `WithXmp` overloads with the same validation and byte-for-byte storage.

`WithOutline` writes the bookmark tree, nesting included. A destination is a one-based page number of
*this* document, a URL, or nothing; `IsOpen` states whether a viewer shows the children. Because pages can
still be added after the outline is set, the page numbers are checked when the document is written: a
bookmark that names a page the document does not have is refused there instead of being written dangling.
A destination that states an `Area` becomes `/XYZ` at its top-left corner with the zoom left to the
viewer; an external file destination, or a name that no table in the document resolves, is refused with
`PdfUnsupportedFeatureException`.

`ImportPage` and `ImportPages` copy pages out of another document: the same copy a merge performs, on one
page or one range. The source is read when the call is made, so a document that cannot be read, needs a
password, or has no such page fails there and not when the result is written. The copy keeps its content,
its resources, its annotations, its rotation and its geometry, and states on itself the attributes it
inherited from its own page tree, because the authored document has a single flat one. A link or a
bookmark that points at a page that was not imported points at the imported page rather than at nothing.

## What it deliberately does not do

This is an authoring API for fixed-position content, not a general page-flow engine. Text wraps, aligns
and justifies inside a column — Chapter 16 — but the builder has no table, list, page break or column set
of its own: the optional `PdfReportLayout` layer in Chapter 28 adds flowing paragraphs, simple fixed-column
tables (including styled visual tables with fills, borders, spans, images and custom cells), repeating
table headers, page templates with bands/backgrounds/watermarks, report-local sections, composition blocks
with keep/break constraints and a closing block on top of it, and its rich flow layer adds inline styled
runs, lists, multi-column sections, callout/quote boxes, captioned figures, summary panels, footnotes,
links, anchors, heading bookmarks and tables of contents. What remains outside is text shaping
(kerning and ligatures come from the font program, not from this library), hyphenation, text wrapped
around images, complex-script shaping and bidirectional reordering, form authoring, redaction and
encryption of the authored page. SVG is not embedded, and neither is any format beyond the PNG, JPEG, BMP
and GIF described in Chapter 17: a caller that has another format re-saves it. A document that needs any
of those is better produced by a reporting library; SharpCorePDF can still merge the result.

Fixed-position **vector drawing** is part of this surface: lines, rectangles, ellipses, arbitrary paths of
move/line/curve/close segments, filled or stroked with a colour and an alpha, dashed strokes, clipping and
a saved graphics state. What it is not is a shape model with a scene graph: you place shapes at
coordinates. Chapter 15 covers that surface in full — coordinates, style, clip, transforms and the state.
Every shape is written into the page's content stream in the order you call it, so later shapes paint over
earlier ones.

The authored page is written as PDF 1.7 with a classic cross-reference table, content streams left
uncompressed by default or Flate-compressed when `ContentCompression` selects it, and Flate-compressed
image and font streams. The authoring surface does not itself claim PDF/A or PDF/UA conformance; use
`PdfAWriter` for an archival conversion. The streaming writer writes fixed-position drawn pages, links,
bookmarks, document information and an optional XMP packet; it still does not import pages. A streamed
document carrying links, an outline and a caller-supplied XMP packet converts to PDF/A with the same
`PdfAWriter` path: the caller's packet is replaced by the profile packet, links and bookmarks survive the
rewrite, and the result validates with veraPDF (see `docs/measurements.md` section 17). `PdfReportLayout` (Chapter 28) streams its paragraphs, tables, templates, sections, closing and composition blocks, bands and rich flow blocks through this writer with `RenderAsync`/`RenderToWriterAsync`, including link annotations, heading bookmarks and two-pass table-of-contents and anchor page numbers.
The report flow path builds on the same forward-only writer: `PdfReportLayout` rich-flow planning reuses
pooled wrapping workspaces and the streaming page writes lines, rectangles, paths and clips directly into
the content-stream buffer while caching image keys, so the 1,000-page mixed rich-flow workload allocates
about 9.6 KB per page (9,571 KB total, 10 MiB hard budget; ADR-0016 and `docs/measurements.md` section 18).
Styled visual tables likewise pool page-cell snapshots, reuse style/paint/border-cache entries and serialize
rectangles, border lines and rectangular clips directly, keeping the 1,000-page styled statement at about
66 KiB per page (67,957 KB total; 135,698 KB for 2,000 pages) under a 100 KiB/page hard budget (ADR-0016
and `docs/measurements.md` sections 19 and 21).
Detailed capacity and quota notes stay in Chapter 28.

## The surface at a glance

| Member | What it does |
| --- | --- |
| `PdfDocumentBuilder.Create(options?)` | Starts a document; the options control the date, the identifier, the producer and `ContentCompression` (`None` by default, or `Flate`). |
| `PdfStreamingDocumentWriter.Create(destination, options?)` | Starts a forward-only bounded-memory document over a caller-owned stream; `BeginPage` / `CompletePageAsync` write each page once, `CompleteAsync` finishes and validates the file. |
| `PdfStreamingPage` | The fixed-position drawing surface of one streamed page, with the same calls as `PdfPageCanvas`, a `ReadOnlySpan<char>` `DrawText` overload and `AddLink` for forward-only link annotations. |
| `PdfStreamingWriterOptions` | Sets `Authoring`, `LeaveOpen`, `BufferSize`, `MaxPages`, `MaxPageContentBytes`, `MaxLinks`, `MaxOutlines`, `MaxOutlineDepth` and `MaxXmpBytes`. |
| `PdfStreamingPage.AddLink(...)` | Adds an external URL or internal page/coordinate link annotation on a streamed page; resolved at completion. |
| `PdfStreamingDocumentWriter.WithOutline(...)` / `AddOutlineItem(...)` / `AddBookmark(...)` | Collects the bounded bookmark tree and streamed heading levels; written at completion. |
| `PdfStreamingDocumentWriter.WithXmp(...)` | Writes an XMP packet at completion, with the same validation as the builder. |
| `PdfReportLayout` (Chapter 28) | Flows paragraphs, tables, templates, sections, closing and composition blocks, bands and rich flow blocks (inline runs, lists, columns, boxes, figures, footnotes, links, anchors, bookmarks and tables of contents) through `PdfDocumentBuilder` (`Render`) or bounded-memory streaming (`RenderAsync` / `RenderToWriterAsync`). |
| `PdfReportStreamingOptions` | Wraps `PdfStreamingWriterOptions` and adds report pass mode, metadata, plan/work/resource quotas and a deadline. |
| `WithMetadata(metadata)` | Sets title, author, subject, keywords, creator, dates and custom entries. |
| `WithXmp(packet)` / `WithXmp(xmpMetadata)` | Writes an XMP packet into the catalog exactly as given. |
| `WithOutline(bookmarks)` | Writes the bookmark tree, with nesting, open state and page or URL destinations. |
| `AddPage(size, draw?)` | Adds a page; `draw` receives a `PdfPageCanvas`, or `null` leaves the page blank. |
| `ImportPage(source, pageNumber)` / `ImportPages(source, range)` | Copies pages out of another document, with their content, resources, annotations and geometry. |
| `PdfPageCanvas.DrawText(text, x, y, typeface, size, color?)` | Draws one line at a baseline, in points, top-left origin. |
| `PdfPageCanvas.DrawTextLayout(layout, origin)` | Draws every line of a `PdfTextLayout`, the top-left corner of its box at `origin`. |
| `PdfImage.Open(bytes)` | Reads a PNG, JPEG, BMP or GIF file; the `FromPng`, `FromJpeg`, `FromBmp` and `FromGif` factories state the format. |
| `PdfPageCanvas.DrawImage(image, x, y, width, height)` | Draws an image — bytes or a `PdfImage` — at an explicit size. |
| `PdfPageCanvas.DrawImage(image, x, y)` | Draws an image at the size the file's resolution states, one point per pixel when it states none. |
| `PdfPageCanvas.DrawLine(from, to, stroke)` | Draws one stroked segment. |
| `PdfPageCanvas.DrawRectangle(rect, fill?, stroke?)` | Fills and/or strokes a rectangle. |
| `PdfPageCanvas.DrawEllipse(bounds, fill?, stroke?)` | Fills and/or strokes an ellipse inside a box. |
| `PdfPageCanvas.DrawPath(path, fill?, stroke?)` | Fills and/or strokes a path of `PdfPathSegment` moves, lines, curves and closes. |
| `PdfPageCanvas.SetClip(path, fillRule?)` | Restricts everything drawn afterwards to a path. |
| `PdfPageCanvas.SaveState()` / `RestoreState()` | Brackets a change of fill, stroke, clip or transform. |
| `PdfTypeface.Standard(font)` | Selects one of the twelve standard fonts. |
| `PdfTypeface.FromTrueType(bytes)` | Embeds and subsets a TrueType program. |
| `PdfTypeface.Measure(text, size)` / `.Metrics` | The width of a line in points, and the face's vertical metrics in font units (Chapter 16). |
| `PdfTextLayouter.Layout(text, style, options)` | Wraps a paragraph into a `PdfTextLayout` that fits a width (Chapter 16). |
| `PdfColor.FromRgb(...)` / `FromHex(...)` | Selects a text colour. |
| `PdfPaint(color, alpha?, fillRule?)` / `PdfStroke(paint, width, …)` | States a fill, a stroke, their transparency and their dash pattern. |
| `ToArray()` / `SaveAsync(stream)` / `Build(name)` | Writes the document to bytes, to a stream, or as a merge source. |
