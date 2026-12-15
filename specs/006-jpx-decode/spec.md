# Feature Specification: JPEG 2000 (`JPXDecode`) Image Decoding

**Feature Branch**: `006-jpx-decode`

**Created**: 2026-11-28

**Status**: Phase A (JP2/J2K framing and recognition) delivered 2026-11-28; Phase B is partially delivered —
tier-1 and tier-2 decode the samples (2026-12-11), the reversible 5/3 path lifts a codestream with a wavelet
decomposition bit-exactly and both colour transforms are applied, the inverse quantization and 9/7 path decode
the lossy fixtures within the two-level tolerance, and the T013b variants are pinned by fixtures that report
`ImageFilterVariantUnsupported` (2026-12-14). See [tasks.md](./tasks.md).

**Input**: User description: "Decode JPEG 2000 (`JPXDecode`) images to pixels — the next filter slice ADR-005 schedules, so an archival or scanned page written with a JP2 or raw J2K codestream yields samples instead of an unsupported-filter payload."

## Why this feature

Row 14 of [`docs/parity.md`](../../docs/parity.md) asks the reader to "decode image pixels when asked". It
does that for Flate, LZW, the two ASCII filters, RunLength, CCITT and — since `1.8.0` — DCT. Every other
filter, `JPXDecode` among them, is handed back as stored bytes with `ImageFilterUnsupported`, which is
correct for a filter nobody has a decoder for but is not an answer for a *pixel* API.

[`ADR-005`](../../docs/adr/0005-image-filter-decoders.md) is the decision that closes this gap one filter at a
time, no package and no native binary. Its status table names `JPXDecode` as the next slice after DCT, with
the acceptance this feature inherits: the reversible path bit-exact against an independent decoder, the
irreversible path within two levels. [`docs/release-checklist.md`](../../docs/release-checklist.md) records
the same gap — "`JPXDecode` and `JBIG2Decode` remain pass-through".

JPEG 2000 matters more than its frequency suggests, for one reason the parity matrix states: it is **mandated
for PDF/A-2 and later**, so the archival documents this library helps write and read carry it. A caller that
inspects an archival file today gets a payload it can only pass on; after this feature it gets the picture.

The boundary is unchanged and deliberate. This slice **decodes** JPEG 2000; it does not encode it, does not
add a package, and does not move a single line of the public API snapshot. The pixel it produces lands in the
read model that already carries the samples of every other decoded filter.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Read the pixels of a lossless JPEG 2000 image (Priority: P1)

A service inspects archival documents and hands the images it finds to a downstream consumer. An image stored
with `JPXDecode` reaches it today as `DecodedPixels = null` and `IsDecodable = false`, so the consumer gets
nothing it can display. The service wants the samples — the same way a Flate or CCITT image already gives
them — from the lossless codestream an archive is required to be able to state.

**Why this priority**: this is the archival case the parity matrix and PDF/A-2 make mandatory, and it is the
case with an exact answer (bit-for-bit), so it is both the most valuable slice and the one whose evidence is
unambiguous. Everything else is tolerance or breadth on top of it.

**Independent Test**: decode a committed reversible fixture (JP2 container and the same data as a raw J2K
codestream; grayscale and RGB) through the content reader and assert every sample of `DecodedPixels` equals
the sample `opj_decompress` produced from the same bytes, pixel for pixel.

**Acceptance Scenarios**:

1. **Given** a grayscale reversible codestream, **When** the image is read, **Then** `PixelFormat` is
   `Gray8`, `DecodedPixels` has exactly `width × height` bytes, and every byte equals the reference decode.
2. **Given** an RGB reversible codestream, **When** the image is read, **Then** `PixelFormat` is `Rgb24`,
   the buffer is `width × height × 3` bytes, and every component equals the reference decode.
3. **Given** the same image as a **JP2 container** and as a **raw J2K codestream**, **When** each is read,
   **Then** both yield identical samples, because the container is only framing around the same codestream.
4. **Given** a codestream wider or taller than one tile, **When** it is read, **Then** the geometry reported
   is the codestream's stated size, not the tile size.

---

### User Story 2 - A lossy codestream is close, not identical (Priority: P2)

Not every JPEG 2000 image is lossless. A photograph or a screenshot converted to JP2 uses the irreversible
9/7 wavelet, so its samples cannot be reproduced bit for bit — the decoder's answer is allowed to differ from
the encoder's by a small rounding. The caller wants that answer with the tolerance stated and bounded, rather
than an exactness the format does not promise.

