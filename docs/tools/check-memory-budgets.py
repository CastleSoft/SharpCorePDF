#!/usr/bin/env python3
"""Checks the epic #71 memory-budget scenarios against the agreed allocation and live-heap ceilings.

The scenarios are produced by:

    dotnet run -c Release --project ./tools/SharpCorePDF.Measure -- --memory-budgets --json artifacts/perf/streaming-memory.json

This gate is allocation-first: every scenario must stay within its handler-allocation ceiling, its
live-after-GC ceiling, deterministic output (a captured render and the measured counting+hash render
must agree), and the in-process validation status (readable document, expected page count, expected text
and image/outline/link counts). Wall time is recorded as evidence and is not gated on shared runners.

The ceilings come from ADR-0013 and docs/measurements.md sections 14, 17, 18, 19 and 22. Changing a
ceiling is a deliberate, reviewed change that updates this table, ADR-0013, docs/measurements.md and the
matching regression tests together. `--budget-factor` lowers every byte ceiling for the controlled
regression test of the gate itself.
"""

from __future__ import annotations

import argparse
import json
import math
import re
import sys
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path

KIB = 1024
MIB = 1024 * 1024
SHA256_RE = re.compile(r"^[0-9A-Fa-f]{64}$")
ENVIRONMENT_KEYS = (
    "framework",
    "runtimeVersion",
    "osDescription",
    "osArchitecture",
    "processorCount",
    "serverGarbageCollection",
    "gcLatencyMode",
    "configuration",
    "packageVersion",
    "recordedUtc",
)


@dataclass(frozen=True)
class Budget:
    pages: int
    allocated: int
    live: int
    min_output: int
    max_delta: int | None = None
    compared_to: str | None = None


BUDGETS: dict[str, Budget] = {
    "text-streaming-none": Budget(1_000, 2 * MIB, 16 * MIB, 11_000_000),
    "text-streaming-flate": Budget(1_000, 2 * MIB, 16 * MIB, 700_000),
    "report-streaming-text-flate-1000": Budget(1_000, 1536 * KIB, 24 * MIB, 740_000),
    "report-streaming-text-flate-2000": Budget(2_000, 2560 * KIB, 32 * MIB, 1_480_000),
    "navigation-none": Budget(1_000, 1_536_000, 48 * MIB, 11_270_000, max_delta=512 * KIB),
    "navigation-flate": Budget(1_000, 1_536_000, 48 * MIB, 955_000, max_delta=512 * KIB),
    "composition-report-1000": Budget(1_001, 2 * MIB, 24 * MIB, 750_000),
    "visual-table-100": Budget(100, 100 * KIB * 100, 32 * MIB, 290_000),
    "visual-table-1000": Budget(1_000, 100 * KIB * 1_000, 64 * MIB, 2_900_000),
    "visual-table-2000": Budget(2_000, 100 * KIB * 2_000, 96 * MIB, 5_800_000),
    "rich-flow-1000": Budget(1_000, 10 * MIB, 32 * MIB, 1_410_000),
    "rich-flow-2000": Budget(2_000, 20 * MIB, 48 * MIB, 2_830_000),
    "in-memory-statement-none-1000": Budget(1_000, 40 * MIB, 64 * MIB, 11_000_000, compared_to="text-streaming-none"),
    "in-memory-statement-flate-1000": Budget(1_000, 24 * MIB, 64 * MIB, 700_000, compared_to="text-streaming-flate"),
    "in-memory-report-layout-1000": Budget(1_000, 48 * MIB, 64 * MIB, 5_650_000, compared_to="report-streaming-text-flate-1000"),
    "in-memory-saveasync-1000": Budget(1_000, 16 * MIB, 64 * MIB, 11_000_000, compared_to="text-streaming-none"),
}


def _is_int(value: object) -> bool:
    return isinstance(value, int) and not isinstance(value, bool)


def _number(value: object) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def _validate_environment(environment: object, prefix: str, failures: list[str]) -> None:
    if not isinstance(environment, dict):
        failures.append(f"{prefix}: environment is missing or not an object")
        return

    for key in ENVIRONMENT_KEYS:
        if key not in environment:
            failures.append(f"{prefix}: environment lacks '{key}'")

    if not isinstance(environment.get("packageVersion"), str) or not environment.get("packageVersion"):
        failures.append(f"{prefix}: packageVersion is missing")

    if not isinstance(environment.get("serverGarbageCollection"), bool):
        failures.append(f"{prefix}: serverGarbageCollection is missing")

    recorded = environment.get("recordedUtc")
    if not isinstance(recorded, str):
        failures.append(f"{prefix}: recordedUtc is missing")
    else:
        try:
            datetime.fromisoformat(recorded.replace("Z", "+00:00"))
        except ValueError:
            failures.append(f"{prefix}: recordedUtc is not an ISO-8601 timestamp")


