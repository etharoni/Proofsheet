using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Proofsheet
{
    public sealed class Options
    {
        public int Paper = 0;
        public bool Landscape = true;
        public int Columns = 4, Rows = 3, Margin = 30, Gap = 12;
        public bool Fill = true;
        public int Color = 0;
        public string Title = "", Footer = "";
        public int Caption = 0;
        public int Size = 10;
        public bool Numbers = true, PageNumbers = true, OnlyPicks = false;
        public bool ProofBoxes = false;
        public int Style = 0;
        public Options Copy() { return (Options)MemberwiseClone(); }
        public void Normalize()
        {
            Paper = Limit(Paper, 0, Layout.Papers.Length - 1);
            Columns = Limit(Columns, 1, 10); Rows = Limit(Rows, 1, 12);
            Margin = Limit(Margin, 0, 72); Gap = Limit(Gap, 0, 36);
            Size = Limit(Size, 6, 16);
            Color = Limit(Color, 0, 2); Caption = Limit(Caption, 0, 7);
            Style = Limit(Style, 0, 2);
            Title = Layout.Clean(Title, 100); Footer = Layout.Clean(Footer, 150);
        }
        static int Limit(int n, int min, int max) { return Math.Min(max, Math.Max(min, n)); }
    }

    public sealed class Project
    {
        public Options Settings = new Options();
        public List<Photo> Photos = new List<Photo>();
        public int Revision;
        public bool Example;
        public Project Copy()
        {
            var copy = (Project)MemberwiseClone();
            copy.Photos = Photos.Select(p => p.Copy()).ToList();
            copy.Settings = Settings.Copy();
            return copy;
        }
        public List<Photo> Visible()
        {
            return Settings.OnlyPicks ? Photos.Where(p => p.Picked).ToList() : Photos;
        }
    }

    public static class Layout
    {
        public static readonly string[] Papers = { "US Letter", "A4", "A3", "US Legal", "5 × 7 in", "8 × 10 in", "12 × 12 in" };
        public static readonly string[] Dimensions = { "8.5 × 11 in", "210 × 297 mm", "297 × 420 mm", "8.5 × 14 in", "5 × 7 in", "8 × 10 in", "12 × 12 in" };
        public static readonly string[] Captions = { "File name", "Date taken", "Date created", "File name + date taken", "File name + date created", "Custom note", "Sequence only", "None" };
        public static readonly string[] Styles = { "Editorial", "Modern", "Typewriter" };
        static readonly double[,] Sizes = { {612,792}, {210*72/25.4,297*72/25.4}, {297*72/25.4,420*72/25.4}, {612,1008}, {360,504}, {576,720}, {864,864} };

        public static string Clean(string value, int length)
        {
            if (String.IsNullOrEmpty(value)) return "";
            string clean = new string(value.Select(c => Char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c).ToArray());
            if (clean.Length <= length) return clean;
            return clean.Substring(0, Char.IsHighSurrogate(clean[length - 1]) ? length - 1 : length);
        }

        public static Size PageSize(Options s)
        {
            return new Size(Sizes[s.Paper, s.Landscape ? 1 : 0], Sizes[s.Paper, s.Landscape ? 0 : 1]);
        }

        public static int Count(int n, Options s)
        {
            int per = s.Columns * s.Rows;
            return Math.Max(1, (n + per - 1) / per);
        }

        public static List<SheetPage> All(Project project)
        {
            var photos = project.Visible();
            if (photos.Count == 0) throw new InvalidOperationException("Add photos or switch to all photos first.");
            return Enumerable.Range(0, Count(photos.Count, project.Settings))
                .Select(i => Build(photos, project.Settings, i)).ToList();
        }

        public static string DateLabel(DateTime? date)
        {
            return date.HasValue ? date.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "No EXIF date";
        }

        static string CaptionFor(Photo p, int i, Options s)
        {
            switch (s.Caption)
            {
                case 1: return DateLabel(p.Taken);
                case 2: return DateLabel(p.Created);
                case 5: return String.IsNullOrWhiteSpace(p.Note) ? p.Name : p.Note;
                case 6: return i.ToString("D3");
                case 7: return "";
                default: return p.Name;
            }
        }

        static Color Rgb(byte r, byte g, byte b) { return Color.FromRgb(r, g, b); }

        public static SheetPage Build(IList<Photo> photos, Options s, int page)
        {
            var size = PageSize(s);
            var paper = new SheetPage { Width = size.Width, Height = size.Height,
                Background = s.Color == 2 ? Rgb(31,32,34) : s.Color == 1 ? Rgb(250,246,235) : Colors.White };
            bool dark = s.Color == 2;
            Color ink = dark ? Rgb(251,251,250) : Rgb(30,31,33);
            Color mid = dark ? Rgb(196,197,198) : Rgb(90,94,99);
            Color rule = dark ? Rgb(86,88,90) : Rgb(200,201,201);
            int per = s.Rows * s.Columns, start = page * per;
            int total = Count(photos.Count, s);
            double w = size.Width, h = size.Height;
            double m = Math.Min(s.Margin, Math.Min(w, h) * 0.145);
            double avail = w - 2 * m;
            double top = m, bottom = h - m;
            double scale = Math.Min(1, Math.Min(w, h) / 510);
            bool title = !String.IsNullOrWhiteSpace(s.Title);
            bool footer = !String.IsNullOrWhiteSpace(s.Footer) || s.PageNumbers;
            string headFont = s.Style == 0 ? "Georgia" : s.Style == 1 ? "Arial" : "Consolas";
            string mono = s.Style == 1 ? "Arial" : "Consolas";
            if (title)
            {
                Text(paper, s.Title.Trim(), headFont, 25 * scale, s.Style == 1, ink, Math.Max(m, 2 * scale),
                    Math.Max(2 * scale, top - 3 * scale), avail - 98 * scale, false, false);
                Text(paper, photos.Count.ToString("D2") + (photos.Count == 1 ? " FRAME" : " FRAMES"), mono,
                    10 * scale, false, mid, w - m, top + 9 * scale, 94 * scale, true, false);
                top += 38 * scale;
            }
            if (footer)
            {
                double line = Math.Min(bottom, h - 2 * scale) - 19 * scale;
                paper.Rules.Add(new SheetRule { Color = rule, Bounds = new Rect(m, line, avail, .62) });
                Text(paper, s.Footer.Trim(), mono, 9.3 * scale, false, mid, m, line + 8 * scale, avail - (s.PageNumbers ? 86 * scale : 0), false, false);
                if (s.PageNumbers)
                    Text(paper, String.Format("{0:D2} / {1:D2}", page + 1, total), mono, 9.3 * scale, false, ink, w - m, line + 8 * scale, 82 * scale, true, false);
                bottom = line - 12 * scale;
            }
            double gap = Math.Min(s.Gap, Math.Min(avail / s.Columns, (bottom - top) / s.Rows) * .39);
            double cw = (avail - (s.Columns - 1) * gap) / s.Columns;
            double ch = (bottom - top - (s.Rows - 1) * gap) / s.Rows;
            int lines = s.Caption == 7 && !s.ProofBoxes ? 0 : (s.Caption == 3 || s.Caption == 4 ? 2 : 1);
            double fontSize = Math.Min(s.Size, Math.Min(cw / 4, (ch * .54) / (lines * 1.22 + .46)));
            double labelH = lines == 0 ? 0 : fontSize * (lines * 1.22 + .46);
            double ih = ch - labelH;
            for (int i = start; i < Math.Min(photos.Count, start + per); i++)
            {
                var p = photos[i]; int cell = i - start;
                double x = m + (cell % s.Columns) * (cw + gap);
                double y = top + (cell / s.Columns) * (ch + gap);
                bool sideways = p.Rotation % 180 != 0;
                double pw = sideways ? p.PixelHeight : p.PixelWidth;
                double ph = sideways ? p.PixelWidth : p.PixelHeight;
                double ratio = s.Fill ? Math.Max(cw / pw, ih / ph) : Math.Min(cw / pw, ih / ph);
                double dw = pw * ratio, dh = ph * ratio;
                paper.Images.Add(new SheetImage { Photo = p, Index = i, Clip = new Rect(x, y, cw, ih),
                    Draw = new Rect(x + (cw - dw) * (s.Fill ? p.CropX : .5), y + (ih - dh) * (s.Fill ? p.CropY : .5), dw, dh) });
                if (lines == 0) continue;
                double ty = y + ih + fontSize * .41;
                double labelWidth = cw;
                if (s.ProofBoxes)
                {
                    double side = Math.Min(fontSize * 1.05, cw * .27);
                    var box = new Rect(x + cw - side, ty + .09 * fontSize, side, side);
                    ProofBox(paper, box, ink, mid, i + 1, CaptionFor(p,i+1,s));
                    labelWidth -= side + .55 * fontSize;
                }
                if (s.Caption == 7) continue;
                bool prefix = s.Numbers && s.Caption != 6 && labelWidth >= fontSize * 8;
                double indent = 0;
                if (prefix)
                {
                    string n = (i + 1).ToString("D2");
                    indent = (n.Length * .57 + .93) * fontSize;
                    Text(paper, n, mono, fontSize * .93, false, mid, x, ty + fontSize * .04, indent - 2, false, false);
                }
                Text(paper, CaptionFor(p, i+1, s), mono, fontSize, false, ink, x + indent, ty, labelWidth - indent, false, s.Caption == 0 || lines == 2);
                if (lines == 2)
                    Text(paper, DateLabel(s.Caption == 3 ? p.Taken : p.Created), mono, fontSize * .91, false, mid,
                        x + indent, ty + fontSize * 1.21, labelWidth - indent, false, false);
            }
            return paper;
        }

        static void ProofBox(SheetPage page, Rect box, Color ink, Color stroke, int number, string caption)
        {
            double pen = Math.Max(.3, Math.Min(.8, box.Width / 13));
            page.Rules.Add(new SheetRule { Bounds = new Rect(box.X, box.Y, box.Width, pen), Color = stroke });
            page.Rules.Add(new SheetRule { Bounds = new Rect(box.X, box.Bottom - pen, box.Width, pen), Color = stroke });
            page.Rules.Add(new SheetRule { Bounds = new Rect(box.X, box.Y, pen, box.Height), Color = stroke });
            page.Rules.Add(new SheetRule { Bounds = new Rect(box.Right - pen, box.Y, pen, box.Height), Color = stroke });
            page.Checks.Add(new SheetCheck {
                Bounds = box, Name = "Pick_" + number.ToString("D4", CultureInfo.InvariantCulture), Ink = ink,
                Tooltip = "Select photo " + number + (String.IsNullOrWhiteSpace(caption) ? "" : " - " + Clean(caption, 150))
            });
        }

        static void Text(SheetPage sheet, string text, string font, double size, bool bold,
            Color color, double x, double y, double width, bool right, bool tail)
        {
            if (String.IsNullOrWhiteSpace(text) || width < 1 || size < .5) return;
            text = Clean(text, 2048);
            var label = new SheetText { Text = text, Font = font, Size = size, Bold = bold, Color = color, X = x, Y = y };
            double used = label.Format().WidthIncludingTrailingWhitespace;
            if (used > width)
            {
                var chars = StringInfo.ParseCombiningCharacters(text);
                int lo = 0, hi = chars.Length - 1;
                string best = "…";
                while (lo <= hi)
                {
                    int n = (hi + lo) / 2;
                    int end = tail ? (n + 1) / 2 : 0;
                    label.Text = text.Substring(0, chars[n-end]) + "…" + (end > 0 ? text.Substring(chars[chars.Length - end]) : "");
                    if (label.Format().WidthIncludingTrailingWhitespace <= width) { best = label.Text; lo = n + 1; }
                    else hi = n - 1;
                }
                label.Text = best;
                used = label.Format().WidthIncludingTrailingWhitespace;
                if (used > width) return;
            }
            if (right) label.X -= used;
            sheet.Labels.Add(label);
        }
    }
}
