using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class PdfWriter
    {
        public static void Write(Stream output, IList<SheetPage> pages, int dpi,
                                 Action<int, int> progress, CancellationToken token)
        {
            if (output == null) throw new ArgumentNullException("output");
            if (!output.CanWrite || (output.CanSeek && (output.Position != 0 || output.Length != 0)))
                throw new ArgumentException("PDF export needs an empty writable stream.", "output");
            if (pages == null) throw new ArgumentNullException("pages");
            if (pages.Count == 0) throw new ArgumentException("There are no pages to export.", "pages");
            if (dpi <= 0) throw new ArgumentOutOfRangeException("dpi");
            token.ThrowIfCancellationRequested();

            int total = 0;
            foreach (SheetPage page in pages)
            {
                if (page == null || !(page.Width > 0 && page.Height > 0) ||
                    Double.IsInfinity(page.Width) || Double.IsInfinity(page.Height))
                    throw new ArgumentException("Each page needs a positive size.", "pages");
                total = checked(total + page.Images.Count);
            }
            using (var jpeg = new MemoryStream())
                new Document(output, token, jpeg).Export(pages, dpi, progress, total);
        }

        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        static string Number(double value)
        {
            if (Double.IsInfinity(value) || Double.IsNaN(value))
                throw new InvalidDataException("The sheet contains an invalid coordinate.");
            return value.ToString("0.####", Invariant);
        }

        static string Pair(double x, double y) { return Number(x) + " " + Number(y); }

        static string Hex(string text)
        {
            return BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(text)).Replace("-", "");
        }

        static string Rectangle(Rect box, double height)
        {
            return Pair(box.X, height - box.Bottom) + " " + Pair(box.Width, box.Height) + " re ";
        }

        static string Ink(Color color, Color background)
        {
            double a = color.A / 255.0;
            return Number((a * color.R + (1 - a) * background.R) / 255) + " " +
                   Number((a * color.G + (1 - a) * background.G) / 255) + " " +
                   Number((a * color.B + (1 - a) * background.B) / 255) + " rg\n";
        }

        sealed class Document
        {
            readonly Stream output;
            readonly CancellationToken token;
            readonly MemoryStream jpeg;
            byte[] scratch;
            readonly List<long> offsets = new List<long> { 0 };
            readonly TextFonts fonts;
            readonly HashSet<string> fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, int> checkMarks = new Dictionary<string, int>();
            readonly StringBuilder fields = new StringBuilder();
            int emptyMark;
            long written;

            public Document(Stream output, CancellationToken token, MemoryStream jpeg)
            {
                this.output = output;
                this.token = token;
                this.jpeg = jpeg;
                this.fonts = new TextFonts(this);
            }

            void Bytes(byte[] data, int count = -1)
            {
                if (count < 0) count = data.Length;
                output.Write(data, 0, count);
                written += count;
            }

            void Ascii(string value) { Bytes(Encoding.ASCII.GetBytes(value)); }

            int Reserve()
            {
                offsets.Add(-1);
                return offsets.Count - 1;
            }

            void Begin(int id)
            {
                token.ThrowIfCancellationRequested();
                offsets[id] = written;
                Ascii(id + " 0 obj\n");
            }

            void ObjectAt(int id, string body)
            {
                Begin(id);
                Ascii(body + "\nendobj\n");
            }

            public int Object(string body)
            {
                int id = Reserve();
                ObjectAt(id, body);
                return id;
            }

            public int Data(string text) { return Data("", Encoding.ASCII.GetBytes(text)); }

            int Data(string entries, byte[] data, int count = -1)
            {
                if (count < 0) count = data.Length;
                int id = Reserve();
                Begin(id);
                Ascii("<< " + entries + "/Length " + count + " >>\nstream\n");
                Bytes(data, count);
                Ascii("\nendstream\nendobj\n");
                return id;
            }

            public void Export(IList<SheetPage> pages, int dpi, Action<int, int> progress, int total)
            {
                Ascii("%PDF-1.5\n");
                Bytes(new byte[] { 37, 226, 227, 207, 211, 10 });
                int root = Reserve(), tree = Reserve(), resources = Reserve();
                var kids = new StringBuilder();
                int completed = 0;
                foreach (SheetPage page in pages)
                {
                    token.ThrowIfCancellationRequested();
                    var content = new StringBuilder();
                    var images = new StringBuilder();
                    var bounds = new Rect(0, 0, page.Width, page.Height);
                    content.Append(Ink(page.Background, Colors.White))
                           .Append(Rectangle(bounds, page.Height)).Append("f\n");
                    foreach (SheetRule rule in page.Rules)
                    {
                        if (rule.Bounds.IsEmpty) continue;
                        content.Append(Ink(rule.Color, page.Background))
                               .Append(Rectangle(rule.Bounds, page.Height)).Append("f\n");
                    }
                    for (int index = 0; index < page.Images.Count; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        SheetImage image = page.Images[index];
                        Rect visible = Rect.Intersect(Rect.Intersect(image.Draw, image.Clip), bounds);
                        if (visible.Width > 0 && visible.Height > 0)
                        {
                            Rect drawn;
                            int id = Picture(image, visible, page.Background, dpi, out drawn);
                            Rect clip = SharedEdges(page.Images, index, visible);
                            images.Append("/I").Append(id).Append(" ").Append(id).Append(" 0 R ");
                            content.Append("q ").Append(Rectangle(clip, page.Height)).Append("W n ")
                                   .Append(Number(drawn.Width)).Append(" 0 0 ").Append(Number(drawn.Height))
                                   .Append(" ").Append(Pair(drawn.X, page.Height - drawn.Bottom))
                                   .Append(" cm /I").Append(id).Append(" Do Q\n");
                        }
                        completed++;
                        if (progress != null) progress(completed, total);
                    }
                    foreach (SheetText label in page.Labels)
                    {
                        token.ThrowIfCancellationRequested();
                        if (String.IsNullOrEmpty(label.Text)) continue;
                        content.Append(Ink(label.Color, page.Background));
                        fonts.Draw(content, label, page.Height);
                    }
                    int instructions = Data(content.ToString());
                    int pageId = Reserve();
                    string annotations = Checkboxes(page, pageId);
                    ObjectAt(pageId, "<< /Type /Page /Parent " + tree + " 0 R /MediaBox [0 0 " +
                        Pair(page.Width, page.Height) + "] /Resources << /Font " + resources +
                        " 0 R /XObject << " + images + ">> >> /Contents " + instructions + " 0 R " + annotations + ">>");
                    kids.Append(pageId).Append(" 0 R ");
                }
                ObjectAt(resources, fonts.Write());
                ObjectAt(tree, "<< /Type /Pages /Count " + pages.Count + " /Kids [" + kids + "] >>");
                string acroForm = fields.Length == 0 ? "" : "/AcroForm " +
                    Object("<< /Fields [" + fields + "] /NeedAppearances false >>") + " 0 R ";
                ObjectAt(root, "<< /Type /Catalog /Pages " + tree + " 0 R " + acroForm + ">>");
                long start = written;
                Ascii("xref\n0 " + offsets.Count + "\n0000000000 65535 f \n");
                for (int i = 1; i < offsets.Count; i++)
                {
                    if (offsets[i] < 0 || offsets[i] > 9999999999L)
                        throw new InvalidDataException("The document is too large for PDF export.");
                    Ascii(offsets[i].ToString("D10", Invariant) + " 00000 n \n");
                }
                Ascii("trailer\n<< /Root " + root + " 0 R /Size " + offsets.Count +
                      " >>\nstartxref\n" + start + "\n%%EOF\n");
                if (total == 0 && progress != null) progress(1, 1);
                token.ThrowIfCancellationRequested();
            }

            string FieldName(string requested)
            {
                var safe = new StringBuilder();
                foreach (char c in requested ?? "")
                    safe.Append((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                                (c >= '0' && c <= '9') || c == '-' || c == '_' ? c : '_');
                string stem = safe.Length == 0 ? "Pick" : safe.ToString();
                string name = stem;
                for (int n = 2; !fieldNames.Add(name); n++) name = stem + "_" + n.ToString(Invariant);
                return name;
            }

            string Checkboxes(SheetPage page, int pageId)
            {
                if (page.Checks.Count == 0) return "";
                const string form = "/Type /XObject /Subtype /Form /FormType 1 /BBox [0 0 100 100] /Resources << >> ";
                if (emptyMark == 0) emptyMark = Data(form, new byte[0]);
                var annotations = new StringBuilder("/Annots [");
                foreach (SheetCheck check in page.Checks)
                {
                    token.ThrowIfCancellationRequested();
                    if (check == null || !(check.Bounds.Width > 0 && check.Bounds.Height > 0))
                        throw new InvalidDataException("A proof checkbox has invalid bounds.");
                    Rect box = check.Bounds;
                    string rect = Pair(box.Left, page.Height - box.Bottom) + " " + Pair(box.Right, page.Height - box.Top);
                    string name = FieldName(check.Name);
                    string tooltip = String.IsNullOrWhiteSpace(check.Tooltip) ? name : check.Tooltip;
                    string color = Ink(check.Ink, page.Background);
                    int mark;
                    if (!checkMarks.TryGetValue(color, out mark))
                    {
                        mark = Data(form, Encoding.ASCII.GetBytes(color +
                            "13 48 m 23 58 l 42 39 l 76 80 l 87 71 l 43 18 l h f\n"));
                        checkMarks.Add(color, mark);
                    }
                    int id = Object("<< /Type /Annot /Subtype /Widget /FT /Btn /Ff 0 /F 4 " +
                        "/T (" + name + ") /TU <FEFF" + Hex(tooltip) + "> /P " + pageId + " 0 R " +
                        "/Rect [" + rect + "] /Border [0 0 0] /BS << /W 0 >> /H /N " +
                        "/V /Off /DV /Off /AS /Off /AP << /N << /Off " + emptyMark +
                        " 0 R /Yes " + mark + " 0 R >> >> >>");
                    fields.Append(id).Append(" 0 R ");
                    annotations.Append(id).Append(" 0 R ");
                }
                return annotations.Append("] ").ToString();
            }

            static Rect SharedEdges(List<SheetImage> images, int index, Rect visible)
            {
                // Let only one cell clip each shared edge to avoid hairline gaps from antialiasing.
                const double epsilon = 1e-6;
                bool right = false, below = false;
                for (int i = index + 1; i < images.Count && !(right && below); i++)
                {
                    Rect next = Rect.Intersect(images[i].Draw, images[i].Clip);
                    if (next.Width <= 0 || next.Height <= 0) continue;
                    right |= Math.Abs(visible.Right - next.Left) < epsilon &&
                             next.Top <= visible.Top + epsilon && next.Bottom >= visible.Bottom - epsilon;
                    below |= Math.Abs(visible.Bottom - next.Top) < epsilon &&
                             next.Left <= visible.Left + epsilon && next.Right >= visible.Right - epsilon;
                }
                if (right) visible.Width += 1;
                if (below) visible.Height += 1;
                return visible;
            }

            int Picture(SheetImage image, Rect visible, Color background, int dpi, out Rect drawn)
            {
                Rect box = image.Draw;
                BitmapSource source = image.Photo.Decode(SheetRenderer.DecodeEdge(box, dpi));
                token.ThrowIfCancellationRequested();

                double sx = box.Width / source.PixelWidth, sy = box.Height / source.PixelHeight;
                const double epsilon = 1e-8;
                int x = Math.Min(source.PixelWidth - 1, Math.Max(0, (int)Math.Floor((visible.X - box.X) / sx + epsilon)));
                int y = Math.Min(source.PixelHeight - 1, Math.Max(0, (int)Math.Floor((visible.Y - box.Y) / sy + epsilon)));
                int right = Math.Max(x + 1, Math.Min(source.PixelWidth, (int)Math.Ceiling((visible.Right - box.X) / sx - epsilon)));
                int lower = Math.Max(y + 1, Math.Min(source.PixelHeight, (int)Math.Ceiling((visible.Bottom - box.Y) / sy - epsilon)));
                var crop = new Int32Rect(x, y, right - x, lower - y);
                drawn = new Rect(box.X + sx * x, box.Y + sy * y, sx * crop.Width, sy * crop.Height);
                byte[] pixels = Flatten(source, crop, background);
                token.ThrowIfCancellationRequested();

                // Rebuild from pixels so embedded JPEGs cannot carry GPS or other source metadata.
                BitmapSource clean = BitmapSource.Create(crop.Width, crop.Height, 96, 96,
                    PixelFormats.Bgr24, null, pixels, crop.Width * 3);
                var encoder = new JpegBitmapEncoder { QualityLevel = 94 };
                encoder.Frames.Add(BitmapFrame.Create(clean));
                jpeg.SetLength(0);
                encoder.Save(jpeg);
                token.ThrowIfCancellationRequested();
                return Data("/Type /XObject /Subtype /Image /Width " + crop.Width +
                    " /Height " + crop.Height + " /ColorSpace /DeviceRGB /BitsPerComponent 8 " +
                    "/Interpolate true /Filter /DCTDecode ", jpeg.GetBuffer(), checked((int)jpeg.Length));
            }

            byte[] Flatten(BitmapSource source, Int32Rect crop, Color background)
            {
                bool opaque = source.Format == PixelFormats.Bgr24 || source.Format == PixelFormats.Bgr32 ||
                              source.Format == PixelFormats.Rgb24 || source.Format == PixelFormats.Gray8;
                PixelFormat format = opaque ? PixelFormats.Bgr24 : PixelFormats.Pbgra32;
                if (source.Format != format) source = new FormatConvertedBitmap(source, format, null, 0);
                int stride = checked(crop.Width * (opaque ? 3 : 4));
                int used = checked(stride * crop.Height);
                const int reuseLimit = 4 * 1024 * 1024;
                byte[] data;
                if (used > reuseLimit) data = new byte[used];
                else
                {
                    if (scratch == null || scratch.Length < used)
                        scratch = new byte[Math.Max(used, scratch == null ? 65536 : Math.Min(reuseLimit, scratch.Length * 2))];
                    data = scratch;
                }
                source.CopyPixels(crop, data, stride, 0);
                if (opaque) return data;

                for (int src = 0, dst = 0; src < used; src += 4)
                {
                    if ((src & 0x3ffff) == 0) token.ThrowIfCancellationRequested();
                    int inv = 255 - data[src + 3];
                    data[dst++] = (byte)(data[src]     + (background.B * inv + 127) / 255);
                    data[dst++] = (byte)(data[src + 1] + (background.G * inv + 127) / 255);
                    data[dst++] = (byte)(data[src + 2] + (background.R * inv + 127) / 255);
                }
                return data;
            }
        }

        sealed class TextFonts
        {
            const int First = 33, PerFont = 256 - First;
            readonly Document doc;
            readonly Dictionary<string, int> cache = new Dictionary<string, int>();
            readonly List<Glyph> glyphs = new List<Glyph>();

            public TextFonts(Document doc) { this.doc = doc; }

            public void Draw(StringBuilder content, SheetText label, double height)
            {
                var drawing = new DrawingGroup();
                using (DrawingContext dc = drawing.Open())
                    dc.DrawText(label.Format(), new Point(label.X, label.Y));
                content.Append("/Span << /ActualText <FEFF").Append(Hex(label.Text)).Append("> >> BDC\n");
                DrawGroup(content, drawing, height);
                content.Append("EMC\n");
            }

            void DrawGroup(StringBuilder content, DrawingGroup drawing, double height)
            {
                foreach (Drawing child in drawing.Children)
                {
                    var group = child as DrawingGroup;
                    if (group != null) DrawGroup(content, group, height);
                    var line = child as GlyphRunDrawing;
                    if (line != null) DrawRun(content, line.GlyphRun, height);
                }
            }

            void DrawRun(StringBuilder content, GlyphRun run, double height)
            {
                bool rtl = (run.BidiLevel & 1) != 0;
                double x = run.BaselineOrigin.X;
                var codes = new List<int>();
                var chars = run.Characters;
                var map = run.ClusterMap;
                int count = chars == null ? run.GlyphIndices.Count : chars.Count;
                for (int i = 0; i < count; )
                {
                    int from = map == null ? i : map[i], end = i + 1;
                    while (map != null && end < count && map[end] == from) end++;
                    int until = end == count ? run.GlyphIndices.Count : (map == null ? end : map[end]);
                    var unicode = new StringBuilder();
                    if (chars == null) unicode.Append('\uFFFD');
                    else for (int j = i; j < end; j++) unicode.Append(chars[j]);
                    codes.Add(Register(run, from, until, unicode.ToString(), rtl));
                    i = end;
                }
                if (rtl)
                {
                    codes.Reverse();
                    foreach (double advance in run.AdvanceWidths) x -= advance;
                }

                content.Append("BT ").Append(Pair(x, height - run.BaselineOrigin.Y)).Append(" Td ");
                int font = -1;
                foreach (int code in codes)
                {
                    int current = code / PerFont;
                    if (font != current)
                    {
                        if (font != -1) content.Append("> Tj ");
                        font = current;
                        content.Append("/F").Append(font).Append(" ").Append(Number(run.FontRenderingEmSize))
                               .Append(" Tf <");
                    }
                    content.Append((First + code % PerFont).ToString("X2", Invariant));
                }
                if (font != -1) content.Append("> Tj ");
                content.Append("ET\n");
            }

            int Register(GlyphRun run, int from, int until, string text, bool rtl)
            {
                var face = run.GlyphTypeface;
                double factor = 1000 / run.FontRenderingEmSize;
                var key = new StringBuilder().Append(face.FontUri).Append('|').Append(face.StyleSimulations)
                                             .Append('|').Append(rtl).Append('|');
                var indices = new ushort[until - from];
                var widths = new double[indices.Length];
                var offsets = new Point[indices.Length];
                double total = 0;
                for (int i = 0; i < indices.Length; i++)
                {
                    int j = i + from;
                    indices[i] = run.GlyphIndices[j];
                    widths[i] = run.AdvanceWidths[j] * factor;
                    total += widths[i];
                    Point pt = run.GlyphOffsets == null ? new Point() : run.GlyphOffsets[j];
                    offsets[i] = new Point(pt.X * factor, pt.Y * factor);
                    key.Append(indices[i]).Append(':').Append(Number(widths[i])).Append(':')
                       .Append(Pair(offsets[i].X, offsets[i].Y)).Append('|');
                }
                string lookup = key.Append(text).ToString();
                int id;
                if (cache.TryGetValue(lookup, out id)) return id;

                var cluster = new GlyphRun(face, run.BidiLevel, false, 1000, 1f, indices,
                    new Point(rtl ? total : 0, 0), widths, offsets, null, null, null, null, null);
                var glyph = new Glyph(doc, text, total, cluster.BuildGeometry());
                id = glyphs.Count;
                glyphs.Add(glyph);
                cache.Add(lookup, id);
                return id;
            }

            public string Write()
            {
                var fonts = new StringBuilder("<< ");
                for (int start = 0; start < glyphs.Count; start += PerFont)
                {
                    int count = Math.Min(PerFont, glyphs.Count - start);
                    var widths = new StringBuilder();
                    var names = new StringBuilder();
                    var procs = new StringBuilder();
                    var map = new StringBuilder(
                        "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
                        "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n" +
                        "/CMapName /Proofsheet" + start + " def\n/CMapType 2 def\n" +
                        "1 begincodespacerange\n<00> <FF>\nendcodespacerange\n");
                    Rect bounds = Rect.Empty;
                    for (int i = 0; i < count; i++)
                    {
                        Glyph g = glyphs[start + i];
                        int code = First + i;
                        string name = "/g" + code;
                        widths.Append(Number(g.Width)).Append(' ');
                        names.Append(name).Append(' ');
                        procs.Append(name).Append(' ').Append(g.ObjectId).Append(" 0 R ");
                        bounds.Union(g.Bounds);
                        if (i % 100 == 0) map.Append(Math.Min(100, count - i)).Append(" beginbfchar\n");
                        map.Append('<').Append(code.ToString("X2", Invariant)).Append("> <")
                           .Append(Hex(g.Text)).Append(">\n");
                        if (i % 100 == 99 || i == count - 1) map.Append("endbfchar\n");
                    }
                    map.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
                    int cmap = doc.Data(map.ToString());
                    int id = doc.Object("<< /Type /Font /Subtype /Type3 /FontBBox [" + Box(bounds) +
                        "] /FontMatrix [0.001 0 0 0.001 0 0] /FirstChar " + First + " /LastChar " +
                        (First + count - 1) + " /Widths [" + widths + "] /Resources << >> /CharProcs << " +
                        procs + ">> /Encoding << /Type /Encoding /Differences [" + First + " " + names +
                        "] >> /ToUnicode " + cmap + " 0 R >>");
                    fonts.Append("/F").Append(start / PerFont).Append(" ").Append(id).Append(" 0 R ");
                }
                return fonts.Append(">>").ToString();
            }

            static string Box(Rect bounds)
            {
                if (bounds.IsEmpty) return "0 0 0 0";
                return Pair(Math.Floor(bounds.Left), Math.Floor(-bounds.Bottom)) + " " +
                       Pair(Math.Ceiling(bounds.Right), Math.Ceiling(-bounds.Top));
            }

            sealed class Glyph
            {
                public readonly string Text;
                public readonly int ObjectId;
                public readonly double Width;
                public readonly Rect Bounds;

                public Glyph(Document doc, string text, double width, Geometry geometry)
                {
                    Text = text;
                    Width = width;
                    Bounds = geometry == null ? Rect.Empty : geometry.Bounds;
                    var path = new StringBuilder(Number(width) + " 0 " + Box(Bounds) + " d1\n");
                    if (!Bounds.IsEmpty)
                    {
                        var outline = Outline(geometry);
                        Matrix transform = outline.Transform == null ? Matrix.Identity : outline.Transform.Value;
                        foreach (PathFigure figure in outline.Figures)
                        {
                            Vertex(path, transform.Transform(figure.StartPoint), " m\n");
                            foreach (PathSegment segment in figure.Segments)
                            {
                                if (segment is LineSegment)
                                    Vertex(path, transform.Transform(((LineSegment)segment).Point), " l\n");
                                else if (segment is PolyLineSegment)
                                    foreach (Point q in ((PolyLineSegment)segment).Points)
                                        Vertex(path, transform.Transform(q), " l\n");
                                else if (segment is BezierSegment)
                                {
                                    var curve = (BezierSegment)segment;
                                    Vertex(path, transform.Transform(curve.Point1), " ");
                                    Vertex(path, transform.Transform(curve.Point2), " ");
                                    Vertex(path, transform.Transform(curve.Point3), " c\n");
                                }
                                else
                                {
                                    var points = ((PolyBezierSegment)segment).Points;
                                    for (int i = 0; i < points.Count; i++)
                                        Vertex(path, transform.Transform(points[i]), i % 3 == 2 ? " c\n" : " ");
                                }
                            }
                            path.Append("h\n");
                        }
                        path.Append(outline.FillRule == FillRule.EvenOdd ? "f*\n" : "f\n");
                    }
                    ObjectId = doc.Data(path.ToString());
                }

                static PathGeometry Outline(Geometry geometry)
                {
                    var path = PathGeometry.CreateFromGeometry(geometry);
                    foreach (PathFigure figure in path.Figures)
                        foreach (PathSegment segment in figure.Segments)
                            if (!(segment is LineSegment || segment is PolyLineSegment ||
                                  segment is BezierSegment || segment is PolyBezierSegment))
                                return geometry.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute);
                    return path;
                }

                static void Vertex(StringBuilder path, Point p, string op)
                {
                    path.Append(p.X.ToString("0.##", Invariant)).Append(' ')
                        .Append((-p.Y).ToString("0.##", Invariant)).Append(op);
                }
            }
        }
    }
}
