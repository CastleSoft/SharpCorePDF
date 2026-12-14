#!/usr/bin/env python3
"""Guard the shipped SharpCorePDF packages against ClosedXML/SixLabors and report the example graph.

specs/008-xlsx-font-metrics keeps M1 (the adapter proof; ClosedXML still brings SixLabors.Fonts) apart from
M2 (removal). This reads the restore graphs and project files:

    python docs/tools/check-xlsx-dependencies.py        # M1: shipped packages clean; the example reports its graph
    python docs/tools/check-xlsx-dependencies.py --m2   # M2 claim: the OpenXML prototype graph is clean too

Run after a restore/build, because it reads obj/project.assets.json.
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

SHIPPED = [
    "src/SharpCorePDF.Domain",
    "src/SharpCorePDF.Application",
    "src/SharpCorePDF.Infrastructure",
    "src/SharpCorePDF.DependencyInjection",
    "src/SharpCorePDF",
]
EXAMPLE = "examples/SharpCorePDF.XlsxFontAdapter"
PROTOTYPE = "examples/SharpCorePDF.XlsxOpenXmlPrototype"
FORBIDDEN = ("ClosedXML/", "SixLabors.")


def libraries(project: str) -> list[str]:
    """Return the library keys of a project's restore graph."""
    assets = Path(project) / "obj" / "project.assets.json"
    if not assets.exists():
        raise SystemExit(f"missing {assets}; run 'dotnet restore SharpCorePDF.slnx' first")
    data = json.loads(assets.read_text(encoding="utf-8"))
    return sorted(data.get("libraries", {}))


def package_references(project: str) -> list[str]:
    """Return the PackageReference lines that name ClosedXML or SixLabors."""
    hits: list[str] = []
    for path in Path(project).glob("*.csproj"):
        for line in path.read_text(encoding="utf-8").splitlines():
            if "PackageReference" in line and ("ClosedXML" in line or "SixLabors" in line):
                hits.append(f"{path.name}: {line.strip()}")
    return hits


def main(argv: list[str]) -> int:
    """Runs the dependency checks and returns the process exit code."""
    parser = argparse.ArgumentParser(description="Guard the shipped packages against ClosedXML/SixLabors.")
    parser.add_argument("--m2", action="store_true", help="require the OpenXML prototype graph to be clean")
    args = parser.parse_args(argv)

    failures = 0

    print("shipped packages:")
    for project in SHIPPED:
        hits = [name for name in libraries(project) if name.startswith(FORBIDDEN)]
        refs = package_references(project)
        clean = not hits and not refs
        detail = "clean" if clean else ", ".join(hits + refs)
        print(f"  {'PASS' if clean else 'FAIL'} {project}: {detail}")
        if not clean:
            failures += 1

    example = libraries(EXAMPLE)
    example_hits = [name for name in example if name.startswith(FORBIDDEN)]
    print("example:")
    print(f"  {EXAMPLE}: {', '.join(example_hits) if example_hits else 'no ClosedXML/SixLabors'}")

    if not args.m2:
        has_closedxml = any(name.startswith("ClosedXML/") for name in example)
        has_fonts = any(name.startswith("SixLabors.Fonts/") for name in example)
        present = has_closedxml and has_fonts
        print(f"  {'PASS' if present else 'FAIL'} M1: ClosedXML and SixLabors.Fonts are present through the example")
        if not present:
            failures += 1

    prototype = libraries(PROTOTYPE)
    prototype_hits = [name for name in prototype if name.startswith(FORBIDDEN)]
    print("openxml prototype:")
    print(f"  {PROTOTYPE}: {', '.join(prototype_hits) if prototype_hits else 'no ClosedXML/SixLabors'}")

    if args.m2:
        clean = not prototype_hits
        print(f"  {'PASS' if clean else 'FAIL'} M2 claim: no ClosedXML/SixLabors in the OpenXML prototype graph")
        if not clean:
            failures += 1
    else:
        clean = not prototype_hits
        print(f"  {'PASS' if clean else 'FAIL'} the OpenXML prototype graph is free of ClosedXML/SixLabors")
        if not clean:
            failures += 1

    if failures:
        print(f"\n{failures} dependency check(s) failed", file=sys.stderr)
        return 1

    print("\ndependency checks: all passed")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
