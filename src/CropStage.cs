using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    internal sealed class CropStage : FrameworkElement
    {
        Rect picture, crop;
        Point grab;
        Photo photo;
        BitmapSource pixels;
        double aspect;
        public double Aspect
        {
            get { return aspect; }
            set { if (value > 0) { aspect = value; InvalidateVisual(); } }
        }
        readonly bool fill;
        readonly SolidColorBrush shadow = new SolidColorBrush(Color.FromArgb(163,12,14,15));
        readonly SolidColorBrush neutral = new SolidColorBrush(Color.FromRgb(31,33,34));

        public CropStage(double aspect, bool fill)
        {
            this.aspect = aspect; this.fill = fill;
            Focusable = true;
            ClipToBounds = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            ToolTip = fill ? "Drag the bright area to change the crop. Use arrow keys for fine adjustments." : "The entire image fits on the sheet.";
        }
        public void Set(Photo p, BitmapSource image)
        {
            photo = p; pixels = image; InvalidateVisual();
        }
        public void Center()
        {
            if (photo == null) return;
            photo.CropX = photo.CropY = .5; InvalidateVisual();
        }
        public static Rect Viewport(Rect image, double ratio, double x, double y)
        {
            double visibleW = Math.Min(image.Width, image.Height * ratio);
            double visibleH = Math.Min(image.Height, image.Width / ratio);
            return new Rect(image.X + (image.Width - visibleW) * x,
                image.Y + (image.Height - visibleH) * y, visibleW, visibleH);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(neutral, null, new Rect(RenderSize));
            if (pixels == null || ActualWidth < 32 || ActualHeight < 32) return;
            bool side = photo.Rotation % 180 != 0;
            double pw = side ? photo.PixelHeight : photo.PixelWidth;
            double ph = side ? photo.PixelWidth : photo.PixelHeight;
            double k = Math.Min((ActualWidth - 26) / pw, (ActualHeight - 26) / ph);
            picture = new Rect((ActualWidth - pw * k) * .5, (ActualHeight - ph * k) * .5, pw * k, ph * k);
            dc.DrawImage(pixels, picture);
            if (!fill) return;
            crop = Viewport(picture, aspect, photo.CropX, photo.CropY);
            var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
            mask.Children.Add(new RectangleGeometry(picture));
            mask.Children.Add(new RectangleGeometry(crop));
            dc.DrawGeometry(shadow, null, mask);
            dc.DrawRectangle(null, new Pen(Brushes.White, 1.2), crop);
            var pen = new Pen(Brushes.White, 2.5);
            double length = Math.Min(16, Math.Min(crop.Width, crop.Height) / 4);
            foreach (double x in new[] { crop.Left, crop.Right })
                foreach (double y in new[] { crop.Top, crop.Bottom })
                {
                    dc.DrawLine(pen, new Point(x, y), new Point(x + (x == crop.Left ? length : -length), y));
                    dc.DrawLine(pen, new Point(x, y), new Point(x, y + (y == crop.Top ? length : -length)));
                }
            if (!IsMouseCaptured) return;
            var guide = new Pen(new SolidColorBrush(Color.FromArgb(145,255,255,255)), .9);
            for (int i = 1; i <= 2; i++)
            {
                double x = crop.X + crop.Width * i / 3, y = crop.Y + crop.Height * i / 3;
                dc.DrawLine(guide, new Point(x, crop.Y), new Point(x, crop.Bottom));
                dc.DrawLine(guide, new Point(crop.X, y), new Point(crop.Right, y));
            }
        }
        static double Clamp(double v) { return Math.Max(0, Math.Min(1, v)); }
        internal void Reposition(Point pt)
        {
            double x = picture.Width - crop.Width, y = picture.Height - crop.Height;
            if (x > .01) photo.CropX = Clamp((pt.X - grab.X - picture.X) / x);
            if (y > .01) photo.CropY = Clamp((pt.Y - grab.Y - picture.Y) / y);
            InvalidateVisual();
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            Point pt = e.GetPosition(this);
            if (!fill || !picture.Contains(pt) || photo == null) return;
            grab = crop.Contains(pt) ? new Point(pt.X - crop.X, pt.Y - crop.Y) : new Point(crop.Width * .5, crop.Height * .5);
            CaptureMouse();
            Reposition(pt);
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point pt = e.GetPosition(this);
            Cursor = fill && picture.Contains(pt) ? (crop.Width + .01 < picture.Width ? Cursors.SizeWE :
                crop.Height + .01 < picture.Height ? Cursors.SizeNS : Cursors.Arrow) : Cursors.Arrow;
            if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Reposition(pt);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (IsMouseCaptured) { ReleaseMouseCapture(); InvalidateVisual(); }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!fill || photo == null) return;
            if (crop.Height + .01 < picture.Height && (e.Key == Key.Up || e.Key == Key.Down)) photo.CropY = Clamp(photo.CropY + (e.Key == Key.Up ? -.05 : .05));
            else if (crop.Width + .01 < picture.Width && (e.Key == Key.Left || e.Key == Key.Right)) photo.CropX = Clamp(photo.CropX + (e.Key == Key.Left ? -.05 : .05));
            else return;
            e.Handled = true;
            InvalidateVisual();
        }
    }
}
