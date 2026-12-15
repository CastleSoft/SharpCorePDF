"""Writes the committed generic refinement JBIG2 fixtures.

Run with:  python docs/tools/make_jbig2_refinement.py [<output-dir>]

The page is 16 x 16 and starts with the committed CCITT G4 bitmap, so the page buffer is the reference
image a refinement segment with no referred-to segments sees. An immediate generic refinement segment
then replaces the page with a bitmap that differs from the reference, coded with the arithmetic encoder
in ``make_jbig2_templates.py``. Two fixtures cover the template-0 and template-1 refinement contexts.
``jbig2dec`` decodes both to the committed expected bitmap (``validate-jbig2.py``, check 14).
"""

from __future__ import annotations

import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from make_jbig2_templates import MQ, getp  # noqa: E402

PAGE_WIDTH = 16
PAGE_HEIGHT = 16


def segment(number: int, type_code: int, page: int, data: bytes) -> bytes:
    """Builds one JBIG2 segment with no referred-to segments."""
    return (
        number.to_bytes(4, "big")
        + bytes([type_code & 0x3F, page & 0xFF, 0])
        + struct.pack(">I", len(data))
        + data
    )


def page_information(width: int, height: int) -> bytes:
    """The page information segment data (type 48)."""
    return struct.pack(">IIII", width, height, 0, 0) + bytes([0x00]) + struct.pack(">H", 0)


def generic_region(x: int, y: int, width: int, height: int, mmr: bytes) -> bytes:
    """An immediate generic region (type 38) whose data is MMR coded."""
    return struct.pack(">IIII", width, height, x, y) + bytes([0x00, 0x01]) + mmr


def refinement_region(
    reference: bytes,
    target: bytes,
    width: int,
    height: int,
    template: int,
    grat: tuple[int, int, int, int] = (-1, -1, 1, 1),
) -> bytes:
    """An immediate generic refinement region (type 42) that replaces the page with ``target``."""
    ref = reference
    img = bytearray(len(ref))
    mq = MQ()
    ref_stride = (width + 7) // 8
    target_stride = ref_stride

    for y in range(height):
        for x in range(width):
            if template == 0:
                ctx = getp(img, ref_stride, width, height, x - 1, y)
                ctx |= getp(img, ref_stride, width, height, x + 1, y - 1) << 1
                ctx |= getp(img, ref_stride, width, height, x, y - 1) << 2
                ctx |= getp(img, ref_stride, width, height, x + grat[0], y + grat[1]) << 3
                ctx |= getp(ref, ref_stride, width, height, x + 1, y + 1) << 4
                ctx |= getp(ref, ref_stride, width, height, x, y + 1) << 5
                ctx |= getp(ref, ref_stride, width, height, x - 1, y + 1) << 6
                ctx |= getp(ref, ref_stride, width, height, x + 1, y) << 7
                ctx |= getp(ref, ref_stride, width, height, x, y) << 8
                ctx |= getp(ref, ref_stride, width, height, x - 1, y) << 9
                ctx |= getp(ref, ref_stride, width, height, x + 1, y - 1) << 10
                ctx |= getp(ref, ref_stride, width, height, x, y - 1) << 11
                ctx |= getp(ref, ref_stride, width, height, x + grat[2], y + grat[3]) << 12
            else:
                ctx = getp(img, ref_stride, width, height, x - 1, y)
                ctx |= getp(img, ref_stride, width, height, x + 1, y - 1) << 1
                ctx |= getp(img, ref_stride, width, height, x, y - 1) << 2
                ctx |= getp(img, ref_stride, width, height, x - 1, y - 1) << 3
                ctx |= getp(ref, ref_stride, width, height, x + 1, y + 1) << 4
                ctx |= getp(ref, ref_stride, width, height, x, y + 1) << 5
                ctx |= getp(ref, ref_stride, width, height, x + 1, y) << 6
                ctx |= getp(ref, ref_stride, width, height, x, y) << 7
                ctx |= getp(ref, ref_stride, width, height, x - 1, y) << 8
                ctx |= getp(ref, ref_stride, width, height, x, y - 1) << 9

            bit = (target[(y * target_stride) + (x >> 3)] >> (7 - (x & 7))) & 1
            mq.encode(ctx, bit)
            if bit:
                img[(y * ref_stride) + (x >> 3)] |= 1 << (7 - (x & 7))

    coded = mq.finalize()
    header = struct.pack(">IIII", width, height, 0, 0) + bytes([0x04, template])
    if template == 0:
        header += bytes(value & 0xFF for value in grat)

    return header + coded


def build(reference: bytes, target: bytes, mmr: bytes, template: int) -> bytes:
    """Builds one page stream: page info, reference generic region, refinement region, end of page."""
    refinement = refinement_region(reference, target, PAGE_WIDTH, PAGE_HEIGHT, template)
    return (
        segment(0, 48, 1, page_information(PAGE_WIDTH, PAGE_HEIGHT))
        + segment(1, 38, 1, generic_region(0, 0, PAGE_WIDTH, PAGE_HEIGHT, mmr))
        + segment(2, 42, 1, refinement)
        + segment(3, 49, 1, struct.pack(">I", 1))
    )


def main() -> int:
    here = Path(__file__).resolve().parents[2]
    assets = here / "tests" / "SharpCorePDF.Tests" / "Assets"
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else assets / "jbig2"
    output.mkdir(parents=True, exist_ok=True)

    reference = (assets / "ccitt" / "ccitt-expected.bin").read_bytes()
    mmr = (assets / "ccitt" / "ccitt-g4.bin").read_bytes()
    target = bytearray(reference)

    for y in range(4, 12):
        for x in range(3, 13):
            index = (y * ((PAGE_WIDTH + 7) // 8)) + (x >> 3)
            target[index] ^= 1 << (7 - (x & 7))

    target = bytes(target)

    for template in (0, 1):
        stream = build(reference, target, mmr, template)
        name = f"jbig2-refine-t{template}.jb2"
        (output / name).write_bytes(stream)
        (output / f"{name}.expected.bin").write_bytes(target)
        print(f"wrote {name} ({len(stream)} bytes)")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
