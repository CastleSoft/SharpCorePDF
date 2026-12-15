using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the JBIG2 decoder: the one-bit page a generic region is coded in, against the bitmap
/// <c>jbig2dec</c> produced for the committed fixture, and the three answers the filter owes a caller —
/// decoded, a variant this build does not reconstruct, and damage.
/// </summary>
/// <remarks>
/// The fixture is a single-page stream whose page is one MMR (G4) generic region covering it in full,
/// written by <c>docs/tools/make_jbig2_fixtures.py</c> from the committed CCITT strip. The container
/// <c>docker-compose.validation.yml</c> builds decodes it with <c>jbig2dec</c> to exactly the bytes committed
/// beside it, so the segment structure and the bit-sense are validated by an implementation this repository
/// did not write (ADR-005).
/// </remarks>
public sealed class PdfJbig2FilterTests
{
    private const int Width = 16;
    private const int Height = 16;

    /// <summary>The committed page stream: page information, one MMR generic region, end of page.</summary>
    private static readonly byte[] Page = File.ReadAllBytes(Fixture("jbig2-g4.jb2"));

    /// <summary>The bitmap <c>jbig2dec</c> decodes the fixture to.</summary>
    private static readonly byte[] Expected = File.ReadAllBytes(Fixture("jbig2-g4.jb2.expected.bin"));

    /// <summary>The CCITT G4 strip the fixture's generic region carries.</summary>
    private static readonly byte[] G4 = File.ReadAllBytes(Path.Combine(TestAssets.Folder, "ccitt", "ccitt-g4.bin"));

    private static string Fixture(string name) => Path.Combine(TestAssets.Folder, "jbig2", name);

    /// <summary>The generic region covering the page decodes to the bitmap the fixture states.</summary>
    [Fact]
    public void Decodes_a_mmr_generic_region_to_the_bitmap_the_fixture_states()
    {
        var outcome = Jbig2Segments.TryDecode(Page, Width, Height, 1 << 20, out var bitmap, out var length);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(Expected, bitmap);
        Assert.Equal(Width * Height / 8, length);
    }

    /// <summary>Through the filter the page is decodable, and its bytes are the bitmap.</summary>
    [Fact]
    public void Decodes_the_page_through_the_filter()
    {
        var payload = Decode(Page, "JBIG2Decode");

        Assert.True(payload.IsDecodable);
        Assert.False(payload.Failed);
        Assert.False(payload.UnsupportedVariant);
        Assert.Equal(Width * Height / 8, payload.Length);
        Assert.Equal(Expected, payload.Data!.Value.ToArray());
    }

    /// <summary>The abbreviated name a document may state is the same filter.</summary>
    [Fact]
    public void Recognises_the_abbreviated_name()
    {
        var payload = Decode(Page, "JBIG2");

        Assert.True(payload.IsDecodable);
        Assert.Equal(Expected, payload.Data!.Value.ToArray());
    }

    /// <summary>A bitmap above the budget is measured and nothing is kept.</summary>
    [Fact]
    public void Measures_a_bitmap_above_the_budget_without_keeping_it()
    {
        var payload = Decode(Page, "JBIG2Decode", cap: 16);

        Assert.True(payload.IsDecodable);
        Assert.False(payload.Failed);
        Assert.Equal(Width * Height / 8, payload.Length);
        Assert.Null(payload.Data);
    }

    /// <summary>A page coded with one arithmetic (MQ) generic region decodes to the bitmap the fixture states.</summary>
    [Fact]
    public void Decodes_a_page_coded_with_the_arithmetic_region()
    {
        var page = File.ReadAllBytes(Fixture("jbig2-arith.jb2"));

        var outcome = Jbig2Segments.TryDecode(page, Width, Height, 1 << 20, out var bitmap, out var length);
        var payload = Decode(page, "JBIG2Decode");

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(Expected, bitmap);
        Assert.Equal(Width * Height / 8, length);
        Assert.True(payload.IsDecodable);
        Assert.Equal(Expected, payload.Data!.Value.ToArray());
    }

