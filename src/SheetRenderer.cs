using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class SheetRenderer
    {
        private const double PointsPerInch = 72;
        private const double DipsPerInch = 96;
        private const int MaxSourceEdge = 8192;
        private const int MaxSourcePixels = 24000000;
        private const long MaxPagePixels = 96000000;

        public static DrawingVisual Draw(SheetPage page, int dpi, bool preview)
        {
            return Draw(page, dpi, preview, CancellationToken.None);
        }

        public static DrawingVisual Draw(SheetPage page, int dpi, bool preview,
                                         CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Validate(page, dpi);
            return DrawCore(page, dpi, preview, cancellationToken, Size.Empty);
        }

        private static DrawingVisual DrawCore(SheetPage page, int dpi, bool preview,
                                               CancellationToken cancellationToken, Size pixelsPerPoint)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = visual.RenderOpen())
            {
                var bounds = new Rect(0, 0, page.Width, page.Height);
                dc.PushClip(new RectangleGeometry(bounds));
                dc.DrawRectangle(BrushFor(page.Background), null, bounds);
                foreach (var rule in page.Rules)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    dc.DrawRectangle(BrushFor(rule.Color), null, rule.Bounds);
                }

                foreach (var image in page.Images)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PaintImage(dc, image, dpi, preview, cancellationToken, pixelsPerPoint);
                }

                foreach (var label in page.Labels)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!String.IsNullOrEmpty(label.Text))
                        dc.DrawText(label.Format(), new Point(label.X, label.Y));
                }
                dc.Pop();
            }
            return visual;
        }

        public static BitmapSource Bitmap(SheetPage page, int dpi, bool preview)
        {
            return Bitmap(page, dpi, preview, CancellationToken.None);
        }

        public static BitmapSource Bitmap(SheetPage page, int dpi, bool preview,
                                           CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Validate(page, dpi);
            int width = PixelLength(page.Width, dpi);
            int height = PixelLength(page.Height, dpi);
            if ((long)width * height > MaxPagePixels)
                throw new ArgumentException("The page is too large to render. Choose a smaller paper size or a lower DPI.");

            var pixelsPerPoint = new Size(width / page.Width, height / page.Height);
            DrawingVisual content = DrawCore(page, dpi, preview, cancellationToken, pixelsPerPoint);
            content.Transform = new ScaleTransform(
                width * DipsPerInch / (page.Width * dpi),
                height * DipsPerInch / (page.Height * dpi));
            cancellationToken.ThrowIfCancellationRequested();
            var result = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
            result.Render(content);
            cancellationToken.ThrowIfCancellationRequested();
            result.Freeze();
            return result;
        }

        public static void WriteImage(Stream output, SheetPage page, int dpi, bool png)
        {
            WriteImage(output, page, dpi, png, CancellationToken.None);
        }

        public static void WriteImage(Stream output, SheetPage page, int dpi, bool png,
                                      CancellationToken cancellationToken)
        {
            if (output == null) throw new ArgumentNullException("output");
            if (!output.CanWrite) throw new ArgumentException("The image stream is not writable.", "output");
            BitmapSource bitmap = Bitmap(page, dpi, false, cancellationToken);
            BitmapEncoder encoder = png ? (BitmapEncoder)new PngBitmapEncoder()
                                       : new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            cancellationToken.ThrowIfCancellationRequested();
            if (output.CanSeek)
            {
                encoder.Save(output);
            }
            else
            {
                using (var stage = new MemoryStream())
                {
                    encoder.Save(stage);
                    cancellationToken.ThrowIfCancellationRequested();
                    stage.WriteTo(output);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        private static void PaintImage(DrawingContext dc, SheetImage image, int dpi, bool preview,
                                       CancellationToken cancellationToken, Size pixelsPerPoint)
        {
            Rect box = image.Draw;
            Rect clip = image.Clip;
            if (box.Width <= 0 || box.Height <= 0 || !clip.IntersectsWith(box)) return;
            Photo photo = image.Photo;
            BitmapSource bitmap = preview ? photo.Thumbnail : photo.Decode(DecodeEdge(box, dpi));
            cancellationToken.ThrowIfCancellationRequested();
            if (bitmap == null) throw new InvalidDataException("Unable to load a photo for this page.");

            if (!pixelsPerPoint.IsEmpty)
            {
                clip = AlignToPixels(clip, pixelsPerPoint);
                box = AlignToPixels(box, pixelsPerPoint);
            }
            if (!preview) bitmap = RetainVisiblePixels(bitmap, clip, ref box);
            dc.PushClip(new RectangleGeometry(clip));
            // Thumbnails include only EXIF orientation. Decode also applies the manual rotation.
            int angle = preview ? ((photo.Rotation % 360) + 360) % 360 : 0;
            if (angle != 0)
            {
                double cx = box.X + box.Width / 2;
                double cy = box.Y + box.Height / 2;
                dc.PushTransform(new RotateTransform(angle, cx, cy));
                if (angle == 90 || angle == 270)
                    box = new Rect(cx - box.Height / 2, cy - box.Width / 2, box.Height, box.Width);
            }
            dc.DrawImage(bitmap, box);
            if (angle != 0) dc.Pop();
            dc.Pop();
        }

        private static Rect AlignToPixels(Rect box, Size scale)
        {
            const double half = 0.5 + 1e-7;
            double left = Math.Floor(box.Left * scale.Width + half) / scale.Width;
            double right = Math.Floor(box.Right * scale.Width + half) / scale.Width;
            double top = Math.Floor(box.Top * scale.Height + half) / scale.Height;
            double bottom = Math.Floor(box.Bottom * scale.Height + half) / scale.Height;
            if (left >= right || top >= bottom) return box;
            return new Rect(left, top, right - left, bottom - top);
        }

        private static BitmapSource RetainVisiblePixels(BitmapSource bitmap, Rect clip, ref Rect box)
        {
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            if ((long)width * height < 262144) return bitmap;
            Rect visible = Rect.Intersect(clip, box);
            if (visible.Width * visible.Height >= 0.60 * box.Width * box.Height) return bitmap;

            const int halo = 2;
            double sx = width / box.Width, sy = height / box.Height;
            int left = Math.Max(0, (int)Math.Floor((visible.Left - box.Left) * sx) - halo);
            int top = Math.Max(0, (int)Math.Floor((visible.Top - box.Top) * sy) - halo);
            int right = Math.Min(width, (int)Math.Ceiling((visible.Right - box.Left) * sx) + halo);
            int bottom = Math.Min(height, (int)Math.Ceiling((visible.Bottom - box.Top) * sy) + halo);
            var crop = new Int32Rect(left, top, right - left, bottom - top);
            var kept = new WriteableBitmap(new CroppedBitmap(bitmap, crop));
            kept.Freeze();
            box = new Rect(box.X + left / sx, box.Y + top / sy, crop.Width / sx, crop.Height / sy);
            return kept;
        }

        internal static int DecodeEdge(Rect box, int dpi)
        {
            double longest = Math.Max(box.Width, box.Height);
            double ratio = Math.Min(box.Width, box.Height) / longest;
            double limit = Math.Min(MaxSourceEdge, Math.Sqrt(MaxSourcePixels / ratio));
            return Math.Max(1, (int)Math.Min(limit, Math.Ceiling(longest * dpi / PointsPerInch)));
        }

        private static SolidColorBrush BrushFor(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static int PixelLength(double points, int dpi)
        {
            double pixels = Math.Round(points * dpi / PointsPerInch, MidpointRounding.AwayFromZero);
            if (pixels > Int32.MaxValue) throw new ArgumentOutOfRangeException("points");
            return Math.Max(1, (int)pixels);
        }

        private static void Validate(SheetPage page, int dpi)
        {
            if (page == null) throw new ArgumentNullException("page");
            if (dpi < 1) throw new ArgumentOutOfRangeException("dpi");
            if (!(page.Width > 0 && page.Height > 0) ||
                Double.IsInfinity(page.Width) || Double.IsInfinity(page.Height))
                throw new ArgumentException("The page must have a positive size.", "page");
        }
    }
}
