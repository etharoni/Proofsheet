import argparse
import io
import json
import math
import subprocess
import tempfile
from pathlib import Path
from zipfile import ZipFile

from PIL import Image, ImageChops, ImageStat
from pypdf import PdfReader, PdfWriter


def require(condition, detail):
    if not condition:
        raise AssertionError(detail)


def render(pdf, prefix, page=1, dpi=144):
    subprocess.run(
        ["pdftoppm", "-r", str(dpi), "-f", str(page), "-l", str(page),
         "-png", "-singlefile", str(pdf), str(prefix)],
        check=True,
    )
    with Image.open(prefix.with_suffix(".png")) as page:
        return page.convert("RGB")


def verify():
    root = Path(__file__).resolve().parents[1]
    demo = root / "dist" / "Amalfi Coast.pdf"
    project = json.loads(demo.with_suffix(".proofsheet").read_text(encoding="utf-8-sig"))
    require(project["example"] and project["settings"]["ProofBoxes"], "Wrong sample")
    photos = project["photos"]
    require(len(photos) == 12, "The project should reference twelve photos")
    document = PdfReader(demo, strict=True)
    require(len(document.pages) == 1, "Expected one page")
    page = document.pages[0]
    require(list(page.mediabox) == [0, 0, 792, 612], "Incorrect Letter dimensions")
    text = page.extract_text()
    settings = project["settings"]
    for label in [settings["Title"], settings["Footer"], "12 FRAMES", "01 / 01"]:
        require(label in text, "Missing text: " + label)
    require(len(page.images) == len(photos), "Photo count mismatch")
    for image in page.images:
        require(not image.image.getexif(), "Unexpected EXIF: " + image.name)
    print("PASS  Letter page, heading, footer, page number and 12 image streams without EXIF")

    annotations = [ref.get_object() for ref in page["/Annots"]]
    expected = {f"Pick_{i:04d}" for i in range(1, len(photos) + 1)}
    require(set(document.get_fields()) == expected, "Unexpected field names")
    require(len(annotations) == len(photos), "Unexpected widget count")
    for index, (photo, annotation) in enumerate(zip(photos, annotations), 1):
        label = photo["note"]
        require(f"{index:02d} {label}" in text, "Caption mismatch: " + label)
        require(annotation["/T"] == f"Pick_{index:04d}", "Widget name mismatch")
        require(annotation["/Subtype"] == "/Widget", "Missing widget")
        require(annotation["/FT"] == "/Btn" and annotation["/Ff"] == 0, "Wrong field type")
        require(annotation["/F"] & 4, "Widget is not printable")
        require(annotation["/V"] == annotation["/AS"] == "/Off", "A choice is preselected")
        require(set(annotation["/AP"]["/N"]) == {"/Off", "/Yes"}, "Missing appearance")
        require(label in annotation["/TU"], "Missing checkbox tooltip: " + label)
    print("PASS  12 searchable captions match the project, with 12 named printable fields")

    with tempfile.TemporaryDirectory(prefix="proofsheet-") as tmp:
        folder = Path(tmp)
        marked = folder / "marked.pdf"
        selected = {"Pick_0001", "Pick_0007", "Pick_0012"}
        writer = PdfWriter(clone_from=document)
        writer.update_page_form_field_values(
            writer.pages[0], {key: "/Yes" for key in selected}, auto_regenerate=False
        )
        writer.write(marked)
        reopened = PdfReader(marked, strict=True)
        fields = reopened.get_fields()
        for key in expected:
            require(fields[key]["/V"] == ("/Yes" if key in selected else "/Off"), key)
        print("PASS  Saved and reopened choices 1, 7 and 12, with the other nine still clear")

        blank = render(demo, folder / "blank")
        filled = render(marked, folder / "filled")
        require(blank.size == filled.size == (1584, 1224), "Raster page size changed")
        delta = ImageChops.difference(blank, filled)
        for annotation in annotations:
            x0, y0, x1, y1 = map(float, annotation["/Rect"])
            box = (
                math.floor(2 * x0) - 1, blank.height - math.ceil(2 * y1) - 1,
                math.ceil(2 * x1) + 1, blank.height - math.floor(2 * y0) + 1,
            )
            actual = delta.crop(box).getbbox() is not None
            key = annotation["/T"]
            require(actual == (key in selected), "Wrong visual state: " + key)
            delta.paste((0, 0, 0), box)
        require(delta.getbbox() is None, "Unexpected changes outside checkboxes")
        print("PASS  Poppler confirms the only visible changes are the three selected boxes")


def compare_page(image, rendered, label):
    # WPF rounds to the nearest pixel, while Poppler rounds up.
    require(all(abs(a - b) <= 1 for a, b in zip(image.size, rendered.size)),
            f"{label} has different physical dimensions")
    bounds = (0, 0, min(image.width, rendered.width), min(image.height, rendered.height))
    difference = ImageChops.difference(image.convert("RGB").crop(bounds), rendered.crop(bounds))
    error = sum(ImageStat.Stat(difference).mean) / 3
    require(error < 10, f"{label} layout or color drift, mean absolute error {error:.2f}")
    print(f"PASS  {label} and PDF agree at 150 dpi, mean absolute channel error {error:.2f}/255")


def verify_exports():
    checks = Path(__file__).resolve().parents[1] / "work" / "checks"
    dates = checks / "Dates.pdf"
    doc = PdfReader(dates, strict=True)
    require(len(doc.pages) == 2 and len(doc.get_fields()) == 12, "Two A4 pages expected")
    with tempfile.TemporaryDirectory(prefix="proofsheet-") as tmp:
        prefix = Path(tmp) / "page"
        with ZipFile(checks / "Dates.zip") as archive:
            require(archive.testzip() is None, "Damaged JPEG archive")
            require(archive.namelist() == ["Page-001.jpg", "Page-002.jpg"], "Unexpected order")
            for i, page in enumerate(doc.pages):
                text = page.extract_text()
                require(text.count("16 Aug 2026") == 6, "Missing EXIF date")
                require(f"{i+1:02d} / 02" in text, "Missing page number")
                require(len(page.images) == len(page["/Annots"]) == 6, "Wrong per-page count")
                for j in range(i*6, i*6 + 6):
                    require(f"{j+1:02d} DSC_{4811+j}.jpg" in text, "Filename or sequence changed")
                    annotation = page["/Annots"][j%6].get_object()
                    require(annotation["/T"] == f"Pick_{j+1:04d}", "Wrong field on page")
                with Image.open(io.BytesIO(archive.read(archive.namelist()[i]))) as image:
                    require(image.format == "JPEG" and image.size == (1240, 1754), "Wrong A4 JPEG")
                    compare_page(image, render(dates, prefix, i+1, 150), f"A4 JPEG {i+1}")
        with Image.open(checks / "Amalfi.png") as image:
            require(image.format == "PNG" and image.size == (1650, 1275), "Wrong Letter PNG")
            compare_page(image, render(checks / "Amalfi.pdf", prefix, 1, 150), "Letter PNG")


if __name__ == "__main__":
    options = argparse.ArgumentParser(description="Verify PDF fields and rendered output.")
    options.add_argument("--proofs", action="store_true", help="Also inspect TestRunner --proofs output")
    flags = options.parse_args()
    verify()
    if flags.proofs:
        verify_exports()
