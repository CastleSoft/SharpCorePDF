using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>One component's decoded samples, with the size that component occupies in the image.</summary>
/// <param name="Width">The component's width in samples.</param>
/// <param name="Height">The component's height in samples.</param>
/// <param name="Samples">The samples, row-major, level-shifted and clamped to the component's precision.</param>
internal sealed record JpxPlane(int Width, int Height, int[] Samples);

/// <summary>The samples a JPEG 2000 payload decodes to, one plane per component.</summary>
/// <param name="Width">The image width in samples.</param>
/// <param name="Height">The image height in samples.</param>
/// <param name="Precision">The precision of the first component.</param>
/// <param name="Planes">The decoded planes, in the order <c>SIZ</c> states.</param>
internal sealed record JpxSampleImage(int Width, int Height, int Precision, JpxPlane[] Planes);

/// <summary>What a JPEG 2000 payload became of the decoder, which is what a caller reports on.</summary>
internal enum JpxSampleOutcome
{
    /// <summary>Every sample the image states was reconstructed.</summary>
    Decoded,

    /// <summary>
    /// The payload is JPEG 2000 and this library has the decoder for it, but the image needs more samples
    /// than the caller's budget allows. Nothing was held, and the payload is not damaged.
    /// </summary>
    TooLarge,

    /// <summary>
    /// The payload is JPEG 2000, and its codestream states a form this build does not reconstruct: a wavelet and
    /// quantization style that disagree, a quantization style beyond scalar derived or expounded, a component
    /// transform outside three components, precinct subdivision, a progression order other than LRCP, a code-block
    /// style beyond the default, subsampled components, a non-zero image or tile origin, a second tile-part for
    /// one tile, per-component overrides, or a component count other than one, three or four. It is not damaged;
    /// it is outside the ported subset.
    /// </summary>
    Variant,

    /// <summary>
    /// The payload identifies itself as JPEG 2000 and cannot be read as one: the data is damage.
    /// </summary>
    Damaged,
}

/// <summary>
/// Reconstructs the samples of a JPEG 2000 payload: the tile-parts, the packets and the code-blocks below them,
/// decoded by <see cref="JpxTier1"/>, lifted by <see cref="JpxWavelet"/> and level-shifted into each component's
/// sample range.
/// </summary>
/// <remarks>
/// <para>
/// This is the slice <see cref="JpxCodestream"/> leaves for later, and it states its own boundary rather than
/// guessing outside it. What it reads is a codestream with the default code-block style, no precinct
/// subdivision, one tile-part per tile, the LRCP progression order, unit subsampling and zero image/tile origins:
/// the reversible 5/3
/// transform with the no-quantization style, or the irreversible 9/7 transform with scalar derived or scalar
/// expounded quantization, and the matching colour transform (RCT or ICT) over three components where the
/// codestream states one. Anything else is refused with <see langword="false"/>, so the caller keeps reporting
/// the pipeline as undecoded rather than as pixels.
/// </para>
/// <para>
/// The tier-1 values arrive in the doubled domain the coder reconstructs in. For the reversible transform they
/// are halved as they are copied into the tile hierarchy, and for the irreversible transform they are multiplied
/// by half the band's quantization step, as the reference decoder does. The inverse wavelet runs over the tile
/// component, the ICT runs across the three floating-point tile components, then the samples are copied to their
/// place, level-shifted, and clamped to the range the component's precision and sign allow.
/// </para>
/// </remarks>
internal static class JpxSamples
{
    /// <summary>The largest number of samples this decoder allocates for one image, so a lying header cannot.</summary>
    private const long MaximumSamples = 1L << 26;

    /// <summary>The number of coding passes a segment of the default code-block style holds.</summary>
    private const int PassesPerSegment = 109;

    /// <summary>Decodes a JPEG 2000 payload to the samples of its components.</summary>
    /// <param name="payload">The payload: a JP2 file or a raw codestream.</param>
    /// <param name="sampleBudget">
    /// The largest number of samples the caller will hold. An image that needs more is refused rather than
    /// allocated, so a header that lies about its geometry cannot size an allocation; zero holds nothing.
    /// </param>
    /// <param name="image">The decoded image, when the payload is within the boundary this type states.</param>
    /// <param name="outcome">What became of the payload: decoded, refused for its size, outside the subset, or damaged.</param>
    /// <returns><see langword="true"/> when every sample the image states was reconstructed.</returns>
    public static bool TryDecode(
        ReadOnlySpan<byte> payload,
        int sampleBudget,
        [NotNullWhen(true)] out JpxSampleImage? image,
        out JpxSampleOutcome outcome)
    {
        image = null;
        outcome = JpxSampleOutcome.Damaged;

        if (!JpxCodestream.TryReadLayout(payload, out var layout))
        {
            return false;
        }

        if (!Supports(layout))
        {
            outcome = JpxSampleOutcome.Variant;
            return false;
        }

        var samples = (long)layout.Width * layout.Height * layout.Components.Length;

        if (sampleBudget <= 0 || samples > sampleBudget || samples > MaximumSamples)
        {
            outcome = JpxSampleOutcome.TooLarge;
            return false;
        }

        outcome = TryDecodeTiles(payload.Slice(layout.CodestreamOffset, layout.CodestreamLength), layout, out image);
        return outcome == JpxSampleOutcome.Decoded;
    }

    /// <summary>Interleaves a decoded image's planes into the one-byte-per-channel form a caller reads.</summary>
    /// <param name="image">An image <see cref="TryDecode"/> returned as <see cref="JpxSampleOutcome.Decoded"/>.</param>
    /// <returns>
    /// <c>Gray8</c>, <c>Rgb24</c> or <c>Cmyk32</c> and the samples interleaved per pixel, top row first.
    /// </returns>
    /// <remarks>
    /// The component count and the plane geometry are already settled by <see cref="TryDecode"/>, so this is
    /// a copy and not a decision: one plane is grey, three are RGB and four are the device samples of a
    /// CMYK image, which this library states rather than converts.
    /// </remarks>
    public static (string Format, ReadOnlyMemory<byte> Pixels) Interleave(JpxSampleImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var planes = image.Planes;
        var channels = planes.Length;
        var format = channels switch
        {
            1 => ImagePixels.Gray8,
            3 => ImagePixels.Rgb24,
            _ => ImagePixels.Cmyk32,
        };

        var pixels = new byte[(long)image.Width * image.Height * channels];
        var target = 0;

        for (var row = 0; row < image.Height; row++)
        {
            for (var column = 0; column < image.Width; column++)
            {
                var index = (row * image.Width) + column;

                for (var component = 0; component < channels; component++)
                {
                    pixels[target++] = (byte)planes[component].Samples[index];
                }
            }
        }

        return (format, pixels);
    }

