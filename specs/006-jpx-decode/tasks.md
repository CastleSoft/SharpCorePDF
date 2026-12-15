# Tasks: JPEG 2000 (`JPXDecode`) Image Decoding

**Feature**: `006-jpx-decode` | **Plan**: [plan.md](./plan.md) | **Spec**: [spec.md](./spec.md)

**Tests**: required. Constitution IV and the spec make a test that fails on revert part of every behaviour
change. Phase A's tests are runnable here; Phase B's comparison runs against the committed fixtures and the
pixels Pillow's OpenJPEG decode produced for them, because `opj_decompress` is not installed in this
environment.

**Split**: Phase A (framing and recognition) is delivered. Phase B's entropy layers (tier-1 and tier-2) and its
reversible 5/3 inverse lifting, inverse quantization, the 9/7 path, both colour transforms (RCT and ICT) and the
T013b variant fixtures are delivered and pinned against OpenJPEG — a task is checked only when its evidence
exists.

## Phase A — framing and recognition (delivered)

- [x] **T001** `src/SharpCorePDF.Infrastructure/Pdf/JpxCodestream.cs` — new internal parser: JP2 box walk
  (`jP  ` signature, `ftyp`, `jp2h`, `jp2c`) and codestream main header (`SOC`, `SIZ`, `COD` up to `SOT`).
  Returns a small internal value (width, height, components, precision, wavelet, component transform,
  decomposition levels, container-or-raw) or `false`. Bounds-checked span reads; never throws.
- [x] **T002** `src/SharpCorePDF.Infrastructure/Pdf/PdfImageFilters.cs` — `Normalize` maps `JPX` to
  `JPXDecode`; the pass-through branch classifies a `JPXDecode` payload with the parser: broken → `Failed`
  (damaged), well-formed → unchanged (undecoded, stored bytes). No pixel decode yet.
- [x] **T003** `tests/SharpCorePDF.Tests/PdfJpxFilterTests.cs` — hand-built markers: a 16×16 one-component
  8-bit reversible codestream, a three- and four-component variant, a JP2 wrapper around the same `jp2c`, a
  truncated stream, a bad signature, and each parsed field asserted. The class also reads the five
  OpenJPEG-written fixtures under `Assets/jpx` (grayscale, RGB, lossy, tiled, raw codestream) and asserts
  their framing, plus the extended-length, box-to-end and malformed-marker branches.
- [x] **T004** `tests/SharpCorePDF.Tests/PdfJpxFilterTests.cs` — through `PdfImageFilters.Decode`: a
  well-formed `JPXDecode` stream stays `IsDecodable = false`, `Failed = false`; a broken one is
  `Failed = true`; the `JPX` abbreviation is recognised.
- [x] **T005** `docs/manual/src/08-inspection.md` — the filter table says `JPXDecode` is *recognised and framed*
  (geometry, components, precision) but not yet decoded to pixels, and a broken one is damage.
- [x] **T006** `docs/parity.md` row 14 — the evidence cell records Phase A and states plainly that
  `JPXDecode` pixels remain Phase B.
- [x] **T007** `CHANGELOG.md` `[Unreleased] → Added` — the recognition and damage-classification entry.
- [x] **T008** `docs/adr/0005-image-filter-decoders.md` — the status table notes Phase A landed and Phase B is
  the remaining slice.
- [x] **T009** Build and tests: `dotnet build .\SharpCorePDF.slnx -c Release` zero warnings on both legs, and
  the new tests green on both legs.

## Phase B — sample reconstruction (tier-1 and tier-2 delivered, the wavelet and routing open)

- [x] **T010** `tests/SharpCorePDF.Tests/Assets/jpx/` — five fixtures written by OpenJPEG through Pillow
  13.0.0 (grayscale, RGB, lossy, tiled, raw J2K) with the pixels Pillow decodes from each committed beside
  them (`*.expected.bin`). `opj_decompress` is not installed here, so Pillow's OpenJPEG decode is the
  reference; the generator and values are recorded in ADR-005.
