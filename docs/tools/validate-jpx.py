"""Validates the committed JPEG 2000 fixtures with a decoder this repository did not write.

Run with:  uv run --with pillow python docs/tools/validate-jpx.py [<fixture-dir>]
           uv run --with pillow python docs/tools/validate-jpx.py --require-openjpeg [<fixture-dir>]

Every codestream under tests/SharpCorePDF.Tests/Assets/jpx is decoded by an independent implementation and
compared with the pixels committed beside it (`<file>.expected.bin`). The reversible fixtures must match
byte for byte; the lossy one is allowed the two levels ADR-005 states for an irreversible path.

`opj_decompress`, OpenJPEG's own command and the tool ADR-005 names as the acceptance, is used when it is on
PATH. When it is not, Pillow's OpenJPEG build stands in and the run says so -- exactly as ADR-005 records for
the fixtures themselves. `--require-openjpeg` (or VALIDATION_REQUIRE_OPENJPEG=1) turns that absence into a
failure, so a workflow meant to prove the stronger reading cannot lose it silently.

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

from PIL import Image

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


def decode_with_openjpeg(path: Path) -> tuple[str, tuple[int, int], bytes]:
    """Decodes a codestream with opj_decompress and returns its mode, size and samples."""
    with tempfile.TemporaryDirectory() as scratch:
        target = Path(scratch) / "decoded.png"
        result = subprocess.run(
            ["opj_decompress", "-i", str(path), "-o", str(target)],
            capture_output=True,
            text=True,
            check=False,
        )

        if result.returncode != 0 or not target.exists():
            raise RuntimeError(
                f"opj_decompress exited with {result.returncode}: {result.stderr.strip()}"
            )

        with Image.open(target) as image:
            return image.mode, image.size, image.tobytes()


def decode_with_pillow(path: Path) -> tuple[str, tuple[int, int], bytes]:
    """Decodes a codestream with Pillow's OpenJPEG build and returns its mode, size and samples."""
    with Image.open(path) as image:
        image.load()
        return image.mode, image.size, image.tobytes()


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

    if shutil.which("opj_decompress"):
        decoder, decoder_name = decode_with_openjpeg, "opj_decompress"
        print("decoder: opj_decompress, OpenJPEG's own command")
    elif required:
        print("FAILED: opj_decompress is required but is not on PATH")
        print("  install libopenjp2-tools, or run this inside")
        print("  `docker compose -f docker-compose.validation.yml run --rm decoders`")
        sys.exit(1)
    else:
        decoder, decoder_name = decode_with_pillow, "Pillow's OpenJPEG build"
        print("NOTE: opj_decompress is not on PATH, so Pillow's OpenJPEG build stands in.")
        print("      That is the decoder ADR-005 records for these fixtures, but it shares its")
        print("      implementation with the pixels they carry, so it catches a damaged fixture")
        print("      rather than an error in OpenJPEG. --require-openjpeg makes its absence fatal.")

    exit_code = check(directory, decoder, decoder_name)
    print(
        f"== {len(FIXTURES)} fixture(s): "
        f"{'every reading agrees' if exit_code == 0 else f'{exit_code} problem(s)'}"
    )
    sys.exit(0 if exit_code == 0 else 1)


if __name__ == "__main__":
    main()