    /// <summary>Whether a layout is inside the subset this decoder states, as opposed to a variant of it.</summary>
    /// <param name="layout">The main header's layout.</param>
    /// <returns><see langword="true"/> when every part of the codestream is one this build reconstructs.</returns>
    private static bool Supports(JpxLayout layout)
    {
        return SupportsQuantization(layout)
            && SupportsCodingParameters(layout)
            && SupportsGeometry(layout)
            && SupportsTileExtent(layout)
            && SupportsSubBands(layout)
            && SupportsComponents(layout);
    }

    private static bool SupportsQuantization(JpxLayout layout) =>
        layout.Reversible
            ? layout.QuantizationStyle == 0
            : layout.QuantizationStyle is 1 or 2;

    private static bool SupportsCodingParameters(JpxLayout layout)
    {
        return layout.DecompositionLevels is >= 0 and <= 30
            && layout.CodingStyle == 0
            && layout.ProgressionOrder == 0
            && layout.CodeBlockStyle == 0
            && layout.CodeBlockWidthExponent is >= 0 and <= 8
            && layout.CodeBlockHeightExponent is >= 0 and <= 8
            && layout.SubBandExponents.Length == 1 + (3 * layout.DecompositionLevels)
            && layout.SubBandMantissas.Length == layout.SubBandExponents.Length;
    }

    private static bool SupportsGeometry(JpxLayout layout)
    {
        return !(layout.ComponentTransform && layout.Components.Length != 3)
            && layout.OriginX == 0
            && layout.OriginY == 0
            && layout.TileOriginX == 0
            && layout.TileOriginY == 0
            && !layout.HasComponentOverrides
            && layout.Layers >= 1
            && layout.TilePartOffset >= 0
            && layout.Components.Length is 1 or 3 or 4;
    }

    // The packet walk reads one default precinct of 2^15 samples per resolution; a tile wider or taller
    // than that would carry more than one.
    private static bool SupportsTileExtent(JpxLayout layout)
    {
        return Math.Min(layout.TileWidth, layout.Width) <= (1 << 15)
            && Math.Min(layout.TileHeight, layout.Height) <= (1 << 15);
    }

    private static bool SupportsSubBands(JpxLayout layout)
    {
        foreach (var exponent in layout.SubBandExponents)
        {
            var bitPlanes = exponent + layout.GuardBits - 1;

            if (exponent < 1 || bitPlanes is < 1 or > 30)
            {
                return false;
            }
        }

        return true;
    }

