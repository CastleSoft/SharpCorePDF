using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The framing a JPEG 2000 payload states about its image, before any sample is decoded.
/// </summary>
/// <param name="Width">The image width in samples, from <c>SIZ</c> (<c>Xsiz − XOsiz</c>).</param>
/// <param name="Height">The image height in samples, from <c>SIZ</c> (<c>Ysiz − YOsiz</c>).</param>
/// <param name="Components">The number of components <c>Csiz</c> states.</param>
/// <param name="BitsPerComponent">The precision of the first component, from its <c>Ssiz</c>.</param>
/// <param name="HasUniformPrecision">Whether every component states that same precision.</param>
/// <param name="DecompositionLevels">The wavelet decomposition levels <c>COD</c> states.</param>
/// <param name="UsesReversibleWavelet">Whether <c>COD</c> selects the 5/3 reversible transform.</param>
/// <param name="UsesComponentTransform">Whether <c>COD</c> states a multiple-component transform (RCT/ICT).</param>
/// <param name="IsJp2Container">Whether the payload is a JP2 file rather than a raw codestream.</param>
internal readonly record struct JpxImageInfo(
    int Width,
    int Height,
    int Components,
    int BitsPerComponent,
    bool HasUniformPrecision,
    int DecompositionLevels,
    bool UsesReversibleWavelet,
    bool UsesComponentTransform,
    bool IsJp2Container)
{
    /// <inheritdoc />
    public override string ToString() =>
        $"{Width}x{Height}, {Components} component(s), {BitsPerComponent}-bit, " +
        $"{(IsJp2Container ? "JP2" : "J2K")}, {(UsesReversibleWavelet ? "5/3" : "9/7")}";
}

/// <summary>
/// The layout a JPEG 2000 codestream states in its main header, which is everything a sample decoder needs
/// before it reads the first packet.
/// </summary>
/// <param name="CodestreamOffset">Where the codestream starts inside the payload (a JP2 box may lead it).</param>
/// <param name="CodestreamLength">The codestream's length in bytes.</param>
/// <param name="TilePartOffset">Where the first tile-part's <c>SOT</c> sits, or <c>-1</c> when the header states none.</param>
/// <param name="Width">The image width in samples.</param>
/// <param name="Height">The image height in samples.</param>
/// <param name="OriginX">The image's horizontal origin.</param>
/// <param name="OriginY">The image's vertical origin.</param>
/// <param name="TileWidth">The nominal tile width.</param>
/// <param name="TileHeight">The nominal tile height.</param>
/// <param name="TileOriginX">The tile grid's horizontal origin.</param>
/// <param name="TileOriginY">The tile grid's vertical origin.</param>
/// <param name="Components">The per-component precision and subsampling <c>SIZ</c> states.</param>
/// <param name="CodingStyle">The coding-style flags <c>COD</c> states (precincts, <c>SOP</c>, <c>EPH</c>).</param>
/// <param name="ProgressionOrder">The progression order <c>COD</c> states.</param>
/// <param name="Layers">The number of quality layers.</param>
/// <param name="DecompositionLevels">The wavelet decomposition levels.</param>
/// <param name="CodeBlockWidthExponent">The code-block width exponent as <c>COD</c> states it, two below the real one.</param>
/// <param name="CodeBlockHeightExponent">The code-block height exponent as <c>COD</c> states it, two below the real one.</param>
/// <param name="CodeBlockStyle">The code-block style flags.</param>
/// <param name="Reversible">Whether the 5/3 reversible wavelet is selected.</param>
/// <param name="ComponentTransform">Whether a multiple-component transform is stated.</param>
/// <param name="QuantizationStyle">The quantization style <c>QCD</c> states, or <c>-1</c> when it states none.</param>
/// <param name="GuardBits">The number of guard bits <c>QCD</c> states.</param>
/// <param name="SubBandExponents">
/// The exponent <c>QCD</c> states for each sub-band, in the marker's order: the LL band once, then HL, LH and HH
/// for each resolution above it. Empty for a quantization style whose exponents are not read yet.
/// </param>
/// <param name="SubBandMantissas">
/// The mantissa <c>QCD</c> states for each sub-band, in the same order; zero for the no-quantization style.
/// </param>
/// <param name="IsJp2Container">Whether the codestream arrived inside a JP2 <c>jp2c</c> box.</param>
/// <param name="HasComponentOverrides">
/// Whether the main header carried a <c>COC</c>, <c>QCC</c>, <c>RGN</c> or <c>POC</c> marker that overrides one
/// component's coding, quantization, region or progression; this build reads the shared <c>COD</c> and <c>QCD</c>.
/// </param>
internal sealed record JpxLayout(
    int CodestreamOffset,
    int CodestreamLength,
    int TilePartOffset,
    int Width,
    int Height,
    int OriginX,
    int OriginY,
    int TileWidth,
    int TileHeight,
    int TileOriginX,
    int TileOriginY,
    JpxComponent[] Components,
    int CodingStyle,
    int ProgressionOrder,
    int Layers,
    int DecompositionLevels,
    int CodeBlockWidthExponent,
    int CodeBlockHeightExponent,
    int CodeBlockStyle,
    bool Reversible,
    bool ComponentTransform,
    int QuantizationStyle,
    int GuardBits,
    int[] SubBandExponents,
    int[] SubBandMantissas,
    bool IsJp2Container,
    bool HasComponentOverrides);

