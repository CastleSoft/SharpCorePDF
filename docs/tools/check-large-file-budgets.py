#!/usr/bin/env python3
"""Checks the lazily-read large-file allocation budgets against a competitive large-files.json run.

The budgets come from issues #73/#75: opening/inspecting a 500/560 MiB seekable PDF through the lazy path
allocates at most 150 KiB, and extracting text from one selected page allocates at most 250 KiB. These are
allocation gates, not wall-time gates, so they do not depend on how busy the host is. They are the same
budgets `PdfSeekBasedReaderTests.Budgets.cs` enforces against the in-memory padded fixtures; this script
checks the Release harness output and the sentinel/size metadata that the test-level gate cannot see.

Run it on a completed competitive report:

    python3 docs/tools/check-large-file-budgets.py artifacts/large-files/large-files.json \
        --require-size 100 --require-size 500 --require-size 560

For the recorded two-process run (separate `--engine SharpCorePDF` and `--engine OpenNetPDF` outputs),
pass the OpenNetPDF report with `--opennet-report artifacts/large-files/opennet/large-files.json --require-opennet`.

The scheduled workflow runs the cheaper 100 MiB row in one process with both engines; pass each size
that is present and required.
`--self-test` exercises the gate logic against synthetic reports, including one intentional allocation
regression in a lazily-read row, without needing a benchmark run.
"""

from __future__ import annotations

import argparse
import contextlib
import copy
import io
import json
import sys
from pathlib import Path

INSPECT_BUDGET_BYTES = 150 * 1024
TEXT_BUDGET_BYTES = 250 * 1024

# scenario -> (operation, mode, budget kind, expected work marker)
LAZY_SCENARIOS = {
    "sharp-lazy-inspect": ("inspect", "lazy", "inspect", "pages=2"),
    "sharp-auto-inspect": ("inspect", "auto", "inspect", "pages=2"),
    "sharp-lazy-text-page-1": ("text-page-1", "lazy", "text", "sentinel=present"),
    "sharp-lazy-text-last-page": ("text-last-page", "lazy", "text", "sentinel=present"),
}

# scenario -> (operation, mode, expected work marker) for OpenNetPDF raised-limit rows.
OPENNET_RAISED_SCENARIOS = {
    "opennet-preview-inspect": ("inspect", "preview", "pages=2"),
    "opennet-lazy-inspect": ("inspect", "lazy", "pages=2"),
    "opennet-full-inspect": ("inspect", "full", "pages=2"),
    "opennet-full-text-page-1": ("text-page-1", "full", "sentinel=present"),
    "opennet-full-text-last-page": ("text-last-page", "full", "sentinel=present"),
    "opennet-lazy-text-page-1": ("text-page-1", "lazy", "sentinel=present"),
    "opennet-lazy-text-last-page": ("text-last-page", "lazy", "sentinel=present"),
}


def check_report(
    report: dict,
    require_sizes: list[int],
    require_opennet: bool,
    inspect_budget: int,
    text_budget: int,
) -> tuple[list[str], int]:
    """Returns (printed lines, failure count)."""
    lines: list[str] = []
    failures = 0
    rows = list(report.get("rows", []))
    fixtures = {int(fixture["sizeMiB"]) for fixture in report.get("fixtures", [])}

    pins = {
        pin.get("subject"): pin.get("informationalVersion", "")
        for pin in report.get("pinnedSubjects", [])
    }
    sharp_pin = pins.get("SharpCorePDF", "")
    if not sharp_pin:
        failures += 1
        lines.append("FAIL metadata: the report has no pinned SharpCorePDF version")
    else:
        lines.append(f"PASS metadata: SharpCorePDF {sharp_pin}")
    if require_opennet:
        opennet_pin = pins.get("OpenNetPDF", "")
        if not opennet_pin:
            failures += 1
            lines.append("FAIL metadata: the report has no pinned OpenNetPDF version")
        else:
            lines.append(f"PASS metadata: OpenNetPDF {opennet_pin}")

    environment = report.get("environment", {})
    for key in ("runtime", "operatingSystem", "operatingSystemArchitecture", "processArchitecture"):
        if not environment.get(key):
            failures += 1
            lines.append(f"FAIL metadata: the report has no environment.{key}")

    if not require_sizes:
        failures += 1
        lines.append("FAIL fixtures: no required size was requested, so nothing was checked")
        return lines, failures

    for size in require_sizes:
        if size not in fixtures:
            failures += 1
            lines.append(f"FAIL fixtures: no {size} MiB fixture in the report")
            continue

        fixture_rows = [row for row in rows if row.get("fixtureMiB") == size]
        for scenario, (operation, mode, kind, marker) in LAZY_SCENARIOS.items():
            matches = [row for row in fixture_rows if row.get("scenario") == scenario]
            if not matches:
                failures += 1
                lines.append(f"FAIL {size} MiB: missing scenario {scenario}")
                continue

            row = matches[0]
            budget = inspect_budget if kind == "inspect" else text_budget
            allocated = row.get("medianAllocatedBytes", -1)
            status = row.get("status")
            work = row.get("work", "")
            record_ok = (
                row.get("engine") == "SharpCorePDF"
                and row.get("operation") == operation
                and row.get("mode") == mode
                and status == "Completed"
                and marker in work
            )
            held = record_ok and isinstance(allocated, int) and 0 <= allocated <= budget
            failures += 0 if held else 1
            lines.append(
                f"{'PASS' if held else 'FAIL'} {size} MiB {scenario}: {allocated:,} B "
                f"(budget {budget:,} B), status={status}, work={work}"
            )

        if require_opennet:
            for scenario, (operation, mode, marker) in OPENNET_RAISED_SCENARIOS.items():
                matches = [row for row in fixture_rows if row.get("scenario") == scenario]
                if not matches:
                    failures += 1
                    lines.append(f"FAIL {size} MiB: missing OpenNetPDF scenario {scenario}")
                    continue

                row = matches[0]
                ok = (
                    row.get("engine") == "OpenNetPDF"
                    and row.get("operation") == operation
                    and row.get("mode") == mode
                    and row.get("limitProfile") == "raised"
                    and row.get("status") == "Completed"
                    and marker in row.get("work", "")
                )
                failures += 0 if ok else 1
                lines.append(
                    f"{'PASS' if ok else 'FAIL'} {size} MiB {scenario}: status={row.get('status')}, "
                    f"work={row.get('work', '')}"
                )

            default_refusals = [
                row
                for row in fixture_rows
                if row.get("engine") == "OpenNetPDF"
                and row.get("limitProfile") == "default"
                and row.get("status") == "Refused"
            ]
            held = bool(default_refusals)
            failures += 0 if held else 1
            lines.append(
                f"{'PASS' if held else 'FAIL'} {size} MiB OpenNetPDF default rows refused: "
                f"{len(default_refusals)} refused row(s)"
            )

    errors = [row for row in rows if row.get("status") == "Error"]
    if errors:
        failures += len(errors)
        for row in errors:
            lines.append(
                f"FAIL row {row.get('scenario')} on {row.get('fixtureMiB')} MiB: "
                f"{row.get('work', '')}"
            )

    return lines, failures


