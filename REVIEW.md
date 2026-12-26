# Proofsheet 1.0.1 review

The Windows x64 application launched from `dist/Proofsheet.exe`. The desktop shortcut resolves to that file. The portable ZIP contains the same executable, the editable example, the fillable PDF and a quick start. Each of the four archived files matched its distribution copy byte for byte.

## Desktop walkthrough

- Opened the sample, inspected a photo, adjusted its crop and set a custom note. Saved the project through the Windows dialog, opened a blank sheet, imported a PNG, undid the import and reopened the project. The saved note was intact.
- Found and fixed a case where importing personal photos into a saved example retained the example's save path. The final build suggested a new filename on **Ctrl+S**. Canceling and undoing restored the saved example, including its footer. The tests cover both directions of this transition.
- Exported a 300 dpi PDF through the updated desktop app. A separate PDF reader recovered all 12 photos, captions and form fields, including the edited caption and matching field tooltip.
- Restored the built-in sample to leave the editor ready for a new import. The example uses generated images and fictional metadata. No personal photo collection was needed.

## Test results

All nine C# suites passed on the final source. See [build and verification instructions](README.md#build-and-verify).

| Area | Checks |
| --- | --- |
| Image decoding | Orientation, dates, first frame, thumbnail sizing, invalid or modified sources |
| Project persistence | Linked paths, settings and photo edits, missing files, invalid project data |
| Page layout | 70 combinations across seven paper sizes, two orientations and five grids, plus caption and selection tests |
| Rendering and printing | Image fit, clipping, page geometry, raster sizes and in-memory print pagination |
| PDF | Searchable text, cropping, alpha, form references, metadata removal, JPEG buffer isolation and cancellation |
| File export | PDF, JPEG, PNG, ZIP, cancellation, original-file protection and failed writes |
| Editor integration | History, filtering, multiselect, ordering, crop and note editing, view sizes and project reopening |
| Example exports | Generated the built-in sheet, date-captioned A4 pages and the editable client example |
| Capacity | Loaded and reopened 500 distinct files, rendered 13 A4 pages, verified 500 independent fields and rejected a 501st entry |

### Independent PDF and image checks

The [Python check](tests/verify_pdf.py) reads the actual [distributed PDF](dist/Amalfi%20Coast.pdf) with pypdf in strict mode. Its twelve captions match the [project](dist/Amalfi%20Coast.proofsheet). The twelve image streams contained no EXIF data. After marking choices 1, 7 and 12, saving and reopening a temporary copy, all nine other choices stayed off. Poppler rendered both versions at 144 dpi. The only pixels that changed were inside the three selected boxes.

At 150 dpi the two A4 JPEGs measured 1,240 × 1,754 pixels. Both retained their position in the ZIP. Each PDF page had six dates, six photo names, the right page number and six form controls. The Letter PNG measured 1,650 × 1,275 pixels. Mean absolute color differences from the matching PDF render were 3.95 and 3.41 out of 255 for the JPEGs and 8.18 for the PNG. JPEG compression, image resampling and text rasterization can vary across renderers.

### Capacity and memory

The isolated worker test created 450 JPEGs and 50 PNGs between 320 × 240 and 640 × 360 pixels, with some portrait files up to 480 pixels tall. It checked the original content digests and write timestamps after export. All 500 matched. The 5 × 8 portrait A4 layout had 20 photos on its final page.

One isolated run took 4.27 seconds including test data creation, with 0.93 seconds for the 8.56 MB PDF export. The process peaked at 456 MiB. The combined suite peaked at 1,830 MiB after running the other tests in the same process. These measurements describe the test fixtures on this computer. Larger originals, codecs and layouts will affect performance.

## Limits

- No physical print job was submitted. Hardware margins, color and printer drivers remain unverified.
- Support for optional image codecs varies by Windows installation. HEIC, HEIF and AVIF were not validated here.
- A PDF viewer must support interactive forms to retain selections digitally. The checkboxes can also be marked on paper.
- The executable is locally built and unsigned. Windows Application Control rejected some intermediate test builds. The final app and test build ran successfully without changing system security settings.