/// <summary>One component's precision and subsampling, as <c>SIZ</c> states them.</summary>
/// <param name="Precision">The sample precision in bits.</param>
/// <param name="Signed">Whether the samples are signed.</param>
/// <param name="HorizontalSubsampling">The component's horizontal subsampling factor.</param>
/// <param name="VerticalSubsampling">The component's vertical subsampling factor.</param>
internal readonly record struct JpxComponent(int Precision, bool Signed, int HorizontalSubsampling, int VerticalSubsampling);

/// <summary>
/// Reads the framing of a JPEG 2000 payload — the JP2 container or the raw codestream — far enough to know
/// the image's geometry, components and coding style without decoding a single sample.
/// </summary>
/// <remarks>
/// <para>
/// A <c>JPXDecode</c> payload in PDF is either a JP2 file or a bare J2K codestream. The main header of that
/// codestream states everything this type answers: <c>SIZ</c> carries the geometry, tile size and
/// per-component precision, <c>COD</c> carries the wavelet (5/3 reversible or 9/7 irreversible) and whether a
/// multiple-component transform applies, and <c>QCD</c> carries the exponents a sample decoder starts from.
/// Decoding the samples — tier-1, tier-2 and the wavelet — is a separate step this type deliberately does not
/// take.
/// </para>
/// <para>
/// Every read is a bounds-checked slice and every failure is a <see langword="false"/>; a truncated, lying or
/// absent marker never throws. That is what lets the reader call this on any payload before deciding whether
/// it is damaged or merely undecoded.
/// </para>
/// </remarks>
internal static class JpxCodestream
{
    private const ushort SocMarker = 0xFF4F;
    private const byte SizMarker = 0x51;
    private const byte CodMarker = 0x52;
    private const byte CocMarker = 0x53;
    private const byte QcdMarker = 0x5C;
    private const byte QccMarker = 0x5D;
    private const byte RgnMarker = 0x5E;
    private const byte PocMarker = 0x5F;
    private const byte SotMarker = 0x90;
    private const byte SodMarker = 0x93;
    private const byte EocMarker = 0xD9;
    private const byte TemMarker = 0x01;
    private const byte FillMarker = 0xFF;
    private const byte ReservedMarker = 0x00;

