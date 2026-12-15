# 27. Reading Images and Untrusted Input

> **Availability.** This chapter documents what `1.8.0` added to the read side and what `1.9.0` through `1.11.0`
> add to it: the image filters the reader decodes, how a colour space turns samples into a `PixelFormat`, the
> bounds and hardening that keep a file the library did not write from reading as an instruction to allocate, the
> JPEG 2000 framing `1.9.0` added, the samples `1.10.0` and `1.11.0` reconstruct for the reversible and lossy
> codestreams, and the JBIG2 pages `1.11.0` decodes, with the forms they do not reconstruct named by
> `ImageFilterVariantUnsupported` rather than guessed at.

Chapter 8 introduced `IPdfContentReader.ReadImagesAsync` and the `DecodedPixels` a read may carry; this
chapter is the reference for what those pixels are. Chapter 17 is the other half of the picture: the
formats a page can be given. This is what a page can take back.

## Filters that yield pixels

`ReadImagesAsync` reports one entry per distinct image object a page range paints. `Data` carries the
stored payload when it fits the inline budget, `IsDecodable` says whether the reader could decode it, and
`DecodedPixels` carries the samples when it could. `PixelFormat` says how to read them:

| `PixelFormat` | Bytes per pixel | What they are |
| --- | --- | --- |
| `Gray8` | 1 | one grey sample per pixel |
| `Rgb24` | 3 | red, green and blue, in that order |
| `Cmyk32` | 4 | four device samples left as CMYK, with no ink conversion and no ICC transform |

Which filters reach pixels:

| Filter | What it decodes | Pixels |
| --- | --- | --- |
| none, `FlateDecode`, `LZWDecode`, `ASCIIHexDecode`, `ASCII85Decode` | the samples themselves | as the colour space states |
| `RunLengthDecode` | PackBits runs, stopping at the end-of-data byte or the end of the stream | as the samples state |
| `CCITTFaxDecode` | Group 3 (one- and two-dimensional) and Group 4 bilevel fax; `K`, `Columns`, `Rows`, `BlackIs1`, `EncodedByteAlign` and `EndOfLine` are honoured | `Gray8` |
| `DCTDecode` | baseline and extended sequential, and progressive JPEG; a subsampled component is upsampled with libjpeg's 3:1 fancy filter | `Gray8`, `Rgb24` (YCbCr converted), `Cmyk32` (Adobe YCCK) |
| `JPXDecode`, `JPX` | the reversible 5/3 and irreversible 9/7 codestreams, with or without a wavelet decomposition: the JP2 container or the main header, the tile-parts, the packets, the tier-1 bit planes below them, inverse quantization, the inverse wavelet over every decomposition level, and the matching colour transform (RCT or ICT) when `COD` states a component transform over three components | `Gray8`, `Rgb24`, `Cmyk32` (see below for the forms this edition does not reconstruct) |
| `JBIG2Decode`, `JBIG2` | MMR and arithmetic generic regions (templates 0–3, with or without typical prediction), arithmetic symbol dictionaries and text regions, generic refinement and several regions composed onto the page, with `/DecodeParms /JBIG2Globals`; typical prediction over non-standard adaptive template pixels for template 0, Huffman symbol/text forms, refinement/aggregate symbols, pattern dictionaries, halftone regions and striped pages are named by `ImageFilterVariantUnsupported` | `Gray8` for the decoded one-bit page |

An image behind a filter the reader does not decode is not an error. `Data` still carries the stored
bytes, `IsDecodable` is false, and the result carries an `ImageFilterUnsupported` warning. A filter name
the library has never seen gets the same answer, which keeps an unsupported filter distinct from damaged
bytes rather than folding the two together.

### What `JPXDecode` answers today

A JPEG 2000 payload is reconstructed, not merely framed. The reader walks the JP2 boxes (`jP  `, `ftyp`,
`jp2h`/`ihdr`, `jp2c`) or a bare codestream's main header up to `SOT`, then decodes the tile-parts, the packets
and the code-blocks below them, applies inverse quantization and the inverse wavelet over every decomposition
level the `COD` marker states (5/3 or 9/7), applies the matching colour transform (RCT or ICT) when `COD` states a
component transform over three components, and level-shifts the result: the samples come back as `Gray8`,
`Rgb24` or `Cmyk32`, exactly as a PNG or a JPEG's pixels do. Reversible codestreams decode bit-exactly against
OpenJPEG; lossy codestreams decode within the two sample levels ADR-005 allows. The codestream itself stays in `Data`, so a caller that wants the JPEG 2000 file still has it —
the same contract `DCTDecode` keeps with the JPEG.

The subset this edition reconstructs is deliberately narrow, and the record says which answer a payload gets:

| The codestream | The answer |
| --- | --- |
| reversible 5/3 with no quantization, or irreversible 9/7 with scalar-derived or scalar-expounded quantization (any decomposition level); one precinct per band, LRCP progression, the default code-block style; no component transform or RCT/ICT over three components; unit subsampling; one tile-part per tile; one, three or four components | pixels, in the format the component count states |
| outside that subset — a wavelet and quantization style that disagree, a quantization style beyond scalar derived/expounded, a component transform over anything but three components, precincts, another progression order, a code-block style beyond the default, subsampled components, a non-zero image or tile origin, a second tile-part for one tile | `IsDecodable` false, no pixels, and `ImageFilterVariantUnsupported`, whose remark names the form |
| identifies itself as JPEG 2000 and cannot be read — no tile data, a broken packet, a stream cut short | `IsDecodable` false, no pixels, and `ImageDataUnreadable`: this is damage |
| not recognisably JPEG 2000 at all | the older, safer answer: an unsupported filter |

