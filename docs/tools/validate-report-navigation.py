"""Checks the links, outline and XMP of a streamed report with independent implementations.

Run with:  python docs/tools/validate-report-navigation.py <corpus-dir>

The corpus manifest records, for `report-streaming-navigation.pdf`, the links of every page, the
nested outline and the text its XMP packet must carry. This script reads the file back through
pikepdf 10.19.0 (qpdf), pypdf 7.4.2 in strict mode and MuPDF 1.28.2 (PyMuPDF), and fails if any of
the three readers disagrees with the manifest or with the others. The file is written by the
forward-only `PdfStreamingDocumentWriter`, not by `PdfDocumentBuilder`.
"""

import json
import sys
from pathlib import Path

import pikepdf
import pypdf
import pymupdf


def resolve(value):
    """Returns a pikepdf value; pikepdf resolves indirect objects when a dictionary or array is read."""
    return value


def object_number(value):
    """Returns the (generation-stripped) object number of an indirect value."""
    objgen = getattr(value, "objgen", None)
    if callable(objgen):
        objgen = objgen()

    if isinstance(objgen, tuple):
        return objgen[0]

    reference = getattr(value, "indirect_reference", None)
    if reference is not None:
        return reference.idnum

    return None


def expected_links(entry):
    by_page = {}

    for link in entry["links"]:
        by_page.setdefault(link["page"], []).append(link)

    return by_page


def flatten_outline(items, depth=0):
    flattened = []

    for item in items:
        flattened.append(
            (
                depth,
                item["title"],
                item.get("targetPage"),
                item.get("uri"),
                item.get("open", True),
                bool(item.get("children")),
            )
        )
        flattened.extend(flatten_outline(item.get("children", []), depth + 1))

    return flattened


def pikepdf_link(annotation):
    action = resolve(annotation.get("/A"))
    if action is None:
        return None

    kind = str(action.get("/S", ""))
    if kind == "/URI":
        return {"uri": str(action.get("/URI"))}

    if kind != "/GoTo":
        return {"kind": kind}

    destination = resolve(action.get("/D"))
    if destination is None or len(destination) < 2:
        return {"kind": kind, "destination": destination}

    target = object_number(destination[0])
    mode = str(destination[1])
    result = {"targetObject": target, "mode": mode}

    if mode == "/FitR" and len(destination) >= 6:
        result["area"] = [float(value) for value in destination[2:6]]
    elif mode == "/XYZ" and len(destination) >= 4:
        result["point"] = [float(destination[2]), float(destination[3])]

    return result