**Why this priority**: it extends the same decoder to the other wavelet transform and the common photographic
case. It is P2 rather than P1 because its evidence is a tolerance, and a tolerance is only meaningful once the
exact path is proven.

**Independent Test**: decode a committed irreversible fixture and assert every sample is within **two levels**
of `opj_decompress`'s decode of the same bytes — the same tolerance the DCT slice already accepts for a
different inverse transform.

**Acceptance Scenarios**:

1. **Given** an irreversible RGB codestream, **When** it is read, **Then** `DecodedPixels` has the right
   geometry and every sample is within two levels of the reference.
2. **Given** a codestream whose components state a colour transform, **When** it is read, **Then** the
   reverse transform (reversible RCT or irreversible ICT) is applied so the samples are RGB, not the raw
   Y/Cb/Cr the codestream stores.
3. **Given** a codestream that states **no** colour transform, **When** it is read, **Then** no transform is
   invented and the components are exposed as they are stored.

---

### User Story 3 - Tiled and multi-component codestreams keep their shape (Priority: P3)

A scanned archival page may be tiled, split across tile-parts, and carry four components (CMYK). A caller
wants one image of the stated size and component count, not a set of tiles or a guess at the colour space.

**Why this priority**: it is breadth on top of a working decoder — the least likely shapes in the corpus and
the ones whose absence would be reported as "this image did not read" rather than as a wrong pixel. It closes
the row without stretching towards codestream features the read model cannot state.

**Independent Test**: decode a tiled fixture and a four-component fixture; assert the reported geometry equals
the stated image size and that a four-component codestream reports `Cmyk32` with the right byte length.

**Acceptance Scenarios**:

1. **Given** a codestream split into tile-parts, **When** it is read, **Then** the tiles are reassembled into
   one image whose geometry is the stated size.
2. **Given** a four-component codestream, **When** it is read, **Then** `PixelFormat` is `Cmyk32` and the
   buffer is `width × height × 4` bytes.

---

### Edge Cases

- **A corrupt or truncated codestream** keeps its stored bytes, produces no pixels, and names the failure in
  the read's warnings; the read completes and never throws — the rule a refused DCT scan already follows.
- **A precision above eight bits** is described through the image's declared properties but not expanded to
  pixels, the same boundary the reader draws for a sixteen-bit PNG; the record states what it is.
- **A codestream feature this slice does not implement** — Part 15 (HTJ2K) coding, an unknown marker or box —
  is refused by name rather than half-decoded into a plausible-looking wrong picture.
- **A payload whose decoded size crosses the inline budget** is measured and not held: `ByteLength` stays
  truthful, `DecodedPixels` is `null`, and the copy route still writes every byte.
- **A decoded image whose size crosses `MaxDecodedStreamBytes`** stops at the budget instead of allocating
  unbounded, so a crafted codestream cannot exhaust memory.
- **A JP2 file that states its colour space** (enumerated sRGB or grayscale) and a raw codestream that states
  none produce the same pixel format for the same component count; the format follows the component count,
  not a box that may be absent.
- **A component count the pixel model cannot state** (for example two components) is described but not
  expanded, rather than being forced into `Gray8` or `Rgb24`.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The reader MUST decode a `JPXDecode` payload into samples carried by the existing read model —
  `PdfImageInfo.DecodedPixels` and `PdfImageInfo.PixelFormat` — exactly as it already does for Flate, LZW,
  RunLength, CCITT and DCT.
- **FR-002**: Both a **JP2 container** and a **raw J2K codestream** MUST be accepted and MUST yield the same
  samples for the same image data.
- **FR-003**: The reversible (5/3) wavelet path MUST reproduce samples **bit-exactly** against an independent
  decoder.
- **FR-004**: The irreversible (9/7) wavelet path MUST land every sample within **two levels** of an
  independent decoder.
- **FR-005**: A one-, three- and four-component codestream MUST map to `PixelFormat` `Gray8`, `Rgb24` and
  `Cmyk32` respectively; a component count the pixel model cannot state MUST be described but not expanded.
- **FR-006**: A codestream split into tiles or tile-parts MUST decode to one image whose geometry is the
  codestream's stated size.
- **FR-007**: A colour transform the codestream states MUST be reversed (RCT for reversible, ICT for
  irreversible) so RGB samples are exposed; a codestream that states no transform MUST NOT have one invented.
- **FR-008**: A codestream the decoder refuses MUST keep its stored bytes, produce no pixels, and name the
  failure in the read's warnings — never throw, never fabricate samples.