    // One sample per pixel per component is what the read model can interleave; a subsampled component
    // would need an upsampling rule this library does not state.
    private static bool SupportsComponents(JpxLayout layout)
    {
        foreach (var component in layout.Components)
        {
            if (component.HorizontalSubsampling != 1 || component.VerticalSubsampling != 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The <c>EOC</c> marker byte that ends the codestream.</summary>
    private const byte EndOfCodestreamMarker = 0xD9;

    /// <summary>The <c>SOT</c> marker byte that starts a tile-part.</summary>
    private const byte StartOfTilePartMarker = 0x90;

    /// <summary>The <c>SOD</c> marker byte that ends a tile-part's header.</summary>
    private const byte StartOfDataMarker = 0x93;

    /// <summary>Allocates each component's plane and walks the tile-parts into them.</summary>
    /// <param name="codestream">The codestream, already sliced out of the payload.</param>
    /// <param name="layout">The main header's layout.</param>
    /// <param name="image">The decoded image, when every tile and sample was read.</param>
    /// <returns>
    /// <see cref="JpxSampleOutcome.Decoded"/> when the tiles cover the image and every packet was consumed; a
    /// <c>SOT</c> that names a second tile-part for one tile is a variant this build does not join, and every
    /// other interruption is damage.
    /// </returns>
    private static JpxSampleOutcome TryDecodeTiles(
        ReadOnlySpan<byte> codestream,
        JpxLayout layout,
        out JpxSampleImage? image)
    {
        image = null;

        var components = layout.Components;

        if (!TryCreatePlanes(layout, components, out var bounds, out var planes))
        {
            return JpxSampleOutcome.Damaged;
        }

        var tilesAcross = CeilDiv(layout.OriginX + layout.Width - layout.TileOriginX, layout.TileWidth);
        var tilesDown = CeilDiv(layout.OriginY + layout.Height - layout.TileOriginY, layout.TileHeight);

        if (tilesAcross <= 0 || tilesDown <= 0 || (long)tilesAcross * tilesDown > MaximumSamples)
        {
            return JpxSampleOutcome.Damaged;
        }

        var state = new TileDecodeState
        {
            Layout = layout,
            TilesAcross = tilesAcross,
            Bounds = bounds,
            Planes = planes,
            Decoded = new bool[tilesAcross * tilesDown],
            Position = layout.TilePartOffset,
        };

        var loopOutcome = DecodeTileParts(codestream, state);

        if (loopOutcome is not null)
        {
            return loopOutcome.Value;
        }

        if (!state.SawEnd || state.DecodedCount != state.Decoded.Length || !FinishTiles(state, components))
        {
            return JpxSampleOutcome.Damaged;
        }

        image = new JpxSampleImage(layout.Width, layout.Height, components[0].Precision, state.Planes);
        return JpxSampleOutcome.Decoded;
    }

    private static bool TryCreatePlanes(
        JpxLayout layout,
        JpxComponent[] components,
        out PlaneBounds[] bounds,
        out JpxPlane[] planes)
    {
        bounds = new PlaneBounds[components.Length];
        planes = new JpxPlane[components.Length];
        long total = 0;

        for (var index = 0; index < components.Length; index++)
        {
            var component = components[index];
            var x0 = CeilDiv(layout.OriginX, component.HorizontalSubsampling);
            var x1 = CeilDiv(layout.OriginX + layout.Width, component.HorizontalSubsampling);
            var y0 = CeilDiv(layout.OriginY, component.VerticalSubsampling);
            var y1 = CeilDiv(layout.OriginY + layout.Height, component.VerticalSubsampling);

            var width = x1 - x0;
            var height = y1 - y0;

            if (width <= 0 || height <= 0)
            {
                return false;
            }

            total += (long)width * height;

            if (total > MaximumSamples)
            {
                return false;
            }

            bounds[index] = new PlaneBounds(x0, y0, width, height);
            planes[index] = new JpxPlane(width, height, new int[width * height]);
        }

        return true;
    }

    private static JpxSampleOutcome? DecodeTileParts(ReadOnlySpan<byte> codestream, TileDecodeState state)
    {
        while (state.Position + 2 <= codestream.Length)
        {
            if (codestream[state.Position] != 0xFF)
            {
                return JpxSampleOutcome.Damaged;
            }

            var marker = codestream[state.Position + 1];

            if (marker == EndOfCodestreamMarker)
            {
                state.SawEnd = true;
                break;
            }

            if (marker == 0xFF)
            {
                state.Position++;
                continue;
            }

            var outcome = DecodeTilePartAt(codestream, marker, state);

            if (outcome is not null)
            {
                return outcome;
            }
        }

        return null;
    }

    private static JpxSampleOutcome? DecodeTilePartAt(
        ReadOnlySpan<byte> codestream,
        byte marker,
        TileDecodeState state)
    {
        var position = state.Position;

        if (marker != StartOfTilePartMarker || position + 14 > codestream.Length)
        {
            return JpxSampleOutcome.Damaged;
        }

        if (BinaryPrimitives.ReadUInt16BigEndian(codestream.Slice(position + 2, 2)) != 10)
        {
            return JpxSampleOutcome.Damaged;
        }

        var tileIndex = BinaryPrimitives.ReadUInt16BigEndian(codestream.Slice(position + 4, 2));
        var tilePartBytes = BinaryPrimitives.ReadUInt32BigEndian(codestream.Slice(position + 6, 4));
        var tilePartIndex = codestream[position + 10];
        var tilePartCount = codestream[position + 11];

        if (tileIndex >= state.Decoded.Length)
        {
            return JpxSampleOutcome.Damaged;
        }

        // A codestream that states more than one tile-part for a tile, or a tile-part numbered above zero,
        // is split across a progression this build does not join. It is a variant, not damage.
        if (tilePartCount > 1 || tilePartIndex != 0 || state.Decoded[tileIndex])
        {
            return JpxSampleOutcome.Variant;
        }

        if (codestream[position + 12] != 0xFF || codestream[position + 13] != StartOfDataMarker)
        {
            return JpxSampleOutcome.Damaged;
        }

        var end = tilePartBytes == 0 ? codestream.Length : position + (long)tilePartBytes;

        if (end > codestream.Length || end < position + 14)
        {
            return JpxSampleOutcome.Damaged;
        }

        var data = codestream.Slice(position + 14, (int)end - position - 14);

        if (!DecodeTilePart(data, state.Layout, tileIndex, state.TilesAcross, state.Bounds, state.Planes))
        {
            return JpxSampleOutcome.Damaged;
        }

        state.Decoded[tileIndex] = true;
        state.DecodedCount++;
        state.Position = (int)end;
        return null;
    }

    private static bool FinishTiles(TileDecodeState state, JpxComponent[] components)
    {
        if (state.Layout.ComponentTransform
            && state.Layout.Reversible
            && !JpxColourTransform.InverseRct(state.Planes))
        {
            return false;
        }

        for (var index = 0; index < state.Planes.Length; index++)
        {
            LevelShift(state.Planes[index], components[index]);
        }

        return true;
    }

    /// <summary>Reads one tile-part's packets and writes the decoded samples of every component.</summary>
    /// <param name="data">The tile-part's bytes, from after <c>SOD</c> to the end of the tile-part.</param>
    /// <param name="layout">The main header's layout.</param>
    /// <param name="tileIndex">The tile this tile-part belongs to.</param>
    /// <param name="tilesAcross">How many tiles the grid states across the image.</param>
    /// <param name="bounds">Each component's plane origin and size in the image.</param>
    /// <param name="planes">Each component's sample buffer.</param>
    /// <returns><see langword="true"/> when every packet was read and every code-block decoded.</returns>
    private static bool DecodeTilePart(
        ReadOnlySpan<byte> data,
        JpxLayout layout,
        int tileIndex,
        int tilesAcross,
        PlaneBounds[] bounds,
        JpxPlane[] planes)
    {
        if (!TryBuildTileComponents(layout, tileIndex, tilesAcross, planes.Length, out var tiles))
        {
            return false;
        }

        var position = 0;

        if (!DecodePackets(data, layout, tiles, ref position) || position != data.Length)
        {
            return false;
        }

        if (!LiftTiles(tiles) || !ApplyInverseIct(layout, tiles) || !WriteTiles(tiles, bounds, planes))
        {
            return false;
        }

        return true;
    }

    private static bool TryBuildTileComponents(
        JpxLayout layout,
        int tileIndex,
        int tilesAcross,
        int componentCount,
        out TileComponent?[] tiles)
    {
        var tileX = tileIndex % tilesAcross;
        var tileY = tileIndex / tilesAcross;

        var imageRight = layout.OriginX + (long)layout.Width;
        var imageBottom = layout.OriginY + (long)layout.Height;
        var tileLeft = Math.Max(layout.TileOriginX + ((long)tileX * layout.TileWidth), layout.OriginX);
        var tileRight = Math.Min(layout.TileOriginX + ((long)(tileX + 1) * layout.TileWidth), imageRight);
        var tileTop = Math.Max(layout.TileOriginY + ((long)tileY * layout.TileHeight), layout.OriginY);
        var tileBottom = Math.Min(layout.TileOriginY + ((long)(tileY + 1) * layout.TileHeight), imageBottom);

        tiles = new TileComponent?[componentCount];

        for (var index = 0; index < componentCount; index++)
        {
            var component = layout.Components[index];
            var x0 = CeilDiv(tileLeft, component.HorizontalSubsampling);
            var x1 = CeilDiv(tileRight, component.HorizontalSubsampling);
            var y0 = CeilDiv(tileTop, component.VerticalSubsampling);
            var y1 = CeilDiv(tileBottom, component.VerticalSubsampling);
            var width = x1 - x0;
            var height = y1 - y0;

            if (width <= 0 || height <= 0)
            {
                continue;
            }

            if ((long)width * height > MaximumSamples)
            {
                return false;
            }

            tiles[index] = BuildTileComponent(layout, component, x0, y0, x1, y1);
        }

        return true;
    }

    private static bool DecodePackets(
        ReadOnlySpan<byte> data,
        JpxLayout layout,
        TileComponent?[] tiles,
        ref int position)
    {
        for (var layer = 0; layer < layout.Layers; layer++)
        {
            // LRCP: layer, resolution, component, position. With one precinct per band the position is fixed,
            // so every resolution of every component carries exactly one packet in this order.
            for (var resolutionIndex = 0; resolutionIndex <= layout.DecompositionLevels; resolutionIndex++)
            {
                for (var index = 0; index < tiles.Length; index++)
                {
                    if (tiles[index] is { } tile
                        && !ReadPacket(data, ref position, tile.Resolutions[resolutionIndex], layer))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool LiftTiles(TileComponent?[] tiles)
    {
        for (var index = 0; index < tiles.Length; index++)
        {
            if (tiles[index] is { } tile && !LiftTile(tile))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ApplyInverseIct(JpxLayout layout, TileComponent?[] tiles)
    {
        if (!layout.ComponentTransform || layout.Reversible)
        {
            return true;
        }

        _ = JpxColourTransform.InverseIct(
            tiles[0]!.FloatSamples,
            tiles[1]!.FloatSamples,
            tiles[2]!.FloatSamples);
        return true;
    }

    private static bool WriteTiles(TileComponent?[] tiles, PlaneBounds[] bounds, JpxPlane[] planes)
    {
        for (var index = 0; index < tiles.Length; index++)
        {
            if (tiles[index] is { } tile && !WriteTile(tile, bounds[index], planes[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Builds one tile component's resolution and band states and its full-resolution buffer.</summary>
    /// <param name="layout">The main header's layout.</param>
    /// <param name="component">The component's precision and sign.</param>
    /// <param name="x0">The tile component's horizontal origin.</param>
    /// <param name="y0">The tile component's vertical origin.</param>
    /// <param name="x1">The tile component's horizontal end.</param>
    /// <param name="y1">The tile component's vertical end.</param>
    /// <returns>The tile component, with every band's code-block grid and tag trees ready to read.</returns>
    private static TileComponent BuildTileComponent(
        JpxLayout layout,
        in JpxComponent component,
        int x0,
        int y0,
        int x1,
        int y1)
    {
        var levels = layout.DecompositionLevels;
        var blockWidth = 1 << (layout.CodeBlockWidthExponent + 2);
        var blockHeight = 1 << (layout.CodeBlockHeightExponent + 2);
        var resolutions = new ResolutionState[levels + 1];

        for (var resolution = 0; resolution <= levels; resolution++)
        {
            var levelNo = levels - resolution;
            var bands = new List<BandState>(3);

            if (resolution == 0)
            {
                AddBand(bands, BuildBand(
                    layout,
                    component,
                    new BandBounds(
                        CeilDivPow2(x0, levelNo),
                        CeilDivPow2(y0, levelNo),
                        CeilDivPow2(x1, levelNo),
                        CeilDivPow2(y1, levelNo),
                        0,
                        0),
                    new BandGrid(0, 0, blockWidth, blockHeight)));
            }
            else
            {
                var previousX0 = CeilDivPow2(x0, levelNo + 1);
                var previousY0 = CeilDivPow2(y0, levelNo + 1);
                var previousWidth = CeilDivPow2(x1, levelNo + 1) - previousX0;
                var previousHeight = CeilDivPow2(y1, levelNo + 1) - previousY0;
                var shift = 1L << levelNo;
                var exponentBase = 1 + (3 * (resolution - 1));

                // HL: horizontal high, vertical low — to the right of the previous resolution.
                AddBand(bands, BuildBand(
                    layout,
                    component,
                    new BandBounds(
                        CeilDivPow2(x0 - shift, levelNo + 1),
                        previousY0,
                        CeilDivPow2(x1 - shift, levelNo + 1),
                        CeilDivPow2(y1, levelNo + 1),
                        previousWidth,
                        0),
                    new BandGrid(exponentBase, 1, blockWidth, blockHeight)));

                // LH: horizontal low, vertical high — below the previous resolution.
                AddBand(bands, BuildBand(
                    layout,
                    component,
                    new BandBounds(
                        previousX0,
                        CeilDivPow2(y0 - shift, levelNo + 1),
                        CeilDivPow2(x1, levelNo + 1),
                        CeilDivPow2(y1 - shift, levelNo + 1),
                        0,
                        previousHeight),
                    new BandGrid(exponentBase + 1, 2, blockWidth, blockHeight)));

                // HH: high in both directions — the bottom-right corner.
                AddBand(bands, BuildBand(
                    layout,
                    component,
                    new BandBounds(
                        CeilDivPow2(x0 - shift, levelNo + 1),
                        CeilDivPow2(y0 - shift, levelNo + 1),
                        CeilDivPow2(x1 - shift, levelNo + 1),
                        CeilDivPow2(y1 - shift, levelNo + 1),
                        previousWidth,
                        previousHeight),
                    new BandGrid(exponentBase + 2, 3, blockWidth, blockHeight)));
            }

            resolutions[resolution] = new ResolutionState([.. bands]);
        }

        return new TileComponent(x0, y0, x1 - x0, y1 - y0, levels, resolutions, layout.Reversible);
    }

    /// <summary>Adds a band when it covers at least one coefficient, which a degenerate tile may not.</summary>
    /// <param name="bands">The resolution's list of bands.</param>
    /// <param name="band">The band, or <see langword="null"/> when it is empty.</param>
    private static void AddBand(List<BandState> bands, BandState? band)
    {
        if (band is not null)
        {
            bands.Add(band);
        }
    }

    /// <summary>Builds one band's code-block grid and its tag trees.</summary>
    /// <param name="layout">The main header's layout.</param>
    /// <param name="component">The component's precision and sign.</param>
    /// <param name="bounds">The band's extent in the component and in the tile buffer.</param>
    /// <param name="grid">The band's exponent entry, orientation and code-block size.</param>
    /// <returns>The band, or <see langword="null"/> when it is empty.</returns>
    private static BandState? BuildBand(
        JpxLayout layout,
        in JpxComponent component,
        BandBounds bounds,
        BandGrid grid)
    {
        var width = bounds.X1 - bounds.X0;
        var height = bounds.Y1 - bounds.Y0;

        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var gridX0 = (bounds.X0 / grid.BlockWidth) * grid.BlockWidth;
        var gridY0 = (bounds.Y0 / grid.BlockHeight) * grid.BlockHeight;
        var gridX1 = ((bounds.X1 + grid.BlockWidth - 1) / grid.BlockWidth) * grid.BlockWidth;
        var gridY1 = ((bounds.Y1 + grid.BlockHeight - 1) / grid.BlockHeight) * grid.BlockHeight;
        var across = (gridX1 - gridX0) / grid.BlockWidth;
        var down = (gridY1 - gridY0) / grid.BlockHeight;
        var exponent = layout.SubBandExponents[grid.ExponentIndex];
        var mantissa = layout.SubBandMantissas[grid.ExponentIndex];
        var bitPlanes = exponent + layout.GuardBits - 1;
        var bandStep = (float)((1.0 + (mantissa / 2048.0)) * Math.Pow(2.0, component.Precision - exponent));
        var quantizationStep = 0.5f * bandStep;

        return new BandState(new BandState.Definition
        {
            X0 = bounds.X0,
            Y0 = bounds.Y0,
            Width = width,
            Height = height,
            GridX0 = gridX0,
            GridY0 = gridY0,
            BlockWidth = grid.BlockWidth,
            BlockHeight = grid.BlockHeight,
            BlocksAcross = across,
            BlocksDown = down,
            BufferX = bounds.BufferX,
            BufferY = bounds.BufferY,
            BitPlanes = bitPlanes,
            Orientation = grid.Orientation,
            QuantizationStep = quantizationStep,
        });
    }

    /// <summary>Decodes every band of a tile component and applies its inverse wavelet.</summary>
    /// <param name="tile">The tile component to lift in place.</param>
    /// <returns><see langword="true"/> when every band decoded and the wavelet transformed the buffer.</returns>
    private static bool LiftTile(TileComponent tile)
    {
        if (tile.Resolutions.Any(resolution => resolution.Bands.Any(band => !WriteSamples(band, tile))))
        {
            return false;
        }

        return tile.Reversible
            ? JpxWavelet.Inverse53(tile.Samples, tile.Width, tile.Height, tile.Levels, tile.X0, tile.Y0)
            : JpxWavelet.Inverse97(tile.FloatSamples, tile.Width, tile.Height, tile.Levels, tile.X0, tile.Y0);
    }

    /// <summary>Copies a lifted tile component into the component's plane, rounding the lossy floats.</summary>
    /// <param name="tile">The tile component to copy.</param>
    /// <param name="bounds">The component's plane origin and size in the image.</param>
    /// <param name="plane">The component's sample buffer.</param>
    /// <returns><see langword="true"/> when the tile fits the plane.</returns>
    private static bool WriteTile(TileComponent tile, in PlaneBounds bounds, JpxPlane plane)
    {
        var left = tile.X0 - bounds.X0;
        var top = tile.Y0 - bounds.Y0;

        if (left < 0 || top < 0 || left + tile.Width > plane.Width || top + tile.Height > plane.Height)
        {
            return false;
        }

        if (tile.Reversible)
        {
            for (var row = 0; row < tile.Height; row++)
            {
                Array.Copy(tile.Samples, row * tile.Width, plane.Samples, ((top + row) * plane.Width) + left, tile.Width);
            }

            return true;
        }

        for (var row = 0; row < tile.Height; row++)
        {
            var target = ((top + row) * plane.Width) + left;
            var source = row * tile.Width;

            for (var column = 0; column < tile.Width; column++)
            {
                plane.Samples[target + column] =
                    (int)MathF.Round(tile.FloatSamples[source + column], MidpointRounding.ToEven);
            }
        }

        return true;
    }

    /// <summary>Divides by a power of two, rounding towards positive infinity.</summary>
    /// <param name="value">The value to divide.</param>
    /// <param name="power">The exponent of the divisor, at most 30.</param>
    /// <returns>The ceiling of the quotient.</returns>
    private static int CeilDivPow2(long value, int power) =>
        (int)((value + (1L << power) - 1) >> power);

    /// <summary>Reads one packet's header and the code-block data that follows it.</summary>
    /// <param name="data">The tile-part's bytes.</param>
    /// <param name="position">How far the previous packet reached; advanced over this one.</param>
    /// <param name="resolution">The resolution whose precinct the packet covers, with its bands in marker order.</param>
    /// <param name="layer">The quality layer being read.</param>
    /// <returns><see langword="true"/> when the packet was read and its data sits inside the tile-part.</returns>
    private static bool ReadPacket(
        ReadOnlySpan<byte> data,
        ref int position,
        ResolutionState resolution,
        int layer)
    {
        var reader = new JpxBitReader(data.Slice(position));

        if (reader.ReadBit() == 0)
        {
            // An empty packet: the header is the single zero bit, aligned, and nothing follows it.
            position += reader.Align();
            return !reader.EndOfData;
        }

        var bands = resolution.Bands;
        var allocations = new PacketAllocation[bands.Length][];

        for (var bandIndex = 0; bandIndex < bands.Length; bandIndex++)
        {
            if (!TryReadBandHeader(ref reader, bands[bandIndex], layer, out allocations[bandIndex]))
            {
                return false;
            }
        }

        var body = position + reader.Align();

        if (reader.EndOfData)
        {
            return false;
        }

        if (!TryReadPacketBody(data, bands, allocations, ref body))
        {
            return false;
        }

        position = body;
        return true;
    }

    private static bool TryReadBandHeader(
        ref JpxBitReader reader,
        BandState state,
        int layer,
        out PacketAllocation[] allocations)
    {
        var blocks = state.Blocks;
        allocations = new PacketAllocation[blocks.Length];

        for (var leaf = 0; leaf < blocks.Length; leaf++)
        {
            if (!TryReadBlockHeader(ref reader, state, blocks[leaf], leaf, layer, out allocations[leaf]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadBlockHeader(
        ref JpxBitReader reader,
        BandState state,
        CodeBlock block,
        int leaf,
        int layer,
        out PacketAllocation allocation)
    {
        allocation = default;

        var included = block.Passes == 0
            ? state.Inclusion.Decode(ref reader, leaf, layer + 1)
            : reader.ReadBit() != 0;

        if (!included)
        {
            return true;
        }

        if (block.Passes == 0 && !TryReadInitialBlockHeader(ref reader, state, block, leaf))
        {
            return false;
        }

        var passes = ReadPassCount(ref reader);

        if (passes > PassesPerSegment - block.Passes)
        {
            return false;
        }

        block.LengthBits += ReadCommaCode(ref reader);

        if (block.LengthBits > 32)
        {
            return false;
        }

        allocation = new PacketAllocation(passes, reader.Read(block.LengthBits + FloorLog2(passes)));
        return true;
    }

    private static bool TryReadInitialBlockHeader(
        ref JpxBitReader reader,
        BandState state,
        CodeBlock block,
        int leaf)
    {
        var missing = 0;

        while (!state.ZeroPlanes.Decode(ref reader, leaf, missing))
        {
            missing++;

            if (missing > state.BitPlanes)
            {
                return false;
            }
        }

        block.BitPlanes = state.BitPlanes - missing + 1;
        block.LengthBits = 3;
        return true;
    }

    private static bool TryReadPacketBody(
        ReadOnlySpan<byte> data,
        BandState[] bands,
        PacketAllocation[][] allocations,
        ref int body)
    {
        for (var bandIndex = 0; bandIndex < bands.Length; bandIndex++)
        {
            var state = bands[bandIndex];
            var bandAllocations = allocations[bandIndex];

            for (var leaf = 0; leaf < state.Blocks.Length; leaf++)
            {
                var allocation = bandAllocations[leaf];

                if (allocation.Passes == 0)
                {
                    continue;
                }

                if (body + allocation.Length > data.Length)
                {
                    return false;
                }

                state.Blocks[leaf].Append(data.Slice(body, allocation.Length));
                state.Blocks[leaf].Passes += allocation.Passes;
                body += allocation.Length;
            }
        }

        return true;
    }

    /// <summary>Decodes every code-block of one band and copies its samples into the tile component's buffer.</summary>
    /// <param name="state">The band to decode.</param>
    /// <param name="tile">The tile component whose buffer receives the coefficients.</param>
    /// <returns><see langword="true"/> when every included code-block could be decoded.</returns>
    private static bool WriteSamples(BandState state, TileComponent tile)
    {
        for (var row = 0; row < state.BlocksDown; row++)
        {
            for (var column = 0; column < state.BlocksAcross; column++)
            {
                var block = state.Blocks[(row * state.BlocksAcross) + column];

                if (block.Passes == 0 || !TryComputeBlockArea(state, row, column, out var area))
                {
                    continue;
                }

                if (!WriteBlock(state, tile, block, area))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool TryComputeBlockArea(BandState state, int row, int column, out BlockArea area)
    {
        var cellLeft = state.GridX0 + (column * state.BlockWidth);
        var cellTop = state.GridY0 + (row * state.BlockHeight);
        var left = Math.Max(cellLeft, state.X0);
        var top = Math.Max(cellTop, state.Y0);
        var width = Math.Min(cellLeft + state.BlockWidth, state.X0 + state.Width) - left;
        var height = Math.Min(cellTop + state.BlockHeight, state.Y0 + state.Height) - top;

        area = new BlockArea(left, top, width, height);
        return width > 0 && height > 0;
    }

    private static bool WriteBlock(BandState state, TileComponent tile, CodeBlock block, BlockArea area)
    {
        if (!JpxTier1.TryDecode(
                [.. block.Data],
                new JpxTier1.Parameters(
                    area.Width,
                    area.Height,
                    state.Orientation,
                    block.BitPlanes,
                    block.Passes,
                    0),
                out var coefficients))
        {
            return false;
        }

        var targetLeft = state.BufferX + (area.Left - state.X0);
        var targetTop = state.BufferY + (area.Top - state.Y0);

        if (targetLeft < 0 || targetTop < 0
            || targetLeft + area.Width > tile.Width
            || targetTop + area.Height > tile.Height)
        {
            return false;
        }

        var target = new BlockTarget(targetLeft, targetTop, area.Width, area.Height);

        if (tile.Reversible)
        {
            CopyReversibleBlock(tile, coefficients, target);
        }
        else
        {
            CopyIrreversibleBlock(tile, coefficients, target, state.QuantizationStep);
        }

        return true;
    }

    private static void CopyReversibleBlock(TileComponent tile, int[] coefficients, BlockTarget target)
    {
        for (var y = 0; y < target.Height; y++)
        {
            var rowTarget = ((target.Top + y) * tile.Width) + target.Left;
            var source = y * target.Width;

            for (var x = 0; x < target.Width; x++)
            {
                // The tier-1 values are in the doubled domain; the reversible transform halves them.
                tile.Samples[rowTarget + x] = coefficients[source + x] / 2;
            }
        }
    }

    private static void CopyIrreversibleBlock(
        TileComponent tile,
        int[] coefficients,
        BlockTarget target,
        float quantizationStep)
    {
        for (var y = 0; y < target.Height; y++)
        {
            var rowTarget = ((target.Top + y) * tile.Width) + target.Left;
            var source = y * target.Width;

            for (var x = 0; x < target.Width; x++)
            {
                // The irreversible transform scales the doubled tier-1 value by half the step.
                tile.FloatSamples[rowTarget + x] = coefficients[source + x] * quantizationStep;
            }
        }
    }

    /// <summary>Adds the level shift a component's sign and precision state, and clamps to its range.</summary>
    /// <param name="plane">The component's plane, shifted in place.</param>
    /// <param name="component">The component the plane belongs to.</param>
    private static void LevelShift(JpxPlane plane, in JpxComponent component)
    {
        var shift = component.Signed ? 0 : 1 << (component.Precision - 1);
        var minimum = component.Signed ? -(1 << (component.Precision - 1)) : 0;
        var maximum = component.Signed ? (1 << (component.Precision - 1)) - 1 : (1 << component.Precision) - 1;

        for (var index = 0; index < plane.Samples.Length; index++)
        {
            plane.Samples[index] = Math.Clamp(plane.Samples[index] + shift, minimum, maximum);
        }
    }

    /// <summary>Reads the number of coding passes a code-block contributes to a packet.</summary>
    /// <param name="reader">The reader over the packet header.</param>
    /// <returns>The pass count the header's variable-length code states.</returns>
    private static int ReadPassCount(ref JpxBitReader reader)
    {
        if (reader.ReadBit() == 0)
        {
            return 1;
        }

        if (reader.ReadBit() == 0)
        {
            return 2;
        }

        var count = reader.Read(2);

        if (count != 3)
        {
            return 3 + count;
        }

        count = reader.Read(5);
        return count != 31 ? 6 + count : 37 + reader.Read(7);
    }

    /// <summary>Reads the comma-separated increment the length field's bit count grows by.</summary>
    /// <param name="reader">The reader over the packet header.</param>
    /// <returns>The number of one bits before the terminating zero, capped at 31.</returns>
    private static int ReadCommaCode(ref JpxBitReader reader)
    {
        var count = 0;

        while (reader.ReadBit() != 0)
        {
            count++;

            if (count > 31)
            {
                break;
            }
        }

        return count;
    }

    /// <summary>The floor of a value's base-two logarithm, which the length field's bit count adds.</summary>
    /// <param name="value">The value, at least one.</param>
    /// <returns>The number of times it can be halved before reaching one.</returns>
    private static int FloorLog2(int value)
    {
        var result = 0;

        while (value > 1)
        {
            value >>= 1;
            result++;
        }

        return result;
    }

    /// <summary>Divides and rounds up, so a partial sample or tile still counts as one.</summary>
    /// <param name="value">The extent to divide.</param>
    /// <param name="divisor">The subsampling factor or tile size.</param>
    /// <returns>The number of whole units the extent needs.</returns>
    private static int CeilDiv(long value, int divisor) => (int)((value + divisor - 1) / divisor);

    /// <summary>Where a component's plane sits in the image, and how large it is.</summary>
    /// <param name="X0">The plane's horizontal origin in image coordinates.</param>
    /// <param name="Y0">The plane's vertical origin in image coordinates.</param>
    /// <param name="Width">The plane's width in samples.</param>
    /// <param name="Height">The plane's height in samples.</param>
    private readonly record struct PlaneBounds(int X0, int Y0, int Width, int Height);

    private readonly record struct BandBounds(int X0, int Y0, int X1, int Y1, int BufferX, int BufferY);

    private readonly record struct BlockArea(int Left, int Top, int Width, int Height);

    private readonly record struct BlockTarget(int Left, int Top, int Width, int Height);

    private readonly record struct BandGrid(int ExponentIndex, int Orientation, int BlockWidth, int BlockHeight);

    private sealed class TileDecodeState
    {
        public required JpxLayout Layout { get; init; }

        public required int TilesAcross { get; init; }

        public required PlaneBounds[] Bounds { get; init; }

        public required JpxPlane[] Planes { get; init; }

        public required bool[] Decoded { get; init; }

        public int DecodedCount { get; set; }

        public int Position { get; set; }

        public bool SawEnd { get; set; }
    }

    /// <summary>What one packet contributes to one code-block: how many passes and how many bytes.</summary>
    /// <param name="Passes">The number of coding passes the packet adds.</param>
    /// <param name="Length">The number of bytes the packet adds.</param>
    private readonly record struct PacketAllocation(int Passes, int Length);

    /// <summary>One code-block's state across the packets of every layer.</summary>
    private sealed class CodeBlock
    {
        /// <summary>The number of coding passes the packets have delivered so far.</summary>
        public int Passes { get; set; }

        /// <summary>The number of bit-planes the zero-bit-plane tree stated at first inclusion.</summary>
        public int BitPlanes { get; set; }

        /// <summary>How many bits the length field of the next packet uses.</summary>
        public int LengthBits { get; set; } = 3;

        /// <summary>The code-block's bytes, in the order the packets delivered them.</summary>
        public List<byte> Data { get; } = [];

        /// <summary>Adds one packet's bytes to the code-block.</summary>
        /// <param name="bytes">The bytes the packet states for this code-block.</param>
        public void Append(ReadOnlySpan<byte> bytes)
        {
            foreach (var value in bytes)
            {
                Data.Add(value);
            }
        }
    }

    /// <summary>One component's bands inside one tile, with the state its packets share across the layers.</summary>
    private sealed class TileComponent
    {
        /// <summary>Initializes one tile component and its full-resolution coefficient buffer.</summary>
        /// <param name="x0">The tile component's horizontal origin in component coordinates.</param>
        /// <param name="y0">The tile component's vertical origin in component coordinates.</param>
        /// <param name="width">The tile component's full-resolution width.</param>
        /// <param name="height">The tile component's full-resolution height.</param>
        /// <param name="levels">The wavelet decomposition levels.</param>
        /// <param name="resolutions">The resolution states, lowest first.</param>
        /// <param name="reversible">Whether the tile component uses the integer 5/3 transform.</param>
        public TileComponent(
            int x0,
            int y0,
            int width,
            int height,
            int levels,
            ResolutionState[] resolutions,
            bool reversible)
        {
            X0 = x0;
            Y0 = y0;
            Width = width;
            Height = height;
            Levels = levels;
            Resolutions = resolutions;
            Reversible = reversible;
            Samples = reversible ? new int[width * height] : [];
            FloatSamples = reversible ? [] : new float[width * height];
        }

        /// <summary>The tile component's horizontal origin in component coordinates.</summary>
        public int X0 { get; }

        /// <summary>The tile component's vertical origin in component coordinates.</summary>
        public int Y0 { get; }

        /// <summary>The tile component's full-resolution width.</summary>
        public int Width { get; }

        /// <summary>The tile component's full-resolution height.</summary>
        public int Height { get; }

        /// <summary>The wavelet decomposition levels.</summary>
        public int Levels { get; }

        /// <summary>The resolution states, lowest first.</summary>
        public ResolutionState[] Resolutions { get; }

        /// <summary>Whether the tile component uses the integer 5/3 transform.</summary>
        public bool Reversible { get; }

        /// <summary>The full-resolution integer coefficient buffer for the reversible transform, row-major.</summary>
        public int[] Samples { get; }

        /// <summary>The full-resolution floating-point coefficient buffer for the irreversible transform, row-major.</summary>
        public float[] FloatSamples { get; }
    }

    /// <summary>One resolution's bands, in the order the packet header names them.</summary>
    private sealed class ResolutionState
    {
        /// <summary>Initializes one resolution.</summary>
        /// <param name="bands">The bands of the resolution, empty for a degenerate tile.</param>
        public ResolutionState(BandState[] bands) => Bands = bands;

        /// <summary>The bands the packet header and body carry.</summary>
        public BandState[] Bands { get; }
    }

    /// <summary>One component's band inside one tile, with the state its packets share across the layers.</summary>
    private sealed class BandState
    {
        /// <summary>Initializes the state of one band.</summary>
        /// <param name="definition">The geometry, orientation and quantization the band is created from.</param>
        public BandState(Definition definition)
        {
            X0 = definition.X0;
            Y0 = definition.Y0;
            Width = definition.Width;
            Height = definition.Height;
            GridX0 = definition.GridX0;
            GridY0 = definition.GridY0;
            BlockWidth = definition.BlockWidth;
            BlockHeight = definition.BlockHeight;
            BlocksAcross = definition.BlocksAcross;
            BlocksDown = definition.BlocksDown;
            BufferX = definition.BufferX;
            BufferY = definition.BufferY;
            BitPlanes = definition.BitPlanes;
            Orientation = definition.Orientation;
            QuantizationStep = definition.QuantizationStep;
            Inclusion = new JpxTagTree(definition.BlocksAcross, definition.BlocksDown);
            ZeroPlanes = new JpxTagTree(definition.BlocksAcross, definition.BlocksDown);
            Blocks = new CodeBlock[definition.BlocksAcross * definition.BlocksDown];

            for (var index = 0; index < Blocks.Length; index++)
            {
                Blocks[index] = new CodeBlock();
            }
        }

        /// <summary>The geometry, orientation and quantization a <see cref="BandState"/> is created from.</summary>
        public sealed class Definition
        {
            public required int X0 { get; init; }

            public required int Y0 { get; init; }

            public required int Width { get; init; }

            public required int Height { get; init; }

            public required int GridX0 { get; init; }

            public required int GridY0 { get; init; }

            public required int BlockWidth { get; init; }

            public required int BlockHeight { get; init; }

            public required int BlocksAcross { get; init; }

            public required int BlocksDown { get; init; }

            public required int BufferX { get; init; }

            public required int BufferY { get; init; }

            public required int BitPlanes { get; init; }

            public required int Orientation { get; init; }

            public required float QuantizationStep { get; init; }
        }

        /// <summary>The band's horizontal origin in component coordinates.</summary>
        public int X0 { get; }

        /// <summary>The band's vertical origin in component coordinates.</summary>
        public int Y0 { get; }

        /// <summary>The band's width in coefficients.</summary>
        public int Width { get; }

        /// <summary>The band's height in coefficients.</summary>
        public int Height { get; }

        /// <summary>The code-block grid's horizontal origin, aligned to the block width.</summary>
        public int GridX0 { get; }

        /// <summary>The code-block grid's vertical origin, aligned to the block height.</summary>
        public int GridY0 { get; }

        /// <summary>The code-block width.</summary>
        public int BlockWidth { get; }

        /// <summary>The code-block height.</summary>
        public int BlockHeight { get; }

        /// <summary>How many code-blocks the band states across.</summary>
        public int BlocksAcross { get; }

        /// <summary>How many code-block rows the band states.</summary>
        public int BlocksDown { get; }

        /// <summary>Where the band starts horizontally in the tile component's buffer.</summary>
        public int BufferX { get; }

        /// <summary>Where the band starts vertically in the tile component's buffer.</summary>
        public int BufferY { get; }

        /// <summary>The number of bit-planes the band's exponent and guard bits state.</summary>
        public int BitPlanes { get; }

        /// <summary>The sub-band orientation: <c>0</c> LL, <c>1</c> HL, <c>2</c> LH, <c>3</c> HH.</summary>
        public int Orientation { get; }

        /// <summary>Half the band's quantization step, applied to irreversible tier-1 values.</summary>
        public float QuantizationStep { get; }

        /// <summary>The code-blocks, in the order the packet header names them.</summary>
        public CodeBlock[] Blocks { get; }

        /// <summary>The tree that answers whether each code-block has contributed yet.</summary>
        public JpxTagTree Inclusion { get; }

        /// <summary>The tree that answers how many bit-planes each code-block starts below the band.</summary>
        public JpxTagTree ZeroPlanes { get; }
    }
}