def check_pikepdf(path, entry, failures):
    with pikepdf.open(path) as pdf:
        if len(pdf.pages) != entry["pages"]:
            failures.append(f"pikepdf: {len(pdf.pages)} page(s), expected {entry['pages']}")

        page_numbers = {page.objgen[0]: index for index, page in enumerate(pdf.pages, start=1)}
        expected_by_page = expected_links(entry)

        for page_number, page in enumerate(pdf.pages, start=1):
            annotations = page.get("/Annots", [])
            actual = []

            for annotation in annotations:
                annotation = resolve(annotation)
                if str(annotation.get("/Subtype")) == "/Link":
                    actual.append(pikepdf_link(annotation))

            wanted = expected_by_page.get(page_number, [])
            if len(actual) != len(wanted):
                failures.append(
                    f"pikepdf: page {page_number} has {len(actual)} link(s), expected {len(wanted)}"
                )
                continue

            for index, (found, expected) in enumerate(zip(actual, wanted), start=1):
                if "uri" in expected:
                    if found.get("uri") != expected["uri"]:
                        failures.append(
                            f"pikepdf: page {page_number} link {index} URI {found.get('uri')!r}, "
                            f"expected {expected['uri']!r}"
                        )
                else:
                    target = page_numbers.get(found.get("targetObject"))
                    if target != expected["targetPage"]:
                        failures.append(
                            f"pikepdf: page {page_number} link {index} targets page {target}, "
                            f"expected {expected['targetPage']}"
                        )

                    area = expected.get("area")
                    if area is None:
                        if found.get("mode") != "/Fit":
                            failures.append(
                                f"pikepdf: page {page_number} link {index} mode "
                                f"{found.get('mode')!r}, expected '/Fit'"
                            )
                    elif found.get("mode") != "/FitR" or len(found.get("area", [])) != 4:
                        failures.append(
                            f"pikepdf: page {page_number} link {index} has no /FitR area"
                        )
                    elif any(abs(a - b) > 0.001 for a, b in zip(found["area"], area)):
                        failures.append(
                            f"pikepdf: page {page_number} link {index} area {found['area']}, expected {area}"
                        )

        if "/Metadata" not in pdf.Root:
            failures.append("pikepdf: catalog has no /Metadata stream")
        else:
            stream = pdf.Root.Metadata
            if stream.get("/Filter") is not None:
                failures.append(f"pikepdf: XMP stream is compressed with {stream.get('/Filter')}")
            packet = bytes(stream.read_bytes()).decode("utf-8")
            for text in entry["xmp"]:
                if text not in packet:
                    failures.append(f"pikepdf: XMP does not contain {text!r}")

        if "/Outlines" not in pdf.Root:
            failures.append("pikepdf: catalog has no /Outlines")
            return

        actual_outline = []

        def walk(node, depth):
            current = node.get("/First")
            while current is not None:
                item = resolve(current)
                title = str(item.get("/Title"))
                action = resolve(item.get("/A"))
                destination = resolve(item.get("/Dest"))
                target_page = None
                uri = None

                if action is not None and str(action.get("/S")) == "/URI":
                    uri = str(action.get("/URI"))
                elif action is not None and str(action.get("/S")) == "/GoTo":
                    destination = resolve(action.get("/D"))

                if destination is not None and len(destination) >= 1:
                    target_page = page_numbers.get(object_number(destination[0]))

                count = item.get("/Count")
                is_open = count is None or int(count) >= 0
                has_children = item.get("/First") is not None
                actual_outline.append((depth, title, target_page, uri, is_open, has_children))
                walk(item, depth + 1)
                current = item.get("/Next")

        walk(pdf.Root.Outlines, 0)
        expected_outline = flatten_outline(entry["outline"])

        if len(actual_outline) != len(expected_outline):
            failures.append(
                f"pikepdf: outline has {len(actual_outline)} bookmark(s), expected {len(expected_outline)}"
            )
        else:
            for actual, expected in zip(actual_outline, expected_outline):
                depth, title, target_page, uri, is_open, has_children = actual
                expected_depth, expected_title, expected_page, expected_uri, expected_open, expected_has_children = expected

                if depth != expected_depth or title != expected_title:
                    failures.append(
                        f"pikepdf: outline entry ({depth}, {title!r}), expected "
                        f"({expected_depth}, {expected_title!r})"
                    )
                if target_page != expected_page or uri != expected_uri:
                    failures.append(
                        f"pikepdf: outline {title!r} target ({target_page}, {uri!r}), expected "
                        f"({expected_page}, {expected_uri!r})"
                    )
                if has_children != expected_has_children:
                    failures.append(f"pikepdf: outline {title!r} child presence differs")
                if has_children and is_open != expected_open:
                    failures.append(
                        f"pikepdf: outline {title!r} open={is_open}, expected {expected_open}"
                    )


def check_pypdf(path, entry, failures):
    reader = pypdf.PdfReader(str(path), strict=True)

    if len(reader.pages) != entry["pages"]:
        failures.append(f"pypdf strict: {len(reader.pages)} page(s), expected {entry['pages']}")

    expected_by_page = expected_links(entry)

    for page_number, page in enumerate(reader.pages, start=1):
        annotations = page.get("/Annots")
        annotations = annotations.get_object() if annotations is not None else []
        links = [annotation.get_object() for annotation in annotations]
        links = [link for link in links if str(link.get("/Subtype")) == "/Link"]
        wanted = expected_by_page.get(page_number, [])

        if len(links) != len(wanted):
            failures.append(
                f"pypdf strict: page {page_number} has {len(links)} link(s), expected {len(wanted)}"
            )
            continue

        for index, (link, expected) in enumerate(zip(links, wanted), start=1):
            action = link.get("/A")
            if "uri" in expected:
                if str(action.get("/S")) != "/URI" or str(action.get("/URI")) != expected["uri"]:
                    failures.append(
                        f"pypdf strict: page {page_number} link {index} URI differs: {action}"
                    )
                continue

            if str(action.get("/S")) != "/GoTo":
                failures.append(
                    f"pypdf strict: page {page_number} link {index} is not a GoTo action"
                )
                continue

            destination = action.get("/D").get_object()
            target_page = object_number(destination[0])
            if target_page != reader.pages[expected["targetPage"] - 1].indirect_reference.idnum:
                failures.append(
                    f"pypdf strict: page {page_number} link {index} targets object {target_page}, "
                    f"expected page {expected['targetPage']}"
                )

            area = expected.get("area")
            if area is not None:
                if str(destination[1]) != "/FitR" or any(
                    abs(float(a) - b) > 0.001 for a, b in zip(destination[2:6], area)
                ):
                    failures.append(
                        f"pypdf strict: page {page_number} link {index} /FitR {destination} "
                        f"does not match {area}"
                    )

    root = reader.trailer["/Root"]
    metadata = root.get("/Metadata")
    if metadata is None:
        failures.append("pypdf strict: catalog has no /Metadata stream")
    else:
        packet = metadata.get_object().get_data().decode("utf-8")
        for text in entry["xmp"]:
            if text not in packet:
                failures.append(f"pypdf strict: XMP does not contain {text!r}")


