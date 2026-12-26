using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class RenderTests
    {
        private static readonly Color[] Swatches = { Colors.Red, Colors.Lime, Colors.Blue, Colors.Gold };

        public static void Run()
        {
            Photo photo = Sample(false);
            int[][] corners = {
                new[] { 0, 1, 2, 3 }, new[] { 2, 0, 3, 1 },
                new[] { 3, 2, 1, 0 }, new[] { 1, 3, 0, 2 }
            };
            for (int turn = 0; turn < 4; turn++)
            {
                photo.Rotation = turn * 90;
                SheetPage page = TestPage(photo);
                foreach (bool preview in new[] { true, false })
                {
                    BitmapSource image = SheetRenderer.Bitmap(page, 144, preview);
                    Require(image.IsFrozen, "Bitmap must be usable by the UI thread.");
                    Require(image.PixelWidth == 288 && image.PixelHeight == 288, "Incorrect point-to-pixel scale.");
                    Require(image.DpiX == 144 && image.DpiY == 144, "Incorrect bitmap DPI.");
                    Rect box = page.Images[0].Draw;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        int x = (int)(2 * (box.X + (corner % 2 == 0 ? 0.25 : 0.75) * box.Width));
                        int y = (int)(2 * (box.Y + (corner < 2 ? 0.25 : 0.75) * box.Height));
                        CheckPixel(image, x, y, Swatches[corners[turn][corner]], 2);
                    }
                    CheckPixel(image, 50, 50, Colors.Magenta, 1);
                    CheckPixel(image, 1, 1, Colors.WhiteSmoke, 1);
                    CheckPixel(image, 287, 287, Colors.WhiteSmoke, 1);
                    CheckCaption(image);
                }

                var cropped = new SheetPage { Width = 120, Height = 120 };
                cropped.Images.Add(new SheetImage {
                    Photo = photo,
                    Draw = turn % 2 == 0 ? new Rect(-60, 0, 240, 120) : new Rect(0, -60, 120, 240),
                    Clip = new Rect(30, 30, 60, 60)
                });
                var detail = SheetRenderer.Bitmap(cropped, 300, false);
                for (int corner = 0; corner < 4; corner++)
                    CheckPixel(detail, corner % 2 == 0 ? 187 : 312, corner < 2 ? 187 : 312,
                               Swatches[corners[turn][corner]], 2);
                CheckPixel(detail, 124, 250, Colors.White, 0);
            }

            var iso = new SheetPage { Width = 210 * 72 / 25.4, Height = 297 * 72 / 25.4 };
            var drawing = SheetRenderer.Draw(iso, 300, false);
            Require(Math.Abs(drawing.ContentBounds.Width - iso.Width) < 0.001 &&
                    Math.Abs(drawing.ContentBounds.Height - iso.Height) < 0.001,
                    "Print visual must retain its geometry in points.");
            BitmapSource paper = SheetRenderer.Bitmap(iso, 96, true);
            Require(paper.PixelWidth == 794 && paper.PixelHeight == 1123, "A4 size must round to the nearest pixel.");
            CheckPixel(paper, 793, 1122, Colors.White, 0);

            foreach (bool png in new[] { true, false })
                using (var stream = new MemoryStream())
                {
                    SheetRenderer.WriteImage(stream, TestPage(photo), 300, png);
                    Require(stream.CanWrite && stream.Length > 0, "Export must leave the caller's stream open.");
                    stream.Position = 0;
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    Require(png ? decoder is PngBitmapDecoder : decoder is JpegBitmapDecoder, "Wrong image format.");
                    BitmapSource frame = decoder.Frames[0];
                    Require(frame.PixelWidth == 600 && frame.PixelHeight == 600, "Incorrect export dimensions.");
                    Require(Math.Abs(frame.DpiX - 300) < 0.03 && Math.Abs(frame.DpiY - 300) < 0.03,
                            "Export is missing print resolution metadata.");
                    var pixels = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    CheckPixel(pixels, 150, 200, Colors.Lime, png ? 2 : 8);
                }

            var cancelled = new CancellationToken(true);
            Expect<OperationCanceledException>(() => SheetRenderer.Draw(iso, 72, false, cancelled));
            Expect<OperationCanceledException>(() => SheetRenderer.Bitmap(iso, 72, true, cancelled));
            using (var output = new MemoryStream())
            {
                Expect<OperationCanceledException>(() => SheetRenderer.WriteImage(output, iso, 72, true, cancelled));
                Require(output.Length == 0, "Cancelled export wrote data.");
            }
            Expect<ArgumentOutOfRangeException>(() => SheetRenderer.Bitmap(iso, 0, true));
            Expect<ArgumentException>(() => SheetRenderer.Bitmap(new SheetPage(), 72, true));
            Expect<ArgumentException>(() => SheetRenderer.Bitmap(iso, 5000, false));
            CheckPrintLayout(photo);
            CheckWorkerAndArchive(TestPage(photo));
            CheckFullBleed();
        }

        private static void CheckWorkerAndArchive(SheetPage page)
        {
            using (var archive = new MemoryStream())
            {
                var preview = Task.Run(() => {
                    using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, true))
                        foreach (bool png in new[] { true, false })
                        {
                            var entry = zip.CreateEntry(png ? "page.png" : "page.jpg", CompressionLevel.NoCompression);
                            using (var output = entry.Open())
                                SheetRenderer.WriteImage(output, page, 72, png);
                        }
                    return SheetRenderer.Bitmap(page, 144, true);
                }).GetAwaiter().GetResult();
                CheckPixel(preview, 72, 96, Colors.Lime, 2);
                archive.Position = 0;
                using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, true))
                {
                    Require(zip.Entries.Count == 2, "Missing image in ZIP.");
                    foreach (var entry in zip.Entries)
                        using (var input = entry.Open())
                        using (var data = new MemoryStream())
                        {
                            input.CopyTo(data);
                            data.Position = 0;
                            var frame = BitmapFrame.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                            Require(frame.PixelWidth == 144 && frame.PixelHeight == 144, "ZIP image size changed.");
                        }
                }
            }
        }

        private static void CheckPrintLayout(Photo photo)
        {
            photo.Rotation = 270;
            var pages = new[] { TestPage(photo), new SheetPage { Width = 288, Height = 144 } };
            var paper = new Size(320, 440);
            var paginator = new SheetPaginator(pages, paper, new Rect(10, 20, 288, 384));
            Require(paginator.IsPageCountValid && paginator.PageCount == 2, "Printer page count is incorrect.");
            Require(paginator.Source.DocumentPaginator == paginator, "Printer lost its source.");
            using (var print = paginator.GetPage(0))
            {
                Require(print.Size == paper, "Physical page size was changed.");
                Require(print.ContentBox == new Rect(10, 68, 288, 288),
                        "Sheet should be centered inside asymmetric printer margins.");
                var proof = new RenderTargetBitmap(320, 440, 96, 96, PixelFormats.Pbgra32);
                proof.Render(print.Visual);
                CheckPixel(proof, 82, 164, Colors.Lime, 2);
                CheckPixel(proof, 11, 69, Colors.WhiteSmoke, 1);
                CheckPixel(proof, 9, 100, Color.FromArgb(0, 0, 0, 0), 0);
                CheckPixel(proof, 100, 356, Color.FromArgb(0, 0, 0, 0), 0);
            }
            using (var second = paginator.GetPage(1))
                Require(second.ContentBox == new Rect(10, 140, 288, 144), "Landscape sheet should retain its aspect ratio.");
            Require(paginator.GetPage(2) == DocumentPage.Missing, "Missing print page was not signaled.");
            Expect<ArgumentOutOfRangeException>(() => paginator.GetPage(-1));
            paginator.PageSize = new Size(640, 880);
            using (var larger = paginator.GetPage(0))
                Require(larger.ContentBox == new Rect(20, 136, 576, 576), "Changed size lost margins.");

            var fallback = new SheetPaginator(pages, paper, Rect.Empty);
            using (var noMetrics = fallback.GetPage(1))
                Require(noMetrics.ContentBox == new Rect(0, 140, 320, 160), "Missing printer metrics fallback failed.");
            Expect<ArgumentOutOfRangeException>(() => new SheetPaginator(pages, new Size(), Rect.Empty));
        }

        private static void CheckFullBleed()
        {
            var photo = Sample(true);
            var page = new SheetPage { Width = 103.7, Height = 73.8, Background = Colors.Cyan };
            double w = page.Width / 7, h = page.Height / 6;
            for (int row = 0; row < 6; row++)
                for (int column = 0; column < 7; column++)
                {
                    var copy = photo.Copy();
                    copy.Rotation = ((row + column) % 4) * 90;
                    Rect clip = new Rect(column * w, row * h, w, h);
                    Rect draw = copy.Rotation % 180 == 0
                        ? new Rect(clip.Left + w / 2 - h, clip.Top, h * 2, h)
                        : new Rect(clip.Left, clip.Top + h / 2 - w, w, w * 2);
                    page.Images.Add(new SheetImage { Photo = copy, Clip = clip, Draw = draw });
                }
            foreach (int dpi in new[] { 72, 138, 300 })
            {
                var image = SheetRenderer.Bitmap(page, dpi, dpi != 300);
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                for (int i = 0; i < pixels.Length; i += 4)
                    if (pixels[i] != 0 || pixels[i + 1] != 0 || pixels[i + 2] != 255 || pixels[i + 3] != 255)
                        throw new InvalidOperationException("A full-bleed grid exposed a seam at " + dpi + " DPI.");
            }
        }

        private static Photo Sample(bool solidRed)
        {
            int w = solidRed ? 64 : 960, h = w / 2;
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color color = solidRed ? Colors.Red : Swatches[(y < h / 2 ? 0 : 2) + (x < w / 2 ? 0 : 1)];
                    int i = (y * w + x) * 4;
                    pixels[i] = color.B;
                    pixels[i + 1] = color.G;
                    pixels[i + 2] = color.R;
                    pixels[i + 3] = 255;
                }
            var data = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(data));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return Photo.Sample(stream.ToArray(), "corners.png", new DateTime(2020, 1, 1));
            }
        }

        private static SheetPage TestPage(Photo photo)
        {
            var page = new SheetPage { Width = 144, Height = 144, Background = Colors.WhiteSmoke };
            bool tall = photo.Rotation % 180 != 0;
            var box = new Rect(24, 24, tall ? 48 : 96, tall ? 96 : 48);
            Rect clip = box;
            clip.Inflate(-box.Width / 8, -box.Height / 8);
            page.Rules.Add(new SheetRule { Bounds = box, Color = Colors.Magenta });
            page.Images.Add(new SheetImage { Photo = photo, Draw = box, Clip = clip });
            page.Labels.Add(new SheetText { Text = "A/12", X = 8, Y = 122, Size = 10 });
            return page;
        }

        private static void CheckCaption(BitmapSource image)
        {
            var area = new Int32Rect(12, 240, 80, 40);
            var pixels = new byte[area.Width * area.Height * 4];
            image.CopyPixels(area, pixels, area.Width * 4, 0);
            int ink = 0;
            for (int i = 0; i < pixels.Length; i += 4)
                if (pixels[i] < 150 && pixels[i + 1] < 150 && pixels[i + 2] < 150) ink++;
            Require(ink > 15, "Caption was not drawn in the expected region.");
        }

        private static void CheckPixel(BitmapSource bitmap, int x, int y, Color color, int tolerance)
        {
            var data = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), data, 4, 0);
            Require(Math.Abs(data[0] - color.B) <= tolerance && Math.Abs(data[1] - color.G) <= tolerance &&
                    Math.Abs(data[2] - color.R) <= tolerance && data[3] == color.A,
                    String.Format("Pixel ({0}, {1}) expected {2}, received BGRA {3}.",
                                  x, y, color, BitConverter.ToString(data)));
        }

        private static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("Missing " + typeof(T).Name);
        }

        private static void Require(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
    }
}