    /// <summary>A page coded with typical prediction decodes to the bitmap the fixture states.</summary>
    [Fact]
    public void Decodes_a_page_coded_with_typical_prediction()
    {
        var page = File.ReadAllBytes(Fixture("jbig2-arith-tpgd.jb2"));

        var outcome = Jbig2Segments.TryDecode(page, Width, Height, 1 << 20, out var bitmap, out _);
        var payload = Decode(page, "JBIG2Decode");

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(Expected, bitmap);
        Assert.True(payload.IsDecodable);
        Assert.Equal(Expected, payload.Data!.Value.ToArray());
    }

    /// <summary>Each smaller template decodes to the bitmap its fixture states, with and without typical prediction.</summary>
    /// <param name="name">The committed fixture: template 1, 2 or 3, plain or with typical prediction.</param>
    [Theory]
    [InlineData("jbig2-arith-t1.jb2")]
    [InlineData("jbig2-arith-t2.jb2")]
    [InlineData("jbig2-arith-t3.jb2")]
    [InlineData("jbig2-arith-t1-tpgd.jb2")]
    [InlineData("jbig2-arith-t2-tpgd.jb2")]
    [InlineData("jbig2-arith-t3-tpgd.jb2")]
    public void Decodes_a_page_coded_with_a_smaller_template(string name)
    {
        var page = File.ReadAllBytes(Fixture(name));
        var expected = File.ReadAllBytes(Fixture(name + ".expected.bin"));

        var outcome = Jbig2Segments.TryDecode(page, Width, Height, 1 << 20, out var bitmap, out _);
        var payload = Decode(page, "JBIG2Decode");

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(expected, bitmap);
        Assert.True(payload.IsDecodable);
        Assert.Equal(expected, payload.Data!.Value.ToArray());
    }

