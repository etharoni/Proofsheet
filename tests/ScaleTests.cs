using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class ScaleTests
    {
        const int Count = 500;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        public static void Run() { Run(null); }

        public static void Run(Action<string> verifyPdf)
        {
            string root = Path.GetFullPath(Path.Combine("work", "scale", "run-" + Guid.NewGuid().ToString("N")));
            string folder = Path.Combine(root, "Camera roll");
            string projectFile = Path.Combine(root, "Review.proofsheet");
            string pdf = Path.Combine(root, "Review.pdf");
            var created = new List<string>();
            var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var timestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(folder);
            try
            {
                var project = new Project { Settings = new Options {
                    Paper = 1, Landscape = false, Columns = 5, Rows = 8, Margin = 24, Gap = 6,
                    Title = "Client proofs", Footer = "Batch 05", Size = 8, Fill = true,
                    Caption = 0, Numbers = true, PageNumbers = true, ProofBoxes = true
                } };
                var timer = Stopwatch.StartNew();
                var total = Stopwatch.StartNew();
                Report("Baseline", timer);
                long bytes = 0;
                var buffers = new int[5][];
                for (int i = 1; i <= Count; i++)
                {
                    string path = Path.Combine(folder, Filename(i));
                    using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created.Add(path);
                        WriteFixture(stream, i, buffers);
                        bytes += stream.Length;
                    }
                    originals.Add(path, Digest(path));
                    timestamps.Add(path, File.GetLastWriteTimeUtc(path));
                }
                Require(originals.Values.Distinct().Count() == Count, "Duplicate fixture content.");
                Report("Generated 500 distinct local originals (" + bytes + " bytes)", timer);
                for (int i = 1; i <= Count; i++)
                {
                    Photo photo = Photo.Load(Path.Combine(folder, Filename(i)));
                    Require(photo.Thumbnail.IsFrozen && Math.Max(photo.Thumbnail.PixelWidth, photo.Thumbnail.PixelHeight) <= 380,
                            "Thumbnail is oversized or not portable across threads.");
                    if (i % 7 == 0 && i % 10 != 0)
                        Require(photo.Taken == new DateTime(2026, 3, 17, 14, 2, 0), "Missing EXIF capture time.");
                    if (i == 7)
                        Require(photo.PixelWidth == 480 && photo.PixelHeight == 360, "EXIF rotation was missed.");
                    photo.Picked = i % 5 == 0;
                    photo.Note = "Caf\u00e9 " + i.ToString(Invariant);
                    photo.Rotation = (i % 4) * 90;
                    photo.CropX = (i % 4) / 4.0;
                    photo.CropY = 1 - (i % 3) / 4.0;
                    project.Photos.Add(photo);
                }
                Report("Loaded all source images", timer);
                CheckLimit(project, projectFile);
                Output.Atomic(projectFile, project.Photos, ".proofsheet", CancellationToken.None,
                    output => ProjectFile.Save(output, project, projectFile));
                created.Add(projectFile);
                var saved = File.ReadAllText(projectFile);
                Require(!saved.Contains("run-") && saved.Contains("Camera roll"), "Expected relative source paths.");
                Report("Saved project (" + new FileInfo(projectFile).Length + " bytes)", timer);

                var warnings = new List<string>();
                int loaded = 0;
                Project reopened = ProjectFile.Open(projectFile, null, (done, n) =>
                    Require(done == ++loaded && n == Count, "Reopen progress skipped a source."),
                    CancellationToken.None, warnings);
                Require(loaded == Count && warnings.Count == 0 && reopened.Photos.Count == Count, "Incomplete project reload.");
                Require(reopened.Settings.ProofBoxes && reopened.Settings.Rows == 8 && reopened.Settings.Columns == 5 &&
                        !reopened.Settings.Landscape && reopened.Settings.Paper == 1, "Settings failed to round-trip.");
                for (int i = 0; i < Count; i++)
                {
                    var a = project.Photos[i];
                    var b = reopened.Photos[i];
                    Require(a.Path == b.Path && a.Name == b.Name && a.Taken == b.Taken && a.Note == b.Note &&
                            a.CropX == b.CropX && a.CropY == b.CropY && a.Rotation == b.Rotation && a.Picked == b.Picked,
                            "Edited source metadata changed on reload at " + i);
                }
                project.Photos.Clear();
                Report("Reopened project and verified all photo edits", timer);
                CheckPages(reopened);
                Report("Checked 13 layouts and 500 checkboxes", timer);
                int exported = 0;
                Output.Export(reopened.Copy(), pdf, OutputKind.Pdf, 300, -1, (done, n) =>
                    Require(done == ++exported && n == Count, "Export progress skipped a source."), CancellationToken.None);
                created.Add(pdf);
                Require(exported == Count, "Export stopped early.");
                Report("Wrote 300 dpi PDF (" + new FileInfo(pdf).Length + " bytes)", timer);
                CheckPdf(pdf);
                foreach (var pair in originals)
                    Require(Digest(pair.Key) == pair.Value && File.GetLastWriteTimeUtc(pair.Key) == timestamps[pair.Key],
                            "Source file changed during processing.");
                Require(Directory.GetFiles(root).Length == 2 && Directory.GetFiles(folder).Length == Count,
                        "Unexpected leftover files.");
                Report("Verified PDF and 500 original digests and timestamps", timer);
                Console.WriteLine("Scale test elapsed: {0} ms before independent reader and cleanup.", total.ElapsedMilliseconds);
                if (verifyPdf != null) verifyPdf(pdf);
            }
            finally
            {
                foreach (string path in created) File.Delete(path);
                Directory.Delete(folder, false);
                Directory.Delete(root, false);
            }
        }

        static void CheckLimit(Project project, string path)
        {
            var tooMany = project.Copy();
            tooMany.Photos.Add(tooMany.Photos[0].Copy());
            using (var output = new MemoryStream())
            {
                bool rejected = false;
                try { ProjectFile.Save(output, tooMany, path); }
                catch (InvalidDataException) { rejected = true; }
                Require(rejected && output.Length == 0, "A project over 500 images must fail before writing.");
            }
        }

        static void CheckPages(Project project)
        {
            var pages = Layout.All(project);
            Require(pages.Count == 13, "Incorrect page count.");
            int frame = 0;
            foreach (var page in pages)
            {
                int expected = Math.Min(Count - frame, 40);
                Require(page.Images.Count == expected && page.Checks.Count == expected &&
                        Math.Abs(page.Width - 595.27559) < .001 && Math.Abs(page.Height - 841.88976) < .001,
                        "Incorrect A4 page geometry or number of controls.");
                for (int i = 0; i < expected; i++)
                {
                    var check = page.Checks[i];
                    Require(page.Images[i].Index == frame && page.Images[i].Photo.Name == Filename(frame + 1) &&
                            check.Name == "Pick_" + (frame + 1).ToString("D4", Invariant) &&
                            check.Bounds.Top >= page.Images[i].Clip.Bottom && check.Bounds.Right <= page.Width &&
                            check.Bounds.Bottom <= page.Height, "Invalid image, order or checkbox geometry.");
                    frame++;
                }
            }
            Require(frame == Count && pages.Last().Images.Count == 20 &&
                    pages.Last().Labels.Any(l => l.Text == "13 / 13") &&
                    pages.Last().Labels.Any(l => l.Text == Filename(Count)), "The final page is incomplete.");
        }

        static void CheckPdf(string path)
        {
            string text = Encoding.ASCII.GetString(File.ReadAllBytes(path));
            Require(text.StartsWith("%PDF-1.") && text.EndsWith("%%EOF\n") && text.Contains("/AcroForm ") &&
                    Regex.Matches(text, "/Type /Page /").Count == 13 && Regex.Matches(text, "/Subtype /Image ").Count == Count,
                    "Incomplete PDF page or image data.");
            var names = Regex.Matches(text, @"/T \(Pick_(\d{4})\)");
            Require(names.Count == Count && Regex.Matches(text, "/Subtype /Widget /FT /Btn ").Count == Count,
                    "Missing or extra PDF checkbox fields.");
            for (int i = 0; i < Count; i++)
                Require(names[i].Groups[1].Value == (i + 1).ToString("D4", Invariant), "Wrong checkbox ordering.");
        }

        static string Filename(int i)
        {
            return "F" + i.ToString("D4", Invariant) + (i % 10 == 0 ? ".png" : ".jpg");
        }

        static void WriteFixture(Stream output, int i, int[][] buffers)
        {
            int[] widths = { 320, 480, 360, 640, 384 };
            int[] heights = { 240, 320, 480, 360, 384 };
            int w = widths[i % widths.Length], h = heights[i % heights.Length];
            bool png = i % 10 == 0;
            int slot = i % widths.Length;
            var pixels = buffers[slot] ?? (buffers[slot] = new int[w * h]);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int r = 32 + ((x * 123 / w + i * 17) % 192);
                    int g = 20 + ((y * 186 / h + i * 71) % 211);
                    int b = 26 + ((x / 35 + y / 29 + i) % 5) * 45;
                    int a = png && x < w / 8 ? 136 : 255;
                    pixels[y * w + x] = (a << 24) | (r << 16) | (g << 8) | b;
                }
            var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            BitmapEncoder encoder = png ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 88 };
            BitmapMetadata metadata = null;
            if (!png && i % 7 == 0)
            {
                metadata = new BitmapMetadata("jpg");
                metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
                metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:03:17 14:02:00");
            }
            encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
            encoder.Save(output);
        }

        static string Digest(string path)
        {
            using (var algorithm = SHA256.Create())
            using (var source = File.OpenRead(path))
                return BitConverter.ToString(algorithm.ComputeHash(source));
        }

        static void Report(string label, Stopwatch timer)
        {
            using (var process = Process.GetCurrentProcess())
                Console.WriteLine("{0}: {1} ms, resident {2} MiB, peak {3} MiB, private {4} MiB, managed {5} MiB, gen2 collections {6}",
                    label, timer.ElapsedMilliseconds, process.WorkingSet64 / 1048576, process.PeakWorkingSet64 / 1048576,
                    process.PrivateMemorySize64 / 1048576, GC.GetTotalMemory(false) / 1048576, GC.CollectionCount(2));
            timer.Restart();
        }

        static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Scale test failed. " + message);
        }
    }
}
