# ADR-005: Decoding the image filters the reader passes through

- **Status**: **Accepted** (2026-11-14) — `RunLengthDecode` (2026-11-14), `CCITTFaxDecode` (2026-11-15) and
  `DCTDecode` (baseline 2026-11-15, progressive 2026-11-15) implemented; `JPXDecode` framing read
  (2026-11-28), its tier-1 and tier-2 layers decode the samples internally (2026-12-11) and `1.10.0` hands the
  reversible 5/3 codestream back as pixels (2026-12-11), with the inverse 5/3 lifting over every decomposition
  level and the inverse reversible colour transform bit-exact since 2026-12-14, and the inverse quantization,
  inverse 9/7 lifting and inverse ICT decode the lossy fixtures within the two-level tolerance since
  2026-12-14, and the T013b variants are pinned by fixtures and refused as `ImageFilterVariantUnsupported`;
  `JBIG2Decode`'s generic region — MMR (G4), and the
  arithmetic (MQ) path for all four templates, with or without typical prediction — symbol dictionaries,
  text regions, generic refinement, region composition and `JBIG2Globals` reach a caller as pixels
  (2026-12-14), held to `jbig2dec` on 14 fixtures
- **Date**: 2026-11-14
- **Related**: [`docs/parity.md`](../parity.md) row 14,
  [`docs/manual/src/08-inspection.md`](../../manual/src/08-inspection.md),
  [`ADR-001`](0001-pdf-platform-boundary.md)

## Context

Row 14 of the parity matrix asks the reader to "decode image pixels when asked". It does that for
`FlateDecode` (with predictors), `LZWDecode`, `ASCIIHexDecode`, `ASCII85Decode` and, since this ADR,
`RunLengthDecode`. Every other filter is handed back as stored bytes with `ImageFilterUnsupported` rather
than decoded, which is correct for a filter nobody has written a decoder for — but four of those filters
are common enough that "the caller can read the JPEG itself" is not an answer for a *pixel* API:

| Filter | What it is | Why it matters |
| --- | --- | --- |
| `CCITTFaxDecode` | Group 3 and Group 4 fax coding for bilevel data | the shape a scanned page usually has |
| `DCTDecode` | JPEG (baseline, extended, progressive) | the shape a photograph or a screenshot usually has |
| `JPXDecode` | JPEG 2000 (JP2 or raw codestream) | mandated for PDF/A-2 and later, so archival documents carry it |
| `JBIG2Decode` | JBIG2 generic region, symbol dictionary, text region | the compact shape a scanned text page can have |

`CCITTFaxDecode`, `JPXDecode` and `JBIG2Decode` are **not** bytes a caller can hand to another reader: they
have no container a JPEG viewer accepts. `DCTDecode` is the exception — its bytes *are* a JPEG — which is
why it was the one pass-through this library documented.

## Decision

Each filter is **hand-written**, in this repository, against the specification, with no new package
reference. ADR-001 keeps the product free of a third-party PDF or imaging engine, and the trimming and
Native AOT claims rest on `src/` depending on the base class library alone. A decoder is added in
`PdfFilters` (a partial beside `PdfFilters.Lzw.cs`), wired into `PdfImageFilters.TryDecodeOne`, and exposed
through the same contract `ImagePixels.Of` already applies: `Gray8`, `Rgb24` or `Cmyk32`, a payload that
matches the geometry, and `null` for anything the decoder cannot state.

Shipping order and acceptance criteria:

| Filter | Variants in scope | Acceptance |
| --- | --- | --- |
| `RunLengthDecode` | — | **Done.** Literal and repeat runs, an optional end-of-data byte, a truncated stream decoded as far as it goes. `PdfImageFilterTests` and the `FilterChains` fixture pin it, and the image is exposed as `Gray8`. |
| `CCITTFaxDecode` | Group 3 one-dimensional (`/K` = 0), Group 3 two-dimensional (`/K` > 0), Group 4 (`/K` < 0); `/Columns`, `/Rows`, `/BlackIs1`, `/EncodedByteAlign`, `/EndOfLine` | The decoded bilevel bits equal an independent decoder's output on the same bytes. Evidence: Pillow's CCITT reader through `pikepdf` on the fixture, and a real fax sample in `tests/.../Assets/parity/images`. |
| `DCTDecode` | SOF0, SOF1, SOF2; restart markers; 1, 3 and 4 components; 4:4:4, 4:2:2, 4:2:0; YCbCr and CMYK/YCCK (Adobe APP14); EXIF orientation | Geometry and component count exact; every sample within **2 levels** of a reference decoder (an integer IDCT is allowed to differ by rounding). Evidence: Pillow on the `tests/SharpCorePDF.Tests/Assets/jpeg/jpeg-*.jpg` fixtures — baseline 4:4:4, grayscale, 4:2:0, CMYK and restart, plus progressive 4:4:4, 4:2:0, grayscale, CMYK, non-square, sparse and restart-interval — compared pixel by pixel, with the per-image maximum recorded in `docs/mutation-testing.md`. |
| `JPXDecode` | JP2 and raw J2K codestream; 5/3 reversible and 9/7 irreversible; tiles and tile-parts | Reversible path **bit-exact**; irreversible path within 2 levels. Evidence: `opj_decompress` on the same codestream. |
| `JBIG2Decode` | Generic region, symbol dictionary, text region, MMR | Bit-exact bilevel output. Evidence: `jbig2dec` on the same stream. |