- **FR-009**: A decoded image above `MaxInlineContentBytes` MUST be measured and not held: `ByteLength` stays
  truthful, `DecodedPixels` is `null`, and the copy route (`CopyImageDataAsync`) writes every byte.
- **FR-010**: The decoder MUST be bounded by `MaxDecodedStreamBytes`, so a crafted codestream cannot allocate
  past the budget.
- **FR-011**: The slice MUST NOT add a package, a native library or a target framework; the decoder is written
  in this repository against the specification, per ADR-001 and constitution principle I.
- **FR-012**: A codestream whose precision is above eight bits, or that uses Part-15 (HTJ2K) coding, MUST be
  refused by name rather than suppressed or silently mis-decoded.
- **FR-013**: The public API surface MUST NOT change: `PublicAPI.Shipped.txt` is untouched and nothing is
  added to `PublicAPI.Unshipped.txt`, because the feature fills read models that already exist.
- **FR-014**: The `JPXDecode` name and its abbreviated form MUST be recognised wherever the reader already
  normalises a filter name, so a document that states either spelling decodes.

### Key Entities

Not applicable: the feature introduces no new public type, record or value object. It fills the samples of an
existing read model (`PdfImageInfo.DecodedPixels` / `PixelFormat`) and reuses the existing payload budget and
warning channel. The internal decoder is an implementation detail the plan stage places; it is not part of the
specification's vocabulary.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: On the committed reversible fixtures, **100%** of samples equal `opj_decompress`'s decode of the
  same bytes (bit-exact), for grayscale, RGB and a tiled codestream.
- **SC-002**: On the committed irreversible fixtures, **every** sample is within **two levels** of
  `opj_decompress`'s decode.
- **SC-003**: Both a JP2 container and a raw J2K codestream decode to identical samples; one-, three- and
  four-component codestreams report `Gray8`, `Rgb24` and `Cmyk32` with geometry equal to the stated size.
- **SC-004**: A corrupt codestream yields no pixels, its stored bytes and a named warning, and the read
  completes without throwing; the same holds for a codestream above the precision or coding this slice
  supports.
- **SC-005**: A decoded image above the inline budget is measured rather than held — `ByteLength` equals the
  decoded size, `DecodedPixels` is `null` — and the copy route writes the full payload; a payload above
  `MaxDecodedStreamBytes` stops at the budget.
- **SC-006**: `dotnet build .\SharpCorePDF.slnx -c Release` reports zero warnings on `net10.0` and `net11.0`,
  and the full suite passes on both legs.
- **SC-007**: A scoped Stryker run over the new decoder is reported with its survivors read and explained in
  `docs/mutation-testing.md`, per `.clinerules/tooling.md`.
- **SC-008**: Row 14 of `docs/parity.md` gains the new test names and the `opj_decompress` command that was
  actually run, in the row's evidence cell, and the manual's filter table states that `JPXDecode` now yields
  pixels.

## Assumptions

- The decoder is **hand-written against ISO/IEC 15444-1**, as ADR-005 decides, with no package reference; a
  third-party imaging library would break ADR-001 and the "depends on nothing but the base class library"
  claim the AOT smoke app checks.
- "Decodes to pixels" means the **eight-bit** sample model the read side already states (`Gray8`, `Rgb24`,
  `Cmyk32`); the ADR's "bit-exact / within two levels" acceptance is read as eight-bit agreement, which is the
  common archival case.
- The committed fixtures are produced by a reference encoder (OpenJPEG through `opj_compress`, or Pillow's
  JPEG 2000 writer) and the reference decode for each is committed beside it, the way the JPEG and CCITT
  slices recorded their provenance and expected bytes; the exact tool and command are recorded with the
  fixtures rather than in this specification.
- `opj_decompress` (OpenJPEG) is the independent authority ADR-005 names; the run and its output are recorded
  in the row's evidence, not asserted here.
- An **alpha or opacity channel** in a JP2 file is not combined into a soft mask in this slice; the image's
  components are decoded, and a shape the read model cannot state is described rather than approximated.
- The writer is not touched: JPEG 2000 **encoding** stays out of scope, and the PDF/A rule that forbids
  `JPXDecode` under PDF/A-1b is a conversion refusal, not a read-time concern.
- No new `PdfEngineOptions` member is added; the existing `MaxInlineContentBytes` and `MaxDecodedStreamBytes`
  bound the work, so this feature changes no configuration surface.