- [x] **T011** `src/SharpCorePDF.Infrastructure/Pdf/JpxMqTables.cs` + `JpxMqDecoder.cs` — the MQ arithmetic
  decoder (Annex C; port of OpenJPEG `mqc.c`). The table's first thirteen states are checked against
  OpenJPEG's rows, a two-zero-byte block decodes to a hand-computed first symbol, and a stream decodes past
  its end to the artificial terminator. The definitive fixture comparison lands with T012/T013.
- [x] **T011b** `src/SharpCorePDF.Infrastructure/Pdf/JpxContextLabels.cs` — the Annex D context labels
  (zero coding, sign, magnitude refinement and sign prediction), ported from OpenJPEG's
  `t1_generate_luts.c`/`t1.c` and pinned by `JpxContextLabelsTests` (46 cases). Consumed by the T012 passes.
- [x] **T012** `src/SharpCorePDF.Infrastructure/Pdf/JpxTier1.cs` — the significance-propagation, magnitude-refinement
  and cleanup passes of Annex D, the vertical-stripe scan and the run-length mode, reconstructed in the doubled
  domain the coder works in. Pinned by `JpxSamplesTests`: the four reversible fixtures decode **bit-exactly** to
  the committed `*.expected.bin`, which is stricter than the ±2 levels ADR-005 asks of a reversible path.
  `JpxTier1Tests` pins the boundary: a code-block style beyond the default, a geometry outside the accepted range
  and no passes at all. Two facts the first attempt got wrong are recorded in ADR-005 — the doubled domain, and
  that the aggregation bit needs an empty *neighbourhood* and not merely an empty group of four.
- [x] **T013** `JpxBitReader.cs`, `JpxTagTree.cs` and `JpxSamples.cs` — Annex B.10.2's bit reader (the seven bits a
  `0xFF` leaves its follower, the header alignment, the artificial end), the inclusion and zero-bit-plane tag trees,
  and the walk from the tile-parts through the packets to the code-blocks, with the level shift at the end.
  Multi-layer packets accumulate. `JpxCodestream` answers a `JpxLayout` for it, so one parser still reads the
  framing. Pinned by the same fixture comparison, by `JpxBitReaderTests` and `JpxTagTreeTests`, and by the refusals
  `JpxSamplesTests` states (the lossy fixture, a truncated payload, and a coding style that states otherwise).
  `docs/tools/validate-jpx.py` reads the same five fixtures back with **`opj_decompress`** — inside
  `docker-compose.validation.yml`, because a Windows workstation has no such command — and every one agrees
  exactly, so the acceptance ADR-005 names is now measured with the tool it names, on every push.
- [x] **T013b** the variants this slice refuses, each with a fixture and a reading: ten OpenJPEG-written variant
  fixtures (`jpx-variant-bypass`, `-reset`, `-termination`, `-vertical-causal`, `-segmentsymbol`, `-precincts`,
  `-progression`, `-subsampling`, `-tileorigin`, `-tileparts`) are committed with their reference pixels beside
  them (Pillow's decode, except the subsampled fixture, whose reference is the lossless input expanded to the
  31 × 31 grid — `opj_decompress -upsample`'s reading) and read by `validate-jpx.py`; `JpxSamplesTests` asserts
  each is reported as a variant and that each fixture states the field whose refusal it pins. `JpxSamples` now
  also refuses non-zero image/tile origins and detects a tile that states more than one tile-part
  (`TNsot > 1`). `docs/tools/make_jpx_variant_fixtures.py` regenerates the fixtures through `opj_compress`
  (locally or in the validation container).
- [x] **T014** `JpxWavelet.cs` — the inverse 5/3 lifting (port of OpenJPEG `dwt.c`'s two-pass
  `opj_dwt_decode_1_`): interleaving by the resolution origin's parity, the update and prediction steps with
  repeated edge samples, run over every level per tile component. `JpxCodestream` reads every `QCD` sub-band
  exponent, `JpxSamples` builds the per-resolution HL/LH/HH bands with their own bit-planes and orientation and
  walks LRCP across resolutions and components. Pinned by three new fixtures (`jpx-gray-wavelet.jp2` 19 × 13 at
  two levels, `jpx-rgb-wavelet.jp2` 16 × 16 at two levels, `jpx-rgb-tiled-wavelet.jp2` in 8 × 8 tiles), all
  bit-exact against the committed Pillow/OpenJPEG pixels, by `PdfContentReaderTests` through the read model, by
  `JpxWaveletTests` for even/odd origins and a single sample, and by `validate-jpx.py` naming every fixture
  (nine with T016a).
  `ImagePixels.Of` no longer treats a `JPXDecode` payload as raw samples when its length equals the pixel count.
  A `COD`/`QCD` exponent-count mismatch and `COC`/`QCC`/`RGN`/`POC` overrides are refused as variants.
- [x] **T015** `JpxWavelet.cs`, `JpxCodestream.cs` and `JpxSamples.cs` — inverse quantization and the inverse 9/7
  lifting (port of OpenJPEG `dwt.c`'s `opj_v8dwt_decode`): `QCD` styles 1 (scalar derived, expanded across the
  bands) and 2 (scalar expounded) are read with exponents and mantissas, the band step is computed from
  precision, exponent and mantissa, and tier-1 values are scaled by half the band step before the 9/7 lifting
  with OpenJPEG's `two_invK` low/high scaling and repeated edge samples. `jpx-rgb-lossy.jp2` (and the new
  `jpx-rgb-lossy-rct.jp2`) decode within the two levels ADR-005 allows; `JpxWaveletTests` pins even/odd-origin
  lines, a single sample, no levels and the refused arguments, and `PdfJpxFilterTests` pins scalar-derived
  expansion and malformed `QCD` payloads.
