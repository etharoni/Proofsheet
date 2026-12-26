using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilePath = System.IO.Path;

namespace Proofsheet
{
    public sealed class Photo
    {
        const int ThumbnailEdge = 380;
        const long MaxBytes = 512L * 1024 * 1024;
        const long MaxSourcePixels = 160000000;
        const long MaxDecodedPixels = 64000000;
        static readonly string[] Extensions = {
            ".jpg", ".jpeg", ".jfif", ".png", ".tif", ".tiff", ".bmp", ".gif",
            ".webp", ".heic", ".heif", ".avif"
        };

        public string Path { get; private set; }
        public string Name { get; private set; }
        public DateTime? Taken { get; private set; }
        public DateTime Created { get; private set; }
        public int PixelWidth { get; private set; }
        public int PixelHeight { get; private set; }
        public BitmapSource Thumbnail { get; private set; }
        public int Rotation { get; set; }
        double cropX = 0.5, cropY = 0.5;
        public double CropX { get { return cropX; } set { cropX = ClampCrop(value); } }
        public double CropY { get { return cropY; } set { cropY = ClampCrop(value); } }
        public string Note { get; set; }
        public bool Picked { get; set; }
        int originalOrientation;
        long originalLength;
        DateTime originalWriteTimeUtc;
        byte[] sample;

        Photo() { Note = ""; }

        public Photo Copy() { return (Photo)MemberwiseClone(); }

        static double ClampCrop(double value)
        {
            return Double.IsNaN(value) ? 0.5 : Math.Max(0, Math.Min(1, value));
        }

        public void TurnClockwise()
        {
            double x = CropX;
            CropX = 1 - CropY;
            CropY = x;
            Rotation = (Rotation % 360 + 90 + 360) % 360;
        }

