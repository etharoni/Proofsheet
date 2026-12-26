using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Proofsheet
{
    // Sheet coordinates are points (1/72 inch) measured from the top left.
    public sealed class SheetPage
    {
        public double Width, Height;
        public Color Background = Colors.White;
        public readonly List<SheetRule> Rules = new List<SheetRule>();
        public readonly List<SheetImage> Images = new List<SheetImage>();
        public readonly List<SheetText> Labels = new List<SheetText>();
        public readonly List<SheetCheck> Checks = new List<SheetCheck>();
    }

    public sealed class SheetCheck
    {
        public Rect Bounds;
        public string Name;
        public string Tooltip;
        public Color Ink;
    }

    public sealed class SheetRule
    {
        public Rect Bounds;
        public Color Color;
    }

    public sealed class SheetImage
    {
        public Photo Photo;
        public Rect Clip;
        public Rect Draw;
        public int Index;
    }

    public sealed class SheetText
    {
        public string Text;
        public string Font = "Arial";
        public bool Bold;
        public double Size;
        public Color Color = Colors.Black;
        public double X, Y;

        public FormattedText Format()
        {
            SolidColorBrush brush = new SolidColorBrush(Color);
            brush.Freeze();
            string display = Text ?? "";
            try { display = display.Normalize(); } catch (ArgumentException) { }
            return new FormattedText(display, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(new FontFamily(Font), FontStyles.Normal,
                Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), Size, brush, 1.0);
        }
    }
}
