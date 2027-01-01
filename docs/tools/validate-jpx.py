"""Validates the committed JPEG 2000 fixtures with a decoder this repository did not write.

Run with:  python docs/tools/validate-jpx.py [<fixture-dir>]
           python docs/tools/validate-jpx.py --require-openjpeg [<fixture-dir>]

Every codestream under tests/SharpCorePDF.Tests/Assets/jpx is decoded by an independent implementation and
compared with the pixels committed beside it (`<file>.expected.bin`). The reversible fixtures must match
byte for byte; the lossy one is allowed the two levels ADR-005 states for an irreversible path.

`opj_decompress`, OpenJPEG's own command and the tool ADR-005 names as the acceptance, is always used, with
`-upsample`: a codestream whose components are subsampled is otherwise written at the component resolution
(16 x 16 for the 31 x 31 subsampling fixture), while the committed pixels are on the image's reference grid.
`--require-openjpeg` (and VALIDATION_REQUIRE_OPENJPEG=1) are still accepted for the workflow and container that
pass them; opj_decompress is required whether or not the flag is present. There is no Pillow fallback: Pillow is
not a validation dependency (CVE-2026-137940 / GHSA-rr9w-vmjp-9cg9 affects Pillow <= 13.0.0), and the reference
pixels remain the bytes Pillow's OpenJPEG build wrote when the fixtures were generated.

A fixture set that is empty, a codestream without its reference pixels, and a codestream the table below does
not name are all failures: zero fixtures is not a pass.

The container this also runs in is Dockerfile.validation, through docker-compose.validation.yml, for a
workstation that has neither opj_decompress nor the wish to install it.
"""

import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

# Each fixture and the tolerance its reading is held to, in sample levels. The table is authoritative: a
# codestream that is not named here fails the run, so a fixture cannot arrive without a reading.
FIXTURES = [
    ("jpx-gray-reversible.jp2", 0),
    ("jpx-gray-raw.j2k", 0),
    ("jpx-rgb-reversible.jp2", 0),
    ("jpx-rgb-tiled.jp2", 0),
    ("jpx-gray-wavelet.jp2", 0),
    ("jpx-rgb-wavelet.jp2", 0),
    ("jpx-rgb-wavelet-rct.jp2", 0),
    ("jpx-rgb-tiled-wavelet.jp2", 0),
    ("jpx-rgb-lossy.jp2", 2),
    ("jpx-rgb-lossy-rct.jp2", 2),
    ("jpx-variant-bypass.jp2", 0),
    ("jpx-variant-reset.jp2", 0),
    ("jpx-variant-termination.jp2", 0),
    ("jpx-variant-vertical-causal.jp2", 0),
    ("jpx-variant-segmentsymbol.jp2", 0),
    ("jpx-variant-precincts.jp2", 0),
    ("jpx-variant-progression.jp2", 0),
    ("jpx-variant-subsampling.jp2", 0),
    ("jpx-variant-tileorigin.jp2", 0),
    ("jpx-variant-tileparts.jp2", 0),
]

CODESTREAM_SUFFIXES = {".jp2", ".j2k"}

REFERENCE_SUFFIX = ".expected.bin"

DEFAULT_DIRECTORY = (
    Path(__file__).resolve().parents[2] / "tests" / "SharpCorePDF.Tests" / "Assets" / "jpx"
)


def parse_pnm(data: bytes) -> tuple[str, tuple[int, int], bytes]:
    """Parses the binary PGM/PPM opj_decompress writes and returns its mode, size and samples."""
    tokens: list[bytes] = []
    position = 0
    length = len(data)

    while len(tokens) < 4:
        while position < length:
            byte = data[position]
            if byte in b" \t\r\n\v\f":
                position += 1
            elif byte == 0x23:
                newline = data.find(b"\n", position)
                if newline < 0:
                    raise ValueError("the PNM header has a comment with no end")
                position = newline + 1
            else:
                break

        start = position
        while position < length and data[position] not in b" \t\r\n\v\f#":
            position += 1

        if position == start:
            raise ValueError("the PNM header ended before its four fields")

        tokens.append(data[start:position])

    if data[position : position + 1] not in (b" ", b"\t", b"\r", b"\n", b"\v", b"\f"):
        raise ValueError("the PNM header is not separated from its samples by whitespace")

    position += 1
    if data[position - 1 : position] == b"\r" and data[position : position + 1] == b"\n":
        position += 1

    if tokens[0] == b"P5":
        mode, components = "L", 1
    elif tokens[0] == b"P6":
        mode, components = "RGB", 3
    else:
        raise ValueError(f"the decoder wrote PNM type {tokens[0]!r}, which this check does not compare")

    width, height, maxval = (int(token) for token in tokens[1:])
    if maxval != 255:
        raise ValueError(f"the decoder wrote {maxval} levels per sample, which this check does not compare")

    samples = data[position:]
    expected = width * height * components
    if len(samples) != expected:
        raise ValueError(
            f"the decoder wrote {len(samples)} sample byte(s) for {width}x{height} with "
            f"{components} component(s), which is not {expected}"
        )

    return mode, (width, height), samples