    /// <summary>Reads the framing of a JPEG 2000 payload.</summary>
    /// <param name="data">The payload: a JP2 file or a raw codestream.</param>
    /// <param name="info">The framing, when one could be read.</param>
    /// <returns><see langword="true"/> when the payload is a well-formed codestream or JP2 file.</returns>
    public static bool TryRead(ReadOnlySpan<byte> data, out JpxImageInfo info)
    {
        info = default;

        if (!TryReadLayout(data, out var layout))
        {
            return false;
        }

        var precision = layout.Components[0].Precision;
        var uniform = true;

        foreach (var component in layout.Components)
        {
            if (component.Precision != precision)
            {
                uniform = false;
                break;
            }
        }

        info = new JpxImageInfo(
            layout.Width,
            layout.Height,
            layout.Components.Length,
            precision,
            uniform,
            layout.DecompositionLevels,
            layout.Reversible,
            layout.ComponentTransform,
            layout.IsJp2Container);

        return true;
    }

    /// <summary>Reads the layout a JPEG 2000 payload states in its main header.</summary>
    /// <param name="data">The payload: a JP2 file or a raw codestream.</param>
    /// <param name="layout">The layout, when the main header could be read to its end.</param>
    /// <returns><see langword="true"/> when the payload states a geometry, a coding style and its components.</returns>
    public static bool TryReadLayout(ReadOnlySpan<byte> data, [NotNullWhen(true)] out JpxLayout? layout)
    {
        layout = null;

        return TryFindCodestream(data, out var offset, out var length, out var isJp2)
            && TryReadMainHeader(data.Slice(offset, length), offset, isJp2, out layout);
    }

    /// <summary>
    /// Determines whether a payload positively identifies itself as JPEG 2000 — a raw codestream's
    /// <c>SOC</c> or a complete JP2 signature box — so a failure to read the rest can be called damage.
    /// </summary>
    /// <param name="data">The payload to inspect.</param>
    /// <returns><see langword="true"/> when the first bytes are a JPEG 2000 signature this library knows.</returns>
    /// <remarks>
    /// A payload that merely has a <c>JPXDecode</c> name but no recognisable signature is left as an
    /// unsupported filter, exactly as an invented filter name is: a reader that cannot even identify the
    /// framing has no evidence the document is damaged, only that it is newer than the reader.
    /// </remarks>
    public static bool LooksLikeJpx(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 2 && BinaryPrimitives.ReadUInt16BigEndian(data) == SocMarker)
        {
            return true;
        }

