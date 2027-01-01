"""Golden visual checks of the styled report-table corpus with two independent renderers.

Run with:  python docs/tools/validate-report-tables.py <corpus-dir>
           (after: uv pip install -r docs/tools/validation-requirements.txt)

The corpus directory is written by `dotnet run --project tools/SharpCorePDF.Validation -- corpus <dir>`.
`report-visual-table.pdf` and `report-visual-table-streaming.pdf` must be byte-identical and carry the
same styled 5-column table: dark header fill, alternating row fills, repeated table footer, green page
footer, rounded cells, border lines, a repeated image and a rowspan/colspan pair. qpdf (pikepdf) checks
the structure and one embedded image object; PDFium (pypdfium2) and MuPDF rasterise every page and are
compared for solid differing pixels and darkness using the tolerances of render-compare.py; RGB samples
at fixed interior points prove the fills, the image and the merged span rectangles were painted, not
only written into the content stream. The sampled colours must agree between the two engines within a
small anti-aliasing tolerance.
"""

import argparse
import sys
from pathlib import Path

DIFFERENCE = 48
SOLID_PIXELS = 200
DARKNESS_SHARE = 0.20
DARKNESS_FLOOR = 1000 * 255
COLOUR_TOLERANCE = 14
DPI = 144


def render_pdfium(path: Path):
    import pypdfium2 as pdfium
    import raster

    document = pdfium.PdfDocument(str(path))
    document.init_forms()

    try:
        rgb = []

        for page in document:
            bitmap = page.render(scale=DPI / 72, may_draw_forms=True)

            try:
                rgb.append(raster.from_pdfium_rgb(bitmap))
            finally:
                bitmap.close()

        return rgb
    finally:
        document.close()


def render_mupdf(path: Path):
    import pymupdf
    import raster

    pages = []
    scale = DPI / 72

    with pymupdf.open(str(path)) as document:
        for page in document:
            pixmap = page.get_pixmap(matrix=pymupdf.Matrix(scale, scale), alpha=False)
            pages.append(raster.from_mupdf_pixmap(pixmap))

    return pages


def sample(image, x: float, y: float) -> tuple[int, int, int]:
    import numpy as np

    px = int(round(x * DPI / 72))
    py = int(round(y * DPI / 72))
    height, width = image.shape[:2]
    x0, y0 = px - 2, py - 2
    box = np.zeros((5, 5, 3), dtype=np.int32)
    xs, xe = max(0, x0), min(width, x0 + 5)
    ys, ye = max(0, y0), min(height, y0 + 5)

    if xs < xe and ys < ye:
        box[ys - y0 : ye - y0, xs - x0 : xe - x0] = image[ys:ye, xs:xe]

    mean = box.reshape(-1, 3).mean(axis=0)
    return tuple(int(round(channel)) for channel in mean)


def close(first: tuple[int, int, int], second: tuple[int, int, int], tolerance: int = COLOUR_TOLERANCE) -> bool:
    return all(abs(a - b) <= tolerance for a, b in zip(first, second))


def check_colour(name: str, actual: tuple[int, int, int], expected: tuple[int, int, int], failures: list[str]) -> None:
    if not close(actual, expected):
        failures.append(f"{name}: painted {actual}, expected about {expected}")


def compare_pages(first, second, failures: list[str]) -> None:
    import numpy as np
    import raster

    if first.shape != second.shape:
        second = raster.resize(second, first.shape[0], first.shape[1])

    a = raster.rgb_to_luma(first).astype(np.int32)
    b = raster.rgb_to_luma(second).astype(np.int32)
    solid = int(raster.erode_5(np.abs(a - b) > DIFFERENCE).sum())
    ink_a, ink_b = float((255 - a).sum()), float((255 - b).sum())
    gap = abs(ink_a - ink_b)
    share = gap / max(ink_a, ink_b, 1.0)

    if solid > SOLID_PIXELS or (share > DARKNESS_SHARE and gap > DARKNESS_FLOOR):
        failures.append(f"renderers disagree: {solid} solid pixels, darkness share {share:.1%}")


