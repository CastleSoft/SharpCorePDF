#!/usr/bin/env python3
"""Compare two SharpCorePDF.Measure outputs and fail on a merge regression.

`SharpCorePDF.Measure --json <path>` writes the default merge table as JSON; without `--json` the same
rows are printed as text, and this script reads either form. Take a baseline before a change and the
same table after it, on the same machine:

    dotnet run -c Release --project ./tools/SharpCorePDF.Measure -- --json artifacts/before.json
    # make the change
    dotnet run -c Release --project ./tools/SharpCorePDF.Measure -- --json artifacts/after.json
    python docs/tools/compare-measurements.py artifacts/before.json artifacts/after.json

What fails, and why:

* `outputBytes` must be identical. Output size is a deterministic fingerprint of the merge, so a change
  is a behaviour change, not noise, and is reported whatever its sign.
* `allocatedRatio` (allocated bytes per input byte) must not grow by more than `--max-regression`
  percent (default 10). Allocation is the quantity the NFR 7.1 budget is stated in and is stable across
  runs.
* `throughputMBs` is wall-clock and depends on the machine and its load. It is always reported; with
  `--strict-wall` a drop larger than `--max-regression` percent fails too. Leave that off on a busy
  workstation and read it as information.

The two runs must come from one machine: a committed baseline would compare machines, not code, which
is why this script takes two files and commits neither.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

ROW = re.compile(
    r"(?P<label>.+?)\s+:\s+(?P<kb>[\d,]+)\s+KB/merge\s+"
    r"(?P<ms>[\d.,]+)\s+ms/merge\s+"
    r"(?P<ratio>[\d.,]+)x input\s+"
    r"(?P<mbps>[\d.,]+)\s+MB/s\s+"
    r"live after GC\s+(?P<live>[\d.,]+)\s+MB\s+"
    r"output\s+(?P<output>[\d,]+)\s+B\s*$"
)


def number(text: str) -> float:
    """Reads an N-formatted number (invariant separators) back into a float."""
    return float(text.replace(",", ""))


def parse_text(path: Path) -> list[dict]:
    """Reads the rows out of a captured console run."""
    rows = []
    for line in path.read_text(encoding="utf-8").splitlines():
        match = ROW.search(line)
        if match is None:
            continue
        rows.append(
            {
                "label": match["label"].strip(),
                "allocatedRatio": number(match["ratio"]),
                "elapsedMs": number(match["ms"]),
                "throughputMBs": number(match["mbps"]),
                "retainedBytes": number(match["live"]) * 1024 * 1024,
                "outputBytes": int(match["output"].replace(",", "")),
                "allocatedBytes": int(match["kb"].replace(",", "")) * 1024,
                "inputBytes": None,
            }
        )
    return rows


def parse_json(path: Path) -> list[dict]:
    """Reads the rows out of a --json file."""
    document = json.loads(path.read_text(encoding="utf-8"))
    return list(document.get("rows", []))


def load(path: Path) -> list[dict]:
    """Reads either form, deciding on the first non-space character."""
    head = path.read_text(encoding="utf-8").lstrip()[:1]
    return parse_json(path) if head == "{" else parse_text(path)


def percent(baseline: float, current: float) -> float:
    """The change from baseline to current, as a percentage of the baseline."""
    if baseline == 0:
        return 0.0 if current == 0 else 100.0
    return (current - baseline) / baseline * 100.0


def compare(
    baseline_rows: list[dict],
    current_rows: list[dict],
    max_regression: float,
    strict_wall: bool,
    allow_missing: bool,
) -> tuple[list[str], list[tuple[str, str, str, str]]]:
    """Reports every row and returns the failures and the printable cells."""
    baseline = {row["label"]: row for row in baseline_rows}
    current = {row["label"]: row for row in current_rows}
    failures: list[str] = []
    cells: list[tuple[str, str, str, str]] = []

    for label, before in baseline.items():
        after = current.get(label)
        if after is None:
            if allow_missing:
                cells.append((label, "row", "present", "missing (allowed)"))
            else:
                failures.append(f"missing row: {label}")
                cells.append((label, "row", "present", "missing  FAIL"))
            continue

        before_output, after_output = before.get("outputBytes"), after.get("outputBytes")
        if before_output is not None and after_output is not None:
            if before_output == after_output:
                cells.append((label, "outputBytes", f"{before_output:,}", "unchanged"))
            else:
                failures.append(f"output changed for {label}: {before_output:,} -> {after_output:,} bytes")
                cells.append((label, "outputBytes", f"{before_output:,}", f"{after_output:,}  FAIL"))

        ratio_before, ratio_after = before.get("allocatedRatio"), after.get("allocatedRatio")
        if ratio_before and ratio_after is not None:
            change = percent(ratio_before, ratio_after)
            failed = change > max_regression
            if failed:
                failures.append(
                    f"allocations grew for {label}: {ratio_before:.3f}x -> {ratio_after:.3f}x ({change:+.1f}%)"
                )
            cells.append(
                (
                    label,
                    "allocatedRatio",
                    f"{ratio_before:.3f}x",
                    f"{ratio_after:.3f}x ({change:+.1f}%){'  FAIL' if failed else ''}",
                )
            )

        speed_before, speed_after = before.get("throughputMBs"), after.get("throughputMBs")
        if speed_before and speed_after is not None:
            change = percent(speed_before, speed_after)
            failed = strict_wall and change < -max_regression
            if failed:
                failures.append(
                    f"throughput fell for {label}: {speed_before:.1f} -> {speed_after:.1f} MB/s ({change:+.1f}%)"
                )
            note = "  FAIL" if failed else ("  (wall-clock)" if change < -max_regression else "")
            cells.append((label, "throughputMBs", f"{speed_before:.1f}", f"{speed_after:.1f} ({change:+.1f}%){note}"))

    for label in current:
        if label not in baseline:
            cells.append((label, "row", "-", "new row"))

    return failures, cells


def main(argv: list[str]) -> int:
    """Runs the comparison and returns the process exit code."""
    parser = argparse.ArgumentParser(description="Fail when a merge measurement regresses.")
    parser.add_argument("baseline", type=Path)
    parser.add_argument("current", type=Path)
    parser.add_argument("--max-regression", type=float, default=10.0, metavar="PERCENT")
    parser.add_argument("--strict-wall", action="store_true")
    parser.add_argument("--allow-missing", action="store_true")
    args = parser.parse_args(argv)

    baseline_rows = load(args.baseline)
    current_rows = load(args.current)
    if not baseline_rows:
        print(f"no merge rows in {args.baseline}", file=sys.stderr)
        return 2
    if not current_rows:
        print(f"no merge rows in {args.current}", file=sys.stderr)
        return 2

    failures, cells = compare(baseline_rows, current_rows, args.max_regression, args.strict_wall, args.allow_missing)

    label_width = max(len(cell[0]) for cell in cells)
    metric_width = max(len(cell[1]) for cell in cells)
    before_width = max(len(cell[2]) for cell in cells)

    print(f"{'row'.ljust(label_width)}  {'metric'.ljust(metric_width)}  {'before'.rjust(before_width)}  after")
    for label, metric, before, after in cells:
        print(f"{label.ljust(label_width)}  {metric.ljust(metric_width)}  {before.rjust(before_width)}  {after}")

    if failures:
        print(f"\n{len(failures)} regression(s):", file=sys.stderr)
        for failure in failures:
            print(f"  - {failure}", file=sys.stderr)
        return 1

    print("\nno regressions")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
