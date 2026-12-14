# Measurements — XLSX font adapter (Phase 2)

Recorded 2026-12-13, `Release`, `net11.0`, Windows. Fixtures: Carlito (regular, bold, italic, bold-italic) and
Lato Regular, subsets committed with their OFL licences under
`examples/SharpCorePDF.XlsxFontAdapter/Assets` (sources, subset command and preserved metrics in
[`Assets/NOTICE.md`](../../examples/SharpCorePDF.XlsxFontAdapter/Assets/NOTICE.md)).

```powershell
dotnet run --project ./examples/SharpCorePDF.XlsxFontAdapter -c Release
```

## Method

The same font bytes are loaded into the adapter (`PdfTypeface` via `FontSet`) and into ClosedXML 0.105.1's
`DefaultGraphicEngine.CreateOnlyWithFonts(regular, bold, italic, boldItalic)`. A workbook cell style supplies
`IXLFontBase` at 11 pt; the style's bold/italic flags select the face on both sides. DPI values: 96, 120, 144
and 192. No PDF is created and no system font is read.

## Carlito — exact matches at 96 dpi (regular)

| Metric | Adapter | ClosedXML | Delta |
| --- | ---: | ---: | ---: |
| Maximum digit width | 7.43359375 | 7.43359375 | 0 |
| Descent | 3.9388020833 | 3.9388020833 | 0 |
| Text height | 21.8424479167 | 21.8424479167 | 0 |

These are the issue's probe numbers for the same family, now from the full Carlito face rather than the
metric-only embedded one.

## Carlito — widths at 96 dpi (regular), px

| Text | Adapter | ClosedXML | Delta |
| --- | ---: | ---: | ---: |
| `Hello world` | 68.6211 | 68.75 | −0.1289 |
| `0123456789` | 74.3359 | 75.1667 | −0.8307 |
| `Resume` | 47.7168 | 48.5833 | −0.8665 |
| `€ 1.234,56` | 62.7129 | 63.25 | −0.5371 |
| `Café` | 26.6191 | 27.5 | −0.8809 |
| `Café crème` | 67.5612 | 67.8333 | −0.2721 |
| `A` + U+0301 | refused: no glyph for the mark | — | — |

## Carlito — maximum absolute width delta by style and dpi, px

| Style | 96 dpi | 120 dpi | 144 dpi | 192 dpi | Largest sample |
| --- | ---: | ---: | ---: | ---: | --- |
| regular | 0.8809 | 1.1011 | 1.3213 | 1.7617 | `Café` |
| bold | 1.7904 | 2.2380 | 2.6855 | 3.5807 | `Hello world` |
| italic | 1.7617 | 2.2021 | 2.6426 | 3.5234 | `Resume` |
| bold-italic | 2.3132 | 2.8914 | 3.4697 | 4.6263 | `Registration` |

Tolerances for this fixture: regular widths agree within **0.88 px at 96 dpi** and **1.32 px at 144 dpi** (the
same band the issue measured); bold and italic are wider apart, up to **3.58 px at 192 dpi** for
`Hello world`, and bold-italic reaches **4.63 px at 192 dpi** for `Registration`. The pinned checks in
`Verify.cs` therefore allow 1.0 px at 96 dpi and 2.0 px above for regular, and 5.0 px for bold/italic faces.
These are fixture results, not general Excel equivalence.

## Multiline

`"Line one\nLine two"`: the adapter returns 50.9824 px (widest line; the line break never reaches
`PdfTypeface.Measure`, which refuses it); the widest baseline line is 51.3333 px, a −0.35 px delta.

## Lato — the vertical-metric convention

Lato Regular has `hhea` 1974 / −426 and `OS/2` win 2233 / 599 (units per em 2000); its `OS/2` typo values equal
`hhea`. SharpCorePDF reports ascent 1974, descent −426.

| Metric at 96 dpi | Adapter (hhea) | ClosedXML | Delta |
| --- | ---: | ---: | ---: |
| Height | 20.724 | 20.724 | 0 |
| Descent | 3.124 | 3.124 | 0 |

Conclusion: ClosedXML 0.105.1's default engine uses **`hhea`** (SixLabors `VerticalMetrics`), not the
`OS/2` win values, and matches the adapter exactly. The Windows convention would give height 25.1607 px and
descent 4.3927 px — 4.4367 px and 1.2687 px above both engines. Matching ClosedXML therefore needs no additive
metrics API; matching Excel's Windows convention for such fonts would need `OS/2` win values exposed
(additive, and a separate decision).

## Text policy observed

- Text is measured rune by rune (no shaping, no normalization), like `PdfTypeface.Measure`: a combining mark is
  its own rune. With Lato, which carries U+0301, `A` + U+0301 measures 9.9293 px against ClosedXML's 10.0833 px
  (−0.154 px). With Carlito, which lacks the mark, the same text raises the named `ArgumentException`.
- Multiline text is split on CR/LF; the widest line is the width and an empty line contributes nothing.
- Pictures are refused with `NotSupportedException`; the adapter never delegates to the SixLabors engine.
- PostScript (CFF) outlines are refused with `NotSupportedException` naming CFF/glyf, pinned by the 12-byte
  `OTTO` header fixture (`Assets/cff-otto-header.bin`); empty and malformed font bytes raise `ArgumentException`.
- A style without its own face falls back to the regular face; the font name is not used to discover a system
  font.

## Phase 4 — workbooks, cap and independent reader

The example writes three workbooks with the adapter as the workbook's `IXLGraphicEngine`:

| Workbook | Sheet | Cells | Auto-fit | ms | Allocated bytes |
| --- | --- | ---: | --- | ---: | ---: |
| `table-download.xlsx` | `Overzicht` | 8 | yes | 17.37 | 43,128 |
| `registration-export.xlsx` | `Inschrijvingen` | 20 | yes | 0.73 | 90,896 |
| `demo-export.xlsx` | `Demo` | 5,400 | no (cap 5,000) | 0 | 40 |

Times and allocations are one run on this workstation, not a budget; the cap decision is deterministic (cells
≤ 5,000). `docs/tools/validate-xlsx.py` (openpyxl via `uv run --with openpyxl`) reads the files independently
and checks 23 items: sheet names, typed values, date/number formats, bold/filled header with borders, tables,
bounds, adjusted column widths on the below-cap workbooks and no explicit widths on the capped demo. All pass.

The proof also exposed a consequence of the missing-glyph policy: an em dash (U+2014) is not in the committed
Carlito subset, and `AdjustToContents` raised the named `ArgumentException` from `GetGlyphBox`. The fixture text
uses `-` instead; a consumer must supply a font whose cmap covers its workbook text, or pre-validate characters.

## What these results do not claim

No general Excel pixel identity, no shaping or script coverage beyond the committed fixtures, and no claim
about bold/italic accuracy tighter than the numbers above. M1 still resolves `SixLabors.Fonts` through
ClosedXML; the removal evaluation is Phase 6.
