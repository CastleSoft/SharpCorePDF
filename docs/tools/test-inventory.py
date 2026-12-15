#!/usr/bin/env python3
"""Inventory the test tree: what it covers and where it repeats itself.

Run it from the repository root:

    python docs/tools/test-inventory.py

It reads tests/SharpCorePDF.Tests/**/*.cs and prints the files and test methods, the partial-class
families, the method names that appear in more than one file, and the candidates a pruning pass would
look at: a repeated [InlineData] within one theory, two tests with the same body, and a test with no
assertion. docs/test-inventory.md records what one run found and what was decided.
"""
from __future__ import annotations

import re
from collections import Counter, defaultdict
from pathlib import Path

ROOT = Path("tests/SharpCorePDF.Tests")
FACT = re.compile(r"\[Fact(?:\([^)]*\))?\]")
THEORY = re.compile(r"\[Theory(?:\([^)]*\))?\]")
TOKEN = re.compile(
    r"\[(Fact|Theory)(?:\([^)]*\))?\]"  # a test attribute
    r"|\[InlineData\((.*)\)\]"  # or one of its cases (the argument may hold a ']')
    r"|(?:Task|void)\s+(\w+)\s*\("  # or the method declaration that closes the block
)


def body_after(text: str, position: int) -> str:
    """Return the body that follows a method signature, block or expression bodied."""
    # `position` is just past the opening parenthesis of the parameter list; skip to its close so that a
    # brace or a semicolon inside a default value cannot be mistaken for the body.
    depth = 1
    index = position

    while index < len(text) and depth > 0:
        if text[index] == "(":
            depth += 1
        elif text[index] == ")":
            depth -= 1
        index += 1

    while index < len(text) and text[index] in " \t\r\n":
        index += 1

    if text.startswith("=>", index):
        semicolon = text.find(";", index)
        return text[index:] if semicolon < 0 else text[index : semicolon + 1]

    brace = text.find("{", index)

    if brace < 0:
        return ""

    depth = 0
    for cursor in range(brace, len(text)):
        if text[cursor] == "{":
            depth += 1
        elif text[cursor] == "}":
            depth -= 1
            if depth == 0:
                return text[brace : cursor + 1]

    return text[brace:]


def methods(text: str) -> list[tuple[str, list[str], str]]:
    """Return (name, inline cases, body) for every test method in a file."""
    found: list[tuple[str, list[str], str]] = []
    current: list[str] | None = None

    for token in TOKEN.finditer(text):
        if token.group(1) is not None:
            current = []
        elif token.group(2) is not None:
            if current is not None:
                current.append(token.group(2).strip())
        else:
            name = token.group(3)
            if current is not None:
                found.append((name, current, body_after(text, token.end())))
                current = None

    return found


def family(label: str) -> str:
    """The partial-class family a file belongs to, from its name before the first dot."""
    name = label.rsplit("/", 1)[-1]
    return name.split(".", 1)[0].removesuffix("Tests")


def main() -> int:
    """Prints the inventory and the duplication candidates."""
    files = sorted(
        path
        for path in ROOT.rglob("*.cs")
        if "/bin/" not in path.as_posix() and "/obj/" not in path.as_posix()
    )

    rows: list[tuple[str, int, int, int]] = []
    names: dict[str, list[str]] = defaultdict(list)
    families: Counter[str] = Counter()
    repeated_cases: list[tuple[str, str, int]] = []
    bodies: dict[str, list[str]] = defaultdict(list)
    unasserted: list[str] = []
    facts = 0
    theories = 0

    for path in files:
        text = path.read_text(encoding="utf-8")
        label = path.relative_to(ROOT).as_posix()
        found = methods(text)
        facts += len(FACT.findall(text))
        theories += len(THEORY.findall(text))

        for name, cases, body in found:
            names[name].append(label)
            families[family(label)] += 1
            for case, count in Counter(cases).items():
                if count > 1:
                    repeated_cases.append((label, case, count))
            normalized = re.sub(r"\s+", "", body)
            if normalized:
                bodies[normalized].append(f"{name}@{label}")
            if "Assert" not in body:
                unasserted.append(f"{name}@{label}")

        rows.append((label, len(text.splitlines()), len(found), sum(len(c) for _, c, _ in found)))

    rows.sort(key=lambda row: (-row[2], row[0]))

    print("=== summary ===")
    print(
        f"files={len(rows)} methods={sum(r[2] for r in rows)} facts={facts} theories={theories} "
        f"inline={sum(r[3] for r in rows)}"
    )
    print()
    print("=== families (>= 5 test methods) ===")
    for name, count in families.most_common():
        if count >= 5:
            print(f"{name}|{count}")
    print()
    print("=== files ===")
    for label, lines, tests, cases in rows:
        print(f"{label}|{lines}|{tests}|{cases}")
    print()
    print("=== same method name in more than one file ===")
    for name, owners in sorted(names.items()):
        unique = sorted(set(owners))
        if len(unique) > 1:
            print(f"{name}|{','.join(unique)}")
    print()
    print("=== repeated InlineData within one method ===")
    for label, case, count in repeated_cases:
        print(f"{label}|x{count}|{case}")
    print()
    print("=== two tests with the same body ===")
    for owner in sorted(bodies.values()):
        if len(owner) > 1:
            print("|".join(owner))
    print()
    print("=== tests without an assertion ===")
    for owner in sorted(unasserted):
        print(owner)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
