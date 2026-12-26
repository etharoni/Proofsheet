using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class ProjectTests
    {
        static void Assert(bool ok, string message)
        {
            if (!ok) throw new Exception("Project test failed. " + message);
        }

        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Project accepted " + message);
        }

        static byte[] Png()
        {
            var source = BitmapSource.Create(12, 8, 96, 96, PixelFormats.Bgr32, null, new int[96], 48);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var ms = new MemoryStream()) { encoder.Save(ms); return ms.ToArray(); }
        }

        static byte[] Save(Project project, string path)
        {
            using (var ms = new MemoryStream())
            {
                ProjectFile.Save(ms, project, path);
                Assert(ms.CanWrite, "caller owns the stream");
                return ms.ToArray();
            }
        }

        static void BadDocument(string path, string json, string reason)
        {
            File.WriteAllText(path, json, new UTF8Encoding(false));
            int calls = 0;
            Reject(delegate {
                ProjectFile.Open(path, delegate { calls++; return null; }, null, CancellationToken.None, null);
            }, reason);
            Assert(calls == 0, "validation must finish before resolving any image");
        }

        public static void Run()
        {
            string root = Path.GetFullPath(Path.Combine("work", "photos", "project-" + Guid.NewGuid().ToString("N")));
            string album = Path.Combine(root, "album"), moved = Path.Combine(root, "moved");
            string outside = Path.Combine(root, "album-other");
            Directory.CreateDirectory(album);
            Directory.CreateDirectory(moved);
            Directory.CreateDirectory(outside);
            string first = Path.Combine(album, "near.png"), other = Path.Combine(outside, "far.png");
            string file = Path.Combine(album, "proof.proofsheet");
            string copy = Path.Combine(moved, "copy.proofsheet"), nearCopy = Path.Combine(moved, "near.png");
            try
            {
                byte[] png = Png();
                File.WriteAllBytes(first, png);
                File.WriteAllBytes(other, png);
                ProjectFile.CheckPhotoPath(first);
                foreach (string bad in new[] { null, "near.png", @"\\server\share\file.jpg",
                    "https://example.invalid/pic.jpg", @"C:\..\file.png", @"C:\CON.jpg", @"C:\file.exe" })
                    Reject(delegate { ProjectFile.CheckPhotoPath(bad); }, "invalid incoming path");
                Photo cached = Photo.Sample(png, "sample.jpg", new DateTime(2026, 7, 1));
                Func<string, Photo> lookup = name => name == cached.Name ? cached : null;
                var project = new Project {
                    Example = true, Settings = new Options {
                        Paper = 4, Landscape = false, Columns = 8, Rows = 4, Margin = 27, Gap = 9,
                        Fill = false, Color = 2, Title = "Été \uD83C\uDF0A", Footer = "海岸", Caption = 4,
                        Size = 14, Numbers = false, PageNumbers = false, OnlyPicks = true, Style = 2
                    }
                };
                project.Photos.AddRange(new[] { cached.Copy(), Photo.Load(first), Photo.Load(other), cached.Copy() });
                project.Photos[0].Picked = true;
                project.Photos[0].Note = "Sample \uD83D\uDCF7";
                project.Photos[0].Rotation = 90;
                project.Photos[1].Note = "Local picture";
                project.Photos[1].Rotation = 270;
                project.Photos[2].Rotation = 180;
                project.Photos[3].Note = "Same source, separate edit";
                byte[] legacy = Save(project, file);
                Assert(!Encoding.UTF8.GetString(legacy).Contains("\"crop"), "centered pictures retain the original format");
                File.WriteAllBytes(file, legacy);
                var oldProject = ProjectFile.Open(file, lookup, null, CancellationToken.None, null);
                Assert(oldProject.Photos.All(p => p.CropX == 0.5 && p.CropY == 0.5), "legacy crop defaults");
                project.Photos[0].CropX = 0;
                project.Photos[0].CropY = 0.75;
                project.Photos[1].CropX = 0.25;
                project.Photos[1].CropY = 1;
                project.Photos[2].CropY = 0;
                byte[] saved = Save(project, file);
                string json = Encoding.UTF8.GetString(saved);
                Assert(json.Contains("\"path\":\"near.png\"") && json.Contains("album-other"), "relative and absolute paths");
                string outsideBounds = json.Replace("\"cropX\":0.25", "\"cropX\":-12").Replace("\"cropY\":0.75", "\"cropY\":42");
                File.WriteAllText(file, outsideBounds, new UTF8Encoding(false));
                var clamped = ProjectFile.Open(file, lookup, null, CancellationToken.None, null);
                Assert(clamped.Photos[1].CropX == 0 && clamped.Photos[0].CropY == 1, "untrusted crop bounds");
                File.WriteAllBytes(file, saved);
                var warnings = new List<string>();
                int completed = 0;
                Project loaded = ProjectFile.Open(file, lookup, delegate(int n, int total)
                {
                    Assert(n == ++completed && total == 4, "progress order");
                }, CancellationToken.None, warnings);
                Assert(warnings.Count == 0 && completed == 4 && loaded.Example && loaded.Photos.Count == 4, "full load");
                Assert(loaded.Visible().Count == 1 && !cached.Picked && cached.Note == "", "picks and sample isolation");
                foreach (var field in typeof(Options).GetFields())
                    Assert(Object.Equals(field.GetValue(project.Settings), field.GetValue(loaded.Settings)), "setting " + field.Name);
                for (int i = 0; i < 4; i++)
                {
                    Photo expected = project.Photos[i], actual = loaded.Photos[i];
                    Assert(actual.Path == expected.Path && actual.Name == expected.Name &&
                           actual.Picked == expected.Picked && actual.Note == expected.Note &&
                           actual.CropX == expected.CropX && actual.CropY == expected.CropY &&
                           actual.Rotation == expected.Rotation, "photo " + i);
                }
                File.WriteAllBytes(copy, saved);
                File.WriteAllBytes(nearCopy, png);
                loaded = ProjectFile.Open(copy, lookup, null, CancellationToken.None, warnings);
                Assert(loaded.Photos[1].Path == nearCopy && loaded.Photos[2].Path == other, "moved project");
                File.Delete(nearCopy);
                loaded = ProjectFile.Open(copy, null, null, CancellationToken.None, warnings);
                Assert(loaded.Photos.Count == 1 && loaded.Photos[0].Path == other && warnings.Count == 3, "skip missing references");
                Assert(warnings.Any(w => w.Contains("near.png")), "warning identifies the missing file");
                Assert(File.ReadAllBytes(first).SequenceEqual(png) && File.ReadAllBytes(other).SequenceEqual(png), "originals preserved");
                using (var cancel = new CancellationTokenSource())
                {
                    int seen = 0;
                    try
                    {
                        ProjectFile.Open(file, lookup, delegate { seen++; cancel.Cancel(); }, cancel.Token, null);
                        throw new Exception("Ignored cancellation");
                    }
                    catch (OperationCanceledException) { Assert(seen == 1, "stop promptly between images"); }
                }
                foreach (string invalid in new[] { "../near.png", "./near.png", "D:relative.png", "/other.png",
                    "//server/share/photo.jpg", "https://example.invalid/image.jpg", "file:///C:/photo.jpg",
                    "C:/photo.jpg:stream.png", "C://server/share.png", "CON.jpg", "LPT1.jpg", "bad.exe", " " })
                    BadDocument(copy, json.Replace("near.png", invalid), invalid);
                BadDocument(copy, json.Replace("sample.jpg", "../sample.jpg"), "sample traversal");
                BadDocument(copy, json.Replace("\"version\":1", "\"version\":2"), "unsupported version");
                BadDocument(copy, json.Replace("\"rotation\":90", "\"rotation\":45"), "invalid rotation");
                BadDocument(copy, json.Replace("\"cropY\":0.75", "\"cropY\":\"invalid\""), "invalid crop value");
                BadDocument(copy, json.Replace("Local picture", new string('n', 513)), "oversize note");
                BadDocument(copy, json.Substring(0, json.Length / 2), "truncated JSON");
                BadDocument(copy, json + "{}", "trailing JSON");
                BadDocument(copy, "", "empty file");
                using (var fs = File.Create(copy)) fs.SetLength(8 * 1024 * 1024 + 1);
                Reject(delegate { ProjectFile.Open(copy, null, null, CancellationToken.None, null); }, "oversized file");
                Reject(delegate { Save(project, first); }, "source image as destination");
                project.Photos.Clear();
                cached.CropX = 0;
                cached.CropY = 1;
                for (int i = 0; i < 500; i++) project.Photos.Add(cached.Copy());
                File.WriteAllBytes(copy, Save(project, copy));
                Assert(ProjectFile.Open(copy, lookup, null, CancellationToken.None, null).Photos.Count == 500, "exact capacity");
                project.Photos.Add(cached.Copy());
                Reject(delegate { Save(project, copy); }, "501 pictures");
                string many = File.ReadAllText(copy);
                int offset = many.IndexOf("[{", StringComparison.Ordinal) + 1;
                int length = many.IndexOf("},", offset, StringComparison.Ordinal) - offset + 2;
                BadDocument(copy, many.Insert(offset, many.Substring(offset, length)), "501 references on open");
            }
            finally
            {
                foreach (string used in new[] { first, other, file, copy, nearCopy }) File.Delete(used);
                foreach (string used in new[] { album, moved, outside, root }) Directory.Delete(used);
            }
        }

#if PROJECT_TEST_MAIN
        [STAThread]
        public static void Main()
        {
            try { Run(); Console.WriteLine("Project tests passed."); }
            catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
        }
#endif
    }
}