Every slice also lands a manual section (chapter 8's filter table and the image chapter), a sentence in
parity row 14, a changelog entry, and a scoped Stryker run over the new decoder whose survivors are read
and recorded, the way this repository treats every other file.

## Rejected alternatives

- **A package** (`SkiaSharp`, `ImageSharp`, `Magick.NET`): breaks ADR-001 and the "depends on nothing but the
  base class library" claim the AOT smoke app checks; it also puts a native load in the first call that
  reads a page.
- **Shelling out** to `opj_decompress`, `jbig2dec` or `djpeg`: a library that needs an external process to
  read a page is not the product.
- **Leaving `DCTDecode` as a pass-through**: a caller can already read the JPEG from `PdfImage.Data`; what
  it cannot do is get *pixels*, which is what row 14 asks for.

## Consequences

- The order is by frequency: most scanned pages are CCITT G4 or JPEG, so the first two slices cover the
  common case before the archival and text-optimised codecs follow.
- `JPXDecode` and `JBIG2Decode` are the largest. If a slice's acceptance criteria prove too broad (JPX
  tiling, JBIG2 symbol refinement), that slice gets its own ADR rather than widening this one.
- A decoded JPEG or JP2 image stops reporting `IsDecodable=false`, so the `ImagePixels` budget rules apply:
  a payload above the inline budget is measured rather than held, and `PixelFormat` stays `null` for it.
- `PdfFilters.Decode` (the strict route for object streams and attachments) is unchanged: a filter is added
  there only when the specification allows it in an object stream, which `RunLengthDecode` and the four
  image codecs do not.

## Fixtures for the CCITT slice (2026-11-14)

The next slice starts from data rather than from a description. Two strips and the bitmap they must produce
are committed beside the other image fixtures:

- `tests/SharpCorePDF.Tests/Assets/ccitt/ccitt-g4.bin` — 26 bytes, Group 4, a 16 x 16 bilevel fixture
  (a diagonal and a 6 x 6 block), written by Pillow 13.0.0 through libtiff.
- `ccitt-g3.bin` — the same bitmap as Group 3 one-dimensional, 68 bytes.
- `ccitt-expected.bin` — the 32 bytes Pillow decodes for that bitmap (`tobytes()`, 1 is white), rows padded
  to a whole byte; the geometry is 16 x 16.

They sit under `Assets/ccitt`, not `Assets/parity`, because `ParityCorpusTests` treats every file under
`Assets/parity` as a manifest entry.

The generator is the one that produced `lzw-tiff-strip.bin`: `Image.save(format='TIFF',
compression='group4'|'group3')`, then a TIFF IFD read of `StripOffsets` (273) and `StripByteCounts` (279).

Two facts the first attempt established, so the next one does not rediscover them:

1. **The raw bitmap and `tobytes()` are complements.** Pillow's TIFF states a photometric that makes the
   decoded samples the inverse of the mode-`1` pixels, so a decoder that fills black runs with 1 matches
   `ccitt-expected.txt` only under the matching `BlackIs1` value.
2. **A line may start with a zero-length white run.** The transition at position 0 is what a line that
   starts black states; a decoder that records only transitions after the first pixel shifts the parity of
   every later `b1`. Record every transition, including one at 0.
3. **`b1` is measured from the last changing element, not from the paint position.** After a vertical or
   horizontal mode the last transition *is* the new position, so a search of `>= position` selects the
   transition the decoder has just consumed. That is what the Group 4 fixture hits on its twelfth line:
   reference line 11 (`FFEF`) has transitions `[0, 11, 12, 16]`, the decoder reaches position 12 with
   white, and `b1 = 12` makes the stream's `0000010` (V-3) resolve to 9, left of the position. The fix is
   to carry `a0` — starting at -1 and set to the transition after every mode (pass moves it to `b2`,
   horizontal to `a2`, vertical to `a1`) — and to search for the first reference transition **strictly
   greater than `a0`**. With that, line 12's `b1` is 16, V-3 resolves to 13, and the line completes.

Both slices are shipped: the Group 4 fixture decodes every line against this data, the Group 3 fixture
decodes as well, and `PdfCcittFilterTests` pins both.

## Fixtures for the DCT slice (2026-11-15)

The baseline decoder starts from a 4:4:4 reference so that chroma upsampling cannot mask a bug:

- `tests/SharpCorePDF.Tests/Assets/jpeg/jpeg-444.jpg` — 16 x 16 RGB, quality 95, `subsampling=0`, written
  by Pillow 13.0.0.
