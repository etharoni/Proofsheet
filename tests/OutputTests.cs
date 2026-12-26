using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class OutputTests
    {
        static readonly Color[] ColorsByPage = { Colors.Red, Colors.Lime, Colors.Blue };
        const string Previous = "Previously confirmed destination";

        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("Output test failed. " + message);
        }

        static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Output test expected " + typeof(T).Name);
        }

        sealed class Scratch : IDisposable
        {
            readonly string root = Path.GetFullPath(Path.Combine("work", "output", Guid.NewGuid().ToString("N")));
            readonly List<string> files = new List<string>();
            readonly string unrelated;

            public Scratch()
            {
                Directory.CreateDirectory(root);
                unrelated = Name(".proofsheet-unrelated.tmp");
                File.WriteAllText(unrelated, Previous);
            }

            public string Name(string leaf)
            {
                string file = Path.Combine(root, leaf);
                files.Add(file);
                return file;
            }

            public void CheckCleanup()
            {
                Check(Directory.GetFiles(root).All(file => files.Contains(file, StringComparer.OrdinalIgnoreCase)) &&
                      File.ReadAllText(unrelated) == Previous, "a temporary file leaked or another writer's file changed");
            }

            public void Dispose()
            {
                foreach (string file in files) File.Delete(file);
                if (Directory.GetFileSystemEntries(root).Length == 0) Directory.Delete(root);
            }
        }

        static byte[] Picture(Color color)
        {
            int pixel = color.R << 16 | color.G << 8 | color.B;
            var source = BitmapSource.Create(140, 100, 96, 96, PixelFormats.Bgr32, null,
                Enumerable.Repeat(pixel, 14000).ToArray(), 560);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new MemoryStream()) { png.Save(stream); return stream.ToArray(); }
        }

        static void CheckImage(Stream stream, OutputKind format, Color expected)
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check(format == OutputKind.Png ? decoder is PngBitmapDecoder : decoder is JpegBitmapDecoder, "wrong image format");
            var bitmap = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgr24, null, 0);
            Check(bitmap.PixelWidth == 504 && bitmap.PixelHeight == 360 &&
                Math.Abs(bitmap.DpiX - 72) < .03 && Math.Abs(bitmap.DpiY - 72) < .03, "wrong physical size");
            byte[] bgr = new byte[3];
            bitmap.CopyPixels(new Int32Rect(252, 180, 1, 1), bgr, 3, 0);
            Check(Math.Abs(bgr[2] - expected.R) <= 5 && Math.Abs(bgr[1] - expected.G) <= 5 &&
                  Math.Abs(bgr[0] - expected.B) <= 5, "wrong page or page order");
        }

        static void Export(Project project, string path, OutputKind format, int index, int expectedCount)
        {
            int count = 0;
            Output.Export(project, path, format, 72, index, (done, total) =>
                Check(done == ++count && total == expectedCount, "progress order or total"), CancellationToken.None);
            Check(count == expectedCount, "missing progress callback");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }

        static void CheckExports(Scratch scratch, Project project)
        {
            string pdf = scratch.Name("contact sheet.PDF");
            File.WriteAllText(pdf, Previous);
            foreach (int index in new[] { -1, 1 })
            {
                int count = index < 0 ? 3 : 1;
                Export(project, pdf, OutputKind.Pdf, index, count);
                string body = Encoding.ASCII.GetString(File.ReadAllBytes(pdf));
                Check(body.StartsWith("%PDF-1.") && body.EndsWith("%%EOF\n") &&
                      body.Contains("/Count " + count + " ") && body.Contains("/MediaBox [0 0 504 360]"),
                      "incomplete PDF or wrong selected pages");
            }
            foreach (OutputKind format in new[] { OutputKind.Png, OutputKind.Jpeg })
            {
                string extension = format == OutputKind.Png ? ".png" : ".jpg";
                string single = scratch.Name("selected" + extension.ToUpperInvariant());
                Export(project, single, format, 1, 1);
                using (var input = File.OpenRead(single)) CheckImage(input, format, ColorsByPage[1]);

                var picks = project.Copy();
                picks.Settings.OnlyPicks = true;
                Export(picks, single, format, -1, 1);
                using (var input = File.OpenRead(single)) CheckImage(input, format, ColorsByPage[2]);

                string archive = scratch.Name(format + ".zip");
                Export(project, archive, format, -1, 3);
                using (var input = File.OpenRead(archive))
                using (var zip = new ZipArchive(input, ZipArchiveMode.Read))
                {
                    Check(zip.Entries.Count == 3, "missing or extra archive entries");
                    for (int i = 0; i < 3; i++)
                    {
                        var entry = zip.Entries[i];
                        Check(entry.FullName == "Page-" + (i + 1).ToString("D3") + extension, "unexpected archive name");
                        using (var entryStream = entry.Open())
                        using (var image = new MemoryStream())
                        {
                            entryStream.CopyTo(image);
                            image.Position = 0;
                            CheckImage(image, format, ColorsByPage[i]);
                        }
                    }
                }
            }
            scratch.CheckCleanup();
        }

        static void CheckWorkerExport(Scratch scratch, Project project)
        {
            var snapshot = project.Copy();
            snapshot.Settings.Columns = 2;
            snapshot.Settings.Title = "Caf\u00e9 proofs";
            snapshot.Settings.Footer = "Round one";
            snapshot.Settings.Caption = 5;
            snapshot.Settings.PageNumbers = true;
            snapshot.Photos[0].Note = "Custom caption";
            string pdf = scratch.Name("worker.pdf"), zip = scratch.Name("worker.zip");
            Task.Run(() =>
            {
                Export(snapshot, pdf, OutputKind.Pdf, -1, 3);
                Export(snapshot, zip, OutputKind.Png, -1, 2);
            }).GetAwaiter().GetResult();
            string body = Encoding.ASCII.GetString(File.ReadAllBytes(pdf));
            Check(body.Contains("/Count 2 ") && body.Contains("/ToUnicode "), "worker PDF lost pages or text");
            using (var file = File.OpenRead(zip))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
                Check(archive.Entries.Count == 2, "worker skipped the partially filled page");
            scratch.CheckCleanup();
        }

        static void CheckFailures(Scratch scratch, Project project)
        {
            var none = CancellationToken.None;
            var hidden = project.Copy();
            hidden.Settings.OnlyPicks = true;
            string original = project.Photos[0].Path;
            string alias = Path.Combine(Path.GetDirectoryName(original), ".", "SOURCE.PNG");
            Expect<InvalidOperationException>(() => Output.Export(hidden, alias, OutputKind.Png, 72, -1, null, none));
            string mismatch = scratch.Name("wrong.png");
            File.WriteAllText(mismatch, Previous);
            Expect<InvalidDataException>(() => Output.Export(project, mismatch, OutputKind.Pdf, 72, -1, null, none));
            Expect<InvalidDataException>(() => Output.Export(project, mismatch, OutputKind.Png, 72, -1, null, none));
            Expect<ArgumentOutOfRangeException>(() => Output.Export(project, mismatch, OutputKind.Png, 72, 3, null, none));
            Expect<InvalidOperationException>(() => Output.Export(new Project(), mismatch, OutputKind.Png, 72, -1, null, none));
            Check(File.ReadAllText(mismatch) == Previous, "rejected output changed an existing file");

            string file = scratch.Name("old.pdf");
            File.WriteAllText(file, Previous);
            bool called = false;
            Expect<InvalidOperationException>(() => Output.Atomic(file, project.Photos, ".pdf", none, stream =>
            {
                called = true;
                stream.WriteByte(42);
                Check(File.ReadAllText(file) == Previous, "changed destination before finishing the write");
                throw new InvalidOperationException("simulated encoder failure");
            }));
            Expect<IOException>(() => Output.Atomic(file, project.Photos, ".pdf", none, stream => { }));
            Check(called && File.ReadAllText(file) == Previous, "a failed or empty write damaged the old file");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Expect<IOException>(() => Output.Atomic(file, project.Photos, ".pdf", none, stream => stream.WriteByte(1)));
            Check(File.ReadAllText(file) == Previous, "locked target was replaced");
            scratch.CheckCleanup();

            const string other = "An unrelated new version";
            foreach (string target in new[] { file, scratch.Name("new.pdf") })
            {
                Expect<IOException>(() => Output.Atomic(target, project.Photos, ".pdf", none, stream =>
                {
                    stream.WriteByte(1);
                    File.WriteAllText(target, other);
                }));
                Check(File.ReadAllText(target) == other, "concurrent changes were overwritten");
                scratch.CheckCleanup();
            }

            string moved = scratch.Name("moved.png");
            File.WriteAllBytes(moved, Picture(Colors.Purple));
            var broken = project.Copy();
            broken.Photos[1] = Photo.Load(moved);
            File.Delete(moved);
            foreach (var kind in new[] { OutputKind.Pdf, OutputKind.Jpeg, OutputKind.Png })
            {
                int completed = 0;
                string target = scratch.Name("broken-" + kind + Output.Extension(kind, 3));
                File.WriteAllText(target, Previous);
                Expect<InvalidDataException>(() => Output.Export(broken, target, kind, 72, -1,
                    (done, total) => completed = done, none));
                Check(completed == 1 && File.ReadAllText(target) == Previous, "missing source produced partial output");
                scratch.CheckCleanup();
            }
        }

        static void CheckCancellation(Scratch scratch, Project project)
        {
            string unused = scratch.Name("not-started.pdf");
            Expect<OperationCanceledException>(() =>
                Output.Export(project, unused, OutputKind.Pdf, 72, -1, null, new CancellationToken(true)));
            Check(!File.Exists(unused), "pre-cancelled export created an output");
            foreach (var kind in new[] { OutputKind.Pdf, OutputKind.Png, OutputKind.Jpeg })
            foreach (int index in new[] { -1, 0 })
            {
                string path = scratch.Name("cancel-" + kind + "-" + index + Output.Extension(kind, index < 0 ? 3 : 1));
                File.WriteAllText(path, Previous);
                using (var cancel = new CancellationTokenSource())
                {
                    int calls = 0;
                    Expect<OperationCanceledException>(() => Output.Export(project, path, kind, 72, index,
                        (done, total) => { calls++; cancel.Cancel(); }, cancel.Token));
                    Check(calls == 1 && File.ReadAllText(path) == Previous, "cancellation committed a partial output");
                }
                scratch.CheckCleanup();
            }
        }

        public static void Run()
        {
            Check(Output.SafeName(null) == "Contact sheet" && Output.SafeName("...") == "Contact sheet", "empty filename");
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                foreach (string reserved in new[] { "CON", "CON .", "CONOUT$", "conin$", "lpt9.jpg", "COM\u00B2.pdf", "LPT0" })
                    Check(Output.SafeName(reserved).StartsWith("_"), "reserved filename " + reserved);
            }
            finally { Thread.CurrentThread.CurrentCulture = previous; }
            string punctuation = Output.SafeName(new string('x', 93) + " .ending");
            Check(!punctuation.EndsWith(" ") && !punctuation.EndsWith("."), "unsafe trailing punctuation");
            Check(Output.SafeName("A/B:*?").IndexOfAny(Path.GetInvalidFileNameChars()) == -1, "illegal filename characters");
            string longName = Output.SafeName(new string('x', 94) + "\uD83D\uDCF7");
            Check(longName.Length <= 95 && !Char.IsHighSurrogate(longName.Last()), "truncated surrogate pair");
            using (var scratch = new Scratch())
            {
                string source = scratch.Name("source.png");
                byte[] original = Picture(ColorsByPage[0]);
                File.WriteAllBytes(source, original);
                var project = new Project { Settings = new Options {
                    Columns = 1, Rows = 1, Paper = 4, Landscape = true, Caption = 7, PageNumbers = false
                } };
                project.Photos.Add(Photo.Load(source));
                for (int i = 1; i < 3; i++)
                    project.Photos.Add(Photo.Sample(Picture(ColorsByPage[i]), "sample" + i + ".png", new DateTime(2024, 1, 1)));
                project.Photos[2].Picked = true;
                CheckExports(scratch, project);
                CheckWorkerExport(scratch, project);
                CheckFailures(scratch, project);
                CheckCancellation(scratch, project);
                Check(File.ReadAllBytes(source).SequenceEqual(original), "export modified a source photo");
            }
        }
    }
}