def check_file(directory: Path, failures: list[str]) -> None:
    import pikepdf
    import pypdf

    built_path = directory / "report-visual-table.pdf"
    streaming_path = directory / "report-visual-table-streaming.pdf"

    for path in (built_path, streaming_path):
        if not path.exists():
            failures.append(f"missing {path.name}")
            return

    built = built_path.read_bytes()
    streaming = streaming_path.read_bytes()

    if built != streaming:
        failures.append("report-visual-table.pdf and report-visual-table-streaming.pdf are not byte-identical")

    with pikepdf.open(built_path) as pdf:
        pages = len(pdf.pages)

        if pages != 2:
            failures.append(f"expected 2 pages, got {pages}")

        for index, page in enumerate(pdf.pages, start=1):
            box = [float(value) for value in page.MediaBox]
            if box != [0.0, 0.0, 360.0, 220.0]:
                failures.append(f"page {index} unexpected MediaBox {box}")

    reader = pypdf.PdfReader(str(built_path))
    image_refs = set()
    for page in reader.pages:
        resources = page.get("/Resources")
        xobjects = resources.get("/XObject") if resources is not None else None
        if xobjects is None:
            continue
        for name, reference in xobjects.items():
            obj = reference.get_object()
            if obj.get("/Subtype") == "/Image":
                image_refs.add(getattr(reference, "idnum", id(obj)))
    if len(image_refs) != 1:
        failures.append(f"expected one embedded image object, found {len(image_refs)}")
    page_text = [page.extract_text() or "" for page in reader.pages]
    joined = "\n".join(page_text)
    for expected in ("Styled report validation", "Statement item 01", "Statement item 12", "SPAN", "Merged note across three columns", "Total", "Grand total footer", "328.00", "Page 1 of 2", "Page 2 of 2"):
        if expected not in joined:
            failures.append(f"missing extracted text {expected!r}")

    pdfium_pages = render_pdfium(built_path)
    mupdf_pages = render_mupdf(built_path)

    if len(pdfium_pages) != 2 or len(mupdf_pages) != 2:
        failures.append("renderer page counts differ from two")
        return

    header = (30, 60, 110)
    white = (255, 255, 255)
    stripe = (242, 244, 248)
    footer = (225, 245, 225)
    span = (220, 230, 255)
    merged = (255, 245, 200)

    for index in range(2):
        compare_pages(pdfium_pages[index], mupdf_pages[index], failures)

    for engine, pages in (("PDFium", pdfium_pages), ("MuPDF", mupdf_pages)):
        first, second = pages
        check_colour(f"{engine} page 1 header fill", sample(first, 190, 35), header, failures)
        check_colour(f"{engine} page 2 header fill", sample(second, 190, 35), header, failures)
        check_colour(f"{engine} page 1 row 1 fill", sample(first, 190, 49), white, failures)
        check_colour(f"{engine} page 1 row 2 stripe", sample(first, 190, 63), stripe, failures)
        check_colour(f"{engine} page 1 row 3 fill", sample(first, 190, 77), white, failures)
        check_colour(f"{engine} page 1 row 4 stripe", sample(first, 190, 91), stripe, failures)
        check_colour(f"{engine} page 1 table footer fill", sample(first, 190, 185), footer, failures)
        check_colour(f"{engine} page 2 table footer fill", sample(second, 190, 119), footer, failures)
        check_colour(f"{engine} page 2 rowspan cell fill", sample(second, 56, 88), span, failures)
        check_colour(f"{engine} page 2 colspan cell fill", sample(second, 280, 90), merged, failures)

        logo = sample(first, 324, 49)
        if all(channel > 235 for channel in logo):
            failures.append(f"{engine} logo image cell sampled as white {logo}")

        border_pixels = []
        for dx in range(-2, 3):
            for dy in range(-2, 3):
                px = int(round(209 * DPI / 72)) + dx
                py = int(round(49 * DPI / 72)) + dy
                border_pixels.append(tuple(int(channel) for channel in first[py, px]))
        if min(min(pixel) for pixel in border_pixels) > 160:
            failures.append(f"{engine} border line at x=209 is not dark: {border_pixels}")

    for label, page_index, point in (("header", 0, (190, 35)), ("stripe", 0, (190, 63)), ("span", 1, (56, 88))):
        left = sample(pdfium_pages[page_index], *point)
        right = sample(mupdf_pages[page_index], *point)
        if not close(left, right):
            failures.append(f"renderers disagree on {label} colour: PDFium {left}, MuPDF {right}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("directory", type=Path)
    options = parser.parse_args()
    failures: list[str] = []
    check_file(options.directory, failures)

    if failures:
        print("report visual table validation: FAILED")

        for failure in failures:
            print(f"  {failure}")

        return 1

    print("report visual table validation: passed (qpdf structure, one image object, pypdf text, PDFium + MuPDF colour and rendering agreement)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
