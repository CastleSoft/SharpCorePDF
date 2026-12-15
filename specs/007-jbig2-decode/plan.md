# Implementation Plan: JBIG2 (`JBIG2Decode`) Image Decoding

**Branch**: `007-jbig2-decode` | **Date**: 2026-12-13 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/007-jbig2-decode/spec.md`

## Summary

Decode a JBIG2 page to pixels the way every other decoded filter already does: hand-written, no package, into
the existing `PdfImageInfo.DecodedPixels` / `PixelFormat` read model. ADR-005 slices the work one release at a
time, and this increment is the first slice — the shape a scanned page most often has:

- **Phase A — segment framing and the generic region (this increment).** A walk of the JBIG2 segment structure
  (`Jbig2Segments`) reads the page information segment and the generic region a page is coded in. When the
  region is MMR (CCITT Group 4) coded and covers the page, it is handed to the CCITT decoder this repository
  already has, and the packed one-bit page reaches `DecodedPixels` as `Gray8`. A page that needs a symbol
  dictionary, a text region, generic refinement, the arithmetic generic region or a `JBIG2Globals` stream is a
  **variant** (`ImageFilterVariantUnsupported`); a malformed or truncated stream is **damage**
  (`ImageDataUnreadable`). The three are the contract the JPX slice established.
- **Phase B — the remaining forms (delivered).** The arithmetic (MQ) generic region, symbol dictionaries and
  text regions, generic refinement, composition of several regions and `JBIG2Globals`. Each is its own task in
  [tasks.md](./tasks.md), each with an `jbig2dec` reading, because that is how this repository accepts a
  decoder.

The split is honest: Phase A is verifiable against `jbig2dec` on a committed fixture today; claiming the
arithmetic or symbol-dictionary paths without a fixture and a reference decode would violate principle IV.

## Technical Context

**Language/Version**: C# 14 on `net10.0`, C# 15 with `runtime-async=on` on `net11.0`.

**Primary Dependencies**: none added. The segment walk uses `System.Buffers.Binary` and `ReadOnlySpan<byte>`
from the base class library; the MMR region reuses `PdfFilters.TryDecodeCcitt`.

**Testing**: xUnit v3 on Microsoft.Testing.Platform, both legs; `net10.0` needs `-r win-x64`. `PdfJbig2FilterTests`
uses the committed fixture plus hand-built segment streams for the variant and damage paths.

**Constraints**: zero public API diff; zero build warnings on both legs; no new runtime dependency; the
existing `MaxInlineContentBytes` and `MaxDecodedStreamBytes` bound the work; a refused stream never throws.

**Scale/Scope**: one new infrastructure file (`Jbig2Segments.cs`), a small edit to `PdfImageFilters`, one new
test file, a fixture generator and a validator tool, a manual note, `docs/parity.md` row 14, `CHANGELOG.md`,
and the ADR-005 status line.

## Constitution Check

| Principle | How this plan meets it |
| --- | --- |
| I. Every PDF byte is ours | The segment walk and the MMR path are code in this repository; no package, no native binary, no shelling out at runtime. |
| II. Dependencies point inward | The walk lives in `Infrastructure/Pdf`, beside `PdfFilters`; it names no Domain port and adds no outward edge. |
| III. Copy bytes, never re-encode | A JBIG2 payload keeps its stored bytes as the payload; the bitmap is a decode of them. Nothing is re-encoded. |
| IV. A test that fails on revert | `PdfJbig2FilterTests` pins the decode against the committed fixture, the variant paths and the damage paths; reverting the decoder fails them. |
| V. Public surface is snapshotted | Nothing is added: the walk is `internal`, the read model already exists, and `PublicAPI.*.txt` is untouched. |
| VI. Zero warnings | The new code is bounds-checked span reads with no nullable or analyzer finding expected; the build is the check. |
| VII. The boundary is part of the API | A page the decoder reconstructs is pixels; one it does not is a named variant; a broken one is damage. The manual and row 14 say which is which. |

## Project Structure

```text
src/SharpCorePDF.Infrastructure/Pdf/
├── Jbig2Segments.cs         # NEW: segment walk, page information, MMR generic region
└── PdfImageFilters.cs       # EDIT: recognise JBIG2Decode/JBIG2, dispatch, map the four outcomes

tests/SharpCorePDF.Tests/
├── PdfJbig2FilterTests.cs   # NEW: fixture decode, variant, damage
└── Assets/jbig2/            # committed fixture + jbig2dec's decode beside it

docs/tools/
├── make_jbig2_fixtures.py   # writes the fixture from the committed CCITT G4 strip
└── validate-jbig2.py        # jbig2dec reads the fixture back (check 14)
```

**Structure Decision**: the walk is a new `internal static` type in the one place that already understands file
structure — `Infrastructure/Pdf` — beside `PdfFilters`'s partials, the same shape the JPEG, CCITT and JPX
slices already use.

## Complexity Tracking

No constitutional violation. Phase A adds one internal type and one branch in `PdfImageFilters.Decode`; Phase B,
when it lands, adds partials of that type and no public member.
