"""Writes the committed JPEG 2000 variant fixtures T013b pins.

Run with ``opj_compress`` on PATH, or through the validation container::

    python docs/tools/make_jpx_variant_fixtures.py
    python docs/tools/make_jpx_variant_fixtures.py --docker sharpcorepdf-validation:latest

The fixtures state the forms ``JpxSamples`` refuses as ``ImageFilterVariantUnsupported``: precincts, another
progression order, each code-block style beyond the default, more than one tile-part per tile, non-unit
subsampling and a non-zero image/tile origin.  ``opj_compress`` writes the codestreams (OpenJPEG 2.5.0 in
``Dockerfile.validation``); Pillow's OpenJPEG build writes the reference pixels beside them -- except for the
subsampled fixture, whose reference is the lossless input expanded onto the codestream's image grid by nearest
neighbour (see ``expanded_input_reference``) -- and ``docs/tools/validate-jpx.py`` re-reads every one with the
independent decoder.
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import tempfile
from pathlib import Path

from PIL import Image

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_OUT = REPO_ROOT / "tests" / "SharpCorePDF.Tests" / "Assets" / "jpx"

# (fixture name, input, opj_compress options)
VARIANTS = [
    ("jpx-variant-bypass.jp2", "gray.pgm", ["-M", "1", "-n", "2"]),
    ("jpx-variant-reset.jp2", "gray.pgm", ["-M", "2", "-n", "2"]),
    ("jpx-variant-termination.jp2", "gray.pgm", ["-M", "4", "-n", "2"]),
    ("jpx-variant-vertical-causal.jp2", "gray.pgm", ["-M", "8", "-n", "2"]),
    ("jpx-variant-segmentsymbol.jp2", "gray.pgm", ["-M", "32", "-n", "2"]),
    ("jpx-variant-precincts.jp2", "gray.pgm", ["-c", "[8,8]", "-n", "3"]),
    ("jpx-variant-progression.jp2", "gray.pgm", ["-p", "RLCP", "-n", "2"]),
    ("jpx-variant-subsampling.jp2", "rgb.ppm", ["-s", "2,2", "-n", "1"]),
    ("jpx-variant-tileorigin.jp2", "gray.pgm", ["-d", "2,2", "-T", "1,1", "-n", "2"]),
    ("jpx-variant-tileparts.jp2", "gray.pgm", ["-TP", "R", "-n", "3"]),
]

# The one fixture whose components are subsampled. Pillow's decode of a codestream with subsampled components
# interleaves the component planes at the image size and is not a reading of the fixture, so its reference is
# the lossless input expanded onto the codestream's image grid by nearest neighbour -- the reading
# ``opj_decompress -upsample`` prints and ``validate-jpx.py`` compares.
SUBSAMPLED_REFERENCES = {"jpx-variant-subsampling.jp2": ("rgb.ppm", 2)}


def write_inputs(folder: Path) -> dict[str, bytes]:
    """Writes the deterministic 16 x 16 gray and colour inputs opj_compress reads and returns their bytes."""
    width = height = 16
    gray = bytearray(f"P5\n{width} {height}\n255\n".encode())
    colour = bytearray(f"P6\n{width} {height}\n255\n".encode())

    for y in range(height):
        for x in range(width):
            gray.append((x * 16 + y) % 256)
            colour += bytes(((x * 17) % 256, (y * 13) % 256, (x * y) % 256))

    (folder / "gray.pgm").write_bytes(gray)
    (folder / "rgb.ppm").write_bytes(colour)
    return {"gray.pgm": bytes(gray), "rgb.ppm": bytes(colour)}


def expanded_input_reference(pnm: bytes, factor: int) -> bytes:
    """Expands a PNM input onto the grid a codestream with ``factor`` subsampling states, by nearest neighbour."""
    magic, size, _, pixels = pnm.split(b"\n", 3)
    width, height = (int(part) for part in size.split())
    channels = 3 if magic == b"P6" else 1
    grid_width = ((width - 1) * factor) + 1
    grid_height = ((height - 1) * factor) + 1
    expanded = bytearray(grid_width * grid_height * channels)

    for y in range(grid_height):
        for x in range(grid_width):
            source = ((y // factor) * width + (x // factor)) * channels
            target = (y * grid_width + x) * channels
            expanded[target : target + channels] = pixels[source : source + channels]

    return bytes(expanded)


def run_opj(input_dir: Path, output_dir: Path, docker: str | None) -> None:
    """Runs opj_compress for every variant, locally or inside the validation image."""
    commands = " && ".join(
        f"opj_compress -i {source} -o {name} " + " ".join(options)
        for name, source, options in VARIANTS
    )

    if docker is None:
        executable = shutil.which("opj_compress")
        if executable is None:
            raise SystemExit("opj_compress is not on PATH; pass --docker sharpcorepdf-validation:latest")

        subprocess.run(
            ["sh", "-c", commands],
            cwd=input_dir,
            check=True,
        )
        for name, _, _ in VARIANTS:
            shutil.copyfile(input_dir / name, output_dir / name)
        return

    mount = f"{input_dir.resolve()}:/work"
    subprocess.run(
        [
            "docker",
            "run",
            "--rm",
            "--entrypoint",
            "sh",
            "-v",
            mount,
            docker,
            "-c",
            f"cd /work && {commands} && chmod 644 *.jp2",
        ],
        check=True,
    )
    for name, _, _ in VARIANTS:
        shutil.copyfile(input_dir / name, output_dir / name)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--docker", default=None, help="validation image to run opj_compress in")
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory() as scratch:
        folder = Path(scratch)
        inputs = write_inputs(folder)
        run_opj(folder, args.out, args.docker)

    for name, _, _ in VARIANTS:
        path = args.out / name
        if name in SUBSAMPLED_REFERENCES:
            source, factor = SUBSAMPLED_REFERENCES[name]
            expected = expanded_input_reference(inputs[source], factor)
        else:
            with Image.open(path) as decoded:
                decoded.load()
                expected = decoded.tobytes()
        (args.out / f"{name}.expected.bin").write_bytes(expected)
        print(f"{name}: {path.stat().st_size} bytes")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