The three warnings are the point of the split: a caller can tell "this file is damaged, ask for it again" from
"this build does not reconstruct this form, re-encode the image or upgrade" from "this library has never heard
of this filter", and each is a `PdfWarningKind` rather than a sentence to match on.

The decoder is written here, against ISO/IEC 15444-1 Annexes B.10, C and D, with no package and no native
library, and it is held to an independent one: reversible codestreams must decode bit-exactly against
OpenJPEG's own `opj_decompress`, which `docs/validation.md` check 13 repeats on every push. The inverse 5/3
and 9/7 lifting, inverse quantization and both colour transforms are ported; the forms outside the subset are
pinned by ten OpenJPEG-written variant fixtures, each refused with `ImageFilterVariantUnsupported`;
[`docs/adr/0005-image-filter-decoders.md`](../../adr/0005-image-filter-decoders.md) records the acceptance they
are judged by, and `docs/parity.md` row 14 states where the row stands.

### What `JBIG2Decode` answers today

A JBIG2 page is reconstructed too. The reader walks the segment structure and applies the page information and
every region in order: MMR (T.6) and arithmetic (MQ) generic regions for templates 0–3 with or without typical
prediction, arithmetic symbol dictionaries and text regions, generic refinement with both templates, several
regions composed onto the page with the five combination operators, and the `/DecodeParms /JBIG2Globals` stream
resolved and decoded through its filters. The one-bit page comes back as `Gray8`. A form outside that set —
typical prediction over non-standard adaptive template pixels for template 0, a Huffman-compressed symbol
dictionary or text region, a refinement or aggregate symbol, a pattern dictionary, a halftone region or a
striped page — is `ImageFilterVariantUnsupported`; a malformed or truncated stream is `ImageDataUnreadable`.
The decoder is written here against ISO/IEC 14492-2 (T.88) with no package and no native library, and is held to
`jbig2dec` on the committed fixtures by `docs/validation.md` check 14.

## Colour spaces, and when a sample becomes a colour

Samples alone do not make a picture: the colour space decides what a byte means. The reader resolves
`/ColorSpace` through the document. `DeviceGray`, `DeviceRGB` and `DeviceCMYK` are followed directly; an
`[/Indexed base hival lookup]` array is followed to the palette it points at, a stream or a string decoded
through the same filters as any payload; and an `[/ICCBased profile]` array is read for the component count
its `/N` states. A sample narrower than a byte is widened to the scale of its depth, so a four-bit grey
image yields one byte per pixel rather than a row read as a continuous bit stream.

Four shapes stay payloads, and the record says which one it is: a `Separation`, `DeviceN` or `Lab` space,
sixteen bits per sample, a palette whose index runs past its own table, and an image that states no extent.
Turning any of them into pixels would be a colour or a scale decision the file has not made.

## The bounds that make an untrusted file safe

Reading a file you did not write is the library's hardest case, and `PdfEngineOptions` carries the limits
that bound it:

| Option | Default | Bounds |
| --- | --- | --- |
| `MaxSourceBytes` | 256 MiB | the input itself |
| `MaxDecodedStreamBytes` | 128 MiB | what one stream may decode to, because Flate reaches about a thousand to one |
| `MaxInlineContentBytes` | 256 KiB | the bytes a read record carries inline; above it `Data` is null and `ByteLength` still tells the truth |
| `MaxNestingDepth` | 100 | how deep the page tree, the form tree, object streams and a stream chain may go |
| `MaxFormPaintsPerPage` | 100,000 | how many times one page may paint a form XObject, across every level of forms inside forms |

A page that reaches `MaxFormPaintsPerPage` is read as far as it got and carries a
`FormPaintLimitExceeded` warning. A stream that would decode past `MaxDecodedStreamBytes` stops there
rather than growing the process. A stream chain followed past `MaxNestingDepth` is found by its
`endstream` keyword instead of recursing. None of the limits is a quality setting: they are the line
between a large document and a hostile one, and raising one is a decision about the files you accept.

## Hardening the read

`1.8.0` closes a set of defects that fuzzing, independent readers and the veraPDF corpus found in the read
path. The signature validator no longer accepts a byte range that leaves a writable gap around the signed
bytes; the decompressors and the object-stream reader no longer size an allocation from a number the file
states before checking it; a deep or looping outline, a form that paints without end and a hybrid-reference
file all read to a bound rather than ending the process. None of it changes the API. Where the bytes
cannot be trusted the reader refuses them, and it reports the refusal through the same `PdfWarningKind`
vocabulary Chapter 9 describes.

## What a caller should do

- Ask for pixels when you need them. `ReadImagesAsync` decodes each distinct image object once, however
  many pages draw it, but a range that paints a hundred photographs still decodes a hundred payloads.
- Treat `DecodedPixels` being null as an answer, not a failure. It means the bytes are there and the
  samples are not being turned into a picture by this reader, which is a different statement from damage.
- Treat the `Kind` of a warning as the contract, never the wording of its message. The set of kinds is
  open, so a `switch` that handles the ones you know and falls through on a `default` keeps working.