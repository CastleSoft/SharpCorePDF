#!/usr/bin/env python3
"""Measure the package, dependency and public-API footprint of the five packages.

Build and pack first, then run this script:

    dotnet pack .\\SharpCorePDF.slnx -c Release -o .\\artifacts\\packages
    python docs/tools/footprint.py --packages artifacts/packages
    python docs/tools/footprint.py --packages artifacts/packages --markdown

The data comes from the packed .nupkg files (their nuspec dependency groups and lib/ assemblies),
the project files under src/ (direct references and package metadata) and the PublicAPI snapshot
files. Nothing is inferred from a previous run; commit or paste the table with the version it
describes.
"""
from __future__ import annotations

import argparse
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path


def project_files(root: Path) -> list[Path]:
    return sorted((root / "src").glob("*/*.csproj"))


def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def parse_csproj(path: Path) -> dict:
    root = ET.parse(path).getroot()
    project_refs = [
        Path(ref.attrib["Include"]).stem
        for ref in root.iter()
        if local_name(ref.tag) == "ProjectReference" and "Include" in ref.attrib
    ]
    package_refs = [
        (ref.attrib.get("Include", ""), ref.attrib.get("Version", ""))
        for ref in root.iter()
        if local_name(ref.tag) == "PackageReference" and "Include" in ref.attrib
    ]
    return {"name": path.stem, "project_refs": project_refs, "package_refs": package_refs}


def target_frameworks(root: Path) -> list[str]:
    props = root / "src" / "Directory.Build.props"
    tree = ET.parse(props)
    for node in tree.getroot().iter():
        if local_name(node.tag) == "TargetFrameworks" and node.text:
            return node.text.split(";")
    return []


def api_counts(project_dir: Path) -> tuple[int, int]:
    entries: set[str] = set()
    for name in ("PublicAPI.Shipped.txt", "PublicAPI.Unshipped.txt"):
        path = project_dir / name
        if not path.exists():
            continue
        for line in path.read_text(encoding="utf-8").splitlines():
            line = line.strip()
            if not line or line.startswith("#"):
                continue
            entries.add(line)
    types = [
        line
        for line in entries
        if "(" not in line and " -> " not in line and line.startswith("SharpCorePDF.")
    ]
    return len(types), len(entries)


def inspect_nupkg(path: Path) -> dict:
    with zipfile.ZipFile(path) as archive:
        nuspec = next(name for name in archive.namelist() if name.endswith(".nuspec"))
        xml = ET.fromstring(archive.read(nuspec))
        ns = {"n": xml.tag.split("}")[0].strip("{")} if "}" in xml.tag else {}
        def findall(element, tag):
            if ns:
                return element.findall(f"n:{tag}", ns)
            return element.findall(tag)
        metadata = xml.find("n:metadata", ns) if ns else xml.find("metadata")
        groups = []
        dep_node = metadata.find("n:dependencies", ns) if ns else metadata.find("dependencies")
        if dep_node is not None:
            group_nodes = findall(dep_node, "group")
            if not group_nodes:
                group_nodes = [dep_node]
            for group in group_nodes:
                tfm = group.attrib.get("targetFramework", "any")
                deps = []
                for dep in findall(group, "dependency"):
                    deps.append(f"{dep.attrib.get('id')} {dep.attrib.get('version')}")
                groups.append((tfm, deps))
        libs: dict[str, int] = {}
        for info in archive.infolist():
            if info.filename.startswith("lib/") and info.filename.endswith(".dll"):
                tfm = info.filename.split("/")[1]
                libs[tfm] = libs.get(tfm, 0) + info.file_size
        return {"size": path.stat().st_size, "dependencies": groups, "libs": libs}


def package_id(path: Path) -> str:
    with zipfile.ZipFile(path) as archive:
        nuspec = next(name for name in archive.namelist() if name.endswith(".nuspec"))
        xml = ET.fromstring(archive.read(nuspec))
        ns = {"n": xml.tag.split("}")[0].strip("{")} if "}" in xml.tag else {}
        metadata = xml.find("n:metadata", ns) if ns else xml.find("metadata")
        node = metadata.find("n:id", ns) if ns else metadata.find("id")
        return node.text.strip() if node is not None and node.text else path.name


