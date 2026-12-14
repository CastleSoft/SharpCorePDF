#!/usr/bin/env python3
"""Independent reader check for the three XLSX exports of specs/008-xlsx-font-metrics.

openpyxl reads what the example wrote; it shares no code with ClosedXML or SharpCorePDF, so the sheet names,
typed values, number formats, header styling, tables, bounds and column widths are checked by a second
implementation. Run from the repository root after the example:

    dotnet run --project ./examples/SharpCorePDF.XlsxFontAdapter -c Release -- artifacts/xlsx
    uv run --with openpyxl python ./docs/tools/validate-xlsx.py ./artifacts/xlsx
"""
from __future__ import annotations

import argparse
import sys
from datetime import date, datetime
from pathlib import Path

import openpyxl


def main(argv: list[str]) -> int:
    """Validates the workbooks in a directory and returns the process exit code."""
    parser = argparse.ArgumentParser(description="Validate the XLSX adapter proof workbooks.")
    parser.add_argument("directory", type=Path)
    args = parser.parse_args(argv)

    failures = 0

    def check(name: str, passed: bool, detail: str = "") -> None:
        nonlocal failures
        if not passed:
            failures += 1
        print(f"{'PASS' if passed else 'FAIL'} {name}{(' — ' + detail) if detail else ''}")

    def book(name: str) -> openpyxl.Workbook:
        path = args.directory / name
        if not path.exists():
            check(f"{name} exists", False, str(path))
            return openpyxl.Workbook()
        return openpyxl.load_workbook(path)

    def header_is_styled(sheet: openpyxl.worksheet.worksheet.Worksheet, columns: int) -> bool:
        return all(
            sheet.cell(1, column).font.bold
            and sheet.cell(1, column).fill.fgColor.rgb == "FFD9E1F2"
            and sheet.cell(1, column).border.top.style == "thin"
            for column in range(1, columns + 1)
        )

    # ---- table download -------------------------------------------------------------------------------
    workbook = book("table-download.xlsx")
    check("table-download sheets", workbook.sheetnames == ["Overzicht"], str(workbook.sheetnames))
    sheet = workbook["Overzicht"]
    check("table-download table", "OverzichtTabel" in sheet.tables, str(list(sheet.tables)))
    check("table-download bounds", (sheet.max_row, sheet.max_column) == (2, 4), f"{sheet.max_row}x{sheet.max_column}")
    check(
        "table-download header",
        [sheet.cell(1, column).value for column in range(1, 5)] == ["Naam", "Aantal", "Bedrag", "Datum"],
    )
    check("table-download header style", header_is_styled(sheet, 4))
    check(
        "table-download typed values",
        sheet["A2"].value == "Café crème"
        and isinstance(sheet["B2"].value, int)
        and sheet["B2"].value == 3
        and isinstance(sheet["C2"].value, float)
        and abs(sheet["C2"].value - 1234.56) < 1e-9
        and isinstance(sheet["D2"].value, datetime)
        and sheet["D2"].value.date() == date(2026, 12, 13),
    )
    check(
        "table-download number formats",
        "€" in sheet["C2"].number_format
        and "#,##0.00" in sheet["C2"].number_format
        and sheet["D2"].number_format == "yyyy-mm-dd",
    )
    check(
        "table-download widths adjusted",
        all((sheet.column_dimensions[column].width or 0) > 8.5 for column in "ABCD"),
    )

    # ---- registration export --------------------------------------------------------------------------
    workbook = book("registration-export.xlsx")
    check("registration sheets", workbook.sheetnames == ["Inschrijvingen"], str(workbook.sheetnames))
    sheet = workbook["Inschrijvingen"]
    check("registration table", "InschrijvingenTabel" in sheet.tables, str(list(sheet.tables)))
    check("registration bounds", (sheet.max_row, sheet.max_column) == (4, 5), f"{sheet.max_row}x{sheet.max_column}")
    check(
        "registration header",
        [sheet.cell(1, column).value for column in range(1, 6)]
        == ["Naam", "E-mail", "Geboortedatum", "Bedrag", "Opmerkingen"],
    )
    check("registration header style", header_is_styled(sheet, 5))
    check(
        "registration typed values",
        sheet["A2"].value == "Café crème"
        and sheet["A4"].value == "Zoë Bakker"
        and isinstance(sheet["C2"].value, datetime)
        and sheet["C2"].value.date() == date(1990, 5, 17)
        and isinstance(sheet["D2"].value, float)
        and abs(sheet["D2"].value - 1234.56) < 1e-9
        and "€" in (sheet["E2"].value or "")
        and "Café" in (sheet["E2"].value or ""),
    )
    check(
        "registration number formats",
        "€" in sheet["D2"].number_format
        and "#,##0.00" in sheet["D2"].number_format
        and sheet["C2"].number_format == "yyyy-mm-dd",
    )
    check(
        "registration widths adjusted",
        all((sheet.column_dimensions[column].width or 0) > 8.5 for column in "ABCDE"),
    )

    # ---- demo export (above the auto-fit cap) ----------------------------------------------------------
    workbook = book("demo-export.xlsx")
    check("demo sheets", workbook.sheetnames == ["Demo"], str(workbook.sheetnames))
    sheet = workbook["Demo"]
    check("demo table", "DemoTabel" in sheet.tables, str(list(sheet.tables)))
    check("demo bounds", (sheet.max_row, sheet.max_column) == (180, 30), f"{sheet.max_row}x{sheet.max_column}")
    check("demo over the 5,000-cell cap", sheet.max_row * sheet.max_column > 5000, str(sheet.max_row * sheet.max_column))
    check("demo header style", header_is_styled(sheet, 5))
    check("demo typed values", sheet["A2"].value == 61 and sheet["C2"].value == 63)
    check(
        "demo auto-fit skipped",
        not any((dimension.width or 0) > 0 for dimension in sheet.column_dimensions.values()),
        "no explicit column widths",
    )

    if failures:
        print(f"\n{failures} check(s) failed", file=sys.stderr)
        return 1

    print("\nxlsx validation: all checks passed")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
