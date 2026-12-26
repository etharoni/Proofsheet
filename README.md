# Proofsheet

Which one was “the boat photo”? If you’ve ever sent someone a folder of 200 photos and gotten that answer back, you’ll know why this exists.

Proofsheet puts your photos on a grid with a filename, date, or short note under each one. You can print the sheet or send a PDF that lets people check off their favorites. It runs offline on 64-bit Windows. Your photos stay on your computer.

[Download the portable ZIP](Proofsheet-portable.zip?raw=true) · [See a sample PDF](dist/Amalfi%20Coast.pdf) · [Read the test results](REVIEW.md)

[![Buy Me a Coffee on PayPal](assets/coffee.svg)](https://www.paypal.com/ncp/payment/PU55X8WMH8ECS "Support Proofsheet on PayPal")

![Proofsheet showing twelve photos from the Amalfi Coast on a single page](assets/Proofsheet-preview.png)

## Try it

Extract the ZIP and open **Proofsheet.exe**. There’s no installer. The current build is unsigned, so Windows may show a warning. You can also [build it from source](#build-and-verify).

The app opens with a set of [generated travel photos](assets/README.md) so you can play around before picking your own. To try the version with captions and checkboxes, drag **Amalfi Coast.proofsheet** from the ZIP’s extracted folder into the window.

1. Drop a folder onto the page. Your photos replace the sample. Proofsheet uses the folder name as the title, so give it a look before sharing.
2. Pick a grid under **Layout**. **Fit** shows the whole photo. **Fill** trims the edges to make every frame the same size. Double-click a photo to adjust the crop or write a note.
3. Open **Labels** to change the title, add a footer, or put dates under the photos. Choose **Date taken** for the camera’s timestamp. If it's missing, the sheet says “No EXIF date”.
4. Press **Ctrl+E** to export. A PDF keeps all the pages together. If you choose JPEG or PNG for a multipage sheet, you’ll get a ZIP with one image per page.

## Picking favorites

If you’re making the picks yourself, press **P** to star a photo and turn on **Starred only** before exporting.

If someone else is choosing, turn on **Labels → Add proof checkboxes** and export a PDF. Ask them to open it in a PDF viewer that supports forms, check their picks, and save a copy. You can read their choices in the returned PDF. They won’t automatically show up as stars in Proofsheet.

## Coming back to a sheet

**Ctrl+S** saves your edits and photo order in a small `.proofsheet` file. **Ctrl+O** opens it again. The project links to the originals, so keep them around. If you plan to move a project, save it in the folder above your photos and move the folder as a whole.

Cropping, rotating, and removing pictures only change the sheet. Share the exported PDF or images with other people. The project file can contain full paths to your photos.

A few shortcuts worth remembering are **Space** to inspect a photo, **R** to rotate it, and **F11** to hide the side panels. Press **F1** for the full list.

## Supported photos

A sheet holds up to 500 photos. Folder imports skip subfolders. Use ordinary local files for photos stored on network shares or in linked folders.

JPEG, JFIF, PNG, TIFF, BMP, and GIF use the first frame. WebP, HEIC, HEIF, and AVIF depend on your Windows codecs. Each file can be up to 512 MiB and 160 megapixels, with a maximum of 100,000 pixels on either side.

## Build and verify

Proofsheet uses C# and WPF. The build script uses the 64-bit .NET Framework compiler included with Windows. From the project folder, run these commands in PowerShell.

```powershell
.\Build.ps1 -Output .\work\release\Proofsheet.exe
.\Build.ps1 -Tests
.\work\Proofsheet.Tests.exe --proofs --scale
```

The first command builds a standalone executable in `work\release`. To update the copy in `dist`, close it and run `.\Build.ps1` without arguments.

The tests write examples to `work\checks`. To compare the PDF pages with the exported images and check that form selections survive a save, run `python tests/verify_pdf.py --proofs`. This optional check uses Python 3, pypdf 6, Pillow, and Poppler’s `pdftoppm`.

## Where the idea came from

A few Reddit threads kept coming back to the same small frustrations. People wanted to [print a contact sheet without Windows hanging](https://www.reddit.com/r/techsupport/comments/1wubtdu/windows_11_will_not_print_contact_sheet_of_photos/), [show dates without renaming every photo](https://www.reddit.com/r/WindowsHelp/comments/1g6vihw/printing_photos_as_a_contact_sheet_but_with_dates/), or [put a job reference at the bottom of each page](https://www.reddit.com/r/digiKam/comments/1qadwx5/ability_to_place_a_footer_on_create_print_contact/). Those were the starting points for Proofsheet.
