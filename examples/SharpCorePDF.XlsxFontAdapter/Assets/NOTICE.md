# Font fixtures

These faces are caller-supplied test fixtures, not bundled application fonts. Neither the adapter nor
SharpCorePDF discovers a system font; the bytes below are the only source.

| File | Family | Licence | Source |
| --- | --- | --- | --- |
| `Carlito-Regular.ttf`, `Carlito-Bold.ttf`, `Carlito-Italic.ttf`, `Carlito-BoldItalic.ttf` | Carlito | SIL Open Font License 1.1 (`OFL-Carlito.txt`) | `google/fonts`, `ofl/carlito` |
| `Lato-Regular.ttf` | Lato | SIL Open Font License 1.1 (`OFL-Lato.txt`) | `google/fonts`, `ofl/lato` |

Each face is a **subset** of the upstream file, produced with fontTools 4.67.0:

```powershell
python -m fontTools.subset <upstream>.ttf `
  --unicodes=U+0020-007E,U+00A0-00FF,U+20AC,U+0300-036F,U+2018-201D `
  --output-file=<name>.ttf
```

The subset keeps the tables SharpCorePDF reads (`head`, `hhea`, `maxp`, `hmtx`, `cmap`, `loca`, `glyf`) and
the `OS/2` vertical metrics; a subset check confirmed `hhea`/`OS/2` values are unchanged:

| Face | Units per em | `hhea` ascent/descent | `OS/2` typo | `OS/2` win |
| --- | ---: | --- | --- | --- |
| Carlito (all four) | 2048 | 1950 / −550 | 1536 / −512 | 1950 / 550 |
| Lato Regular | 2000 | 1974 / −426 | 1974 / −426 | 2233 / 599 |

Carlito has the euro sign but no U+0301 combining acute; Lato has both. Lato is the fixture whose `hhea`
and Windows vertical metrics differ, which is what the vertical-convention check needs.

`cff-otto-header.bin` is not a font: it is the 12-byte sfnt header whose signature is `OTTO`, the OpenType
signature for PostScript (CFF) outlines. `PdfTypeface.FromTrueType` refuses that signature with
`NotSupportedException` before reading any table, and the example pins that refusal with this fixture
([`Verify.cs`](../Verify.cs), task T012).
