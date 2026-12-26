using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Proofsheet
{
    public sealed class SheetPaginator : DocumentPaginator, IDocumentPaginatorSource
    {
        private readonly SheetPage[] pages;
        private readonly Size originalSize;
        private readonly Rect printable;
        private Size paperSize;

        public SheetPaginator(IList<SheetPage> pages, Size paper, Rect printableArea)
        {
            if (pages == null) throw new ArgumentNullException("pages");
            CheckSize(paper);
            this.pages = new List<SheetPage>(pages).ToArray();
            originalSize = paperSize = paper;
            var bounds = new Rect(paper);
            var area = Rect.Intersect(bounds, printableArea);
            printable = area.Width > 0 && area.Height > 0 ? area : bounds;
        }

        public override bool IsPageCountValid { get { return true; } }
        public override int PageCount { get { return pages.Length; } }
        public override IDocumentPaginatorSource Source { get { return this; } }
        DocumentPaginator IDocumentPaginatorSource.DocumentPaginator { get { return this; } }

        public override Size PageSize
        {
            get { return paperSize; }
            set
            {
                CheckSize(value);
                if (value == paperSize) return;
                paperSize = value;
                if (PageCount > 0) OnPagesChanged(new PagesChangedEventArgs(0, PageCount));
            }
        }

        public override DocumentPage GetPage(int pageNumber)
        {
            if (pageNumber < 0) throw new ArgumentOutOfRangeException("pageNumber");
            if (pageNumber >= pages.Length) return DocumentPage.Missing;

            Rect area = printable;
            area.Scale(paperSize.Width / originalSize.Width, paperSize.Height / originalSize.Height);
            var page = pages[pageNumber];
            double scale = Math.Min(area.Width / page.Width, area.Height / page.Height);
            double width = page.Width * scale;
            double height = page.Height * scale;
            var content = new Rect(area.X + (area.Width - width) / 2,
                                   area.Y + (area.Height - height) / 2, width, height);

            int dpi = (int)Math.Max(1, Math.Min(600, Math.Ceiling(300 * scale * 72 / 96)));
            DrawingVisual drawing = SheetRenderer.Draw(page, dpi, false);
            drawing.Transform = new MatrixTransform(scale, 0, 0, scale, content.X, content.Y);
            var visual = new ContainerVisual();
            visual.Children.Add(drawing);
            return new DocumentPage(visual, paperSize, new Rect(paperSize), content);
        }

        private static void CheckSize(Size size)
        {
            if (!(size.Width > 0 && size.Height > 0) ||
                Double.IsInfinity(size.Width) || Double.IsInfinity(size.Height))
                throw new ArgumentOutOfRangeException("paper", "The printer paper size must be positive.");
        }
    }
}