- `jpeg-444-expected.bin` — the 768 bytes Pillow decodes from that file (`RGB`, 3 bytes per pixel).
- `jpeg-gray.jpg` and `jpeg-gray-expected.bin` — the same bitmap as one component (256 bytes).

The expected bytes are Pillow's decode of the JPEG, not the source pixels: JPEG is lossy, so the reference
is the decoder's output, and the acceptance is a per-sample difference of at most 2.

**The contract question the slice settles.** A `DCTDecode` image currently reports `Data` as the stored JPEG
bytes and `DecodedPixels` as `null`. The slice keeps `Data` as the stored bytes — it is the payload the
document holds — and fills `DecodedPixels` from the new decoder, so a caller that wants the JPEG still has it
and a caller that wants pixels gets them. `ImagePixels` stops excluding `DCTDecode` once `TryDecodeJpeg` is
wired; the budget rules then apply to the pixel buffer as they do to every other decoded filter.

Order: SOF0 (baseline) first, against these fixtures; SOF1 (extended) and SOF2 (progressive) after it, with
their own fixtures and the same ±2 tolerance.

The baseline decoder is implemented: `PdfJpegFilterTests` decodes both fixtures within two levels of
Pillow, and the contract above holds — `Data` is the stored JPEG, `DecodedPixels` the samples. The variants
the mutation survivors asked for are there too: `jpeg-420.jpg` (4:2:0, decoded with libjpeg's 3:1 fancy
filter and within two levels of Pillow), `jpeg-cmyk.jpg` (four components, inverted as the `/Decode` array
states) and `jpeg-restart.jpg` (restart markers).

The progressive decoder followed on 2026-11-15: the scans' quantised coefficients are accumulated in one
grid per component and the inverse DCT runs once at the end, so a non-interleaved AC scan (one component,
its blocks) and an interleaved DC scan (every component, MCU order) both land on the same blocks. Seven
fixtures pin it — `jpeg-progressive.jpg` (32 x 32, quality 95, 4:4:4), `jpeg-progressive-420.jpg` (4:2:0),
`jpeg-progressive-gray.jpg` (one component), `jpeg-progressive-cmyk.jpg` (four components), and
`jpeg-progressive-wide.jpg` (32 x 16, so the block counts differ), `jpeg-progressive-sparse.jpg` (flat
areas, so the EOB runs and zero runs are used) and `jpeg-progressive-restart.jpg` (150 restart markers,
so the predictors and the EOB run reset) — each compared with Pillow's decode within two levels. The
truncated-stream theory cuts the entropy data at nine points and pins the refusals.
Two details cost a debugging round and are written down because a first implementation gets both wrong
without failing: in an AC refinement scan the sign bit of a new coefficient is read **before** the
correction bits of the coefficients the run passes over, and a sign bit of **1 means positive** (0 means
negative) — the inverse of the magnitude-field convention an AC first scan uses. Getting either backwards
decodes every scan to the end and leaves a handful of coefficients one or two steps out, which is why the
acceptance is a pixel comparison and not "it decoded".

## Fixtures for the JPX slice (2026-11-28)

The framing slice starts from real files rather than from a description. Five fixtures were written by
OpenJPEG through **Pillow 13.0.0**, the encoder the JPEG and CCITT slices already used, and each carries the
pixels Pillow decodes from it beside it (`*.expected.bin`):

| Fixture | What it states |
| --- | --- |
| `jpx-gray-reversible.jp2` | 16 × 16, one component, 8-bit, 5/3 reversible |
| `jpx-rgb-reversible.jp2` | 16 × 16, three components, 8-bit, 5/3 reversible |
| `jpx-rgb-lossy.jp2` | 16 × 16, three components, 8-bit, 9/7 irreversible |
| `jpx-gray-raw.j2k` | the grayscale image as a bare J2K codestream (no JP2 container) |
| `jpx-rgb-tiled.jp2` | 16 × 16 image in 8 × 8 tiles, three components, 8-bit |

They live under `tests/SharpCorePDF.Tests/Assets/jpx` — not `Assets/parity`, which `ParityCorpusTests` treats
as a manifest entry — and `SharpCorePDF.Tests.csproj` copies them to the test output. `PdfJpxFilterTests`
reads each one and asserts the geometry, component count, precision and wavelet the main header states, so
the parser is validated against an independent encoder and not only against marker bytes it built itself. The
reference pixels are the evidence the sample decoder (the next slice) will be held to; `opj_decompress` is
not installed on this workstation, so Pillow's OpenJPEG decode stands in for it, exactly as its encoder stood
in for `opj_compress`.

The generator is [`docs/tools/make_jpx_fixtures.py`](../tools/make_jpx_fixtures.py) (Pillow 13.0.0): it writes
each codestream with `Image.save(format="JPEG2000", ...)` and each reference pixel file with
`Image.open(...).tobytes()`. Running it again on the same Pillow version reproduces the committed bytes.

**That stood-in reading was retired on 2026-12-11.** `docs/tools/validate-jpx.py` now runs
`opj_decompress` — the command this ADR names as the acceptance — over all five fixtures in the container
`docker-compose.validation.yml` builds, and every one agrees exactly with the pixels committed beside it; the
record is in the tier-1 section below and `validation.yml` repeats the reading on every push.

