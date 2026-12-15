using System.Buffers.Binary;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the JPEG 2000 framing reader: the geometry, components and coding style a JP2 container or a raw
/// codestream states, and the one behaviour it changes in the reader — a broken codestream is damage, not an
/// unsupported filter.
/// </summary>
/// <remarks>
/// The payloads here are marker segments built by hand rather than a committed JPEG 2000 file, because this
/// increment reads framing and never a sample: a well-formed <c>SIZ</c> and <c>COD</c> are enough to prove what
/// the parser answers and what it refuses. Decoding samples is the next increment and is not claimed by these
/// tests.
/// </remarks>
public sealed class PdfJpxFilterTests
{
    /// <summary>A raw codestream states its geometry, component count and precision in its main header.</summary>
    [Fact]
    public void Reads_the_geometry_of_a_raw_codestream()
    {
        var info = Read(Codestream(640, 480, components: 1, precision: 8));

        Assert.Equal(640, info.Width);
        Assert.Equal(480, info.Height);
        Assert.Equal(1, info.Components);
        Assert.Equal(8, info.BitsPerComponent);
        Assert.True(info.HasUniformPrecision);
        Assert.True(info.UsesReversibleWavelet);
        Assert.False(info.UsesComponentTransform);
        Assert.False(info.IsJp2Container);
    }

    /// <summary>The component count is whatever <c>Csiz</c> states, not a colour-space guess.</summary>
    [Fact]
    public void Reads_the_component_count_a_codestream_states()
    {
        Assert.Equal(3, Read(Codestream(1, 1, components: 3, precision: 8)).Components);
        Assert.Equal(4, Read(Codestream(1, 1, components: 4, precision: 8)).Components);
    }

    /// <summary>An irreversible codestream says so, and carries the component transform it states.</summary>
    [Fact]
    public void Reads_the_irreversible_wavelet_and_the_component_transform()
    {
        var info = Read(Codestream(16, 16, components: 3, precision: 8, reversible: false, componentTransform: true));

        Assert.False(info.UsesReversibleWavelet);
        Assert.True(info.UsesComponentTransform);
    }

    /// <summary>A codestream whose components differ in precision is reported, not rounded to the first.</summary>
    [Fact]
    public void Reports_components_that_do_not_share_one_precision()
    {
        var info = Read(Codestream(16, 16, components: 2, precision: 8, precisions: [8, 12]));

        Assert.False(info.HasUniformPrecision);
        Assert.Equal(8, info.BitsPerComponent);
    }

    /// <summary>A JP2 file is framing around the same codestream, so it reads to the same geometry.</summary>
    [Fact]
    public void Reads_a_jp2_container_around_the_same_codestream()
    {
        var raw = Codestream(320, 200, components: 3, precision: 8);
        var info = Read(Jp2(raw, 320, 200, components: 3, precision: 8));

        Assert.True(info.IsJp2Container);
        Assert.Equal(320, info.Width);
        Assert.Equal(200, info.Height);
        Assert.Equal(3, info.Components);
    }

    /// <summary>An empty payload is not a codestream, and is refused rather than guessed at.</summary>
    [Fact]
    public void Reads_nothing_from_an_empty_payload() => Assert.False(JpxCodestream.TryRead([], out _));

    /// <summary>A payload that is neither a codestream nor a JP2 file is refused.</summary>
    /// <param name="data">The bytes that are not a readable JPEG 2000 framing.</param>
    [Theory]
    [InlineData(new byte[] { 0x00, 0x01, 0x02, 0x03 })]
    [InlineData(new byte[] { 0xFF, 0x4F })]
    [InlineData(new byte[] { 0x6A, 0x50, 0x20, 0x20, 0, 0, 0, 8, 0, 0, 0, 0 })]
    public void Refuses_a_payload_that_is_not_a_readable_codestream(byte[] data) =>
        Assert.False(JpxCodestream.TryRead(data, out _));

