using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class PhotosTests
    {
        static readonly DateTime CameraDate = new DateTime(2024, 2, 29, 14, 1, 25);

        static void Assert(bool value, string message)
        {
            if (!value) throw new Exception("Photo test failed. " + message);
        }

        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException e)
            {
                Assert(!String.IsNullOrWhiteSpace(e.Message), message + " must report a reason");
                return;
            }
            throw new Exception("Photo test accepted " + message);
        }

        static byte[] Image(BitmapEncoder encoder, int orientation, int w, int h)
        {
            int[] colors = { 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00 };
            int[] pixels = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    pixels[y * w + x] = colors[(y < h / 2 ? 0 : 2) + (x < w / 2 ? 0 : 1)] | (255 << 24);
            var source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            BitmapMetadata metadata = null;
            if (orientation > 0)
            {
                bool jpeg = encoder is JpegBitmapEncoder;
                metadata = new BitmapMetadata(jpeg ? "jpg" : "tiff");
                string prefix = jpeg ? "/app1/ifd/" : "/ifd/";
                metadata.SetQuery(prefix + "{ushort=274}", (ushort)orientation);
                metadata.SetQuery(prefix + "exif/{ushort=36867}", "2024:02:29 14:01:25");
            }
            encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        static string Corners(BitmapSource image)
        {
            Assert(image.IsFrozen, "unfrozen image");
            var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            byte[] pixel = new byte[4];
            string actual = "";
            foreach (int y in new[] { bitmap.PixelHeight / 4, 3 * bitmap.PixelHeight / 4 })
                foreach (int x in new[] { bitmap.PixelWidth / 4, 3 * bitmap.PixelWidth / 4 })
                {
                    bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
                    actual += pixel[2] > 127 ? (pixel[1] > 127 ? "D" : "A") : (pixel[1] > 127 ? "B" : "C");
                }
            return actual;
        }

        static string Turn(string corners)
        {
            return new string(new[] { corners[2], corners[0], corners[3], corners[1] });
        }

        static void CheckOrientation(string file, BitmapEncoder encoder, int orientation)
        {
            File.WriteAllBytes(file, Image(encoder, orientation, 480, 320));
            Photo p = Photo.Load(file);
            Assert(p.Path == Path.GetFullPath(file) && p.Name == Path.GetFileName(file), "file identity");
            Assert(p.Taken == CameraDate && p.Created == File.GetCreationTime(file), "original capture time for " + p.Name);
            Assert(!p.Picked && p.Note == "" && p.Rotation == 0, "initial state");
            bool swapped = orientation >= 5;
            Assert(p.PixelWidth == (swapped ? 320 : 480) && p.PixelHeight == (swapped ? 480 : 320), "source dimensions");
            Assert(Math.Max(p.Thumbnail.PixelWidth, p.Thumbnail.PixelHeight) == 380, "thumbnail size");
            string expected = new[] { "", "ABCD", "BADC", "DCBA", "CDAB", "ACBD", "CADB", "DBCA", "BDAC" }[orientation];
            Assert(Corners(p.Thumbnail) == expected, "thumbnail EXIF " + orientation + " got " + Corners(p.Thumbnail));
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            for (int turn = 0; turn < 4; turn++)
            {
                p.Rotation = turn * 90;
                BitmapSource image = p.Decode(240);
                Assert(image.PixelWidth == (swapped ? 160 : 240) && image.PixelHeight == (swapped ? 240 : 160), "export dimensions");
                Assert(Corners(image) == expected, "export EXIF " + orientation + " + " + p.Rotation + " got " + Corners(image));
                expected = Turn(expected);
                swapped = !swapped;
            }
            p.Rotation = -90;
            BitmapSource decoded = p.Decode(1000);
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            File.Delete(file);
            Assert(Corners(decoded) == Turn(Turn(Turn(expected))), "negative rotation after file deletion");
            Assert(Corners(p.Thumbnail) == expected, "thumbnail must remain unedited");
            Reject(delegate { p.Decode(256); }, "missing original");
        }

        static void CheckNames(byte[] bytes)
        {
            string[] names = { "F0", "F00", "f1-2", "f01-2", "F1-03", "f1-10", "f2", "F10",
                "f999999999999999999999999999", "f1000000000000000000000000000", "G" };
            Photo[] photos = new Photo[names.Length];
            for (int i = 0; i < names.Length; i++)
                photos[i] = Photo.Sample(bytes, names[i], CameraDate);
            for (int i = 0; i < names.Length; i++)
                for (int j = 0; j < names.Length; j++)
                    Assert(Math.Sign(Photo.CompareNames(photos[i], photos[j])) == Math.Sign(i - j),
                        "natural order " + names[i] + " and " + names[j]);
        }

        static void CheckTransparency()
        {
            var frame = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
                new byte[] { 0, 0, 0, 0, 0, 0, 255, 128 }, 8);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                var photo = Photo.Sample(stream.ToArray(), "overlay.png", CameraDate);
                photo.Rotation = 90;
                var rotated = new FormatConvertedBitmap(photo.Decode(80), PixelFormats.Bgra32, null, 0);
                var pixels = new byte[8];
                rotated.CopyPixels(pixels, 4, 0);
                Assert(rotated.PixelHeight == 2 && pixels[3] == 0 && pixels[7] == 128, "preserve alpha after rotation");
            }
        }

        static void CheckCrop(byte[] bytes)
        {
            Photo p = Photo.Sample(bytes, "crop.png", CameraDate);
            Assert(p.CropX == 0.5 && p.CropY == 0.5, "default crop center");
            p.CropX = 0.125;
            p.CropY = 0.25;
            var copy = p.Copy();
            copy.TurnClockwise();
            Assert(copy.CropX == 0.75 && copy.CropY == 0.125 && copy.Rotation == 90, "clockwise crop transform");
            Assert(p.CropX == 0.125 && p.CropY == 0.25 && p.Rotation == 0, "snapshot crop isolation");
            for (int i = 0; i < 3; i++) copy.TurnClockwise();
            Assert(copy.CropX == p.CropX && copy.CropY == p.CropY && copy.Rotation == 0, "full turn crop");
            copy.CropX = -10;
            copy.CropY = 15;
            Assert(copy.CropX == 0 && copy.CropY == 1, "clamped crop");
            copy.Rotation = -90;
            copy.TurnClockwise();
            Assert(copy.CropX == 0 && copy.CropY == 0 && copy.Rotation == 0, "negative rotation and edge alignment");
            copy.CropX = Double.NaN;
            copy.CropY = Double.PositiveInfinity;
            Assert(copy.CropX == 0.5 && copy.CropY == 1, "nonfinite crop bounds");
        }

        static void CheckSourceChanges(string file)
        {
            byte[] original = Image(new JpegBitmapEncoder(), 1, 64, 32);
            byte[] mirror = Image(new JpegBitmapEncoder(), 2, 64, 32);
            byte[] portrait = Image(new JpegBitmapEncoder(), 1, 32, 64);
            int length = Math.Max(original.Length, Math.Max(mirror.Length, portrait.Length));
            Array.Resize(ref original, length);
            Array.Resize(ref mirror, length);
            Array.Resize(ref portrait, length);
            DateTime stamp = new DateTime(2025, 1, 17, 12, 0, 0, DateTimeKind.Utc);
            File.WriteAllBytes(file, original);
            File.SetLastWriteTimeUtc(file, stamp);
            Photo p = Photo.Load(file).Copy();
            File.SetLastWriteTimeUtc(file, stamp.AddHours(1));
            Reject(delegate { p.Decode(64); }, "updated timestamp");
            File.WriteAllBytes(file, mirror);
            File.SetLastWriteTimeUtc(file, stamp);
            Reject(delegate { p.Decode(64); }, "different EXIF orientation at identical dimensions");
            File.WriteAllBytes(file, portrait);
            File.SetLastWriteTimeUtc(file, stamp);
            Reject(delegate { p.Decode(64); }, "different dimensions at identical byte length");
            Array.Resize(ref original, length + 1);
            File.WriteAllBytes(file, original);
            File.SetLastWriteTimeUtc(file, stamp);
            Reject(delegate { p.Decode(64); }, "different file length");
            Array.Resize(ref original, length);
            File.WriteAllBytes(file, original);
            File.SetLastWriteTimeUtc(file, stamp);
            Assert(Corners(p.Decode(64)) == "ABCD", "restored original");
        }

        public static void Run()
        {
            foreach (string ext in new[] { "jpg", "jpeg", "jfif", "png", "bmp", "gif", "tiff", "tif", "webp", "heic", "heif", "avif" })
                Assert(Photo.Supports("Test." + ext.ToUpperInvariant()), "file extension " + ext);
            Assert(!Photo.Supports(null) && !Photo.Supports("x.txt") && !Photo.Supports("y.png.bak"), "filter");
            string dir = Path.Combine("work", "photos", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string jpg = Path.Combine(dir, "gâteau 2.jpg"), tif = Path.Combine(dir, "scan.tif");
            try
            {
                for (int i = 1; i <= 8; i++) CheckOrientation(jpg, new JpegBitmapEncoder(), i);
                CheckOrientation(tif, new TiffBitmapEncoder(), 6);
                CheckSourceChanges(jpg);
                File.WriteAllBytes(jpg, new byte[0]);
                Reject(delegate { Photo.Load(jpg); }, "empty file");
                File.WriteAllBytes(jpg, new byte[] { 1, 2, 3, 4 });
                Reject(delegate { Photo.Load(jpg); }, "malformed image");
                File.WriteAllBytes(jpg, Image(new JpegBitmapEncoder(), 0, 64, 32));
                Assert(Photo.Load(jpg).Taken == null, "no fabricated capture date");
                var twoPages = new TiffBitmapEncoder();
                twoPages.Frames.Add(BitmapFrame.Create(BitmapSource.Create(36, 18, 96, 96, PixelFormats.Bgr32, null, new int[648], 144)));
                File.WriteAllBytes(tif, Image(twoPages, 0, 64, 64));
                Photo first = Photo.Load(tif);
                Assert(first.PixelWidth == 36 && first.Decode(100).PixelHeight == 18, "first frame of a multipage TIFF");
            }
            finally
            {
                File.Delete(jpg);
                File.Delete(tif);
                Directory.Delete(dir);
            }
            CheckTransparency();
            byte[] enormous = Image(new BmpBitmapEncoder(), 0, 100001, 1);
            Reject(delegate { Photo.Sample(enormous, "oversized.bmp", CameraDate); }, "image wider than 100000 pixels");
            foreach (BitmapEncoder encoder in new BitmapEncoder[] { new PngBitmapEncoder(), new GifBitmapEncoder(), new BmpBitmapEncoder() })
            {
                byte[] bytes = Image(encoder, 0, 64, 32);
                Photo p = Photo.Sample(bytes, "sample", CameraDate);
                Array.Clear(bytes, 0, bytes.Length);
                Assert(p.Path == null && p.Taken == CameraDate && p.Created == CameraDate, "embedded image dates");
                Assert(p.Thumbnail.PixelWidth == 64 && p.Thumbnail.PixelHeight == 32, "no upsampling");
                Photo copy = p.Copy();
                copy.Note = "test";
                copy.Picked = true;
                copy.Rotation = 90;
                Assert(copy.Thumbnail == p.Thumbnail && !p.Picked && p.Note == "" && p.Rotation == 0, "independent edits");
                Assert(Corners(copy.Decode(256)) == "CADB", "rotated sample");
                Assert(copy.Decode(1).PixelWidth == 1, "one-pixel decode");
            }
            byte[] png = Image(new PngBitmapEncoder(), 0, 24, 16);
            CheckCrop(png);
            CheckNames(png);
            Exception error = null;
            Photo other = null;
            Thread worker = new Thread(delegate()
            {
                try { other = Photo.Sample(png, "other", CameraDate); }
                catch (Exception ex) { error = ex; }
            });
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            worker.Join();
            if (error != null) throw error;
            Assert(Corners(other.Thumbnail) == "ABCD" && Corners(other.Decode(128)) == "ABCD", "frozen worker result");
        }

#if PHOTOS_TEST_MAIN
        [STAThread]
        public static void Main()
        {
            try { Run(); Console.WriteLine("Photo tests passed."); }
            catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
        }
#endif
    }
}
