# Public API decision — Phase 5

**Status**: decided 2026-12-13. **No additive member is accepted**: the existing 1.10.0 surface meets the M1
adapter proof for every gap the plan named, and each remaining difference is either an explicit refusal or a
future option that needs its own decision and gates. `PublicAPI.*.txt` is untouched.

Evidence: `examples/SharpCorePDF.XlsxFontAdapter/Verify.cs` and
[`measurements.md`](./measurements.md).

| Gap | Existing API | Evidence from the proof | Decision |
| --- | --- | --- | --- |
| Windows/typographic vertical metrics | `PdfTextMetrics` reports `hhea` ascent, descent and line gap; `OS/2` win values are not exposed | ClosedXML 0.105.1 matches `hhea` exactly on Carlito (height/descent delta 0) and on Lato (1974/−426 vs `OS/2` win 2233/599: height/descent delta 0). The Windows convention would add 4.4367 px height and 1.2687 px descent on Lato at 11 pt/96 dpi. | **No change for M1.** ClosedXML parity needs no new member. If Excel's Windows convention is ever required, an additive metric view (e.g. win ascent/descent) is a separate spec with snapshot, tests and mutation. |
| Missing glyph | `PdfTypeface.Measure` throws a named `ArgumentException` | Carlito `A` + U+0301 raises it; during auto-fit a cell with U+2014 raised the same named error from `GetGlyphBox`. | **No change.** The named error is the declared policy; a fallback font is an adapter concern, not a core `TryMeasure`. |
| Combining marks and shaping | rune-by-rune advance sum; no GSUB/GPOS | Lato `A` + U+0301 = 9.9293 px against ClosedXML's 10.0833 px (delta −0.154) — the same "sum of code points" rule ClosedXML's `GetGlyphBox` remark allows; no shaping is claimed. | **No change.** Documented as unsupported shaping; supported text is rune-by-rune. |
| Glyph box / bounds | advance width + `PdfTextMetrics` (em size via `UnitsPerEm`, descent) | `GetGlyphBox` matches ClosedXML exactly on the fixture (`A` = 10/15/3 at 96 dpi). | **No change.** |
| Font formats | sfnt TrueType; PostScript outlines refused by `PdfTypeface.FromTrueType` with `NotSupportedException`; empty/malformed refused with `ArgumentException` | Empty and malformed bytes and the `OTTO` (CFF) header are pinned in `Verify`; the committed text fixtures are TrueType. | **No change.** The adapter documents TrueType/sfnt only; the CFF refusal is pinned by the `cff-otto-header.bin` fixture. |
| Line height | `PdfTextMetrics.LineHeight(fontSize)` exists | ClosedXML computes height as `(Ascent − 2·Descent)`, which the adapter mirrors; `LineHeight` is not on the XLSX path. | **No change.** |
| Pictures | none | `GetPictureInfo` is refused with `NotSupportedException`; the adapter never delegates to the SixLabors-backed engine. | **No change** (explicit refusal). |

**Consequence**: T018 ("if an additive member is accepted") does not apply. The shipped packages keep their
dependency set, public snapshots and release gates unchanged. Any later additive proposal starts from this
table and must name the consumer need that the proof cannot meet.
