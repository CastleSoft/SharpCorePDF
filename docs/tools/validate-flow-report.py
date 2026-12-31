"""Checks the rich flow report corpus with independent readers and renderers.

Run with:  python docs/tools/validate-flow-report.py <corpus-dir> [--report-dir <dir>]

The corpus manifest (`flow`) states what `report-flow-builder.pdf` and `report-flow-streaming.pdf` carry:
the outline tree, the external URLs, the minimum number of internal links, the table-of-contents titles
and the text tokens of the rich sample. This script reads both documents back through pikepdf/qpdf,
pypdf in strict mode, pdfminer.six, MuPDF (PyMuPDF) and PDFium (pypdfium2), checks links, outline, text and
table-of-contents page numbers, and renders every page with MuPDF and PDFium to compare the in-memory and
streaming backends and the two independent rasterisers.
"""

from __future__ import annotations

import json
import re
import sys
import unicodedata
from pathlib import Path

import pikepdf
import pypdf
import pymupdf
import pypdfium2
from pdfminer.high_level import extract_pages
from pdfminer.layout import LTTextContainer
from PIL import Image, ImageChops, ImageStat


def normalise(text: str) -> str:
    return re.sub(r"\s+", " ", unicodedata.normalize("NFC", text)).strip()


def flatten_outline_mupdf(toc):
    return [(level, title, page) for level, title, page, *_ in toc]


def expected_outline_items(expected):
    items = []

    def walk(nodes):
        for node in nodes:
            items.append((node["level"] + 1, node["title"]))
            walk(node.get("children", []))

    walk(expected["outline"])
    return items


def pikepdf_page_map(pdf):
    return {page.obj.objgen[0]: index + 1 for index, page in enumerate(pdf.pages)}


def pikepdf_links(pdf):
    pages = pikepdf_page_map(pdf)
    links = []

    for number, page in enumerate(pdf.pages, start=1):
        annots = page.get("/Annots")
        if not annots:
            continue

        for reference in annots:
            annot = reference
            action = annot.get("/A")

            if action is None or str(action.get("/S")) != "/URI":
                destination = annot.get("/Dest") or (action.get("/D") if action is not None else None)
                target = None
                if destination is not None and isinstance(destination, pikepdf.Array) and len(destination) > 0:
                    first = destination[0]
                    target = pages.get(getattr(first, "objgen", (None,))[0])
                links.append({"page": number, "targetPage": target})
                continue

            links.append({"page": number, "uri": str(action.get("/URI"))})

    return links


def pikepdf_outline(pdf):
    pages = pikepdf_page_map(pdf)
    root = pdf.Root.get("/Outlines")
    if root is None:
        return []
    result = []

    def walk(item, level):
        while item is not None:
            title = str(item.get("/Title"))
            destination = item.get("/Dest")
            if destination is None:
                action = item.get("/A")
                if action is not None:
                    destination = action.get("/D")
            page = None
            if destination is not None and isinstance(destination, pikepdf.Array) and len(destination) > 0:
                first = destination[0]
                page = pages.get(getattr(first, "objgen", (None,))[0])
            result.append((level, title, page))
            first_child = item.get("/First")
            if first_child is not None:
                walk(first_child, level + 1)
            item = item.get("/Next")

    walk(root.get("/First"), 1)
    return result


def pypdf_texts(reader):
    return [normalise(page.extract_text() or "") for page in reader.pages]


def mupdf_texts(document):
    return [normalise(page.get_text()) for page in document]


def pdfminer_texts(path):
    pages = []
    for layout in extract_pages(str(path)):
        pages.append(normalise("\n".join(element.get_text() for element in layout if isinstance(element, LTTextContainer))))
    return pages


def pdfium_texts(path):
    document = pypdfium2.PdfDocument(str(path))
    try:
        texts = []
        for index in range(len(document)):
            page = document[index]
            textpage = page.get_textpage()
            texts.append(normalise(textpage.get_text_range()))
            textpage.close()
            page.close()
        return texts
    finally:
        document.close()


def render_mupdf(path, report_dir=None, prefix=""):
    images = []
    with pymupdf.open(str(path)) as document:
        for index, page in enumerate(document):
            pixmap = page.get_pixmap(matrix=pymupdf.Matrix(1.5, 1.5), alpha=False)
            image = Image.frombytes("RGB", (pixmap.width, pixmap.height), pixmap.samples)
            images.append(image)
            if report_dir is not None:
                report_dir.mkdir(parents=True, exist_ok=True)
                image.save(report_dir / f"{prefix}-mupdf-page{index + 1}.png")
    return images