- [x] **T016a** `JpxColourTransform.cs` and `JpxSamples.cs` — the inverse reversible colour transform (RCT)
  when `COD` states a component transform on a reversible three-component codestream: `G = Y - ((Cb + Cr) >> 2)`,
  `R = Cr + G`, `B = Cb + G` with the arithmetic floor the standard states, applied after the inverse wavelet and
  before the level shift; a component transform on one component or an irreversible codestream stays a variant.
  `jpx-rgb-wavelet-rct.jp2` (16 × 16 RGB, two levels, `mct=1`) decodes byte for byte, and the new fixture exposed
  and pinned the zero-coding orientation mapping: OpenJPEG's generated LUT gives orientation 1 (HL) the swapped
  horizontal/vertical counts and orientation 2 (LH) the unswapped ones. `JpxContextLabelsTests` now has asymmetric
  neighbour counts for both orientations. The irreversible colour transform (ICT) stays with T015's 9/7 path.
- [x] **T016b** `JpxColourTransform.cs` and `JpxSamples.cs` — the inverse irreversible colour transform (ICT)
  when `COD` states a component transform on an irreversible codestream: OpenJPEG's `opj_mct_decode_real`
  coefficients applied across the three floating-point tile components after the 9/7 lifting and before
  rounding and the level shift. `jpx-rgb-lossy-rct.jp2` (16 × 16 RGB, four levels, scalar expounded, `mct=1`)
  decodes within the two-level tolerance; `JpxColourTransformTests` pins the matrix, null guards and length
  refusals, and `JpxSamplesTests`/`PdfContentReaderTests` take both lossy fixtures through the decoder and the
  read model. The component transform on anything but three components remains a variant.
- [x] **T017** `src/SharpCorePDF.Infrastructure/PdfImageFilters.cs` + `PdfPageContentReader.Images.cs` — the decoded
  samples are interleaved by `JpxSamples.Interleave` and reach `PdfImageInfo.DecodedPixels`/`PixelFormat` under
  the inline budget, with `Data` still the stored codestream. The same slice adds
  `PdfWarningKind.ImageFilterVariantUnsupported` so a codestream outside the ported subset is a different answer
  from damage and from an unknown filter.
- [x] **T018** `tests/SharpCorePDF.Tests/PdfContentReaderTests.Jpx.cs` — grayscale, raw codestream, RGB and tiled
  documents are opened through `PdfDocumentReader` and the samples compared with the pixels committed beside each
  fixture; the variant, truncated and budget cases assert the warning each produces and that no pixels are claimed.
  `JpxSamplesTests` gained the budget and outcome assertions.
- [x] **T019** `docs/parity.md` row 14 states the pixel claim with the test names and the `opj_decompress` reading,
  `CHANGELOG.md` carries `[1.10.0]`, the manual's chapters 8 and 27 describe the subset, and the scoped Stryker run
  over the touched files is recorded in `docs/mutation-testing.md`.
