# Implementation Plan: JPEG 2000 (`JPXDecode`) Image Decoding

**Branch**: `006-jpx-decode` | **Date**: 2026-11-28 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/006-jpx-decode/spec.md`

## Summary

Decode a JPEG 2000 image to pixels the way every other decoded filter already does: hand-written, no package,
into the existing `PdfImageInfo.DecodedPixels` / `PixelFormat` read model. The work is sliced the way ADR-005
sliced the other codecs, because a bit-exact JPEG 2000 decoder is a large, multi-session effort with an
external reference (`opj_decompress`) that is not installed in this environment. This plan therefore states
two phases:

- **Phase A — framing and recognition (this increment).** A hand-written parser reads the JP2 container and
  the raw J2K codestream far enough to *know the image*: geometry, component count, sample precision, the
  wavelet the codestream states, whether a component transform applies, and whether it is a JP2 file or a raw
  codestream. `JPXDecode`/`JPX` become recognised filter names, and a codestream that is structurally broken is
  reported as **damaged** (`ImageDataUnreadable`) instead of as merely **undecoded**
  (`ImageFilterUnsupported`) — the same damage-versus-unsupported distinction `1.4.0` established for unknown
  filter names. A well-formed codestream still returns its stored bytes with `IsDecodable` cleared until
  Phase B fills the pixels.
- **Phase B — sample reconstruction (partially delivered).** The tier-1 entropy decoder (MQ arithmetic
  coder, context modelling, bit-plane passes) and the inverse 5/3 wavelet over any decomposition level are
  delivered and verified bit-exact against `opj_decompress` on committed fixtures, as are both colour transforms
  (RCT and ICT); inverse quantization and the inverse 9/7 path decode the lossy fixtures within the two-level
  tolerance ADR-005 states, and the T013b variants are refused by name with a fixture each. The tasks are named in
  [`tasks.md`](./tasks.md); nothing here claims a pixel it did not produce.

The split is honest rather than convenient: Phase A is the part a reviewer can verify tonight with
hand-constructed marker bytes and no external tool, and it is the foundation Phase B cannot be written
without. Claiming Phase B without `opj_decompress` and a committed fixture would violate principle IV (a test
that fails on revert) and the repository's rule that a claim without a measurement is not one.

## Technical Context

**Language/Version**: C# 14 on `net10.0`, C# 15 with `runtime-async=on` on `net11.0`
(`src/Directory.Build.props`).

**Primary Dependencies**: none added. Phase A uses `System.Buffers.Binary.BinaryPrimitives` and
`ReadOnlySpan<byte>`, both in the base class library. Phase B would add no package either — ADR-005 forbids
one, and a native imaging library would break the AOT claim.

**Storage**: none. The decoder works on the payload bytes the reader already holds.

**Testing**: xUnit v3 on Microsoft.Testing.Platform, both legs; `net10.0` needs `-r win-x64`. Phase A's tests
build marker segments by hand, so no binary fixture and no external tool are required. Phase B's tests need
committed fixtures and `opj_decompress` evidence, recorded with the fixtures as the JPEG and CCITT slices did.

**Target Platform**: any platform the four layer packages support; nothing here is platform-specific.

**Project Type**: class library, layered (`Domain` → `Application` → `Infrastructure` → `DependencyInjection`),
with the `SharpCorePDF` entry point on top.

**Performance Goals**: Phase A is a marker walk over the payload, linear in its length and allocating nothing
beyond what the read already holds. Phase B has no stated budget until it is measured, per the constitution's
"cost is measured, not estimated".

**Constraints**: zero public API diff; zero build warnings on both legs; no new runtime dependency; the
existing `MaxInlineContentBytes` and `MaxDecodedStreamBytes` bound the work; a refused codestream never
throws.

**Scale/Scope**: one new infrastructure file (the parser), a small edit to `PdfImageFilters`, one new test
file, a manual note, `docs/parity.md` row 14, `CHANGELOG.md`, and the ADR-005 status line.

## Constitution Check

*GATE: must pass before Phase 0 research. Re-checked after Phase 1 design — unchanged.*

| Principle | How this plan meets it |
| --- | --- |
| I. Every PDF byte is ours | The parser and the (future) decoder are code in this repository; no package, no native binary, no shelling out to `opj_decompress` at runtime. |
| II. Dependencies point inward | The parser lives in `Infrastructure/Pdf`, beside `PdfFilters`; it names no Domain port and adds no outward edge. |
| III. Copy bytes, never re-encode | A valid JPX keeps its stored bytes exactly as before; Phase A only *reads* them to classify the payload. No re-encoding. |
| IV. A test that fails on revert | Phase A's parser is pinned by tests built from hand-made SIZ/COD/SOT markers and JP2 boxes; reverting the parser fails them. Phase B's bit-exact tests are named and open, not claimed. |
| V. Public surface is snapshotted | Nothing is added: the parser is `internal`, the read model already exists, and `PublicAPI.*.txt` is untouched. |
| VI. Zero warnings | The new code is bounds-checked span reads with no nullable or analyzer finding expected; the build is the check, and a warning is fixed rather than suppressed. |
| VII. The boundary is part of the API | Phase A states the boundary it means: a well-formed JPX is still "not decoded to pixels", a broken one is "damaged". The manual and row 14 say which is which, so the surface does not overclaim. |

## Project Structure

### Documentation (this feature)

```text
specs/006-jpx-decode/
├── spec.md              # /speckit-specify output (done)
├── plan.md              # this file (/speckit-plan output)
├── research.md          # decoder design, complexity and risk
├── quickstart.md        # how a reviewer verifies the increment
├── checklists/
│   └── requirements.md  # /speckit-specify quality gate (done)
└── tasks.md             # /speckit-tasks output
```

### Source Code (repository root)

```text
src/SharpCorePDF.Infrastructure/Pdf/
├── PdfFilters.cs            # existing partial class; no change
├── JpxMqTables.cs           # NEW (Phase B): the 47-state MQ probability table
├── JpxMqDecoder.cs          # NEW (Phase B): the Annex C MQ decoder (T011 done)
├── JpxCodestream.cs         # NEW (Phase A): container + codestream framing
└── PdfImageFilters.cs       # EDIT: recognise JPXDecode/JPX, classify damage

