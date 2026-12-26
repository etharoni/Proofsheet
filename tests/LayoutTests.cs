using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class LayoutTests
    {
        private const double Epsilon = 0.001;

        private static readonly double[,] PaperInches = {
            { 8.5, 11 }, { 210 / 25.4, 297 / 25.4 }, { 297 / 25.4, 420 / 25.4 },
            { 8.5, 14 }, { 5, 7 }, { 8, 10 }, { 12, 12 }
        };

        public static void Run()
        {
            var photos = Fixtures();
            CheckPapersAndGrids(photos);
            CheckCaptions(photos);
            CheckPages(photos);
            CheckText(photos);
        }

        private static List<Photo> Fixtures()
        {
            var pixels = BitmapSource.Create(16, 9, 96, 96, PixelFormats.Bgra32, null, new byte[16 * 9 * 4], 64);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            var date = new DateTime(2020, 2, 29, 8, 45, 0);
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                var bytes = stream.ToArray();
                var regular = Photo.Sample(bytes, "DSC_9820.jpg", date);
                var tall = Photo.Sample(bytes, "Portrait.png", date);
                var pictures = new List<Photo>();
                for (int i = 0; i < 120; i++)
                {
                    var photo = (i % 2 == 0 ? regular : tall).Copy();
                    photo.Rotation = (i % 4) * 90;
                    photo.Note = "Caf\u00e9 " + (i + 1);
                    pictures.Add(photo);
                }
                pictures.Add(Photo.Sample(bytes, "R\u00e9union_" + new string('W', 80) + "_0248.JPG", date));
                return pictures;
            }
        }

        private static void CheckPapersAndGrids(IList<Photo> photos)
        {
            Require(Layout.Papers.Length == PaperInches.GetLength(0), "Check the paper list against physical sizes.");
            int[,] grids = { { 1, 1 }, { 4, 3 }, { 10, 12 }, { 1, 12 }, { 10, 1 } };
            int[] margins = { 0, 30, 72, 0, 72 };
            int[] gaps = { 0, 12, 36, 36, 0 };
            for (int paper = 0; paper < Layout.Papers.Length; paper++)
                for (int orientation = 0; orientation < 2; orientation++)
                    for (int variant = 0; variant < grids.GetLength(0); variant++)
                    {
                        int seed = paper * 10 + orientation * 5 + variant;
                        var settings = new Options {
                            Paper = paper, Landscape = orientation == 1,
                            Columns = grids[variant, 0], Rows = grids[variant, 1],
                            Margin = margins[variant], Gap = gaps[variant], Fill = seed % 2 == 0,
                            Caption = seed % 8, Size = variant == 2 ? 16 : seed % 3 == 0 ? 6 : 10,
                            Title = variant == 0 ? "" : "Contact sheet", Footer = variant == 4 ? "" : "Proof",
                            Numbers = seed % 3 != 0, PageNumbers = seed % 4 != 0,
                            Color = seed % 3, Style = (seed / 3) % 3
                        };
                        double width = PaperInches[paper, orientation];
                        double height = PaperInches[paper, 1 - orientation];
                        int cells = settings.Columns * settings.Rows;
                        var page = Layout.Build(photos, settings, 0);
                        string context = Layout.Papers[paper] + " case " + seed + ". ";
                        Require(Near(page.Width, width * 72) && Near(page.Height, height * 72),
                                context + "Physical page size or orientation changed.");
                        Require(page.Images.Count == cells && Layout.Count(cells, settings) == 1 &&
                                Layout.Count(cells + 1, settings) == 2, context + "Wrong pagination.");
                        if (variant == 0)
                        {
                            var bitmap = SheetRenderer.Bitmap(page, 24, true);
                            Require(bitmap.PixelWidth == Math.Round(width * 24) && bitmap.PixelHeight == Math.Round(height * 24),
                                    context + "Raster dimensions disagree with physical paper size.");
                        }
                        CheckGrid(page, settings, context);
                    }
        }

        private static void CheckGrid(SheetPage page, Options settings, string context)
        {
            var bounds = new Rect(0, 0, page.Width, page.Height);
            var first = page.Images[0].Clip;
            Require(page.Background.A == 255, context + "Page background is transparent.");
            foreach (var rule in page.Rules) Require(Contains(bounds, rule.Bounds), context + "Rule escaped the page.");
            for (int i = 0; i < page.Images.Count; i++)
            {
                var image = page.Images[i];
                Rect cell = image.Clip, draw = image.Draw;
                Require(image.Index == i && cell.Width > 0 && cell.Height > 0 && Contains(bounds, cell),
                        context + "Image cell is missing or out of bounds.");
                Require(Near(cell.Width, first.Width) && Near(cell.Height, first.Height), context + "Uneven grid.");
                Require(Near(cell.Left + cell.Right, draw.Left + draw.Right) &&
                        Near(cell.Top + cell.Bottom, draw.Top + draw.Bottom), context + "Photo is off center.");
                Require(settings.Fill ? Contains(draw, cell) : Contains(cell, draw), context + "Incorrect fill or fit.");
                Require(Near(draw.Width / draw.Height, image.Photo.Rotation % 180 == 0 ? 16.0 / 9 : 9.0 / 16),
                        context + "Photo was stretched or rotated incorrectly.");
                if (i % settings.Columns != 0)
                {
                    var left = page.Images[i - 1].Clip;
                    Require(Near(left.Top, cell.Top) && left.Right <= cell.Left + Epsilon, context + "Columns overlap.");
                }
                if (i >= settings.Columns)
                {
                    var above = page.Images[i - settings.Columns].Clip;
                    Require(Near(above.Left, cell.Left) && above.Bottom <= cell.Top + Epsilon, context + "Rows overlap.");
                }
            }
            foreach (var label in page.Labels)
            {
                Require(label.Size > 0 && label.X >= -Epsilon && label.Y < page.Height &&
                        label.X + label.Format().WidthIncludingTrailingWhitespace <= page.Width + Epsilon,
                        context + "Text extends off the paper.");
            }
        }

        private static void CheckCaptions(IList<Photo> photos)
        {
            var s = new Options { Columns = 1, Rows = 1, Numbers = false, PageNumbers = false };
            var expected = new[] {
                "DSC_9820.jpg", "29 Feb 2020", "29 Feb 2020", "DSC_9820.jpg|29 Feb 2020",
                "DSC_9820.jpg|29 Feb 2020", "Caf\u00e9 1", "001", ""
            };
            for (int caption = 0; caption < expected.Length; caption++)
            {
                s.Caption = caption;
                var p = Layout.Build(photos, s, 0);
                Require(String.Join("|", p.Labels.Select(t => t.Text)) == expected[caption],
                        "Caption mode " + caption + " produced unexpected text.");
            }
            s.Caption = 5;
            var unnamed = photos[0].Copy();
            unnamed.Note = "   ";
            Require(Layout.Build(new[] { unnamed }, s, 0).Labels.Single().Text == unnamed.Name,
                    "Missing custom note lost its filename fallback.");
            Require(Layout.DateLabel(null) == "No EXIF date", "Missing date should stay explicit.");
            s.Caption = 0;
            s.Numbers = true;
            Require(Layout.Build(photos, s, 100).Labels[0].Text == "101", "Sequence should continue across pages.");
        }

        private static void CheckPages(IList<Photo> photos)
        {
            var project = new Project { Photos = photos.Take(17).Select(p => p.Copy()).ToList() };
            var s = project.Settings;
            s.Columns = s.Rows = 2;
            s.Caption = 7;
            s.OnlyPicks = true;
            bool emptyRejected = false;
            try { Layout.All(project); }
            catch (InvalidOperationException) { emptyRejected = true; }
            Require(emptyRejected, "An empty selection should not export blank pages.");
            int[] picks = { 1, 3, 6, 8, 12 };
            foreach (int pick in picks) project.Photos[pick].Picked = true;
            var pages = Layout.All(project);
            Require(pages.Count == 2 && pages[1].Images.Count == 1 &&
                    pages[1].Labels.Single().Text == "02 / 02", "Wrong final page or footer count.");
            var images = pages.SelectMany(p => p.Images).ToArray();
            for (int i = 0; i < picks.Length; i++)
                Require(images[i].Index == i && images[i].Photo == project.Photos[picks[i]], "Picks changed order.");
            var copy = project.Copy();
            copy.Settings.OnlyPicks = false;
            copy.Photos[1].Picked = false;
            Require(Layout.All(copy).Count == 5 && project.Visible().Count == 5, "Snapshot changed the original.");
        }

        private static void CheckText(IList<Photo> photos)
        {
            Require(Layout.Clean("A\r\nB", 10) == "A  B", "Unexpected line break in cleaned text.");
            Require(Layout.Clean("X\ud83d\udcf7Z", 2) == "X", "Truncation split a surrogate pair.");
            var multiline = photos[0].Copy();
            multiline.Note = "A\u2028B\u2029C";
            var noteOnly = new Options { Caption = 5, Numbers = false, PageNumbers = false };
            Require(Layout.Build(new[] { multiline }, noteOnly, 0).Labels.Single().Text == "A B C",
                    "Unicode line and paragraph separators must stay on one line.");
            var narrow = new Options { PageNumbers = false, Numbers = false };
            var label = Layout.Build(new[] { photos[photos.Count - 1] }, narrow, 0).Labels.Single();
            Require(label.Text.Contains("\u2026") && label.Text.EndsWith("0248.JPG", StringComparison.Ordinal),
                    "Truncation lost the distinguishing filename suffix.");
            for (int style = 0; style < 3; style++)
            {
                var s = new Options { Style = style, Margin = 0, Title = "\u00c5\u00c9lie", Caption = 7 };
                var sheet = Layout.Build(photos, s, 0);
                var title = sheet.Labels.First(t => t.Text == s.Title);
                Rect ink = title.Format().BuildGeometry(new Point(title.X, title.Y)).Bounds;
                Require(ink.Top >= -Epsilon && ink.Left >= -Epsilon && ink.Bottom <= sheet.Images[0].Clip.Top,
                        "Zero-margin title clips accented text in " + title.Font + ".");
            }
        }

        private static bool Contains(Rect outer, Rect inner)
        {
            return inner.Left >= outer.Left - Epsilon && inner.Top >= outer.Top - Epsilon &&
                   inner.Right <= outer.Right + Epsilon && inner.Bottom <= outer.Bottom + Epsilon;
        }

        private static bool Near(double a, double b) { return Math.Abs(a - b) < Epsilon; }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
