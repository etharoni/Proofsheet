using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class PdfTests
    {
        static void Require(bool ok, string message)
        {
            if (!ok) throw new Exception("PDF test failed. " + message);
        }

        static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name + " during PDF export.");
        }

        public static void Run()
        {
            var portrait = new SheetPage { Width = 612, Height = 792, Background = Color.FromRgb(20, 40, 60) };
            var landscape = new SheetPage { Width = 297 * 72 / 25.4, Height = 210 * 72 / 25.4 };
            var pages = new[] { portrait, landscape };
            string label = "Caf\u00e9 (A) \\ 42 \u65e5\u672c\u8a9e \ud83d\udcf7";
            portrait.Labels.Add(new SheetText { X = 55, Y = 30, Size = 15, Font = "Georgia",
                                                Text = label, Color = Colors.White });
            portrait.Rules.Add(new SheetRule { Bounds = new Rect(40, 57, 120, 0.5), Color = Colors.Gray });
            portrait.Images.Add(new SheetImage { Photo = Fixture(true),
                Draw = new Rect(10, 60, 180, 120), Clip = new Rect(40, 60, 120, 120) });
            var rotated = Fixture(false);
            rotated.Rotation = 90;
            landscape.Images.Add(new SheetImage { Photo = rotated,
                Draw = new Rect(20, 20, 180, 120), Clip = new Rect(20, 20, 180, 120) });
            landscape.Labels.Add(new SheetText { X = 20, Y = 145, Size = 10,
                Font = "Consolas", Text = "02 / 02", Bold = true });

            byte[] bytes;
            int calls = 0;
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                using (var stream = new ForwardStream())
                {
                    PdfWriter.Write(stream, pages, 144, (done, total) =>
                        Require(total == 2 && done == ++calls, "Incorrect photo progress."), CancellationToken.None);
                    Require(stream.CanWrite && calls == 2, "Closed output stream or missed progress.");
                    bytes = stream.ToArray();
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = previous; }

            string data = Encoding.ASCII.GetString(bytes);
            Require(data.StartsWith("%PDF-1.") && data.EndsWith("%%EOF\n"), "Incomplete PDF.");
            Require(data.Contains("/Count 2 ") && data.Contains("/MediaBox [0 0 612 792]") &&
                    data.Contains("/MediaBox [0 0 841.8898 595.2756]"), "Wrong paper size or number of pages.");
            Require(data.Contains("40 734.5 120 0.5 re f") && data.Contains("40 612 120 120 re W n"),
                    "Rule or crop was not transformed into bottom-left PDF coordinates.");
            Require(data.Contains("/ToUnicode ") && data.Contains("/ActualText <FEFF" +
                    BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(label)).Replace("-", "") + ">"),
                    "Missing searchable Unicode text.");
            Require(!data.Contains("DSC_PRIVATE") && !data.Contains("PRIVATE_CAMERA") &&
                    !data.Contains("2024:02:29") && !data.Contains("Exif\0\0"),
                    "Embedded photos leaked source metadata.");
            Require(!data.Contains("/AcroForm") && !data.Contains("/Annots"),
                    "An ordinary sheet unexpectedly includes form controls.");
            CheckOffsets(data);
            CheckPictures(bytes, data, portrait.Background);
            CheckBufferIsolation(portrait, landscape);
            CheckFontSplit();
            CheckProofForms();

            using (var existing = new MemoryStream(new byte[] { 1, 2, 3 }))
            {
                Expect<ArgumentException>(() => PdfWriter.Write(existing, pages, 144, null, CancellationToken.None));
                Require(existing.Position == 0 && existing.Length == 3, "An existing document was overwritten.");
            }

            using (var output = new MemoryStream())
            {
                Expect<ArgumentException>(() => PdfWriter.Write(output, new SheetPage[0], 144, null, CancellationToken.None));
                Expect<ArgumentException>(() => PdfWriter.Write(output, new[] { new SheetPage() }, 144, null, CancellationToken.None));
                Expect<ArgumentOutOfRangeException>(() => PdfWriter.Write(output, pages, 0, null, CancellationToken.None));
                Expect<OperationCanceledException>(() =>
                    PdfWriter.Write(output, pages, 144, null, new CancellationToken(true)));
                Require(output.Length == 0, "Export wrote data before validation.");
                using (var cancel = new CancellationTokenSource())
                {
                    Expect<OperationCanceledException>(() =>
                        PdfWriter.Write(output, pages, 144, (done, total) => cancel.Cancel(), cancel.Token));
                    Require(output.CanWrite && !Encoding.ASCII.GetString(output.ToArray()).Contains("%%EOF"),
                            "Mid-export cancellation did not stop the writer.");
                }
            }
        }

        static void CheckBufferIsolation(SheetPage first, SheetPage second)
        {
            var small = new SheetPage { Width = 90, Height = 60, Background = Colors.Gold };
            small.Images.Add(new SheetImage { Photo = first.Images[0].Photo,
                Draw = new Rect(0, 0, 90, 60), Clip = new Rect(5, 5, 80, 50) });
            byte[] alone = PictureData(new[] {small}, 0);
            byte[] after = PictureData(new[] {second, small, first}, 1);
            Require(alone.Length == after.Length && after[after.Length-2] == 255 && after[after.Length-1] == 217,
                "The JPEG ended with stale data from a previous cell.");
            for (int i = 0; i < after.Length; i++)
                Require(alone[i] == after[i], "A previous image changed the current JPEG.");
        }

        static byte[] PictureData(SheetPage[] pages, int index)
        {
            using (var stream = new MemoryStream())
            {
                PdfWriter.Write(stream, pages, 144, null, CancellationToken.None);
                byte[] bytes = stream.ToArray();
                var match = Regex.Matches(Encoding.ASCII.GetString(bytes), @"/Subtype /Image [^\n]+/DCTDecode /Length (\d+) >>\nstream\n")[index];
                var data = new byte[Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)];
                Array.Copy(bytes, match.Index + match.Length, data, 0, data.Length);
                return data;
            }
        }

        static void CheckProofForms()
        {
            var first = new SheetPage { Width = 240, Height = 140 };
            var middle = new SheetPage { Width = 240, Height = 140 };
            var last = new SheetPage { Width = 140, Height = 240, Background = Colors.Black };
            string tip = "Caf\u00e9 (A) \\ \u65e5\u672c\u8a9e \ud83d\udcf7";
            first.Checks.Add(new SheetCheck { Bounds = new Rect(15, 20, 18, 18), Name = "Pick_1",
                                              Ink = Colors.Black, Tooltip = tip });
            first.Checks.Add(new SheetCheck { Bounds = new Rect(15, 70, 18, 18), Name = "A.)(",
                                              Ink = Colors.Black });
            last.Checks.Add(new SheetCheck { Bounds = new Rect(10.5, 20, 12, 12), Name = "Pick_1",
                                             Ink = Colors.White });
            using (var stream = new MemoryStream())
            {
                PdfWriter.Write(stream, new[] { first, middle, last }, 144, null, CancellationToken.None);
                string data = Encoding.ASCII.GetString(stream.ToArray());
                CheckOffsets(data);
                var widgets = Regex.Matches(data, @"(?m)^(\d+) 0 obj\n<< /Type /Annot /Subtype /Widget [^\n]+");
                var sheets = Regex.Matches(data, @"(?m)^(\d+) 0 obj\n<< /Type /Page [^\n]+");
                Require(widgets.Count == 3 && sheets.Count == 3 && data.Contains("/AcroForm ") &&
                        !data.Contains("/JavaScript"), "Incorrect interactive form structure.");
                var refs = new string[widgets.Count];
                for (int i = 0; i < widgets.Count; i++)
                {
                    var widget = widgets[i];
                    refs[i] = widget.Groups[1].Value + " 0 R ";
                    string page = sheets[i < 2 ? 0 : 2].Groups[1].Value;
                    Require(widget.Value.Contains("/FT /Btn /Ff 0 /F 4 ") &&
                            widget.Value.Contains("/P " + page + " 0 R ") &&
                            Regex.IsMatch(widget.Value, @"/V /Off /DV /Off /AS /Off /AP << /N << /Off \d+ 0 R /Yes \d+ 0 R"),
                            "Checkbox needs a print flag, page reference, and selectable appearances.");
                }
                Require(sheets[0].Value.Contains("/Annots [" + refs[0] + refs[1] + "]") &&
                        !sheets[1].Value.Contains("/Annots") &&
                        sheets[2].Value.Contains("/Annots [" + refs[2] + "]"),
                        "Checkboxes are missing or attached to the wrong page.");
                Require(data.Contains("/Fields [" + String.Concat(refs) + "] /NeedAppearances false") &&
                        data.Contains("/T (Pick_1) /TU <FEFF" +
                            BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(tip)).Replace("-", "") + ">") &&
                        data.Contains("/T (A___)") && data.Contains("/T (Pick_1_2)"),
                        "Missing or duplicate form fields, unsafe names or corrupted tooltip.");
                Require(widgets[0].Value.Contains("/Rect [15 102 33 120]") &&
                        widgets[2].Value.Contains("/Rect [10.5 208 22.5 220]"),
                        "Checkboxes do not align with the printed squares.");
                Require(Regex.Matches(data, @"/Subtype /Form ").Count == 3 &&
                        data.Contains("/Length 0 >>\nstream\n\nendstream") &&
                        data.Contains("0 0 0 rg\n13 48 m") && data.Contains("1 1 1 rg\n13 48 m"),
                        "Expected transparent off state and reusable light and dark checkmarks.");
            }
        }

        static void CheckFontSplit()
        {
            var page = new SheetPage { Width = 612, Height = 792 };
            for (int row = 0; row < 12; row++)
            {
                var text = new StringBuilder();
                for (int i = 0; i < 24; i++) text.Append((char)(0x4e00 + 24 * row + i));
                page.Labels.Add(new SheetText { X = 20, Y = 20 + 18 * row, Size = 14, Text = text.ToString() });
            }
            using (var stream = new MemoryStream())
            {
                PdfWriter.Write(stream, new[] { page }, 144, null, CancellationToken.None);
                string data = Encoding.ASCII.GetString(stream.ToArray());
                Require(Regex.Matches(data, @"/ToUnicode ").Count >= 2 &&
                        data.Contains("<4E00>") && data.Contains("<4F1F>"),
                        "Missing glyphs across Type 3 font subsets.");
                CheckOffsets(data);
            }
        }

        static Photo Fixture(bool alpha)
        {
            const int w = 720, h = 480;
            var pixels = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int opacity = !alpha ? 255 : x < w / 3 ? 0 : x < 2 * w / 3 ? 255 : 128;
                    int rgb = alpha ? (x < 2 * w / 3 ? 0xFF0000 : 0x00FF00)
                                    : (x < w / 2 ? 0xFF0000 : 0x0000FF);
                    pixels[y * w + x] = (opacity << 24) | rgb;
                }
            var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            BitmapEncoder encoder = alpha ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder();
            BitmapMetadata metadata = null;
            if (!alpha)
            {
                metadata = new BitmapMetadata("jpg");
                metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
                metadata.SetQuery("/app1/ifd/{ushort=271}", "PRIVATE_CAMERA");
                metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2024:02:29 14:01:25");
            }
            encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                return Photo.Sample(buffer.ToArray(), alpha ? "DSC_PRIVATE.png" : "DSC_PRIVATE.jpg",
                                    new DateTime(2024, 2, 29));
            }
        }

        static void CheckOffsets(string data)
        {
            var marker = Regex.Match(data, @"startxref\n(\d+)\n%%EOF\n$");
            Require(marker.Success, "Missing xref marker.");
            int index = Int32.Parse(marker.Groups[1].Value, CultureInfo.InvariantCulture);
            string[] table = data.Substring(index).Split('\n');
            Require(table[0] == "xref" && table[2] == "0000000000 65535 f ", "Wrong cross-reference offset.");
            int count = Int32.Parse(table[1].Split(' ')[1], CultureInfo.InvariantCulture);
            for (int id = 1; id < count; id++)
            {
                string entry = table[2 + id];
                int offset = Int32.Parse(entry.Substring(0, 10), CultureInfo.InvariantCulture);
                Require(entry.Length == 19 && data.IndexOf(id + " 0 obj\n", offset, StringComparison.Ordinal) == offset,
                        "Unresolvable PDF object " + id + ".");
            }
            foreach (Match match in Regex.Matches(data, @"/Length (\d+) >>\nstream\n"))
            {
                int end = match.Index + match.Length + Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                Require(data.IndexOf("\nendstream", end, StringComparison.Ordinal) == end, "Incorrect stream length.");
            }
        }

        static void CheckPictures(byte[] bytes, string data, Color background)
        {
            var pictures = Regex.Matches(data, @"/Subtype /Image [^\n]+/DCTDecode /Length (\d+) >>\nstream\n");
            Require(pictures.Count == 2, "Unexpected number of JPEG images.");
            for (int i = 0; i < pictures.Count; i++)
            {
                Match match = pictures[i];
                int size = Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                using (var buffer = new MemoryStream(bytes, match.Index + match.Length, size, false))
                {
                    var jpeg = new JpegBitmapDecoder(buffer, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    var bgr = new FormatConvertedBitmap(jpeg.Frames[0], PixelFormats.Bgr24, null, 0);
                    Require(bgr.PixelWidth == (i == 0 ? 240 : 360) && bgr.PixelHeight == 240,
                            "Wrong image resolution or hidden pixels retained outside the crop.");
                    if (i == 0)
                    {
                        Pixel(bgr, 15, background);
                        Pixel(bgr, 120, Colors.Red);
                        Pixel(bgr, 220, Color.FromRgb(10, 148, 30));
                    }
                    else
                    {
                        Pixel(bgr, 50, Colors.Blue);
                        Pixel(bgr, 300, Colors.Red);
                    }
                }
            }
        }

        static void Pixel(BitmapSource source, int x, Color expected)
        {
            var bgr = new byte[3];
            source.CopyPixels(new Int32Rect(x, 70, 1, 1), bgr, 3, 0);
            Require(Math.Abs(bgr[0] - expected.B) < 8 && Math.Abs(bgr[1] - expected.G) < 8 &&
                    Math.Abs(bgr[2] - expected.R) < 8, "Wrong orientation or alpha composite at x=" + x + ".");
        }

        sealed class ForwardStream : MemoryStream
        {
            public override bool CanSeek { get { return false; } }
            public override long Position
            {
                get { throw new NotSupportedException(); }
                set { throw new NotSupportedException(); }
            }
        }
    }
}