def decode_with_openjpeg(path: Path) -> tuple[str, tuple[int, int], bytes]:
    """Decodes a codestream with opj_decompress and returns its mode, size and samples.

    The tool is asked for ``-upsample``: without it a codestream whose components are subsampled is written at
    the component resolution, while the reference pixels beside it are on the image's reference grid. It writes
    a PNM file, whose samples are read directly so no image library is needed.
    """
    with tempfile.TemporaryDirectory() as scratch:
        target = Path(scratch) / "decoded.pnm"
        result = subprocess.run(
            ["opj_decompress", "-upsample", "-i", str(path), "-o", str(target)],
            capture_output=True,
            text=True,
            check=False,
        )

        if result.returncode != 0 or not target.exists():
            raise RuntimeError(
                f"opj_decompress exited with {result.returncode}: {result.stderr.strip()}"
            )

        return parse_pnm(target.read_bytes())


def components_of(mode: str) -> int:
    """Returns how many components an image mode interleaves per pixel."""
    if mode == "L":
        return 1

    if mode == "RGB":
        return 3

    raise ValueError(f"the decoder produced mode {mode}, which this check does not compare")


def check(directory: Path, decoder, decoder_name: str) -> int:
    """Decodes every fixture in the directory and compares it with its reference pixels."""
    print(f"== {directory}")

    found = sorted(
        path for path in directory.iterdir() if path.suffix.lower() in CODESTREAM_SUFFIXES
    )

    named = {name for name, _ in FIXTURES}
    exit_code = 0

    if not found:
        print("  FAILED: the fixture folder holds no codestream, so nothing was asked")
        return 1

    for path in found:
        if path.name not in named:
            print(f"  FAILED: {path.name} is in the folder but not in the fixture table above")
            exit_code += 1

    for name, tolerance in FIXTURES:
        path = directory / name
        reference_path = directory / (name + REFERENCE_SUFFIX)

        print(f"== {name}")

        if not path.exists():
            print("  FAILED: the table names a fixture that is not there")
            exit_code += 1
            continue

        if not reference_path.exists():
            print(f"  FAILED: {reference_path.name} is missing, so there is no reading to compare with")
            exit_code += 1
            continue

        expected = reference_path.read_bytes()

        if not expected:
            print(f"  FAILED: {reference_path.name} is empty")
            exit_code += 1
            continue

        try:
            mode, (width, height), actual = decoder(path)
            components = components_of(mode)
        except (OSError, RuntimeError, ValueError) as error:
            print(f"  FAILED: {decoder_name} could not read it: {error}")
            exit_code += 1
            continue

        if len(expected) != width * height * components:
            print(
                f"  FAILED: the reference holds {len(expected)} bytes but the image is "
                f"{width}x{height} with {components} component(s), which is "
                f"{width * height * components}"
            )
            exit_code += 1
            continue

        differing = sum(1 for decoded, committed in zip(actual, expected) if decoded != committed)
        worst = max(
            (abs(decoded - committed) for decoded, committed in zip(actual, expected)), default=0
        )

        print(f"  {decoder_name}: {width}x{height}, {components} component(s), {len(actual)} samples")
        print(f"  reference   : {len(expected)} bytes, {differing} differ, worst {worst} level(s)")

        if worst > tolerance:
            print(f"  FAILED: the worst difference is {worst}, above the {tolerance} this fixture allows")
            exit_code += 1
        else:
            print(f"  matches within {tolerance} level(s)")

    return exit_code


def main() -> None:
    arguments = sys.argv[1:]
    required = "--require-openjpeg" in arguments or (
        os.environ.get("VALIDATION_REQUIRE_OPENJPEG") == "1"
    )

    arguments = [argument for argument in arguments if argument != "--require-openjpeg"]
    directory = Path(arguments[0]) if arguments else DEFAULT_DIRECTORY

    if not directory.is_dir():
        print(f"FAILED: {directory} is not a directory")
        sys.exit(1)

    if not shutil.which("opj_decompress"):
        if required:
            print("FAILED: opj_decompress is required but is not on PATH")
        else:
            print("FAILED: opj_decompress is not on PATH; this validator no longer falls back to Pillow")
        print("  install libopenjp2-tools, or run this inside")
        print("  `docker compose -f docker-compose.validation.yml run --rm decoders`")
        sys.exit(1)

    decoder, decoder_name = decode_with_openjpeg, "opj_decompress"
    print("decoder: opj_decompress, OpenJPEG's own command")

    exit_code = check(directory, decoder, decoder_name)
    verdict = "every reading agrees" if exit_code == 0 else f"{exit_code} problem(s)"
    print(f"== {len(FIXTURES)} fixture(s): {verdict}")
    sys.exit(0 if exit_code == 0 else 1)


if __name__ == "__main__":
    main()