def check_mupdf(path, entry, failures):
    with pymupdf.open(str(path)) as document:
        if len(document) != entry["pages"]:
            failures.append(f"MuPDF: {len(document)} page(s), expected {entry['pages']}")

        expected_by_page = expected_links(entry)

        for page_index, page in enumerate(document, start=1):
            links = page.get_links()
            wanted = expected_by_page.get(page_index, [])

            if len(links) != len(wanted):
                failures.append(
                    f"MuPDF: page {page_index} has {len(links)} link(s), expected {len(wanted)}"
                )
                continue

            for index, (link, expected) in enumerate(zip(links, wanted), start=1):
                if "uri" in expected:
                    if link.get("uri") != expected["uri"]:
                        failures.append(
                            f"MuPDF: page {page_index} link {index} URI {link.get('uri')!r}, "
                            f"expected {expected['uri']!r}"
                        )
                elif link.get("page") != expected["targetPage"] - 1:
                    failures.append(
                        f"MuPDF: page {page_index} link {index} targets page "
                        f"{link.get('page')}, expected {expected['targetPage']}"
                    )

        toc = document.get_toc(simple=False)
        expected_outline = flatten_outline(entry["outline"])

        if len(toc) != len(expected_outline):
            failures.append(f"MuPDF: outline has {len(toc)} bookmark(s), expected {len(expected_outline)}")
        else:
            for row, expected in zip(toc, expected_outline):
                level, title, page_number, details = row
                expected_depth, expected_title, expected_page, expected_uri, expected_open, expected_children = expected

                if level != expected_depth + 1 or title != expected_title:
                    failures.append(
                        f"MuPDF: outline entry ({level}, {title!r}), expected "
                        f"({expected_depth + 1}, {expected_title!r})"
                    )

                if expected_uri is not None:
                    if page_number != -1 or details.get("uri") != expected_uri:
                        failures.append(
                            f"MuPDF: outline {title!r} target ({page_number}, {details}), expected "
                            f"URI {expected_uri!r}"
                        )
                elif page_number != expected_page:
                    failures.append(
                        f"MuPDF: outline {title!r} page {page_number}, expected {expected_page}"
                    )

                if expected_children:
                    closed = bool(details.get("collapse", False))
                    if closed == expected_open:
                        failures.append(
                            f"MuPDF: outline {title!r} collapse={closed}, expected open={expected_open}"
                        )

        metadata = document.get_xml_metadata()
        for text in entry["xmp"]:
            if text not in metadata:
                failures.append(f"MuPDF: XMP does not contain {text!r}")


def main(argv):
    if len(argv) != 2:
        print(__doc__)
        return 2

    corpus = Path(argv[1])
    manifest = json.loads((corpus / "manifest.json").read_text(encoding="utf-8"))
    entries = manifest.get("navigation", [])
    if not entries:
        print("the manifest carries no navigation documents")
        return 1

    failures = []

    for entry in entries:
        path = corpus / entry["file"]
        print(f"== {path.name}")
        check_pikepdf(path, entry, failures)
        check_pypdf(path, entry, failures)
        check_mupdf(path, entry, failures)

    if failures:
        for failure in failures:
            print(f"  FAILED: {failure}")
        return 1

    print("  pikepdf, pypdf strict and MuPDF agree on links, outline and XMP")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