    /// <summary>A codestream cut off inside its <c>SIZ</c> is refused, not read past the end.</summary>
    [Fact]
    public void Refuses_a_codestream_truncated_before_its_header_finishes()
    {
        var full = Codestream(16, 16, components: 1, precision: 8);

        Assert.False(JpxCodestream.TryRead(full.AsSpan(0, 20).ToArray(), out _));
    }

    /// <summary>A <c>SIZ</c> that states no component is malformed and is refused.</summary>
    [Fact]
    public void Refuses_a_siz_that_states_no_component()
    {
        var data = Codestream(16, 16, components: 1, precision: 8);

        // The SIZ segment starts at offset 2; its Csiz field is 38 bytes into the segment.
        data[2 + 38] = 0;
        data[2 + 39] = 0;

        Assert.False(JpxCodestream.TryRead(data, out _));
    }

    /// <summary>A well-formed JPX image keeps its stored bytes and stays undecoded, not damaged.</summary>
    [Fact]
    public void Keeps_a_well_formed_jpx_image_undecoded_but_not_failed()
    {
        var payload = Decode(Codestream(16, 16, components: 1, precision: 8), ("Filter", new PdfName("JPXDecode")));

        Assert.False(payload.IsDecodable);
        Assert.False(payload.Failed);
        Assert.Equal("JPXDecode", payload.Filter);
    }

    /// <summary>A payload that identifies itself as JPEG 2000 but is broken is damage, not "unsupported".</summary>
    [Fact]
    public void Reports_a_broken_jpx_payload_as_damaged()
    {
        // A codestream that begins with SOC and then stops is recognisably JPEG 2000 and unusable.
        var payload = Decode([0xFF, 0x4F, 0x00], ("Filter", new PdfName("JPXDecode")));

        Assert.False(payload.IsDecodable);
        Assert.True(payload.Failed);
    }

    /// <summary>A blob that is not recognisably JPEG 2000 stays unsupported rather than being called damage.</summary>
    [Fact]
    public void Leaves_an_unrecognisable_payload_as_unsupported()
    {
        var payload = Decode([0x00, 0x01, 0x02, 0x03], ("Filter", new PdfName("JPXDecode")));

        Assert.False(payload.IsDecodable);
        Assert.False(payload.Failed);
    }

    /// <summary>A grayscale JP2 written by OpenJPEG through Pillow is framed to its geometry and precision.</summary>
    [Fact]
    public void Reads_a_real_grayscale_jp2()
    {
        var info = Read(File.ReadAllBytes(Fixture("jpx-gray-reversible.jp2")));

        Assert.True(info.IsJp2Container);
        Assert.Equal(16, info.Width);
        Assert.Equal(16, info.Height);
        Assert.Equal(1, info.Components);
        Assert.Equal(8, info.BitsPerComponent);
        Assert.True(info.HasUniformPrecision);
        Assert.True(info.UsesReversibleWavelet);
    }

    /// <summary>A real RGB JP2 reports its three components and reversible wavelet.</summary>
    [Fact]
    public void Reads_a_real_rgb_jp2()
    {
        var info = Read(File.ReadAllBytes(Fixture("jpx-rgb-reversible.jp2")));

        Assert.Equal(16, info.Width);
        Assert.Equal(16, info.Height);
        Assert.Equal(3, info.Components);
        Assert.True(info.UsesReversibleWavelet);
    }

    /// <summary>A real lossy JP2 states the irreversible 9/7 wavelet, not the reversible one.</summary>
    [Fact]
    public void Reads_a_real_lossy_jp2_as_irreversible()
    {
        var info = Read(File.ReadAllBytes(Fixture("jpx-rgb-lossy.jp2")));

        Assert.Equal(3, info.Components);
        Assert.False(info.UsesReversibleWavelet);
    }

    /// <summary>A real raw J2K codestream is read without a JP2 container around it.</summary>
    [Fact]
    public void Reads_a_real_raw_j2k_codestream()
    {
        var info = Read(File.ReadAllBytes(Fixture("jpx-gray-raw.j2k")));

        Assert.False(info.IsJp2Container);
        Assert.Equal(1, info.Components);
        Assert.Equal(16, info.Width);
        Assert.True(info.UsesReversibleWavelet);
    }