tests/SharpCorePDF.Tests/
├── PdfJpxFilterTests.cs     # NEW (Phase A): hand-built markers and boxes
├── Assets/jpx/              # committed OpenJPEG fixtures + expected pixels (2026-11-28)
└── (provenance recorded in ADR-005)
```

**Structure Decision**: the parser is a new `internal static` type in the one place that already understands
file structure — `Infrastructure/Pdf` — beside `PdfFilters`'s partials. The decoder in Phase B joins them as
`PdfFilters.Jpx.cs`, the same shape `PdfFilters.Ccitt.cs`, `PdfFilters.Lzw.cs` and `PdfFilters.RunLength.cs`
already use, so a reviewer reads one pattern and not a fourth.

## Phases

### Phase A — framing and recognition (delivered by this increment)

A marker walk: JP2 boxes (`jP  `, `ftyp`, `jp2h`/`ihdr`/`colr`, `jp2c`) and the codestream main header
(`SOC`, `SIZ`, `COD`, up to `SOT`). It yields a small internal value — width, height, components, sample
precision, wavelet transform, component transform, decomposition levels, container-or-raw — and returns
`false` on anything structurally wrong. `PdfImageFilters.Decode` uses it only to answer one question the
current code answers wrongly: a `JPXDecode` payload that is broken is **damaged**, not merely **undecoded**.

### Phase B — sample reconstruction (open)

Tier-1 (MQ arithmetic decoder, significance/magnitude/cleanup passes, run-length and context labels), tier-2
packet parsing, inverse quantization, the inverse 5/3 and 9/7 lifting steps, and the inverse RCT/ICT. Each is
its own task in `tasks.md`, each with a fixture and an `opj_decompress` reading, because that is the only way
this repository accepts a decoder.

## Complexity Tracking

No constitutional violation. Phase A adds one internal type and one branch; Phase B, when it lands, adds
partials of an existing class and no public member. If Phase B's acceptance proves too broad for one slice
(JPX tiling or a colour-space edge), ADR-005 already says that slice gets its own ADR rather than widening
this one.