def render_pdfium(path, report_dir=None, prefix=""):
    images = []
    document = pypdfium2.PdfDocument(str(path))
    try:
        for index in range(len(document)):
            page = document[index]
            bitmap = page.render(scale=1.5)
            image = bitmap.to_pil().convert("RGB")
            images.append(image)
            if report_dir is not None:
                report_dir.mkdir(parents=True, exist_ok=True)
                image.save(report_dir / f"{prefix}-pdfium-page{index + 1}.png")
            bitmap.close()
            page.close()
    finally:
        document.close()
    return images


def mean_difference(first: Image.Image, second: Image.Image) -> float:
    if first.size != second.size:
        second = second.resize(first.size)
    diff = ImageChops.difference(first.convert("L"), second.convert("L"))
    return ImageStat.Stat(diff).mean[0]


def ink_fraction(image: Image.Image) -> float:
    gray = image.convert("L")
    histogram = gray.histogram()
    white = histogram[255]
    return (image.width * image.height - white) / max(1, image.width * image.height)


def check_toc_text(text: str, toc_items, failures, reader_name, file_name):
    for title, page in toc_items:
        index = text.find(title)
        if index < 0:
            failures.append(f"{file_name} {reader_name}: TOC title '{title}' missing from page 1 text")
            continue
        window = text[index + len(title): index + len(title) + 24]
        if not re.search(rf"\b{page}\b", window):
            failures.append(f"{file_name} {reader_name}: TOC title '{title}' not followed by page {page} (window {window!r})")


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 2

    corpus = Path(argv[1])
    report_dir = None
    if "--report-dir" in argv:
        report_dir = Path(argv[argv.index("--report-dir") + 1])

    manifest = json.loads((corpus / "manifest.json").read_text(encoding="utf-8"))
    expected = manifest["flow"]
    failures: list[str] = []
    semantic = {}

    for file_name in expected["files"]:
        path = corpus / file_name
        if not path.exists():
            failures.append(f"{file_name}: missing")
            continue

        # qpdf through pikepdf
        job = pikepdf.Job(["qpdf", "--check", str(path)])
        job.run()
        if job.exit_code != 0:
            failures.append(f"{file_name}: qpdf --check exited {job.exit_code}")
        pdf = pikepdf.open(path)
        page_count = len(pdf.pages)
        if pdf.docinfo.get("/Title") != expected["tokens"][0]:
            failures.append(f"{file_name}: unexpected title {pdf.docinfo.get('/Title')!r}")
        links = pikepdf_links(pdf)
        outline = pikepdf_outline(pdf)
        pdf.close()

        uris = sorted(link["uri"] for link in links if "uri" in link)
        internal = [link for link in links if "targetPage" in link]
        if uris != sorted(expected["externalUris"]):
            failures.append(f"{file_name}: qpdf URI links {uris} != {expected['externalUris']}")
        if len(internal) < expected["minimumInternalLinks"]:
            failures.append(f"{file_name}: qpdf found {len(internal)} internal link(s), expected at least {expected['minimumInternalLinks']}")
        for link in internal:
            if link["targetPage"] is None or not (1 <= link["targetPage"] <= page_count):
                failures.append(f"{file_name}: qpdf internal link has invalid target {link}")

        outline_titles = [(level, title) for level, title, _ in outline]
        if outline_titles != expected_outline_items(expected):
            failures.append(f"{file_name}: qpdf outline {outline_titles} != {expected_outline_items(expected)}")

        # pypdf strict
        reader = pypdf.PdfReader(str(path), strict=True)
        if len(reader.pages) != page_count:
            failures.append(f"{file_name}: pypdf page count differs")
        pypdf_pages = pypdf_texts(reader)
        pypdf_normalized = " ".join(pypdf_pages)
        for token in expected["tokens"]:
            if normalise(token) not in pypdf_normalized:
                failures.append(f"{file_name}: pypdf missing token {token!r}")

        # pdfminer.six
        miner_pages = pdfminer_texts(path)
        miner_normalized = " ".join(miner_pages)
        for token in expected["tokens"]:
            if normalise(token) not in miner_normalized:
                failures.append(f"{file_name}: pdfminer missing token {token!r}")

        # MuPDF
        with pymupdf.open(str(path)) as document:
            mupdf_pages = mupdf_texts(document)
            mupdf_normalized = " ".join(mupdf_pages)
            toc = flatten_outline_mupdf(document.get_toc())
            mupdf_links = []
            for page_number, page in enumerate(document, start=1):
                for link in page.get_links():
                    if link.get("uri"):
                        mupdf_links.append({"page": page_number, "uri": link["uri"]})
                    elif link.get("page") is not None:
                        mupdf_links.append({"page": page_number, "targetPage": link["page"] + 1})
        for token in expected["tokens"]:
            if normalise(token) not in mupdf_normalized:
                failures.append(f"{file_name}: MuPDF missing token {token!r}")
        if [(level, title) for level, title, _ in toc] != expected_outline_items(expected):
            failures.append(f"{file_name}: MuPDF TOC {toc} differs from manifest")
        toc_pages = {title: page for _, title, page in toc}
        check_toc_text(mupdf_pages[0], [(title, toc_pages[title]) for title in expected["tocTitles"]], failures, "MuPDF", file_name)

        # PDFium
        pdfium_pages = pdfium_texts(path)
        pdfium_normalized = " ".join(pdfium_pages)
        for token in expected["tokens"]:
            if normalise(token) not in pdfium_normalized:
                failures.append(f"{file_name}: PDFium missing token {token!r}")

        # Rendered comparison: builder vs streaming and MuPDF vs PDFium.
        mupdf_images = render_mupdf(path, report_dir, path.stem)
        pdfium_images = render_pdfium(path, report_dir, path.stem)
        for index, (mupdf_image, pdfium_image) in enumerate(zip(mupdf_images, pdfium_images), start=1):
            if ink_fraction(mupdf_image) < 0.001 or ink_fraction(pdfium_image) < 0.001:
                failures.append(f"{file_name}: page {index} rendered blank by one engine")
            ratio = ink_fraction(mupdf_image) / max(1e-9, ink_fraction(pdfium_image))
            if not (0.6 <= ratio <= 1.6):
                failures.append(f"{file_name}: page {index} ink coverage differs between MuPDF and PDFium (ratio {ratio:.3f})")

        semantic[file_name] = {
            "pages": page_count,
            "links": sorted(
                ((link["page"], link.get("uri"), link.get("targetPage")) for link in links),
                key=lambda item: (item[0], item[1] or "", item[2] or 0),
            ),
            "outline": outline,
            "mupdf_text": mupdf_pages,
            "mupdf_images": mupdf_images,
            "pdfium_images": pdfium_images,
            "toc": toc,
        }
        print(f"== {file_name}: {page_count} pages, {len(links)} link(s), {len(outline)} bookmark(s)")

    files = [name for name in expected["files"] if name in semantic]
    if len(files) == 2:
        first, second = semantic[files[0]], semantic[files[1]]
        if first["pages"] != second["pages"]:
            failures.append("builder and streaming page counts differ")
        if first["links"] != second["links"]:
            failures.append(f"builder and streaming links differ:\n  {first['links']}\n  {second['links']}")
        if first["outline"] != second["outline"]:
            failures.append(f"builder and streaming outlines differ:\n  {first['outline']}\n  {second['outline']}")
        if first["mupdf_text"] != second["mupdf_text"]:
            failures.append("builder and streaming MuPDF text differs")
        for engine, key in (("MuPDF", "mupdf_images"), ("PDFium", "pdfium_images")):
            for index, (left, right) in enumerate(zip(first[key], second[key]), start=1):
                difference = mean_difference(left, right)
                print(f"render {engine} page {index}: builder vs streaming mean difference {difference:.4f}/255")
                if difference > 0.5:
                    failures.append(f"{engine} page {index}: builder and streaming renders differ by {difference:.3f}/255")
        for index, (left, right) in enumerate(zip(first["mupdf_images"], first["pdfium_images"]), start=1):
            difference = mean_difference(left, right)
            print(f"render page {index}: MuPDF vs PDFium mean difference {difference:.4f}/255")
            if difference > 12.0:
                failures.append(f"page {index}: MuPDF and PDFium renders differ by {difference:.3f}/255")

    if failures:
        for failure in failures:
            print(f"FAIL: {failure}")
        print(f"{len(failures)} failure(s)")
        return 1

    print("flow report validation passed")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