    /// <summary>A real tiled JP2 reports the image size (16 × 16), not the 8 × 8 tile size.</summary>
    [Fact]
    public void Reads_a_real_tiled_jp2_with_the_image_geometry()
    {
        var info = Read(File.ReadAllBytes(Fixture("jpx-rgb-tiled.jp2")));

        Assert.Equal(16, info.Width);
        Assert.Equal(16, info.Height);
        Assert.Equal(3, info.Components);
    }

    /// <summary>A JP2 whose signature box uses a 64-bit extended length is still read.</summary>
    [Fact]
    public void Reads_a_jp2_whose_signature_box_uses_an_extended_length()
    {
        var bytes = new List<byte>();
        bytes.AddRange(ExtendedSignatureBox());
        bytes.AddRange(Box(
            "ftyp",
            [(byte)'j', (byte)'p', (byte)'2', (byte)' ', 0, 0, 0, 0, (byte)'j', (byte)'p', (byte)'2', (byte)' ']));
        bytes.AddRange(Box("jp2c", Codestream(16, 16, components: 1, precision: 8)));

        var info = Read([.. bytes]);

        Assert.True(info.IsJp2Container);
        Assert.Equal(16, info.Width);
    }

    /// <summary>A <c>jp2c</c> box whose length is zero runs to the end of the payload and is still read.</summary>
    [Fact]
    public void Reads_a_jp2_whose_codestream_box_runs_to_the_end()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Box("jP  ", [0x0D, 0x0A, 0x87, 0x0A]));
        bytes.AddRange(BoxToEnd("jp2c", Codestream(16, 16, components: 1, precision: 8)));

        var info = Read([.. bytes]);

        Assert.True(info.IsJp2Container);
        Assert.Equal(16, info.Width);
    }

    /// <summary>A <c>SIZ</c> whose tile size is zero is malformed and refused.</summary>
    [Fact]
    public void Refuses_a_siz_whose_tile_size_is_zero()
    {
        var data = Codestream(16, 16, components: 1, precision: 8);

        // The SIZ segment starts at offset 2; XTsiz is 22 bytes into it, so at offset 24 in the codestream.
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(2 + 22, 4), 0);

        Assert.False(JpxCodestream.TryRead(data, out _));
    }

    /// <summary>A <c>SIZ</c> whose image has no area — the offset equals the extent — is refused.</summary>
    [Fact]
    public void Refuses_a_siz_whose_image_has_no_area()
    {
        var data = Codestream(16, 16, components: 1, precision: 8);

        // XOsiz, 14 bytes into the SIZ segment, is set equal to Xsiz so the width is zero.
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(2 + 14, 4), 16);

        Assert.False(JpxCodestream.TryRead(data, out _));
    }

    /// <summary>A <c>COD</c> that states an undefined wavelet transform is malformed and refused.</summary>
    [Fact]
    public void Refuses_a_cod_that_states_an_unknown_wavelet()
    {
        var data = Codestream(16, 16, components: 1, precision: 8);
        var cod = IndexOf(data, [0xFF, 0x52]);
        var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(cod + 2, 2));

        data[cod + 2 + length - 1] = 2;

        Assert.False(JpxCodestream.TryRead(data, out _));
    }

    /// <summary>A <c>COD</c> that states an undefined component transform is malformed and refused.</summary>
    [Fact]
    public void Refuses_a_cod_that_states_an_unknown_component_transform()
    {
        var data = Codestream(16, 16, components: 1, precision: 8);
        var cod = IndexOf(data, [0xFF, 0x52]);

        data[cod + 8] = 2;

        Assert.False(JpxCodestream.TryRead(data, out _));
    }

    /// <summary>A scalar-derived QCD expands its one exponent and mantissa across every band.</summary>
    [Fact]
    public void Reads_a_scalar_derived_qcd_and_expands_its_bands()
    {
        var data = WithQcd(
            Codestream(16, 16, components: 1, precision: 8, reversible: false),
            [0x41, 0x6A, 0x00]);

        Assert.True(JpxCodestream.TryReadLayout(data, out var layout));
        Assert.Equal(1, layout.QuantizationStyle);
        Assert.Equal(2, layout.GuardBits);
        Assert.Equal([13, 13, 13, 13, 12, 12, 12, 11, 11, 11, 10, 10, 10, 9, 9, 9], layout.SubBandExponents);
        Assert.All(layout.SubBandMantissas, mantissa => Assert.Equal(512, mantissa));
    }

    /// <summary>A derived exponent that would fall below zero stops at zero.</summary>
    [Fact]
    public void Floors_a_derived_qcd_exponent_at_zero()
    {
        var data = WithQcd(
            Codestream(16, 16, components: 1, precision: 8, reversible: false),
            [0x41, 0x08, 0x00]);

        Assert.True(JpxCodestream.TryReadLayout(data, out var layout));
        Assert.Equal([1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], layout.SubBandExponents);
    }

    /// <summary>Malformed scalar QCD payloads are refused rather than read past their bytes.</summary>
    /// <param name="payload">The QCD segment payload, style byte first.</param>
    [Theory]
    [InlineData(new byte[] { 0x41, 0x6A, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x42, 0x6F, 0x20, 0x00 })]
    [InlineData(new byte[] { 0x42 })]
    public void Refuses_a_malformed_scalar_qcd(byte[] payload)
    {
        var data = WithQcd(Codestream(16, 16, components: 1, precision: 8, reversible: false), payload);

        Assert.False(JpxCodestream.TryRead(data, out _));
    }

    /// <summary>Only a SOC or a complete signature box identifies a payload as JPEG 2000.</summary>
    [Fact]
    public void Recognises_a_soc_or_a_signature_and_nothing_else()
    {
        Assert.True(JpxCodestream.LooksLikeJpx([0xFF, 0x4F, 0x00]));
        Assert.True(JpxCodestream.LooksLikeJpx(Box("jP  ", [0x0D, 0x0A, 0x87, 0x0A])));
        Assert.False(JpxCodestream.LooksLikeJpx([0x00, 0x01, 0x02, 0x03]));
        Assert.False(JpxCodestream.LooksLikeJpx([0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20]));
    }

    /// <summary>The abbreviated name a document may state is recognised as the same filter.</summary>
    [Fact]
    public void Recognises_the_abbreviated_jpx_name()
    {
        var payload = Decode(Codestream(16, 16, components: 1, precision: 8), ("Filter", new PdfName("JPX")));

        Assert.False(payload.IsDecodable);
        Assert.False(payload.Failed);
        Assert.Equal("JPX", payload.Filter);
    }

    /// <summary>The path of a committed JPEG 2000 fixture.</summary>
    /// <param name="name">The fixture file name.</param>
    /// <returns>The absolute path under the test assets folder.</returns>
    private static string Fixture(string name) => Path.Combine(TestAssets.Folder, "jpx", name);

    /// <summary>Builds a signature box whose length is written as a 64-bit extended length.</summary>
    /// <returns>The twenty-byte box.</returns>
    private static byte[] ExtendedSignatureBox()
    {
        var array = new byte[20];

        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(0, 4), 1);
        array[4] = (byte)'j';
        array[5] = (byte)'P';
        array[6] = (byte)' ';
        array[7] = (byte)' ';
        BinaryPrimitives.WriteUInt64BigEndian(array.AsSpan(8, 8), 20);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(16, 4), 0x0D0A870A);

        return array;
    }

    /// <summary>Builds a box whose length field is zero, meaning it runs to the end of the payload.</summary>
    /// <param name="type">The four-character box type.</param>
    /// <param name="payload">The box's contents.</param>
    /// <returns>The box.</returns>
    private static byte[] BoxToEnd(string type, byte[] payload)
    {
        var array = new byte[8 + payload.Length];

        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(0, 4), 0);

        for (var index = 0; index < 4; index++)
        {
            array[4 + index] = (byte)type[index];
        }

        payload.CopyTo(array, 8);
        return array;
    }

    /// <summary>Finds a marker in a codestream, insisting that the fixture carries it.</summary>
    /// <param name="haystack">The codestream to search.</param>
    /// <param name="needle">The marker bytes to find.</param>
    /// <returns>The index of the first occurrence.</returns>
    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var index = 0; index <= haystack.Length - needle.Length; index++)
        {
            var match = true;

            for (var offset = 0; offset < needle.Length; offset++)
            {
                if (haystack[index + offset] != needle[offset])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return index;
            }
        }

        Assert.Fail("the fixture has to carry the marker");
        return -1;
    }

    /// <summary>Reads a payload, insisting that its framing could be read.</summary>
    /// <param name="data">The JPEG 2000 payload.</param>
    /// <returns>The framing the payload states.</returns>
    private static JpxImageInfo Read(byte[] data)
    {
        Assert.True(JpxCodestream.TryRead(data, out var info));
        return info;
    }

    /// <summary>Builds a raw codestream: <c>SOC</c>, <c>SIZ</c>, <c>COD</c> and the <c>SOT</c> that follows.</summary>
    /// <param name="width">The image width in samples.</param>
    /// <param name="height">The image height in samples.</param>
    /// <param name="components">The number of components.</param>
    /// <param name="precision">The precision every component states unless <paramref name="precisions"/> overrides it.</param>
    /// <param name="reversible">Whether the 5/3 reversible wavelet is stated.</param>
    /// <param name="componentTransform">Whether a multiple-component transform is stated.</param>
    /// <param name="precisions">Per-component precisions, when they are not all the same.</param>
    /// <returns>The codestream.</returns>
    private static byte[] Codestream(
        int width,
        int height,
        int components,
        int precision,
        bool reversible = true,
        bool componentTransform = false,
        int[]? precisions = null)
    {
        var bytes = new List<byte>();

        bytes.AddRange([0xFF, 0x4F]);
        bytes.AddRange(Siz(width, height, components, precision, precisions));
        bytes.AddRange(Cod(reversible, componentTransform));
        bytes.AddRange([0xFF, 0x90]);

        return [.. bytes];
    }

    /// <summary>Inserts a <c>QCD</c> marker segment before a codestream's trailing <c>SOT</c>.</summary>
    /// <param name="codestream">The codestream, ending at <c>SOT</c>.</param>
    /// <param name="payload">The QCD segment payload, style byte first.</param>
    /// <returns>The codestream with the segment inserted.</returns>
    private static byte[] WithQcd(byte[] codestream, byte[] payload)
    {
        var bytes = new List<byte>(codestream.Length + payload.Length + 4);
        bytes.AddRange(codestream.AsSpan(0, codestream.Length - 2).ToArray());
        bytes.AddRange([0xFF, 0x5C]);
        bytes.Add((byte)((payload.Length + 2) >> 8));
        bytes.Add((byte)(payload.Length + 2));
        bytes.AddRange(payload);
        bytes.AddRange([0xFF, 0x90]);
        return [.. bytes];
    }

    /// <summary>Builds a <c>SIZ</c> marker segment.</summary>
    /// <param name="width">The image width in samples.</param>
    /// <param name="height">The image height in samples.</param>
    /// <param name="components">The number of components.</param>
    /// <param name="precision">The precision every component states unless <paramref name="precisions"/> overrides it.</param>
    /// <param name="precisions">Per-component precisions, when they are not all the same.</param>
    /// <returns>The marker segment.</returns>
    private static byte[] Siz(int width, int height, int components, int precision, int[]? precisions)
    {
        var length = 38 + (3 * components);
        var array = new byte[2 + length];

        array[0] = 0xFF;
        array[1] = 0x51;
        BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(2, 2), (ushort)length);
        BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(4, 2), 0);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(6, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(10, 4), (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(14, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(18, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(22, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(26, 4), (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(30, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(34, 4), 0);
        BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(38, 2), (ushort)components);

        for (var index = 0; index < components; index++)
        {
            var offset = 40 + (3 * index);
            var componentPrecision = precisions is { Length: > 0 } && index < precisions.Length
                ? precisions[index]
                : precision;

            array[offset] = (byte)(componentPrecision - 1);
            array[offset + 1] = 1;
            array[offset + 2] = 1;
        }

        return array;
    }

    /// <summary>Builds a <c>COD</c> marker segment.</summary>
    /// <param name="reversible">Whether the 5/3 reversible wavelet is stated.</param>
    /// <param name="componentTransform">Whether a multiple-component transform is stated.</param>
    /// <returns>The marker segment.</returns>
    private static byte[] Cod(bool reversible, bool componentTransform)
    {
        var array = new byte[14];

        array[0] = 0xFF;
        array[1] = 0x52;
        BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(2, 2), 12);
        array[4] = 0;
        array[5] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(6, 2), 1);
        array[8] = (byte)(componentTransform ? 1 : 0);
        array[9] = 5;
        array[10] = 4;
        array[11] = 4;
        array[12] = 0;
        array[13] = (byte)(reversible ? 1 : 0);

        return array;
    }

    /// <summary>Wraps a codestream in the JP2 boxes a producer writes around it.</summary>
    /// <param name="codestream">The codestream the <c>jp2c</c> box carries.</param>
    /// <param name="width">The width the header box states.</param>
    /// <param name="height">The height the header box states.</param>
    /// <param name="components">The component count the header box states.</param>
    /// <param name="precision">The precision the header box states.</param>
    /// <returns>The JP2 file.</returns>
    private static byte[] Jp2(byte[] codestream, int width, int height, int components, int precision)
    {
        var signature = Box("jP  ", [0x0D, 0x0A, 0x87, 0x0A]);
        var fileType = Box(
            "ftyp",
            [(byte)'j', (byte)'p', (byte)'2', (byte)' ', 0, 0, 0, 0, (byte)'j', (byte)'p', (byte)'2', (byte)' ']);

        var header = new byte[14];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), (uint)width);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8, 2), (ushort)components);
        header[10] = (byte)(precision - 1);
        header[11] = 7;
        header[12] = 0;
        header[13] = 0;

        var bytes = new List<byte>();
        bytes.AddRange(signature);
        bytes.AddRange(fileType);
        bytes.AddRange(Box("jp2h", Box("ihdr", header)));
        bytes.AddRange(Box("jp2c", codestream));

        return [.. bytes];
    }

    /// <summary>Builds one ISO base-media box: a length, a four-character type and its payload.</summary>
    /// <param name="type">The four-character box type.</param>
    /// <param name="payload">The box's contents.</param>
    /// <returns>The box.</returns>
    private static byte[] Box(string type, byte[] payload)
    {
        var array = new byte[8 + payload.Length];

        BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(0, 4), (uint)array.Length);

        for (var index = 0; index < 4; index++)
        {
            array[4 + index] = (byte)type[index];
        }

        payload.CopyTo(array, 8);
        return array;
    }

    /// <summary>Builds a stream with the entries a test needs.</summary>
    /// <param name="raw">The raw bytes of the stream.</param>
    /// <param name="entries">The entries of the stream dictionary.</param>
    /// <returns>The stream.</returns>
    private static PdfStream Stream(byte[] raw, params (string Key, PdfObject Value)[] entries)
    {
        var dictionary = new PdfDictionary();

        foreach (var (key, value) in entries)
        {
            dictionary.Set(key, value);
        }

        return new PdfStream(dictionary, raw);
    }

    /// <summary>Decodes a stream against the inline budget a read normally gets.</summary>
    /// <param name="raw">The raw bytes of the stream.</param>
    /// <param name="entries">The entries of the stream dictionary.</param>
    /// <returns>What the decoder produced.</returns>
    private static PdfPayload Decode(byte[] raw, params (string Key, PdfObject Value)[] entries) =>
        PdfImageFilters.Decode(Stream(raw, entries), 1 << 20, "sample.pdf");
}