## Tier-1 and tier-2 land (2026-12-11)

The entropy layers are now code in this repository, and the four reversible fixtures are the evidence:

- `JpxMqDecoder` gained the two entry points tier-1 needs — a reset to the state a code-block starts in, and the
  three contexts the standard seeds (`0` at state 4, `17` at 3, `18` at 46) — and the 47-state table was checked
  against OpenJPEG's `mqc_states` for **every** state, not the first thirteen the earlier slice pinned.
- `JpxTier1` decodes one code-block: the significance, magnitude-refinement and cleanup passes of Annex D, the
  vertical-stripe scan, and the run-length mode, reconstructed in the doubled domain the coder works in.
- `JpxBitReader` and `JpxTagTree` are Annex B.10.2: the seven bits a `0xFF` leaves its follower, the byte
  alignment a header ends with, and the inclusion and zero-bit-plane trees that keep their state across layers.
- `JpxSamples` walks the tile-parts and packets, decodes the code-blocks below them and level-shifts the result;
  `JpxCodestream` now answers a whole `JpxLayout` rather than the framing alone.

The acceptance is `JpxSamplesTests`: `jpx-gray-reversible.jp2`, `jpx-gray-raw.j2k`, `jpx-rgb-reversible.jp2` and
`jpx-rgb-tiled.jp2` decode **bit-exactly** to the pixels committed beside them, and the lossy one, a truncated
payload and codestreams whose coding markers state something else are refused. That is a stricter reading than
the ±2 levels this ADR asks of a reversible path, because nothing between the code-block and the sample may
round.

**And it is now the tool this ADR names, not a stand-in.** `docs/tools/validate-jpx.py` decodes every fixture
with `opj_decompress` and compares it with the committed pixels; run through `docker-compose.validation.yml`,
all five agree **exactly** — the lossy fixture has a worst difference of 0 rather than the two levels its path
allows. `validation.yml` repeats that reading on every push and fails when `opj_decompress` is absent instead of
falling back to Pillow, so the "Pillow stood in for opj_decompress" caveat above now applies only to how the
reference pixels were produced.

Three facts cost a debugging round each and are written down rather than rediscovered:

1. **The doubled domain.** The decoder's first cleanup pass uses `one = 1 << numbps`, which sits one bit-plane
   above the encoder's most-significant pass, and the reference divides every coefficient by 2 as it copies a
   code-block into the tile buffer. A decoder that reconstructs the encoder's plane directly ends up out by a
   factor of two.
2. **The aggregation bit is not per group of four.** The cleanup pass's run-length mode may only be used where
   the four coefficients *and every one of their neighbours* are insignificant. Reading it as "the four carry no
   flag yet" desynchronises the MQ stream at the first column beside a significant one, and every coefficient
   after that point is noise — which is what the first run produced.
3. **A code-block's stated length carries slack.** For a non-terminated pass the encoder states up to three
   bytes more than the MQ coder produced, so a tile-part holds bytes the decoder never reads. A packet reader
   that insists on consuming all of them fails a well-formed file.

The boundary is narrow on purpose: one resolution (so no wavelet), the default code-block style, the reversible
transform, one precinct per band, one tile-part per tile, the LRCP progression order and no multiple-component
transform. `jpx-rgb-lossy.jp2` is refused because inverse quantization and the 9/7 lifting are still missing.
Nothing is wired into `PdfImageFilters` yet, so a `JPXDecode` payload still reports its stored bytes with
`IsDecodable` cleared: handing pixels back through `ImagePixels`, with its budgets and the four-component and
truncated cases, is the next slice.

## The samples reach a caller (1.10.0, 2026-12-11)

The entropy layers landed as code one session earlier and nothing used them: `JPXDecode` still reported its
bytes with `IsDecodable` cleared. This slice is the short one that changes what a caller sees, and it is
deliberately small.

`PdfImageFilters.Decode` now runs the decoder on a payload that identifies itself as JPEG 2000 and reports
**what became of it** instead of collapsing it into a boolean:

| The codestream | `IsDecodable` | Pixels | Warning |
| --- | --- | --- | --- |
| the subset the port states — reversible 5/3, one resolution, one precinct per band, LRCP, the default code-block style, no component transform, unit subsampling, one tile-part per tile, one, three or four components | true | `Gray8`, `Rgb24` or `Cmyk32` | none |
| one the samples of which would not fit the caller's budget | true | none | none — the payload is measured, as a JPEG's is |
| outside that subset | false | none | `ImageFilterVariantUnsupported` (new kind) |
| readable frame, no usable tile data or a broken packet | false | none | `ImageDataUnreadable` |
| not recognisably JPEG 2000 | false | none | `ImageFilterUnsupported` |