def render_markdown(rows: list[dict], frameworks: list[str], packages_dir: Path) -> str:
    lines = [
        f"Packages: {len(rows)}; target frameworks: {', '.join(frameworks)}; measured from `{packages_dir.name}`.",
        "",
        "| Package | `.nupkg` bytes | `lib` net10.0 bytes | `lib` net11.0 bytes | NuGet dependencies (net10.0) | NuGet dependencies (net11.0) | Project dependencies | Public types | API snapshot entries |",
        "| --- | ---: | ---: | ---: | --- | --- | --- | ---: | ---: |",
    ]
    for row in rows:
        deps = dict(row["nuspec"]["dependencies"])
        net10 = deps.get("net10.0", deps.get(".NETStandard2.0", []))
        net11 = deps.get("net11.0", deps.get("net10.0", []))
        nuget10 = [d for d in net10 if not d.startswith("SharpCorePDF.")]
        nuget11 = [d for d in net11 if not d.startswith("SharpCorePDF.")]
        libs = row["nuspec"]["libs"]
        lines.append(
            "| {name} | {size:,} | {net10:,} | {net11:,} | {deps10} | {deps11} | {proj} | {types} | {entries} |".format(
                name=row["name"],
                size=row["nuspec"]["size"],
                net10=libs.get("net10.0", 0),
                net11=libs.get("net11.0", 0),
                deps10=", ".join(nuget10) if nuget10 else "none",
                deps11=", ".join(nuget11) if nuget11 else "none",
                proj=", ".join(row["project_refs"]) if row["project_refs"] else "none",
                types=row["types"],
                entries=row["entries"],
            )
        )
    total_size = sum(row["nuspec"]["size"] for row in rows)
    total_types = sum(row["types"] for row in rows)
    total_entries = sum(row["entries"] for row in rows)
    unique_nuget = sorted(
        {
            d.split(" ")[0]
            for row in rows
            for tfm, deps in row["nuspec"]["dependencies"]
            if tfm == "net10.0"
            for d in deps
            if not d.startswith("SharpCorePDF.")
        }
    )
    lines.extend(
        [
            "",
            f"Totals: {total_size:,} bytes of `.nupkg` across {len(rows)} packages; "
            f"{len(unique_nuget)} distinct NuGet dependency id(s) on net10.0 "
            f"({', '.join(unique_nuget) if unique_nuget else 'none'}); "
            f"{total_types:,} public types; {total_entries:,} public API snapshot entries.",
        ]
    )
    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", default=None, help="repository root (default: inferred from this script)")
    parser.add_argument(
        "--packages",
        default=None,
        help="directory containing the packed .nupkg files (default: <root>/artifacts/packages)",
    )
    parser.add_argument("--markdown", action="store_true", help="print the markdown table used in docs/footprint.md")
    args = parser.parse_args()

    root = Path(args.root).resolve() if args.root else Path(__file__).resolve().parents[2]
    packages_dir = Path(args.packages).resolve() if args.packages else root / "artifacts" / "packages"
    nupkgs = {package_id(path): path for path in sorted(packages_dir.glob("*.nupkg"))}
    if not nupkgs:
        print(
            f"error: no .nupkg files in {packages_dir}; run `dotnet pack .\\SharpCorePDF.slnx -c Release -o .\\artifacts\\packages` first",
            file=sys.stderr,
        )
        return 1

    rows = []
    missing = []
    for csproj in project_files(root):
        project = parse_csproj(csproj)
        name = project["name"]
        nupkg = nupkgs.get(name)
        if nupkg is None:
            missing.append(name)
            continue
        types, entries = api_counts(csproj.parent)
        rows.append(
            {
                **project,
                "types": types,
                "entries": entries,
                "nuspec": inspect_nupkg(nupkg),
            }
        )

    if missing:
        print(f"error: missing packages: {', '.join(missing)}", file=sys.stderr)
        return 1

    frameworks = target_frameworks(root)
    if args.markdown:
        print(render_markdown(rows, frameworks, packages_dir))
    else:
        for row in rows:
            deps = "; ".join(f"{tfm}: {', '.join(d) if d else 'none'}" for tfm, d in row["nuspec"]["dependencies"])
            libs = ", ".join(f"{tfm}={size:,}" for tfm, size in sorted(row["nuspec"]["libs"].items()))
            print(
                f"{row['name']}: nupkg={row['nuspec']['size']:,} B, lib=[{libs}], "
                f"deps=[{deps}], project_refs=[{', '.join(row['project_refs']) or 'none'}], "
                f"public_types={row['types']}, api_entries={row['entries']}"
            )
        print(f"target frameworks: {', '.join(frameworks)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