        public static bool Supports(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return false;
            string ext;
            try { ext = FilePath.GetExtension(path); }
            catch (ArgumentException) { return false; }
            foreach (string allowed in Extensions)
                if (String.Equals(ext, allowed, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static Photo Load(string path)
        {
            if (!Supports(path)) throw new InvalidDataException("Unsupported picture extension.");
            string full = FilePath.GetFullPath(path);
            Photo result = new Photo { Path = full, Name = FilePath.GetFileName(full) };
            result.Thumbnail = result.Read(ThumbnailEdge, true);
            return result;
        }

        public static Photo Sample(byte[] bytes, string name, DateTime date)
        {
            if (bytes == null || bytes.Length == 0 || bytes.LongLength > MaxBytes)
                throw new InvalidDataException("Missing or oversized sample picture.");
            Photo result = new Photo {
                sample = (byte[])bytes.Clone(), Name = name, Taken = date, Created = date
            };
            result.Thumbnail = result.Read(ThumbnailEdge, true);
            return result;
        }

        public BitmapSource Decode(int maxEdge)
        {
            if (maxEdge < 1) throw new ArgumentOutOfRangeException("maxEdge");
            if (Rotation % 90 != 0) throw new InvalidOperationException("Rotate pictures in 90-degree steps.");
            return Read(maxEdge, false);
        }

        BitmapSource Read(int maxEdge, bool firstLoad)
        {
            try
            {
                using (Stream stream = sample == null
                    ? (Stream)new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read)
                    : new MemoryStream(sample, false))
                {
                    if (stream.Length == 0)
                        throw new InvalidDataException(Name + " is empty.");
                    if (stream.Length > MaxBytes)
                        throw new InvalidDataException(Name + " exceeds the 512 MiB file limit.");
                    DateTime writeTime = sample == null ? File.GetLastWriteTimeUtc(Path) : DateTime.MinValue;

                    BitmapDecoder probe = BitmapDecoder.Create(stream,
                        BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                        BitmapCacheOption.None);
                    BitmapFrame first = probe.Frames[0];
                    int w = first.PixelWidth, h = first.PixelHeight;
                    long pixels = (long)w * h;
                    if (w <= 0 || h <= 0 || w > 100000 || h > 100000 || pixels > MaxSourcePixels)
                        throw new InvalidDataException(Name + " has unsupported dimensions (maximum 160 MP or 100,000 pixels per side).");

                    BitmapMetadata metadata = Metadata(first);
                    int orientation = Orientation(metadata);
                    int width = orientation >= 5 ? h : w;
                    int height = orientation >= 5 ? w : h;
                    if (firstLoad)
                    {
                        originalOrientation = orientation;
                        originalLength = stream.Length;
                        originalWriteTimeUtc = writeTime;
                        PixelWidth = width;
                        PixelHeight = height;
                        if (sample == null)
                        {
                            Created = File.GetCreationTime(Path);
                            Taken = CaptureDate(metadata);
                        }
                    }
                    else if (orientation != originalOrientation || width != PixelWidth || height != PixelHeight ||
                             stream.Length != originalLength || writeTime != originalWriteTimeUtc)
                    {
                        throw new InvalidDataException(Name + " changed since import. " +
                            "Reopen the project or add this photo again before exporting.");
                    }

                    double scale = Math.Min(1.0, (double)maxEdge / Math.Max(w, h));
                    if (pixels > MaxDecodedPixels)
                        scale = Math.Min(scale, Math.Sqrt((double)MaxDecodedPixels / pixels));
                    stream.Position = 0;
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    if (scale < 1.0)
                    {
                        bitmap.DecodePixelWidth = Math.Max(1, (int)Math.Round(w * scale));
                        bitmap.DecodePixelHeight = Math.Max(1, (int)Math.Round(h * scale));
                    }
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return Orient(bitmap, orientation, firstLoad ? 0 : Rotation);
                }
            }
            catch (FileNotFoundException e) { throw new InvalidDataException(Name + " could not be found.", e); }
            catch (DirectoryNotFoundException e) { throw new InvalidDataException("The folder for " + Name + " could not be found.", e); }
            catch (UnauthorizedAccessException e) { throw new InvalidDataException("Access to " + Name + " was denied.", e); }
            catch (IOException e) { throw new InvalidDataException("Cannot read " + Name + ". " + e.Message, e); }
            catch (Exception e)
            {
                if (!IsImagingError(e)) throw;
                throw new InvalidDataException(Name + " cannot be decoded. The file may be damaged or Windows may lack its image codec.", e);
            }
        }

        static bool IsImagingError(Exception e)
        {
            return e is NotSupportedException || e is FormatException || e is ArgumentException ||
                   e is InvalidOperationException || e is COMException || e is OverflowException;
        }

        static BitmapMetadata Metadata(BitmapFrame frame)
        {
            try { return frame.Metadata as BitmapMetadata; }
            catch (Exception e) { if (!IsImagingError(e)) throw; return null; }
        }

        static object Query(BitmapMetadata metadata, string key)
        {
            try { return metadata.GetQuery(key); }
            catch (Exception e) { if (!IsImagingError(e)) throw; return null; }
        }

        static readonly string[] Ifds = { "/app1/ifd/", "/ifd/", "/eXIf/ifd/", "/exif/ifd/" };

        static int Orientation(BitmapMetadata metadata)
        {
            if (metadata == null) return 1;
            foreach (string prefix in Ifds)
            {
                object value = Query(metadata, prefix + "{ushort=274}");
                int number;
                if (value != null && Int32.TryParse(value.ToString(), out number) && number >= 1 && number <= 8)
                    return number;
            }
            return 1;
        }

        static DateTime? CaptureDate(BitmapMetadata metadata)
        {
            if (metadata == null) return null;
            DateTime date;
            foreach (string field in new[] { "exif/{ushort=36867}", "exif/{ushort=36868}" })
                foreach (string prefix in Ifds)
                {
                    string raw = Query(metadata, prefix + field) as string;
                    if (raw != null && DateTime.TryParseExact(raw.Trim(' ', '\0'),
                        "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                        return date;
                }
            try
            {
                if (DateTime.TryParse(metadata.DateTaken, CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
                    return date;
            }
            catch (Exception e) { if (!IsImagingError(e)) throw; }
            return null;
        }

        static BitmapSource Orient(BitmapSource source, int exif, int rotation)
        {
            Matrix m;
            switch (exif)
            {
                case 2: m = new Matrix(-1, 0, 0, 1, 0, 0); break;
                case 3: m = new Matrix(-1, 0, 0, -1, 0, 0); break;
                case 4: m = new Matrix(1, 0, 0, -1, 0, 0); break;
                case 5: m = new Matrix(0, 1, 1, 0, 0, 0); break;
                case 6: m = new Matrix(0, 1, -1, 0, 0, 0); break;
                case 7: m = new Matrix(0, -1, -1, 0, 0, 0); break;
                case 8: m = new Matrix(0, -1, 1, 0, 0, 0); break;
                default: m = Matrix.Identity; break;
            }
            int turns = ((rotation / 90) % 4 + 4) % 4;
            for (int i = 0; i < turns; i++) m.Append(new Matrix(0, 1, -1, 0, 0, 0));
            if (m.IsIdentity) return source;
            TransformedBitmap result = new TransformedBitmap(source, new MatrixTransform(m));
            result.Freeze();
            return result;
        }

        static bool Digit(char c) { return c >= '0' && c <= '9'; }

        public static int CompareNames(Photo a, Photo b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null || b == null) return a == null ? -1 : 1;
            string x = a.Name ?? "", y = b.Name ?? "";
            int i = 0, j = 0, padding = 0;
            while (i < x.Length && j < y.Length)
            {
                if (Digit(x[i]) && Digit(y[j]))
                {
                    int ix = i, jy = j;
                    while (i < x.Length && x[i] == '0') i++;
                    while (j < y.Length && y[j] == '0') j++;
                    if (padding == 0) padding = (i - ix).CompareTo(j - jy);
                    int startX = i, startY = j;
                    while (i < x.Length && Digit(x[i])) i++;
                    while (j < y.Length && Digit(y[j])) j++;
                    int result = (i - startX).CompareTo(j - startY);
                    if (result == 0)
                        result = String.CompareOrdinal(x, startX, y, startY, i - startX);
                    if (result != 0) return result;
                }
                else
                {
                    int result = Char.ToUpperInvariant(x[i++]).CompareTo(Char.ToUpperInvariant(y[j++]));
                    if (result != 0) return result;
                }
            }
            if (i != x.Length || j != y.Length) return i == x.Length ? -1 : 1;
            if (padding != 0) return padding;
            int byCase = String.CompareOrdinal(x, y);
            return byCase != 0 ? byCase : String.CompareOrdinal(a.Path, b.Path);
        }
    }
}