The new kind is the part that makes the boundary usable rather than merely stated: a caller can tell "this file
is damaged, ask for it again" from "this build does not reconstruct this form, re-encode the image or upgrade".
It is one member added to a public enum, snapshotted in `PublicAPI.Unshipped.txt` in the same commit, and the
enum's own remark already says the set is open and a `switch` over it must keep a `default` arm.

**The pixels travel through the read model the way a JPEG's do.** `PdfImageInfo.Data` stays the stored
codestream, `DecodedPixels` carries the samples and `PixelFormat` names the layout, so a caller that wants the
JP2 still has it — the contract `1.2.0` established for `DCTDecode`. `JpxSamples.Interleave` is the one place
the planar coefficients become the interleaved bytes that contract states.

**What the slice is held to.** `PdfContentReaderTests` (the `Jpx` partial) embeds the four committed reversible
codestreams in documents the reader opens, and asserts the samples against the pixels committed beside each
fixture — bit-exact, through the same path a consumer uses. The variant, damaged and budget cases assert the
warning kind each produces, which is the part a boolean could not express. `JpxSamplesTests` gained the budget
and outcome assertions, and `docs/mutation-testing.md` records the reading of the files this slice touched.

The remaining JPX work is unchanged and still open: inverse quantization and the 5/3 lifting (T014), the 9/7
path (T015), RCT/ICT (T016), and the variants `ImageFilterVariantUnsupported` now names (T013b). Each needs
fixtures that carry a decomposition, which is why the next slice starts with `make_jpx_fixtures.py` rather than
with `dwt.c`.

## The inverse 5/3 wavelet lands (2026-12-14)

The reversible path now lifts a codestream whose `COD` states a decomposition. `JpxWavelet` is a port of
OpenJPEG's two-pass `opj_dwt_decode_1_` form of the 5/3 inverse lifting: the resolution's parity selects the
interleaving, the update step divides by four with a rounding of two, and the prediction step halves, with the
signal's edge samples repeated. It runs over each tile component after the tier-1 coefficients are halved into
the band layout and before the level shift, for every level the main header states. The geometry follows the
same reference (`tcd.c`): the HL, LH and HH bands sit beside, below and diagonally from the previous resolution,
each with its own `QCD` exponent and orientation, and the packet walk is LRCP across resolutions and components
one precinct per band wide.

Three fixtures were added to the set, written by the same generator (Pillow 13.0.0) and committed with the
pixels Pillow decodes beside them:

| Fixture | What it states |
| --- | --- |
| `jpx-gray-wavelet.jp2` | 19 × 13, one component, 8-bit, 5/3 reversible, two decomposition levels — odd and even line lengths |
| `jpx-rgb-wavelet.jp2` | 16 × 16, three components, 8-bit, 5/3 reversible, two decomposition levels, no component transform (`mct=0`) |
| `jpx-rgb-tiled-wavelet.jp2` | 16 × 16 in 8 × 8 tiles, three components, 8-bit, 5/3 reversible, one decomposition level (`mct=0`) |

`JpxSamplesTests` compares all three byte for byte with `*.expected.bin`, `PdfContentReaderTests` (the `Jpx`
partial) takes the grayscale and the tiled colour fixture through the read model, and `docs/tools/validate-jpx.py`
names all eight fixtures so the container run over `opj_decompress` covers the new ones too. `JpxWaveletTests`
pins the even-origin, odd-origin and single-sample lines the fixtures do not isolate.

The remaining JPX slices are unchanged: inverse quantization and the 9/7 lifting (T015), the inverse RCT/ICT when
`COD` states a component transform (T016), and the variants T013b names (precincts, another progression order,
code-block styles beyond the default, a second tile-part per tile, non-unit subsampling or tile origin). A
reversible codestream whose `COD` and `QCD` disagree about the number of sub-bands is refused as a variant, and
the main header's `COC`/`QCC`/`RGN`/`POC` overrides are refused the same way rather than silently ignored.

## The reversible colour transform, and the orientation it exposed (2026-12-14)

A reversible codestream whose `COD` states a component transform (`mct=1`) now decodes to red, green and blue.
`JpxColourTransform.InverseRct` applies ISO/IEC 15444-1 Annex G's inverse transform over three same-length planes
after the inverse wavelet and before the level shift, the order `tcd.c` takes: the green sample is luminance less
a quarter of the summed chrominances with an arithmetic floor, and red and blue add one chrominance back to that
green. `JpxSamples` accepts the transform only for three reversible components; a transform on one component or
an irreversible codestream stays a variant, and the irreversible transform (ICT) belongs to the 9/7 path because
it operates on the floating-point values that path produces.

One fixture joins the set, written by the same generator and committed with Pillow's pixels beside it:

| Fixture | What it states |
| --- | --- |
| `jpx-rgb-wavelet-rct.jp2` | 16 × 16, three components, 8-bit, 5/3 reversible, two decomposition levels, component transform stated (`mct=1`) |

`JpxSamplesTests`, `PdfContentReaderTests` (the `Jpx` partial) and `docs/tools/validate-jpx.py` cover it; the
validation script now names nine fixtures. `JpxColourTransformTests` pins the arithmetic, its negative-sum floor
and the plane sets it refuses.