    /// <summary>Typical prediction over non-standard adaptive template pixels is a variant.</summary>
    [Fact]
    public void Reports_typical_prediction_over_non_standard_pixels_as_a_variant()
    {
        var region = new byte[26];
        region[3] = Width;
        region[7] = Height;
        region[17] = 0x08; // template 0, TPGD on, adaptive template pixels all zero

        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, 38, region));
        var payload = Decode(stream, "JBIG2Decode");

        Assert.True(payload.UnsupportedVariant);
        Assert.False(payload.Failed);
    }

    /// <summary>A symbol dictionary a page needs is still a variant.</summary>
    [Fact]
    public void Reports_a_symbol_dictionary_as_a_variant_again()
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, 0, [0, 0, 0, 0]));

        var payload = Decode(stream, "JBIG2Decode");

        Assert.True(payload.UnsupportedVariant);
        Assert.False(payload.Failed);
    }

    /// <summary>An arithmetic region too short to hold its adaptive template pixels is damage.</summary>
    [Fact]
    public void Reports_a_truncated_arithmetic_region_as_damage()
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, 38, Region(Width, Height, mmr: false)));

        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out _, out _));
    }

    /// <summary>A page that needs a symbol dictionary is a variant, not damage and not pixels.</summary>
    [Fact]
    public void Reports_a_symbol_dictionary_as_a_variant()
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, 0, [0, 0, 0, 0]));

        var payload = Decode(stream, "JBIG2Decode");

        Assert.False(payload.IsDecodable);
        Assert.False(payload.Failed);
        Assert.True(payload.UnsupportedVariant);
    }

    /// <summary>A stream cut inside a segment is damage: its bytes identify it and cannot be read.</summary>
    [Fact]
    public void Reports_a_truncated_stream_as_damage()
    {
        var cut = Page[..50];

        var outcome = Jbig2Segments.TryDecode(cut, Width, Height, 1 << 20, out _, out _);
        var payload = Decode(cut, "JBIG2Decode");

        Assert.Equal(Jbig2Outcome.Failed, outcome);
        Assert.False(payload.IsDecodable);
        Assert.True(payload.Failed);
    }

    /// <summary>A page whose stated geometry disagrees with the image dictionary is damage.</summary>
    [Fact]
    public void Reports_a_geometry_disagreement_as_damage()
    {
        var outcome = Jbig2Segments.TryDecode(Page, Width + 1, Height, 1 << 20, out var bitmap, out _);

        Assert.Equal(Jbig2Outcome.Failed, outcome);
        Assert.Null(bitmap);
    }

    /// <summary>An empty payload is not a page stream.</summary>
    [Fact]
    public void Reports_an_empty_payload_as_damage() =>
        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode([], Width, Height, 1 << 20, out _, out _));

    /// <summary>A page information segment that states no area is malformed and refused.</summary>
    [Fact]
    public void Reports_a_page_with_no_area_as_damage()
    {
        var stream = Concat(Segment(0, 48, PageInformation(0, Height)), Segment(1, 49, BigEndian(1)));

        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode(stream, null, null, 1 << 20, out _, out _));
    }

    /// <summary>Segments may use the long forms: a four-byte page association and a long referred-to count.</summary>
    [Fact]
    public void Decodes_a_page_whose_segments_use_the_long_forms()
    {
        var stream = Concat(
            Segment(0, 48, PageInformation(Width, Height), pageFour: true, longReferred: true),
            Segment(1, 38, Concat(Region(Width, Height, mmr: true), G4), pageFour: true),
            Segment(2, 49, BigEndian(1)));

        var outcome = Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out var bitmap, out _);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(Expected, bitmap);
    }

    /// <summary>A page that needs a segment type this slice does not decode is a variant.</summary>
    /// <param name="type">The segment type: a symbol dictionary, a pattern dictionary or a halftone region.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(20)]
    public void Reports_a_page_that_needs_an_undecoded_segment_as_a_variant(int type)
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, type, [0, 0, 0, 0]));

        Assert.Equal(Jbig2Outcome.Variant, Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out _, out _));
    }

    /// <summary>A text region segment too short for its header is damage.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void Reports_a_text_region_shorter_than_its_header_as_damage(int type)
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, type, [0, 0, 0, 0]));

        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out _, out _));
    }

    /// <summary>A page coded as a symbol dictionary and a text region decodes bit-exactly against jbig2dec.</summary>
    [Fact]
    public void Decodes_a_page_coded_with_symbols_and_text()
    {
        var page = File.ReadAllBytes(Fixture("jbig2-symbol.jb2"));
        var expected = File.ReadAllBytes(Fixture("jbig2-symbol.jb2.expected.bin"));

        var outcome = Jbig2Segments.TryDecode(page, 64, 32, 1 << 20, out var bitmap, out var length);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(expected, bitmap);
        Assert.Equal(64 * 32 / 8, length);
    }

    /// <summary>A text region resolves its symbol dictionary from the globals stream.</summary>
    [Fact]
    public void Decodes_a_symbol_page_with_a_globals_stream()
    {
        var globals = File.ReadAllBytes(Fixture("jbig2-symbol-globals.bin"));
        var page = File.ReadAllBytes(Fixture("jbig2-symbol-page.bin"));
        var expected = File.ReadAllBytes(Fixture("jbig2-symbol.jb2.expected.bin"));

        var outcome = Jbig2Segments.TryDecode(globals, page, 64, 32, 1 << 20, out var bitmap, out _);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(expected, bitmap);
    }

    /// <summary>Two regions compose onto one page with the region's external combination operator.</summary>
    [Fact]
    public void Composes_two_regions_onto_a_page_with_the_xor_operator()
    {
        var page = File.ReadAllBytes(Fixture("jbig2-compose.jb2"));
        var expected = File.ReadAllBytes(Fixture("jbig2-compose.jb2.expected.bin"));

        var outcome = Jbig2Segments.TryDecode(page, 32, 16, 1 << 20, out var bitmap, out var length);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(expected, bitmap);
        Assert.Equal(32 * 16 / 8, length);
    }

    /// <summary>The page's default pixel fills the area no region covers and takes part in composition.</summary>
    [Fact]
    public void Starts_a_page_with_its_default_pixel()
    {
        var page = File.ReadAllBytes(Fixture("jbig2-compose-default.jb2"));
        var expected = File.ReadAllBytes(Fixture("jbig2-compose-default.jb2.expected.bin"));

        var outcome = Jbig2Segments.TryDecode(page, 16, 16, 1 << 20, out var bitmap, out _);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(expected, bitmap);
    }

    /// <summary>An end-of-file segment ends the walk without a decodable page.</summary>
    [Fact]
    public void Stops_at_an_end_of_file_segment()
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, 51, []));

        // No page content, so the outcome is a variant — but the stream is parsed, not damaged.
        Assert.Equal(Jbig2Outcome.Variant, Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out _, out _));
    }

    /// <summary>A refinement segment shorter than its header is damage.</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(42)]
    [InlineData(43)]
    public void Reports_a_refinement_region_shorter_than_its_header_as_damage(int type)
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, type, [0, 0, 0, 0]));

        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out _, out _));
    }

    /// <summary>A generic refinement region refines the page buffer with either refinement template.</summary>
    /// <param name="name">The committed refinement fixture.</param>
    [Theory]
    [InlineData("jbig2-refine-t0.jb2")]
    [InlineData("jbig2-refine-t1.jb2")]
    public void Decodes_a_generic_refinement_region(string name)
    {
        var page = File.ReadAllBytes(Fixture(name));
        var expected = File.ReadAllBytes(Fixture(name + ".expected.bin"));

        var outcome = Jbig2Segments.TryDecode(page, 16, 16, 1 << 20, out var bitmap, out var length);

        Assert.Equal(Jbig2Outcome.Decoded, outcome);
        Assert.Equal(expected, bitmap);
        Assert.Equal(16 * 16 / 8, length);
    }

    /// <summary>A generic region shorter than its own header is damage.</summary>
    [Fact]
    public void Reports_a_generic_region_shorter_than_its_header_as_damage()
    {
        var stream = Concat(Segment(0, 48, PageInformation(Width, Height)), Segment(1, 38, [0, 0, 0, 0]));

        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode(stream, Width, Height, 1 << 20, out _, out _));
    }

    /// <summary>A page information segment shorter than its geometry is damage.</summary>
    [Fact]
    public void Reports_a_page_information_shorter_than_its_geometry_as_damage()
    {
        var stream = Concat(Segment(0, 48, [0, 0, 0, 0]), Segment(1, 49, BigEndian(1)));

        Assert.Equal(Jbig2Outcome.Failed, Jbig2Segments.TryDecode(stream, null, null, 1 << 20, out _, out _));
    }

    private static PdfPayload Decode(byte[] raw, string filter, int cap = 1 << 20) =>
        PdfImageFilters.Decode(Stream(raw, filter), cap, "jbig2.pdf");

    private static PdfStream Stream(byte[] raw, string filter)
    {
        var dictionary = new PdfDictionary()
            .SetName("Filter", filter)
            .SetInteger("Width", Width)
            .SetInteger("Height", Height);

        return new PdfStream(dictionary, raw);
    }

    private static byte[] Segment(
        int number,
        int type,
        byte[] data,
        bool pageFour = false,
        bool longReferred = false)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BigEndian(number));
        bytes.Add((byte)((type & 0x3F) | (pageFour ? 0x40 : 0)));

        // Referred-to count and retention flags, then the referred-to numbers (none here), then the page
        // association, then the data length. The short form holds the count in the high three bits.
        if (longReferred)
        {
            // Long form: a four-byte field whose top three bits are 111 and whose low 29 bits are the
            // count; (0 + 1) / 8 = 0 retention-flag bytes follow.
            bytes.AddRange([0xE0, 0x00, 0x00, 0x00]);
        }
        else
        {
            bytes.Add(0x00);                  // short form: count 0 in the high three bits
        }

        if (pageFour)
        {
            bytes.AddRange(BigEndian(1));     // page association, four bytes
        }
        else
        {
            bytes.Add(1);                     // page association, one byte
        }

        bytes.AddRange(BigEndian(data.Length));
        bytes.AddRange(data);

        return [.. bytes];
    }

    private static byte[] PageInformation(int width, int height) =>
        [.. BigEndian(width), .. BigEndian(height), .. BigEndian(0), .. BigEndian(0), 0x00, 0x00, 0x00];

    private static byte[] Region(int width, int height, bool mmr) =>
        [.. BigEndian(width), .. BigEndian(height), .. BigEndian(0), .. BigEndian(0), 0x00, (byte)(mmr ? 1 : 0)];

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new List<byte>();

        foreach (var part in parts)
        {
            result.AddRange(part);
        }

        return [.. result];
    }

    private static byte[] BigEndian(int value) =>
        [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
}
