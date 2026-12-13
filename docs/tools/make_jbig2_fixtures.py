"""Writes the committed JBIG2 fixture the reader is held to.

Run with:  python docs/tools/make_jbig2_fixtures.py [<output-dir>]

The fixture is a single-page JBIG2 stream whose page is one MMR (CCITT G4) generic region covering it
in full. That is the shape a scanned bilevel page most often has, and the shape ADR-005 names first for
the `JBIG2Decode` slice. Running the script again on the same inputs reproduces the committed bytes exactly.

The region data is the committed CCITT G4 strip `ccitt-g4.bin` (26 bytes, 16 x 16, written by Pillow 13.0.0
through libtiff). The reference bitmap is the one committed beside that strip (`ccitt-expected.bin`); the
container `docker-compose.validation.yml` builds — which installs `jbig2dec`, the reader ADR-005 names —
decodes `jbig2-g4.jb2` to exactly those bytes, so the segment structure and the bit-sense are validated by
an implementation this repository did not write:

    docker compose -f docker-compose.validation.yml run --rm --entrypoint jbig2dec \\
        decoders -e -o /tmp/jbig2-g4.pbm tests/SharpCorePDF.Tests/Assets/jbig2/jbig2-g4.jb2

The two facts the byte layout cost, recorded so a first implementation does not rediscover them:

  * The region segment information field is **width, height, X, Y**, then a flags byte — not X, Y, W, H.
    With the wrong order `jbig2dec` reports "0 x 0 region at (16, 16)" and decodes nothing.
  * A page needs no end-of-file segment to decode; `jbig2dec` reads the page stream to its end. The fixture
    ends at the end-of-page segment, which `jbig2dec` accepts without a warning. (An end-of-file segment
    written by hand here was rejected as "segment too short", and no committed stream needs one.)

The referenced-to segment count is zero for both segments: a page information segment and a generic region
that fills the page refer to nothing but the page they are associated with.

This script writes the *MMR* fixture only. The arithmetic fixtures, `jbig2-arith.jb2` and `jbig2-arith-tpgd.jb2`
(the latter with typical prediction), need an encoder this repository does not ship: they were written once by
`jbig2enc` (`jbig2 -p`, and `jbig2 -p -d`) on the same bitmap and are validated by `jbig2dec` on every push, so only
their generation is external. They are not reproduced here, and they do not need to be — the committed bytes stay
fixed and check 14 re-reads them.
"""

import struct
import sys
from pathlib import Path

PAGE_WIDTH = 16
PAGE_HEIGHT = 16


def segment(number: int, type_code: int, page: int, data: bytes) -> bytes:
    """Builds one JBIG2 segment: number, flags, page association, no referred-to segments, data."""
    out = bytearray()
    out += struct.pack(">I", number)
    out.append(type_code & 0x3F)  # type in bits 0-5; page-association-size bit 6 clear (one byte)
    out.append(page & 0xFF)
    out.append(0x00)  # referred-to segment count 0, retention flags 0
    out += struct.pack(">I", len(data))
    out += data
    return bytes(out)


def page_information(width: int, height: int) -> bytes:
    """The page information segment data (type 48): geometry, zero resolution, no striping."""
    # width, height, X resolution, Y resolution, flags (default pixel 0, OR), 2-byte striping flags
    return struct.pack(">IIII", width, height, 0, 0) + bytes([0x00]) + struct.pack(">H", 0)


def generic_region(x: int, y: int, width: int, height: int, mmr: bytes) -> bytes:
    """An immediate generic region (type 38) whose data is MMR (G4) coded, covering the whole page."""
    # Region segment information field: width, height, X, Y, then the region flags byte.
    info = struct.pack(">IIII", width, height, x, y) + bytes([0x00])
    # Generic region flags: MMR = 1 (bit 0), template 0, no TPGD.
    flags = bytes([0x01])
    return info + flags + mmr


def main() -> int:
    here = Path(__file__).resolve().parents[2]
    assets = here / "tests" / "SharpCorePDF.Tests" / "Assets"
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else assets / "jbig2"
    output.mkdir(parents=True, exist_ok=True)

    g4 = (assets / "ccitt" / "ccitt-g4.bin").read_bytes()
    expected = (assets / "ccitt" / "ccitt-expected.bin").read_bytes()

    stream = (
        segment(0, 48, 1, page_information(PAGE_WIDTH, PAGE_HEIGHT))
        + segment(1, 38, 1, generic_region(0, 0, PAGE_WIDTH, PAGE_HEIGHT, g4))
        + segment(2, 49, 1, struct.pack(">I", 1))  # end of page
    )

    (output / "jbig2-g4.jb2").write_bytes(stream)
    (output / "jbig2-g4.jb2.expected.bin").write_bytes(expected)

    print(
        f"wrote jbig2-g4.jb2 ({len(stream)} bytes) and jbig2-g4.jb2.expected.bin "
        f"({len(expected)} bytes)"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