def check(document: object, factor: float) -> int:
    """Prints the gate result for one JSON document and returns the exit code."""
    failures: list[str] = []
    failure_count = 0

    if not isinstance(document, dict):
        print("FAIL: the report is not a JSON object")
        return 1

    if document.get("schema") != 1:
        failures.append("document schema is not 1")

    environment = document.get("environment")
    _validate_environment(environment, "document", failures)

    raw_scenarios = document.get("scenarios")
    if not isinstance(raw_scenarios, list):
        failures.append("scenarios is missing or not a list")
        raw_scenarios = []

    by_id: dict[str, dict] = {}
    for index, scenario in enumerate(raw_scenarios):
        if not isinstance(scenario, dict):
            failures.append(f"scenario #{index} is not an object")
            continue

        scenario_id = scenario.get("id")
        if not isinstance(scenario_id, str) or not scenario_id:
            failures.append(f"scenario #{index} has no id")
            continue

        if scenario_id in by_id:
            failures.append(f"{scenario_id}: duplicate scenario id")
            continue

        by_id[scenario_id] = scenario

        if scenario_id not in BUDGETS:
            print(f"NOTE {scenario_id}: not in the gate table; recorded but not gated")

    for scenario_id, budget in BUDGETS.items():
        scenario = by_id.get(scenario_id)
        if scenario is None:
            failures.append(f"{scenario_id}: missing from the report")
            continue

        scenario_failures: list[str] = []

        for field in (
            "label",
            "workload",
            "compression",
            "validation",
            "sha256",
            "environment",
            "deterministic",
            "validated",
            "pages",
            "allocatedBytes",
            "wallMs",
            "outputBytes",
            "liveAfterGcBytes",
        ):
            if field not in scenario:
                scenario_failures.append(f"missing field '{field}'")

        if scenario.get("environment") != environment:
            scenario_failures.append("scenario environment does not match the document environment")
        else:
            _validate_environment(scenario.get("environment"), scenario_id, scenario_failures)

        if scenario.get("pages") != budget.pages:
            scenario_failures.append(f"pages {scenario.get('pages')} != {budget.pages}")

        allocated = scenario.get("allocatedBytes")
        if not _is_int(allocated) or allocated < 0:
            scenario_failures.append("allocatedBytes is missing or negative")
        elif allocated > budget.allocated * factor:
            scenario_failures.append(
                f"allocated {allocated} B > ceiling {int(budget.allocated * factor)} B"
            )

        live = scenario.get("liveAfterGcBytes")
        if not _is_int(live) or live < 0:
            scenario_failures.append("liveAfterGcBytes is missing or negative")
        elif live > budget.live * factor:
            scenario_failures.append(
                f"live after GC {live} B > ceiling {int(budget.live * factor)} B"
            )

        output = scenario.get("outputBytes")
        if not _is_int(output) or output < budget.min_output:
            scenario_failures.append(
                f"output {output} B < minimum {budget.min_output} B (workload shrank)"
            )

        wall = scenario.get("wallMs")
        if not _number(wall) or wall < 0:
            scenario_failures.append("wallMs is missing or negative")

        if scenario.get("deterministic") is not True:
            scenario_failures.append("deterministic is not true")

        if scenario.get("validated") is not True:
            scenario_failures.append(
                f"validated is not true ({scenario.get('validation', 'no detail')})"
            )

        sha = scenario.get("sha256")
        if not isinstance(sha, str) or SHA256_RE.fullmatch(sha) is None:
            scenario_failures.append("sha256 is missing or malformed")

        if budget.max_delta is not None:
            baseline = scenario.get("baselineAllocatedBytes")
            delta = scenario.get("deltaBytes")
            if not _is_int(baseline) or baseline < 0:
                scenario_failures.append("baselineAllocatedBytes is missing or negative")
            if not _is_int(delta) or delta < 0:
                scenario_failures.append("deltaBytes is missing or negative")
            elif _is_int(allocated) and _is_int(baseline) and delta != allocated - baseline:
                scenario_failures.append("deltaBytes does not equal allocatedBytes - baselineAllocatedBytes")
            if _is_int(delta) and delta > budget.max_delta * factor:
                scenario_failures.append(
                    f"navigation delta {delta} B > ceiling {int(budget.max_delta * factor)} B"
                )

        if budget.compared_to is not None:
            compared = scenario.get("comparedTo")
            ratio = scenario.get("ratioToStreaming")
            if compared != budget.compared_to:
                scenario_failures.append(
                    f"comparedTo is {compared!r}, expected {budget.compared_to!r}"
                )
            if not _number(ratio) or ratio < 1.0:
                scenario_failures.append("ratioToStreaming is missing or below 1.0")

        failure_count += len(scenario_failures)

        if scenario_failures:
            print(f"FAIL {scenario_id}")
            for failure in scenario_failures:
                print(f"  - {failure}")
        else:
            print(
                f"PASS {scenario_id}: allocated {allocated:,} B <= {int(budget.allocated * factor):,} B; "
                f"live {live:,} B <= {int(budget.live * factor):,} B; output {output:,} B; "
                f"deterministic, validated"
            )

    for failure in failures:
        print(f"FAIL {failure}")

    failure_count += len(failures)
    print(
        "memory budget: every gate holds"
        if failure_count == 0
        else f"memory budget: {failure_count} gate(s) failed"
    )

    return 0 if failure_count == 0 else 1


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="Checks the epic #71 memory-budget scenarios.")
    parser.add_argument("report", type=Path, help="the JSON written by --memory-budgets --json")
    parser.add_argument(
        "--budget-factor",
        type=float,
        default=1.0,
        help="scale every byte ceiling (default 1.0; use 0.5 to prove a regression fails the gate)",
    )
    args = parser.parse_args(argv)

    if not math.isfinite(args.budget_factor) or args.budget_factor <= 0:
        print("FAIL: --budget-factor must be positive and finite")
        return 1

    try:
        document = json.loads(args.report.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        print(f"FAIL: cannot read {args.report}: {error}")
        return 1

    return check(document, args.budget_factor)


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