        // The JP2 signature box is the first box and is exactly twelve bytes: a length, 'jP  ' and a magic.
        return data.Length >= 12
            && BinaryPrimitives.ReadUInt32BigEndian(data) == 12
            && IsBox(data.Slice(4, 4), "jP  ")
            && BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4)) == 0x0D0A870A;
    }

    /// <summary>Finds the codestream a payload carries, whether it is bare or inside a JP2 file.</summary>
    /// <param name="data">The payload.</param>
    /// <param name="offset">Where the codestream starts in the payload.</param>
    /// <param name="length">How many bytes the codestream occupies.</param>
    /// <param name="isJp2">Whether a JP2 container carried it.</param>
    /// <returns><see langword="true"/> when the payload starts a codestream or carries one in a <c>jp2c</c> box.</returns>
    private static bool TryFindCodestream(ReadOnlySpan<byte> data, out int offset, out int length, out bool isJp2)
    {
        offset = 0;
        length = 0;
        isJp2 = false;

        if (data.Length >= 2 && BinaryPrimitives.ReadUInt16BigEndian(data) == SocMarker)
        {
            length = data.Length;
            return true;
        }

        var position = 0;
        var sawSignature = false;

        while (position + 8 <= data.Length)
        {
            var length32 = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position, 4));
            var type = data.Slice(position + 4, 4);

            if (!TryReadBoxLength(data, position, length32, out var boxLength, out var headerLength))
            {
                return false;
            }

            var payload = data.Slice(position + headerLength, (int)boxLength - headerLength);
            var scan = ScanBox(type, payload, ref sawSignature);

            if (scan == BoxScanResult.Failed)
            {
                return false;
            }

            if (scan == BoxScanResult.Codestream)
            {
                offset = position + headerLength;
                length = payload.Length;
                isJp2 = true;
                return true;
            }

            position += (int)boxLength;
        }

        return false;
    }

    private static bool TryReadBoxLength(
        ReadOnlySpan<byte> data,
        int position,
        uint length32,
        out long boxLength,
        out int headerLength)
    {
        headerLength = 8;

        if (length32 == 1)
        {
            if (position + 16 > data.Length)
            {
                boxLength = 0;
                return false;
            }

            var extended = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(position + 8, 8));

            if (extended < 16 || extended > (ulong)(data.Length - position))
            {
                boxLength = 0;
                return false;
            }

            boxLength = (long)extended;
            headerLength = 16;
        }
        else if (length32 == 0)
        {
            boxLength = data.Length - position;
        }
        else
        {
            boxLength = length32;
        }

        return boxLength >= headerLength && boxLength <= data.Length - position;
    }

    private static BoxScanResult ScanBox(ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload, ref bool sawSignature)
    {
        if (IsBox(type, "jP  "))
        {
            if (payload.Length != 4 || BinaryPrimitives.ReadUInt32BigEndian(payload) != 0x0D0A870A)
            {
                return BoxScanResult.Failed;
            }

            sawSignature = true;
            return BoxScanResult.Continue;
        }

        if (!IsBox(type, "jp2c"))
        {
            return BoxScanResult.Continue;
        }

        return sawSignature ? BoxScanResult.Codestream : BoxScanResult.Failed;
    }

    /// <summary>Walks a codestream's main header until <c>SOT</c>, reading <c>SIZ</c>, <c>COD</c> and <c>QCD</c>.</summary>
    /// <param name="data">The codestream, already sliced out of the payload.</param>
    /// <param name="offset">Where the codestream starts in the payload.</param>
    /// <param name="isJp2">Whether the codestream came from a JP2 <c>jp2c</c> box.</param>
    /// <param name="layout">The layout, when the markers this type needs were all read.</param>
    /// <returns><see langword="true"/> when <c>SIZ</c> and <c>COD</c> were both read before the tile data.</returns>
    private static bool TryReadMainHeader(
        ReadOnlySpan<byte> data,
        int offset,
        bool isJp2,
        [NotNullWhen(true)] out JpxLayout? layout)
    {
        layout = null;

        if (data.Length < 4 || BinaryPrimitives.ReadUInt16BigEndian(data) != SocMarker)
        {
            return false;
        }

        var state = new MainHeaderState
        {
            Offset = offset,
            Length = data.Length,
            IsJp2 = isJp2,
        };

        var position = 2;

        while (position + 2 <= data.Length)
        {
            if (data[position] != FillMarker)
            {
                return false;
            }

            var marker = data[position + 1];

            if (marker == FillMarker)
            {
                position++;
                continue;
            }

            if (marker == ReservedMarker)
            {
                return false;
            }

            if (marker == SotMarker)
            {
                state.TilePartOffset = position;
                return state.TryBuild(out layout);
            }

            if (marker is SodMarker or EocMarker)
            {
                return state.TryBuild(out layout);
            }

            if (marker == TemMarker || (marker >= 0xD0 && marker <= 0xD7))
            {
                position += 2;
                continue;
            }

            if (!TryReadMainHeaderSegment(data, marker, ref position, state))
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryReadMainHeaderSegment(
        ReadOnlySpan<byte> data,
        byte marker,
        ref int position,
        MainHeaderState state)
    {
        if (position + 4 > data.Length)
        {
            return false;
        }

        var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position + 2, 2));

        if (segmentLength < 2 || position + 2 + segmentLength > data.Length)
        {
            return false;
        }

        var segment = data.Slice(position + 4, segmentLength - 2);

        if (!ApplyMainHeaderSegment(marker, segment, state))
        {
            return false;
        }

        position += 2 + segmentLength;
        return true;
    }

    private static bool ApplyMainHeaderSegment(
        byte marker,
        ReadOnlySpan<byte> segment,
        MainHeaderState state)
    {
        if (marker == SizMarker)
        {
            if (!TryReadSiz(segment, out var siz))
            {
                return false;
            }

            state.Siz = siz;
            state.SawSiz = true;
            return true;
        }

        if (marker == CodMarker)
        {
            if (!TryReadCod(segment, out var cod))
            {
                return false;
            }

            state.Cod = cod;
            state.SawCod = true;
            return true;
        }

        if (marker == QcdMarker)
        {
            if (!TryReadQcd(segment, out var qcd))
            {
                return false;
            }

            state.Qcd = qcd;
            state.SawQcd = true;
            return true;
        }

        if (marker is CocMarker or QccMarker or RgnMarker or PocMarker)
        {
            // The marker's segment is skipped here; its effect is per-component or per-order, which the
            // sample decoder refuses rather than silently ignoring.
            state.HasComponentOverrides = true;
        }

        return true;
    }

    /// <summary>Reads the geometry, tile size and per-component precision a <c>SIZ</c> segment states.</summary>
    /// <param name="segment">The segment's payload, after its length field.</param>
    /// <param name="siz">The geometry, when the segment is well formed.</param>
    /// <returns><see langword="true"/> when the segment states a positive image and at least one component.</returns>
    private static bool TryReadSiz(ReadOnlySpan<byte> segment, out SizFields siz)
    {
        siz = default;

        // The segment lists its fields in a fixed order: the register set, the image and offset extents,
        // the tile extents and the component count, followed by one precision triple per component.
        if (segment.Length < 36)
        {
            return false;
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(34, 2));

        if (count == 0 || segment.Length < 36 + (3 * count))
        {
            return false;
        }

        var width = (long)BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(2, 4))
            - BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(10, 4));
        var height = (long)BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(6, 4))
            - BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(14, 4));

        if (width <= 0 || height <= 0 || width > int.MaxValue || height > int.MaxValue)
        {
            return false;
        }

        var tileWidth = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(18, 4));
        var tileHeight = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(22, 4));
        var originX = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(10, 4));
        var originY = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(14, 4));
        var tileOriginX = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(26, 4));
        var tileOriginY = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(30, 4));

        if (tileWidth == 0 || tileHeight == 0
            || originX > int.MaxValue || originY > int.MaxValue
            || tileOriginX > int.MaxValue || tileOriginY > int.MaxValue)
        {
            return false;
        }

        var components = new JpxComponent[count];

        for (var index = 0; index < count; index++)
        {
            var at = 36 + (3 * index);
            var subsamplingX = segment[at + 1];
            var subsamplingY = segment[at + 2];

            if (subsamplingX == 0 || subsamplingY == 0)
            {
                return false;
            }

            components[index] = new JpxComponent(
                (segment[at] & 0x7F) + 1,
                (segment[at] & 0x80) != 0,
                subsamplingX,
                subsamplingY);
        }

        siz = new SizFields(
            (int)width,
            (int)height,
            (int)originX,
            (int)originY,
            (int)tileWidth,
            (int)tileHeight,
            (int)tileOriginX,
            (int)tileOriginY,
            components);

        return true;
    }

    /// <summary>Reads the coding style, geometry and wavelet a <c>COD</c> segment states.</summary>
    /// <param name="segment">The segment's payload, after its length field.</param>
    /// <param name="cod">The coding style, when the segment is well formed.</param>
    /// <returns><see langword="true"/> when the segment states a defined transform and component transform.</returns>
    private static bool TryReadCod(ReadOnlySpan<byte> segment, out CodFields cod)
    {
        cod = default;

        // The segment lists its fields in a fixed order: the coding-style flags, the progression order,
        // the layer count, the component transform, the decomposition levels, the block exponents, the
        // code-block style and the wavelet transform.
        if (segment.Length < 10)
        {
            return false;
        }

        var componentTransform = segment[4];
        var transform = segment[9];

        if (componentTransform > 1 || transform > 1)
        {
            return false;
        }

        cod = new CodFields(
            segment[0],
            segment[1],
            BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(2, 2)),
            componentTransform == 1,
            segment[5],
            segment[6],
            segment[7],
            segment[8],
            transform == 1);

        return true;
    }

    /// <summary>Reads the quantization style and the sub-band exponents a <c>QCD</c> segment states.</summary>
    /// <param name="segment">The segment's payload, after its length field.</param>
    /// <param name="qcd">The quantization, when the segment is well formed.</param>
    /// <returns><see langword="true"/> when the segment states a defined style.</returns>
    private static bool TryReadQcd(ReadOnlySpan<byte> segment, out QcdFields qcd)
    {
        qcd = default;

        if (segment.Length < 2)
        {
            return false;
        }

        // A guarded, no-quantization segment states one byte for every sub-band: the exponent in the top
        // five bits and a zero mantissa below them.
        var style = segment[0] & 0x1F;
        var guardBits = (segment[0] >> 5) & 0x07;

        if (!TryReadQuantizationTables(segment, style, out var exponents, out var mantissas))
        {
            return false;
        }

        qcd = new QcdFields(style, guardBits, exponents, mantissas);
        return true;
    }

    private static bool TryReadQuantizationTables(
        ReadOnlySpan<byte> segment,
        int style,
        out int[] exponents,
        out int[] mantissas)
    {
        exponents = [];
        mantissas = [];

        if (style == 0)
        {
            exponents = new int[segment.Length - 1];
            mantissas = new int[segment.Length - 1];

            for (var index = 0; index < exponents.Length; index++)
            {
                exponents[index] = segment[index + 1] >> 3;
            }

            return true;
        }

        if (style == 1)
        {
            if (segment.Length != 3)
            {
                return false;
            }

            var value = BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(1, 2));
            exponents = [value >> 11];
            mantissas = [value & 0x7FF];
            return true;
        }

        return style != 2 || TryReadExpoundedTables(segment, out exponents, out mantissas);
    }

    private static bool TryReadExpoundedTables(
        ReadOnlySpan<byte> segment,
        out int[] exponents,
        out int[] mantissas)
    {
        exponents = [];
        mantissas = [];

        if ((segment.Length - 1) % 2 != 0 || segment.Length < 3)
        {
            return false;
        }

        var count = (segment.Length - 1) / 2;
        exponents = new int[count];
        mantissas = new int[count];

        for (var index = 0; index < count; index++)
        {
            var value = BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(1 + (2 * index), 2));
            exponents[index] = value >> 11;
            mantissas[index] = value & 0x7FF;
        }

        return true;
    }

    /// <summary>Compares a four-byte box type against its ASCII spelling.</summary>
    /// <param name="type">The four bytes the box states.</param>
    /// <param name="name">The four characters to compare against.</param>
    /// <returns><see langword="true"/> when the two are the same four ASCII bytes.</returns>
    private static bool IsBox(ReadOnlySpan<byte> type, ReadOnlySpan<char> name)
    {
        if (type.Length != 4 || name.Length != 4)
        {
            return false;
        }

        for (var index = 0; index < 4; index++)
        {
            if (type[index] != (byte)name[index])
            {
                return false;
            }
        }

        return true;
    }

    private sealed class MainHeaderState
    {
        public required int Offset { get; init; }

        public required int Length { get; init; }

        public required bool IsJp2 { get; init; }

        public SizFields Siz { get; set; }

        public CodFields Cod { get; set; }

        public QcdFields Qcd { get; set; }

        public bool SawSiz { get; set; }

        public bool SawCod { get; set; }

        public bool SawQcd { get; set; }

        public bool HasComponentOverrides { get; set; }

        public int TilePartOffset { get; set; } = -1;

        public bool TryBuild([NotNullWhen(true)] out JpxLayout? layout)
        {
            if (!SawSiz || !SawCod)
            {
                layout = null;
                return false;
            }

            return Build(out layout);
        }

        private bool Build([NotNullWhen(true)] out JpxLayout? layout)
        {
            var qcd = Qcd;
            var exponents = SawQcd ? qcd.Exponents : [];
            var mantissas = SawQcd ? qcd.Mantissas : [];

            if (SawQcd && qcd.Style == 1 && Cod.DecompositionLevels >= 0)
            {
                var bandCount = 1 + (3 * Cod.DecompositionLevels);
                var derivedExponents = new int[bandCount];
                var derivedMantissas = new int[bandCount];

                for (var index = 0; index < bandCount; index++)
                {
                    derivedExponents[index] = index == 0
                        ? qcd.Exponents[0]
                        : Math.Max(qcd.Exponents[0] - ((index - 1) / 3), 0);
                    derivedMantissas[index] = qcd.Mantissas[0];
                }

                exponents = derivedExponents;
                mantissas = derivedMantissas;
            }

            layout = new JpxLayout(
                Offset,
                Length,
                TilePartOffset,
                Siz.Width,
                Siz.Height,
                Siz.OriginX,
                Siz.OriginY,
                Siz.TileWidth,
                Siz.TileHeight,
                Siz.TileOriginX,
                Siz.TileOriginY,
                Siz.Components,
                Cod.CodingStyle,
                Cod.ProgressionOrder,
                Cod.Layers,
                Cod.DecompositionLevels,
                Cod.CodeBlockWidthExponent,
                Cod.CodeBlockHeightExponent,
                Cod.CodeBlockStyle,
                Cod.Reversible,
                Cod.ComponentTransform,
                SawQcd ? qcd.Style : -1,
                qcd.GuardBits,
                exponents,
                mantissas,
                IsJp2,
                HasComponentOverrides);

            return true;
        }
    }

    /// <summary>The fields a <c>SIZ</c> segment carries that this type answers with.</summary>
    /// <param name="Width">The image width in samples.</param>
    /// <param name="Height">The image height in samples.</param>
    /// <param name="OriginX">The image's horizontal origin.</param>
    /// <param name="OriginY">The image's vertical origin.</param>
    /// <param name="TileWidth">The nominal tile width.</param>
    /// <param name="TileHeight">The nominal tile height.</param>
    /// <param name="TileOriginX">The tile grid's horizontal origin.</param>
    /// <param name="TileOriginY">The tile grid's vertical origin.</param>
    /// <param name="Components">The per-component precision and subsampling.</param>
    private readonly record struct SizFields(
        int Width,
        int Height,
        int OriginX,
        int OriginY,
        int TileWidth,
        int TileHeight,
        int TileOriginX,
        int TileOriginY,
        JpxComponent[] Components);

    /// <summary>The fields a <c>COD</c> segment carries that this type answers with.</summary>
    /// <param name="CodingStyle">The coding-style flags: precincts, <c>SOP</c> and <c>EPH</c>.</param>
    /// <param name="ProgressionOrder">The progression order.</param>
    /// <param name="Layers">The number of quality layers.</param>
    /// <param name="ComponentTransform">Whether a multiple-component transform is stated.</param>
    /// <param name="DecompositionLevels">The wavelet decomposition levels.</param>
    /// <param name="CodeBlockWidthExponent">The code-block width exponent, two below the real one.</param>
    /// <param name="CodeBlockHeightExponent">The code-block height exponent, two below the real one.</param>
    /// <param name="CodeBlockStyle">The code-block style flags.</param>
    /// <param name="Reversible">Whether the 5/3 reversible wavelet is selected.</param>
    private readonly record struct CodFields(
        int CodingStyle,
        int ProgressionOrder,
        int Layers,
        bool ComponentTransform,
        int DecompositionLevels,
        int CodeBlockWidthExponent,
        int CodeBlockHeightExponent,
        int CodeBlockStyle,
        bool Reversible);

    /// <summary>The fields a <c>QCD</c> segment carries that this type answers with.</summary>
    /// <param name="Style">The quantization style: <c>0</c> none, <c>1</c> scalar derived, <c>2</c> scalar expounded.</param>
    /// <param name="GuardBits">The number of guard bits.</param>
    /// <param name="Exponents">The exponent of each sub-band, in the marker's order.</param>
    /// <param name="Mantissas">The mantissa of each sub-band, in the marker's order.</param>
    private readonly record struct QcdFields(int Style, int GuardBits, int[] Exponents, int[] Mantissas);

    private enum BoxScanResult
    {
        Continue,
        Failed,
        Codestream,
    }
}
