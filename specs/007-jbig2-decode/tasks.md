# Tasks: JBIG2 (`JBIG2Decode`) Image Decoding

**Feature**: `007-jbig2-decode` | **Plan**: [plan.md](./plan.md) | **Spec**: [spec.md](./spec.md)

**Tests**: required. Constitution IV makes a test that fails on revert part of every behaviour change. A task is
checked only when its evidence exists.

## Phase A — segment framing and the generic region (delivered)

- [x] **T001** `src/SharpCorePDF.Infrastructure/Pdf/Jbig2Segments.cs` — an internal walk of the segment
  structure: segment number, flags, page association, referred-to count (short and long forms) and data length,
  bounded by the lengths the stream states. Reads the page information segment; reconstructs a generic region
  only when it is MMR (G4) coded and covers the page, delegating to `PdfFilters.TryDecodeCcitt`. A page that
  needs a symbol dictionary, text region, refinement or the arithmetic region is `Variant`; a broken stream is
  `Failed`; a page above the inline budget is `TooLarge`.
- [x] **T002** `src/SharpCorePDF.Infrastructure/Pdf/ImagePixels.cs` — no change: a one-bit payload already
  widens to `Gray8` for `BitsPerComponent` 1, which is the shape the generic region produces.
- [x] **T003** `src/SharpCorePDF.Infrastructure/Pdf/PdfImageFilters.cs` — `Normalize` maps `JBIG2` to
  `JBIG2Decode`; `Decode` dispatches a `JBIG2Decode` payload to `DecodeJbig2`, mapping the four outcomes to the
  payload contract (bitmap, measured size, variant, damage). `TryDecodeCcitt` takes a `ReadOnlySpan<byte>` so the
  region slice needs no copy.
- [x] **T004** `docs/tools/make_jbig2_fixtures.py` — writes `Assets/jbig2/jbig2-g4.jb2` from the committed
  `ccitt-g4.bin` (page information, one MMR generic region, end of page) and copies the reference bitmap beside
  it. Running it again reproduces the bytes.
- [x] **T005** `docs/tools/validate-jbig2.py` + `validation.yml` — `jbig2dec` (installed in the runner and in
  `Dockerfile.validation`) decodes the committed fixture and compares it with the bitmap beside it;
  `--require-jbig2dec` makes its absence a failure. This is `docs/validation.md` check 14.
- [x] **T006** `tests/SharpCorePDF.Tests/PdfJbig2FilterTests.cs` — the fixture decodes to the bitmap
  `jbig2dec` produced, byte for byte; through `PdfImageFilters` the page is decodable and its bytes are the
  bitmap; the `JBIG2` abbreviation is the same filter; a bitmap above the budget is measured and not kept; the
  arithmetic region and a symbol dictionary are variants; a truncated stream, an empty payload, a page with no
  area and a geometry disagreement are damage.
- [x] **T007** `docs/manual/src/08-inspection.md` and `27-reading-images-and-untrusted-input.md` — the filter
  tables state that a generic-region page yields `Gray8` and that the forms not reconstructed are a variant.
- [x] **T008** `docs/parity.md` row 14, `docs/adr/0005-image-filter-decoders.md`, `docs/adr/README.md`,
  `docs/validation.md` and `CHANGELOG.md` — the slice and its `jbig2dec` reading are recorded.
- [x] **T009** `docs/mutation-testing.md` — the scoped Stryker run over `Jbig2Segments.cs`, with its survivors
  read and explained.
- [x] **T010** Build and tests: `dotnet build .\SharpCorePDF.slnx -c Release` zero warnings on both legs, and the
  full suite green on both legs (1552 per leg after this increment).

## Phase B — the remaining forms (open)

- [x] **T011** the arithmetic (MQ) generic region for **template 0**, without typical prediction: `Jbig2ArithDecoder`
  (a port of `jbig2dec`'s `jbig2_arith.c`; the JBIG2 `C = ~B << 16` initialization and complemented byte-in, sharing
  the JPEG 2000 MQ probability table) and the template-0 context loop in `Jbig2Segments`. Held to `jbig2dec` on
  `jbig2-arith.jb2`, which decodes to the committed bitmap byte for byte.
- [x] **T011b** typical prediction (TPGD) for template 0: the `LTP` line loop, held to `jbig2dec` on
  `jbig2-arith-tpgd.jb2` (written by `jbig2 -p -d`), which decodes to the committed bitmap byte for byte. TPGD over
  non-standard adaptive template pixels is a variant.
- [x] **T011c** the other generic region templates (1–3): decoders ported from `jbig2dec`'s `_unopt` loops, and
  `docs/tools/make_jbig2_templates.py` (a port of `jbig2enc`'s MQ encoder, held to a byte-identical template-0 stream)
  writes reproducible fixtures that `jbig2dec` decodes to the committed bitmap.
- [x] **T011d** typical prediction for templates 1–3: the LTP line loop with each template's pseudo-context
  (`0x0795`, `0x00E5`, `0x0195`), held to `jbig2dec` on `jbig2-arith-t{1,2,3}-tpgd.jb2` (written by the in-repo encoder
  from a bitmap with duplicate rows, so the copy path is exercised).
- [ ] **T012** symbol dictionaries and text regions: a page a producer coded as symbols and text, decoded
  bit-exactly against `jbig2dec`, with a fixture that carries a dictionary and a text region.
- [ ] **T013** generic refinement regions.
- [ ] **T014** composition of several regions onto the page (the region flags' external combination operator and
  the page's default), so a page coded as more than one region decodes.
- [ ] **T015** `JBIG2Globals`: the `/DecodeParms /JBIG2Globals` stream a page stream may refer to, read as the
  global segments a page needs.