def run_check(report: dict, args: argparse.Namespace) -> tuple[list[str], int]:
    return check_report(
        report,
        list(args.require_size),
        bool(args.require_opennet),
        args.inspect_budget_bytes,
        args.text_budget_bytes,
    )


def merge_reports(sharp_report: dict, opennet_report: dict) -> dict:
    """Merges per-engine reports from separate `--engine` invocations into one report view."""
    merged = dict(sharp_report)
    rows = list(sharp_report.get("rows", [])) + list(opennet_report.get("rows", []))
    merged["rows"] = rows

    pins: dict[str, dict] = {}
    for pin in list(sharp_report.get("pinnedSubjects", [])) + list(opennet_report.get("pinnedSubjects", [])):
        subject = pin.get("subject")
        if subject and subject not in pins:
            pins[subject] = pin
    merged["pinnedSubjects"] = list(pins.values())

    fixtures: dict[int, dict] = {}
    for fixture in list(sharp_report.get("fixtures", [])) + list(opennet_report.get("fixtures", [])):
        size = int(fixture.get("sizeMiB", -1))
        if size >= 0 and size not in fixtures:
            fixtures[size] = fixture
    merged["fixtures"] = list(fixtures.values())
    return merged


def sample_report(size: int = 100) -> dict:
    rows = []
    for scenario, (operation, mode, _kind, marker) in LAZY_SCENARIOS.items():
        rows.append(
            {
                "scenario": scenario,
                "engine": "SharpCorePDF",
                "engineVersion": "1.14.0+test",
                "fixtureMiB": size,
                "operation": operation,
                "mode": mode,
                "limitProfile": "explicit" if mode == "lazy" else "automatic",
                "status": "Completed",
                "medianAllocatedBytes": 80_000 if operation.startswith("text") else 22_000,
                "work": marker,
            }
        )
    for scenario, (operation, mode, marker) in OPENNET_RAISED_SCENARIOS.items():
        rows.append(
            {
                "scenario": scenario,
                "engine": "OpenNetPDF",
                "engineVersion": "0.1.0+test",
                "fixtureMiB": size,
                "operation": operation,
                "mode": mode,
                "limitProfile": "raised",
                "status": "Completed",
                "medianAllocatedBytes": 360_000,
                "work": marker,
            }
        )
    rows.append(
        {
            "scenario": "opennet-full-inspect-default",
            "engine": "OpenNetPDF",
            "engineVersion": "0.1.0+test",
            "fixtureMiB": size,
            "operation": "inspect",
            "mode": "full",
            "limitProfile": "default",
            "status": "Refused",
            "medianAllocatedBytes": 0,
            "work": "PdfException: limit",
        }
    )
    return {
        "environment": {
            "runtime": ".NET test",
            "operatingSystem": "test",
            "operatingSystemArchitecture": "Test",
            "processArchitecture": "Test",
        },
        "pinnedSubjects": [
            {"subject": "SharpCorePDF", "informationalVersion": "1.14.0+test"},
            {"subject": "OpenNetPDF", "informationalVersion": "0.1.0+test"},
        ],
        "fixtures": [{"sizeMiB": size}],
        "rows": rows,
    }


