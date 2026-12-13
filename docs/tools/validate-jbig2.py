"""Validates the committed JBIG2 fixture with a decoder this repository did not write.

Run with:  python docs/tools/validate-jbig2.py [<fixture-dir>]
           python docs/tools/validate-jbig2.py --require-jbig2dec [<fixture-dir>]

The own implementation (Jbig2Segments) reconstructs a page whose generic region is MMR (CCITT G4) coded, or
arithmetic (MQ) coded for templates 0-3, with or without typical prediction.
ADR-005 names `jbig2dec` as the reader that slice is held to, so every fixture under
tests/SharpCorePDF.Tests/Assets/jbig2 is decoded by `jbig2dec` and compared with the bitmap committed beside
it (`<file>.expected.bin`). The comparison is bit-exact: a reversible bilevel page has one answer.

`jbig2dec` is used when it is on PATH. `--require-jbig2dec` (or VALIDATION_REQUIRE_JBIG2DEC=1) turns its
absence into a failure, so a workflow meant to prove the stronger reading cannot lose it silently. A fixture
without its reference bitmap is a failure: zero comparisons is not a pass.

`jbig2dec` reads a PDF embedded stream with `-e` (no file header), which is the shape a `JBIG2Decode` filter
carries. The parser here is deliberately small: a PBM (P4) is `P4`, a whitespace-separated width and height,
then the packed rows.
"""

import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

DEFAULT_DIRECTORY = (
    Path(__file__).resolve().parents[2] / "tests" / "SharpCorePDF.Tests" / "Assets" / "jbig2"
)

FIXTURE_SUFFIX = ".jb2"
REFERENCE_SUFFIX = ".expected.bin"


def decode_with_jbig2dec(path: Path) -> bytes:
    """Decodes a JBIG2 embedded stream with jbig2dec and returns the PBM payload bytes."""
    with tempfile.TemporaryDirectory() as scratch:
        target = Path(scratch) / "decoded.pbm"
        result = subprocess.run(
            ["jbig2dec", "-e", "-o", str(target), str(path)],
            capture_output=True,
            text=True,
            check=False,
        )

        if result.returncode != 0 or not target.exists():
            raise RuntimeError(
                f"jbig2dec exited with {result.returncode}: {result.stderr.strip()}"
            )

        return pbm_payload(target.read_bytes())


def pbm_payload(raw: bytes) -> bytes:
    """Returns the packed rows of a binary PBM (P4) document."""
    if not raw.startswith(b"P4"):
        raise RuntimeError("jbig2dec did not write a binary PBM (P4)")

    first = raw.index(b"\n")
    second = raw.index(b"\n", first + 1)
    return raw[second + 1 :]


def main() -> int:
    arguments = sys.argv[1:]
    require = "--require-jbig2dec" in arguments or os.environ.get("VALIDATION_REQUIRE_JBIG2DEC") == "1"
    arguments = [argument for argument in arguments if not argument.startswith("--")]
    directory = Path(arguments[0]) if arguments else DEFAULT_DIRECTORY

    if shutil.which("jbig2dec") is None:
        if require:
            print("FAIL: jbig2dec is not installed, and --require-jbig2dec was passed")
            return 2

        print("FAIL: jbig2dec is not installed, so the JBIG2 fixture cannot be validated")
        return 2

    fixtures = sorted(directory.glob(f"*{FIXTURE_SUFFIX}"))
    failures = 0
    compared = 0

    for fixture in fixtures:
        reference = fixture.with_name(fixture.name + REFERENCE_SUFFIX)

        if not reference.exists():
            print(f"FAIL {fixture.name}: no reference bitmap beside it")
            failures += 1
            continue

        try:
            decoded = decode_with_jbig2dec(fixture)
        except RuntimeError as error:
            print(f"FAIL {fixture.name}: {error}")
            failures += 1
            continue

        expected = reference.read_bytes()
        compared += 1

        if decoded == expected:
            print(f"ok   {fixture.name}: {len(decoded)} byte(s) match jbig2dec")
        else:
            first = next(
                (index for index, (a, b) in enumerate(zip(decoded, expected)) if a != b),
                min(len(decoded), len(expected)),
            )
            print(
                f"FAIL {fixture.name}: byte {first} differs (decoded {len(decoded)}, expected {len(expected)})"
            )
            failures += 1

    if compared == 0:
        print(f"FAIL: no JBIG2 fixture beside a reference bitmap under {directory}")
        return 1

    print(f"{compared} JBIG2 fixture(s) decoded by jbig2dec, {failures} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