**A bug the fixture found:** the tier-1 zero-coding context mapping had the HL and LH orientations swapped
against OpenJPEG's generated LUT. `t1_generate_luts.c` stores the swapped `h`/`v` table under orientation index 1
(HL) and the unswapped one under 2 (LH); `JpxContextLabels.ZeroCodingContext` swapped orientation 2 instead. The
committed wavelet and RGB fixtures happened not to distinguish the two, and the new `mct=1` fixture did — its HL
and LH bands were the only ones off, by small amounts, while LL and HH decoded exactly. The mapping is corrected
and `JpxContextLabelsTests` now pins asymmetric neighbour counts for both orientations.

The remaining JPX slices were inverse quantization and the 9/7 lifting (T015), the inverse irreversible component
transform (T016b, with T015), and the variants T013b names; the first two landed in the next section.

## The lossy path and the irreversible colour transform (2026-12-14)

A codestream that states the irreversible 9/7 wavelet now decodes too. `JpxCodestream` reads the scalar-derived
(`QCD` style 1, one pair expanded across the bands as OpenJPEG's parser does) and scalar-expounded (style 2)
quantization tables with both exponents and mantissas, alongside the no-quantization style 0 the reversible
path uses. `JpxSamples` computes each band's step from the component precision, exponent and mantissa
(`(1 + mantissa / 2048) × 2^(precision − exponent)` for the decoder, with OpenJPEG's `two_invK` compensation
built into that formula) and scales the doubled tier-1 value by half that step into a floating-point tile
buffer. `JpxWavelet.Inverse97` is the scalar port of `dwt.c`'s `opj_v8dwt_decode`: the low and high samples are
interleaved by the origin's parity, scaled by `K = 1.230174105` and the reference's `two_invK = 1.625732422`,
and lifted by the four steps (`−delta`, `−gamma`, `−beta`, `−alpha`) with the reference's repeated-edge rule.
`JpxColourTransform.InverseIct` applies `opj_mct_decode_real`'s matrix across the three floating-point tile
components, then the samples are rounded with `lrintf`'s nearest-even rule and level-shifted.

One fixture joins the set, written by the same generator and committed with Pillow's pixels beside it:

| Fixture | What it states |
| --- | --- |
| `jpx-rgb-lossy-rct.jp2` | 16 × 16, three components, 8-bit, 9/7 irreversible, four decomposition levels, scalar-expounded quantization, component transform stated (`mct=1`) |

Both `jpx-rgb-lossy.jp2` (`mct=0`) and the new `jpx-rgb-lossy-rct.jp2` decode within the two sample levels
ADR-005 allows for an irreversible path; the exact-match rule stays for the reversible fixtures.
`JpxSamplesTests` and `PdfContentReaderTests` assert the two-level bound over the whole image, `JpxWaveletTests`
pins even- and odd-origin 9/7 lines, a single sample, zero levels and the refused arguments,
`JpxColourTransformTests` pins the ICT matrix, null guards and length refusals, and `PdfJpxFilterTests` pins
scalar-derived `QCD` expansion and malformed scalar payloads. `docs/tools/validate-jpx.py` now names ten
fixtures.

The remaining JPX slice was the set of variants T013b names; it landed in the next section. A codestream
whose wavelet and quantization style disagree — an irreversible transform with style 0, or a reversible one
with style 1 or 2 — is refused as a variant, as is a component transform over anything but three components.

## The JPX variants, pinned as fixtures (2026-12-14)

Ten OpenJPEG-written fixtures state each form the decoder refuses and name its answer
`ImageFilterVariantUnsupported`:

| Fixture | What it states |
| --- | --- |
| `jpx-variant-bypass.jp2` | code-block style `BYPASS` (`-M 1`) |
| `jpx-variant-reset.jp2` | code-block style `RESET` (`-M 2`) |
| `jpx-variant-termination.jp2` | code-block style `TERMALL` (`-M 4`) |
| `jpx-variant-vertical-causal.jp2` | code-block style `VSC` (`-M 8`) |
| `jpx-variant-segmentsymbol.jp2` | code-block style `SEGSYM` (`-M 32`) |
| `jpx-variant-precincts.jp2` | explicit precinct subdivision (`Scod` bit 0) |
| `jpx-variant-progression.jp2` | `RLCP` progression order |
| `jpx-variant-subsampling.jp2` | 2 × 2 component subsampling on a 31 × 31 image |
| `jpx-variant-tileorigin.jp2` | non-zero image origin (2, 2) and tile origin (1, 1) |
| `jpx-variant-tileparts.jp2` | three tile-parts for one tile (`TNsot = 3`) |

`docs/tools/make_jpx_variant_fixtures.py` regenerates them with `opj_compress` (2.5.0 in the validation image)
and Pillow writes the reference pixels beside them, except for the subsampled fixture: Pillow's decode of a
codestream with subsampled components interleaves the component planes at the image size and is not a reading of
it, so that reference is the lossless input expanded onto the 31 × 31 grid by nearest neighbour, which is what
`opj_decompress -upsample` prints (2026-12-15). `docs/tools/validate-jpx.py` names all twenty fixtures and asks
`opj_decompress` for `-upsample`, because without it the tool writes the component resolution (16 × 16);
`opj_decompress` is required and the subsampled fixture is always compared on the 31 × 31 grid. The Pillow
fallback was removed on 2027-01-01 because Pillow <= 13.0.0 is affected by CVE-2026-137940 /
GHSA-rr9w-vmjp-9cg9; the validator reads `opj_decompress`'s PNM output with the standard library instead.
`JpxSamplesTests` asserts each is reported as a variant and reads back the field each fixture states. The decoder
also now refuses a non-zero image or tile origin up front, and detects a tile that declares more than one
tile-part from `SOT`'s `TNsot` before trying to decode a partial tile-part as if it were the whole tile; a
`TNsot` of one with a later `TPsot` above zero is still caught by the existing variant check.

## Fixtures for the JBIG2 slice (2026-12-13)

The first JBIG2 slice reconstructs the shape a scanned page most often has: a page coded as one MMR (CCITT
Group 4) generic region covering it. The fixture is built by `docs/tools/make_jbig2_fixtures.py` from the committed
CCITT G4 strip, and `jbig2dec` — the reader this ADR names — decodes it to the bitmap committed beside it, byte
for byte:

```text
tests/SharpCorePDF.Tests/Assets/jbig2/
├── jbig2-g4.jb2               # page information, one MMR generic region, end of page
└── jbig2-g4.jb2.expected.bin  # the bitmap jbig2dec decodes it to (== ccitt-expected.bin)
```

Two facts the byte layout cost, recorded so a first implementation does not rediscover them:

1. **The region segment information field is width, height, X, Y, then a flags byte** — not X, Y, W, H. With the
   wrong order `jbig2dec` reports "0 x 0 region at (16, 16)" and decodes nothing, a symptom that names the cause
   only once it is known.
2. **A page needs no end-of-file segment to decode.** `jbig2dec` reads the page stream to its end; a hand-written
   end-of-file segment (type 50) was rejected as "segment too short" here, and no committed stream needs one, so the
   fixture ends at the end-of-page segment.

## The arithmetic generic region (2026-12-13)

The second fixture is the arithmetic path `jbig2enc` writes by default. `docs/tools/make_jbig2_fixtures.py` cannot
reproduce it — that needs an encoder — so its provenance is recorded here instead: `jbig2enc` was run once on the same
16 x 16 bitmap (`jbig2 -p`) to write `jbig2-arith.jb2` (88 bytes: page information and one immediate generic region,
MMR off, template 0, TPGD off, the standard adaptive template pixels, 21 bytes of MQ data), and `jbig2dec` decodes it
to exactly `ccitt-expected.bin`. A third fixture, `jbig2-arith-tpgd.jb2`, is the same bitmap encoded with typical
prediction (`jbig2 -p -d`); it exercises the line loop where a line that repeats the one above is copied rather than
decoded, and `jbig2dec` decodes it to the same bitmap. The fixtures stay committed and `jbig2dec` re-reads them on
every push; only their generation is external, and the encoder never enters the repository or CI.

Two facts this slice cost, recorded so the next one does not rediscover them:

1. **The segment header order is number, flags, referred-to count, referred-to numbers, page association, data
   length** — count *before* page association, the short-form count in the *high* three bits, and each referred-to
   number one, two or four bytes by the segment's own number. A parser that reads the page association first
   mis-aligns on `jbig2enc`'s output; the layout here was read from `jbig2dec`'s `jbig2_segment.c`, not guessed.
2. **The MQ decoder's `C` register starts as the one's complement of the first byte** (`~B << 16`), and each byte is
   added complemented (`0xFF00 - (B << 8)`). That is the one place JBIG2's coder differs from JPEG 2000's, and a wrong
   initialization still decodes the first few rows, which is why the comparison is the whole page.

The other templates, typical prediction, symbol dictionaries and text regions are the next slices; a page that needs
one is reported as `ImageFilterVariantUnsupported`, and its fixture and `jbig2dec` reading are what those tasks begin
from.

## The other generic region templates (2026-12-13)

No encoder here writes a generic region other than template 0 (`jbig2enc` hardcodes it, and its 13-pixel path is
symbol refinement, not template 1). So templates 1–3 needed an encoder of their own before they could be claimed.
`docs/tools/make_jbig2_templates.py` carries one: the MQ encoder (`encode_bit`/`byteout`/`encode_final`) is a port of
`jbig2enc`'s `jbig2arith.cc`, and the three context models are the ones `jbig2dec`'s
`jbig2_decode_generic_template{1,2,3}_unopt` decode. It is held to two readings before it is trusted — the
template-0 stream it produces is byte-identical to `jbig2enc`'s own 21 bytes, and `jbig2dec` decodes every stream it
writes to the committed bitmap — so `jbig2-arith-t1.jb2`, `-t2` and `-t3` are reproducible in this repository, and
`validation.yml` re-reads them with `jbig2dec` on every push. The same encoder writes `jbig2-arith-t{1,2,3}-tpgd.jb2`
from a bitmap with duplicate rows, so the copy path is exercised; the typical-prediction pseudo-context is per
template (`0x0795`, `0x00E5`, `0x0195`), which the fixtures confirm. Each fixture states the one adaptive template
pixel as (3, -1).

**One bit-layout fact the slice cost:** the generic region flags are `bit 0 MMR, bits 1–2 GBTEMPLATE, bit 3
TPGDON`, and template 0 states four adaptive template pixels (eight bytes) while templates 1–3 state one (two bytes).
Both were read from `jbig2dec`'s `jbig2_immediate_generic_region`, not guessed — a first reading of the flag bits put
TPGD at bit 4 and the template at bits 2–3, which decodes the wrong context.

## JBIG2 symbols, text, refinement, composition and globals (2026-12-14)

Phase B of `specs/007-jbig2-decode` landed as four parts, each pinned by a `jbig2dec` reading:

- **Symbols and text (`Jbig2SymbolCodec`, `Jbig2TextCodec`).** Arithmetic symbol dictionaries decode height
  classes, arithmetic widths (`IADH`, `IADW`), independent generic-region glyphs sharing one arithmetic state
  and one generic context pool, and export runs (`IAEX`); a dictionary is decoded on demand by segment number,
  so a dictionary in a globals stream or earlier in the page stream is found without a second pass. Arithmetic
  text regions decode strips, symbol IDs (`IAID`), cursor and T deltas, reference corners, transposition and
  combination operators. `jbig2-symbol.jb2` (two glyphs, four instances, 64 × 32) decodes to the bitmap
  `jbig2dec` produces, byte for byte.
- **Generic refinement (`Jbig2Refinement`).** Both refinement templates, adaptive reference pixels, `TPGRON`
  implicit values and the page-buffer or referred-intermediate reference are ported from `jbig2dec`'s
  `jbig2_refinement.c`. `docs/tools/make_jbig2_refinement.py` writes template-0 and template-1 fixtures with
  the in-repo MQ encoder; `jbig2dec` decodes both to the committed bitmaps.
- **Composition.** Each region keeps its `x`, `y` and external combination operator (OR, AND, XOR, XNOR,
  replace) and draws onto a page cleared to its default pixel. `jbig2-compose.jb2` composes two halves with OR
  then XOR; `jbig2-compose-default.jb2` starts from default pixel one.
- **`JBIG2Globals`.** `PdfImageFilters.Decode` takes the document reader, resolves `/DecodeParms /
  JBIG2Globals` to a stream, decodes it through `PdfFilters.Decode` (Flate included) and passes its segments
  with the page stream. A PDF whose globals stream is Flate-compressed exposes the symbol page as `Gray8`;
  the same page stream without globals is a variant, not damage.

The segment walk now uses the standard's type codes: 39 is the immediate lossless generic region, 40/42/43 the
intermediate/immediate/lossless generic refinement, 50 end of stripe and 51 end of file. A refinement segment
whose adaptive pixel and template the standard allows is decoded; the Huffman and refinement/aggregate
symbol forms, pattern dictionaries, halftone regions and striped pages are refused as variants.

## Status of the slices

| Slice | State |
| --- | --- |
| `RunLengthDecode` | **Implemented** (2026-11-14) |
| `CCITTFaxDecode` | **Implemented** (2026-11-15) |
| `DCTDecode` | **Baseline (SOF0/SOF1) and progressive (SOF2) implemented, fancy upsampling** (2026-11-15); `JPXDecode` next |
| `JPXDecode` | **Framing read and validated against OpenJPEG-written fixtures** (2026-11-28); tier-1 and tier-2 decode the samples (2026-12-11); **the reversible 5/3 codestream reaches a caller as `Gray8`/`Rgb24`/`Cmyk32` since `1.10.0`** (2026-12-11); **the inverse 5/3 lifting over any decomposition level, in tiles and across components, and the inverse reversible colour transform over three components are bit-exact against OpenJPEG since 2026-12-14**; **inverse quantization (styles 1 and 2), the inverse 9/7 lifting and the inverse ICT decode both lossy fixtures within the two-level tolerance since 2026-12-14**; **the T013b variants are pinned by ten fixtures and named by `ImageFilterVariantUnsupported` since 2026-12-14 — the JPX subset is complete** |
| `JBIG2Decode` | **MMR and arithmetic generic regions (templates 0–3, with or without typical prediction), arithmetic symbol dictionaries and text regions, generic refinement (both templates, `TPGRON`), composition of several regions with all five operators and the page's default pixel, and `/DecodeParms /JBIG2Globals` are decoded to `Gray8`** (2026-12-14), bit-exact against `jbig2dec` on 14 committed fixtures; Huffman and refinement/aggregate symbol forms, pattern dictionaries, halftone regions and striped pages are named by `ImageFilterVariantUnsupported` |