def self_test() -> int:
    """Checks that the gate passes a clean report and fails intentional regressions."""
    args = argparse.Namespace(
        require_size=[100],
        require_opennet=True,
        inspect_budget_bytes=INSPECT_BUDGET_BYTES,
        text_budget_bytes=TEXT_BUDGET_BYTES,
    )
    cases: list[tuple[str, dict, int]] = []

    clean = sample_report(100)
    cases.append(("clean report", copy.deepcopy(clean), 0))

    regressed_inspect = copy.deepcopy(clean)
    inspect_row = next(row for row in regressed_inspect["rows"] if row["scenario"] == "sharp-lazy-inspect")
    inspect_row["medianAllocatedBytes"] = INSPECT_BUDGET_BYTES + 1
    cases.append(("lazy inspect allocation regression", regressed_inspect, 1))

    regressed_text = copy.deepcopy(clean)
    text_row = next(row for row in regressed_text["rows"] if row["scenario"] == "sharp-lazy-text-page-1")
    text_row["medianAllocatedBytes"] = TEXT_BUDGET_BYTES + 1
    cases.append(("lazy selected-page text allocation regression", regressed_text, 1))

    missing_sentinel = copy.deepcopy(clean)
    sentinel_row = next(row for row in missing_sentinel["rows"] if row["scenario"] == "sharp-lazy-text-last-page")
    sentinel_row["work"] = "chars=0; blocks=0; warnings=0; sentinel=missing"
    cases.append(("missing last-page sentinel", missing_sentinel, 1))

    refused_lazy = copy.deepcopy(clean)
    lazy_row = next(row for row in refused_lazy["rows"] if row["scenario"] == "sharp-lazy-inspect")
    lazy_row["status"] = "Error"
    cases.append(("lazy row error", refused_lazy, 1))

    missing_auto = copy.deepcopy(clean)
    missing_auto["rows"] = [
        row for row in missing_auto["rows"] if row["scenario"] != "sharp-auto-inspect"
    ]
    cases.append(("missing automatic row", missing_auto, 1))

    failures = 0
    for name, report, expected_failures in cases:
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            _lines, actual = check_report(
                report,
                args.require_size,
                args.require_opennet,
                args.inspect_budget_bytes,
                args.text_budget_bytes,
            )
        ok = (actual > 0) == (expected_failures > 0)
        failures += 0 if ok else 1
        print(f"{'PASS' if ok else 'FAIL'} self-test: {name} -> {actual} failure(s)")

    missing_size_args = argparse.Namespace(
        require_size=[100, 500],
        require_opennet=False,
        inspect_budget_bytes=INSPECT_BUDGET_BYTES,
        text_budget_bytes=TEXT_BUDGET_BYTES,
    )
    _lines, actual = run_check(sample_report(100), missing_size_args)
    ok = actual > 0
    failures += 0 if ok else 1
    print(f"{'PASS' if ok else 'FAIL'} self-test: missing required fixture size -> {actual} failure(s)")

    print("self-test: every case holds" if failures == 0 else f"self-test: {failures} case(s) failed")
    return 0 if failures == 0 else 1


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(
        description="Checks the lazy large-file allocation budgets against a competitive large-files.json run."
    )
    parser.add_argument("report", nargs="?", type=Path, help="the JSON the competitive harness wrote")
    parser.add_argument(
        "--require-size",
        action="append",
        type=int,
        default=[],
        help="a fixture size in MiB that must be present (repeatable; required unless --self-test)",
    )
    parser.add_argument(
        "--require-opennet",
        action="store_true",
        help="also require the OpenNetPDF raised-limit rows and default-limit refusals",
    )
    parser.add_argument(
        "--opennet-report",
        type=Path,
        help="merge OpenNetPDF rows from a separate --engine OpenNetPDF report",
    )
    parser.add_argument("--inspect-budget-bytes", type=int, default=INSPECT_BUDGET_BYTES)
    parser.add_argument("--text-budget-bytes", type=int, default=TEXT_BUDGET_BYTES)
    parser.add_argument("--self-test", action="store_true", help="run synthetic gate checks and exit")
    args = parser.parse_args(argv)

    if args.self_test:
        return self_test()

    if args.report is None:
        parser.error("report is required unless --self-test is used")
    if not args.require_size:
        parser.error("pass at least one --require-size or --self-test")

    report = json.loads(args.report.read_text(encoding="utf-8"))
    if args.opennet_report is not None:
        opennet_report = json.loads(args.opennet_report.read_text(encoding="utf-8"))
        report = merge_reports(report, opennet_report)
    lines, failures = run_check(report, args)

    for line in lines:
        print(line)

    print(
        "large-file budgets: every gate holds"
        if failures == 0
        else f"large-file budgets: {failures} gate(s) failed"
    )
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
