using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace Proofsheet
{
    public enum OutputKind { Pdf, Jpeg, Png }

    public static class Output
    {
        public static string Extension(OutputKind format, int pageCount)
        {
            if (format == OutputKind.Pdf) return ".pdf";
            if (pageCount > 1) return ".zip";
            return format == OutputKind.Png ? ".png" : ".jpg";
        }
        public static string SafeName(string title)
        {
            var bad = Path.GetInvalidFileNameChars();
            string clean = Layout.Clean(new string((title ?? "").Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim(), 95).TrimEnd(' ', '.');
            if (String.IsNullOrWhiteSpace(clean)) return "Contact sheet";
            if (System.Text.RegularExpressions.Regex.IsMatch(clean, @"^(CON|CONIN\$|CONOUT\$|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])\s*(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                clean = "_" + clean;
            return Layout.Clean(clean, 95).TrimEnd(' ', '.');
        }

        public static void Atomic(string file, IEnumerable<Photo> originals, string extension,
            CancellationToken token, Action<Stream> write)
        {
            token.ThrowIfCancellationRequested();
            string target = Path.GetFullPath(file);
            if (!String.Equals(Path.GetExtension(target), extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a name ending in " + extension + ".");
            foreach (var image in originals)
            {
                if (image.Path != null && String.Equals(Path.GetFullPath(image.Path), target, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("That name belongs to one of your source photos. Choose another name.");
            }
            var info = new FileInfo(target);
            bool replace = info.Exists;
            DateTime previous = replace ? info.LastWriteTimeUtc : DateTime.MinValue;
            long length = replace ? info.Length : 0;
            if (replace && (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Choose a regular file instead of a link.");
            if (replace && Photo.Supports(target))
                ProjectFile.CheckPhotoPath(target);
            string temp = Path.Combine(info.DirectoryName, ".proofsheet-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    created = true;
                    write(stream);
                    token.ThrowIfCancellationRequested();
                    if (stream.Length == 0) throw new IOException("Nothing was written.");
                    stream.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                if (replace)
                {
                    info.Refresh();
                    if (!info.Exists || info.LastWriteTimeUtc != previous || info.Length != length)
                        throw new IOException("The destination changed during export. Save as a new file.");
                    File.Replace(temp, target, null);
                }
                else File.Move(temp, target);
                created = false;
            }
            finally
            {
                if (created)
                {
                    try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        public static void Export(Project project, string destination, OutputKind format, int dpi, int pageIndex,
            Action<int, int> report, CancellationToken token)
        {
            var images = project.Visible();
            if (images.Count == 0) throw new InvalidOperationException("No photos to export.");
            int n = Layout.Count(images.Count, project.Settings);
            if (pageIndex < -1 || pageIndex >= n) throw new ArgumentOutOfRangeException("pageIndex");
            var pages = new List<SheetPage>();
            for (int i = 0; i < n; i++)
            {
                token.ThrowIfCancellationRequested();
                if (pageIndex < 0 || i == pageIndex) pages.Add(Layout.Build(images, project.Settings, i));
            }
            Atomic(destination, project.Photos, Extension(format, pages.Count), token, stream =>
            {
                if (format == OutputKind.Pdf)
                {
                    PdfWriter.Write(stream, pages, dpi, report, token);
                    return;
                }
                bool png = format == OutputKind.Png;
                if (pages.Count == 1)
                {
                    SheetRenderer.WriteImage(stream, pages[0], dpi, png, token);
                    if (report != null) report(1, 1);
                    return;
                }
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    for (int i = 0; i < pages.Count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        string leaf = "Page-" + (i + 1).ToString("D3") + (png ? ".png" : ".jpg");
                        var entry = zip.CreateEntry(leaf, CompressionLevel.NoCompression);
                        using (var output = entry.Open()) SheetRenderer.WriteImage(output, pages[i], dpi, png, token);
                        if (report != null) report(i + 1, pages.Count);
                    }
                }
            });
        }
    }
}
