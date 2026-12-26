using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public sealed class PhotoRow
    {
        public Photo Source { get; private set; }
        public string Name { get { return Source.Name; } }
        public string AccessibleName { get { return Number + ". " + Source.Name + (Source.Picked ? ", starred" : ""); } }
        public string StarName { get { return (Source.Picked ? "Unstar " : "Star ") + Source.Name; } }
        public string Number { get; private set; }
        public string Star { get { return Source.Picked ? "\uE735" : "\uE734"; } }
        public string StarColor { get { return Source.Picked ? "#D96217" : "#A1A6A2"; } }
        public int Height { get; private set; }
        public int ImageHeight { get { return Math.Min(37, Height - 6); } }
        public string Tip { get { return Name + Environment.NewLine + Source.PixelWidth + " × " + Source.PixelHeight
            + " px   ·   " + Layout.DateLabel(Source.Taken) + Environment.NewLine + "Drag to reorder or double-click to inspect"; } }
        public BitmapSource Picture { get; private set; }
        public PhotoRow(Photo p, int index, bool compact)
        {
            Source = p; Number = (index + 1).ToString("D2");
            Height = compact ? 40 : 47;
            Picture = p.Thumbnail;
            if (p.Rotation != 0)
            {
                Picture = new TransformedBitmap(Picture, new RotateTransform(p.Rotation));
                Picture.Freeze();
            }
        }
    }

    public partial class Editor
    {
        List<PhotoRow> rows = new List<PhotoRow>();
        Photo pressed, dropTarget, collapseTo;
        bool dragInProgress, afterDrop;
        Point pressAt;
        ListBoxItem dragHighlight;
        DateTime lastScroll;
        List<Photo> Selected() { return Photos.SelectedItems.Cast<PhotoRow>().Select(r => r.Source).ToList(); }
        Photo FirstSelected() { var r = Photos.SelectedItem as PhotoRow; return r == null ? null : r.Source; }

        void InitPhotos()
        {
            Click("Rotate", RotateSelection);
            Click("Remove", RemoveSelected);
            Click("Star", StarSelection);
            Click("Inspect", Inspect);
            Photos.SelectionChanged += delegate
            {
                if (updating || doc == null) return;
                var row = FirstSelected();
                if (row != null)
                {
                    int at = visible.IndexOf(row);
                    if (at >= 0 && at / (S.Columns * S.Rows) != pageIndex)
                    {
                        pageIndex = at / (S.Columns * S.Rows);
                        RefreshPage();
                    }
                }
                PaintOverlay(); UpdateSelectionBar();
            };
            Photos.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                var b = e.OriginalSource as Button;
                var row = b == null ? null : b.DataContext as PhotoRow;
                if (row != null && (string)b.Tag == "Pick")
                {
                    e.Handled = true; ToggleStars(new[] { row.Source });
                }
            }));
            Photos.PreviewMouseLeftButtonDown += ListPressed;
            Photos.PreviewMouseRightButtonDown += ListMenu;
            Element("Paper").MouseLeftButtonDown += PaperPressed;
            Element("Paper").MouseRightButtonDown += PaperMenu;
            View.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.OriginalSource == View || e.OriginalSource is ScrollContentPresenter) Photos.UnselectAll();
            };
            Window.PreviewMouseMove += DragMove;
            Window.PreviewMouseLeftButtonUp += delegate
            {
                if (collapseTo != null && pressed == collapseTo && !dragInProgress && Keyboard.Modifiers == ModifierKeys.None)
                    SelectPhoto(collapseTo);
                pressed = collapseTo = null;
            };
            Window.PreviewDragEnter += DragOver;
            Window.PreviewDragOver += DragOver;
            Window.PreviewDragLeave += delegate(object sender, DragEventArgs e)
            {
                Point p = e.GetPosition(Window);
                if (p.X <= 0 || p.Y <= 0 || p.X >= Window.ActualWidth - 1 || p.Y >= Window.ActualHeight - 1)
                    EndDrag();
            };
            Window.PreviewDrop += Drop;
        }

        void Populate(IEnumerable<Photo> selected)
        {
            var keep = selected == null ? new HashSet<Photo>() : new HashSet<Photo>(selected);
            var scroll = Child<ScrollViewer>(Photos);
            double offset = scroll == null ? 0 : scroll.VerticalOffset;
            updating = true;
            try
            {
                bool compact = (Window.ActualHeight > 0 ? Window.ActualHeight : Window.Height) < 818;
                rows = doc.Photos.Select((p, i) => new PhotoRow(p, i, compact)).ToList();
                Photos.ItemsSource = rows;
                foreach (var row in rows.Where(r => keep.Contains(r.Source))) Photos.SelectedItems.Add(row);
                if (scroll != null) scroll.ScrollToVerticalOffset(offset);
            }
            finally { updating = false; }
            UpdateSelectionBar();
        }
        void UpdateSelectionBar()
        {
            int n = Photos.SelectedItems.Count;
            Display("Actions", n > 0); Display("SheetInfo", n == 0);
            Display("SelectedCount", View.ActualWidth > 507);
            Txt("SelectedCount").Text = n + " selected";
            Btn("Inspect").IsEnabled = n == 1;
        }
        void ScrollToPhoto(Photo p)
        {
            var row = rows.FirstOrDefault(r => r.Source == p);
            if (row != null) Photos.ScrollIntoView(row);
        }
        void SelectPhoto(Photo photo, bool additive = false, bool range = false)
        {
            var row = rows.FirstOrDefault(r => r.Source == photo);
            if (row == null) { Photos.UnselectAll(); return; }
            if (range && Photos.SelectedIndex >= 0)
            {
                int index = visible.IndexOf(photo), anchor = visible.IndexOf(FirstSelected());
                if (index < 0 || anchor < 0) { SelectPhoto(photo, additive); return; }
                int low = Math.Min(index, anchor), high = Math.Max(index, anchor);
                var rangeSet = new HashSet<Photo>(visible.Skip(low).Take(high - low + 1));
                updating = true;
                try
                {
                    if (!additive) Photos.UnselectAll();
                    foreach (var current in rows)
                        if (rangeSet.Contains(current.Source) && !Photos.SelectedItems.Contains(current)) Photos.SelectedItems.Add(current);
                }
                finally { updating = false; }
                PaintOverlay(); UpdateSelectionBar();
            }
            else if (additive)
            {
                if (Photos.SelectedItems.Contains(row)) Photos.SelectedItems.Remove(row);
                else Photos.SelectedItems.Add(row);
            }
            else { Photos.UnselectAll(); Photos.SelectedItem = row; }
            Photos.ScrollIntoView(row);
        }
        void ChangePhotos(Action change, IEnumerable<Photo> keep, Photo follow = null)
        {
            if (busy) return;
            BeforeChange();
            change();
            Populate(keep);
            if (follow != null)
            {
                int at = doc.Visible().IndexOf(follow);
                if (at >= 0) pageIndex = at / (S.Columns * S.Rows);
                ScrollToPhoto(follow);
            }
            RefreshPage();
        }
        void ToggleStars(IEnumerable<Photo> photos)
        {
            var group = photos.ToList();
            if (group.Count == 0) return;
            bool value = group.Any(p => !p.Picked);
            ChangePhotos(delegate { foreach (var p in group) p.Picked = value; }, Selected());
        }
        void StarSelection() { ToggleStars(Selected()); }
        void RotateSelection()
        {
            var group = Selected();
            if (group.Count == 0) return;
            ChangePhotos(delegate { foreach (var p in group) p.TurnClockwise(); }, group);
        }
        void RemoveSelected()
        {
            var group = Selected();
            if (group.Count == 0) return;
            int index = doc.Photos.IndexOf(group[0]);
            ChangePhotos(delegate
            {
                doc.Photos.RemoveAll(p => group.Contains(p));
                if (doc.Photos.Count == 0) { S.OnlyPicks = false; LeaveSample(); SyncInspector(); }
            }, null);
            if (index >= 0 && index < doc.Photos.Count) ScrollToPhoto(doc.Photos[index]);
            Toast(group.Count == 1 ? "Removed 1 photo from the sheet" : "Removed " + group.Count + " photos from the sheet", "Undo", () => History(false));
        }
        void ClearSheet()
        {
            if (doc.Photos.Count == 0) return;
            ChangePhotos(delegate { doc.Photos.Clear(); S.OnlyPicks = false; LeaveSample(); SyncInspector(); }, null);
            Toast("All photos removed from the sheet", "Undo", () => History(false));
        }
        void SortPhotos(Comparison<Photo> comparison)
        {
            if (doc.Photos.Count < 2) return;
            var keep = Selected();
            ChangePhotos(delegate { doc.Photos = doc.Photos.OrderBy(p => p, Comparer<Photo>.Create(comparison)).ToList(); },
                keep, keep.FirstOrDefault());
        }
        void MoveSelected(int direction)
        {
            var chosen = Selected(); if (chosen.Count == 0) return;
            var group = new HashSet<Photo>(chosen);
            var next = new List<Photo>(doc.Photos);
            for (int i = direction < 0 ? 1 : next.Count - 2; i >= 0 && i < next.Count; i -= direction)
            {
                int other = i + direction;
                if (!group.Contains(next[i]) || group.Contains(next[other])) continue;
                Photo temp = next[other]; next[other] = next[i]; next[i] = temp;
            }
            if (!next.SequenceEqual(doc.Photos)) ChangePhotos(() => doc.Photos = next, chosen, chosen[0]);
        }
        void Move(List<Photo> group, Photo target, bool after)
        {
            if (group.Count == 0 || target == null || group.Contains(target)) return;
            var next = doc.Photos.Where(p => !group.Contains(p)).ToList();
            int i = next.IndexOf(target);
            if (i < 0) return;
            next.InsertRange(i + (after ? 1 : 0), group);
            if (!next.SequenceEqual(doc.Photos)) ChangePhotos(() => doc.Photos = next, group, group[0]);
        }

        static T Child<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var item = VisualTreeHelper.GetChild(parent, i);
                var match = item as T ?? Child<T>(item);
                if (match != null) return match;
            }
            return null;
        }
        static T Parent<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null && !(node is T))
                node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            return node as T;
        }
        Photo Hit(Point xy)
        {
            if (page == null) return null;
            Point pt = new Point(xy.X / displayScale, xy.Y / displayScale);
            var item = page.Images.FirstOrDefault(i => i.Clip.Contains(pt));
            return item == null ? null : item.Photo;
        }
        void ListPressed(object sender, MouseButtonEventArgs e)
        {
            pressed = collapseTo = null;
            if (Parent<Button>(e.OriginalSource as DependencyObject) != null) return;
            var item = Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (item == null) return;
            var r = item.DataContext as PhotoRow; if (r == null) return;
            if (e.ClickCount == 2)
            {
                e.Handled = true; SelectPhoto(r.Source); Inspect(); return;
            }
            pressed = r.Source; pressAt = e.GetPosition(Window);
            if (Photos.SelectedItems.Count > 1 && item.IsSelected && Keyboard.Modifiers == ModifierKeys.None)
            { collapseTo = r.Source; e.Handled = true; }
        }
        void PaperPressed(object sender, MouseButtonEventArgs e)
        {
            pressed = Hit(e.GetPosition(Element("Paper")));
            pressAt = e.GetPosition(Window);
            Keyboard.Focus(Photos);
            if (pressed == null) { Photos.UnselectAll(); return; }
            bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            if (ctrl || shift || !Selected().Contains(pressed) || e.ClickCount == 2)
                SelectPhoto(pressed, ctrl, shift);
            else if (Photos.SelectedItems.Count > 1) collapseTo = pressed;
            if (e.ClickCount == 2)
            {
                pressed = null; Inspect();
            }
            e.Handled = true;
        }
        void ListMenu(object sender, MouseButtonEventArgs e)
        {
            var item = Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (item == null) return;
            if (!item.IsSelected) SelectPhoto(((PhotoRow)item.DataContext).Source);
            e.Handled = true; SelectionMenu(item);
        }
        void PaperMenu(object sender, MouseButtonEventArgs e)
        {
            var p = Hit(e.GetPosition(Element("Paper"))); if (p == null) return;
            if (!Selected().Contains(p)) SelectPhoto(p);
            e.Handled = true; SelectionMenu(Element("Paper"));
        }
        void DragMove(object sender, MouseEventArgs e)
        {
            if (pressed == null || e.LeftButton != MouseButtonState.Pressed || dragInProgress || busy) return;
            Point now = e.GetPosition(Window);
            if (Math.Abs(pressAt.X - now.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pressAt.Y - now.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var src = pressed; pressed = collapseTo = null;
            if (!Selected().Contains(src)) SelectPhoto(src);
            dragInProgress = true;
            try { DragDrop.DoDragDrop(Window, new DataObject("Proofsheet.Reorder", src.Name), DragDropEffects.Move); }
            finally { dragInProgress = false; EndDrag(); }
        }
        void Highlight(ListBoxItem target)
        {
            if (dragHighlight == target) return;
            if (dragHighlight != null) dragHighlight.Opacity = 1;
            if (target != null) target.Opacity = .48;
            dragHighlight = target;
        }
        void DragOver(object sender, DragEventArgs e)
        {
            e.Handled = true; e.Effects = DragDropEffects.None;
            if (busy || finishDetails != null) return;
            if (dragInProgress)
            {
                var item = Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
                var row = item == null ? null : item.DataContext as PhotoRow;
                var p = row == null ? Hit(e.GetPosition(Element("Paper"))) : row.Source;
                Highlight(item);
                if (p != null)
                {
                    if (row != null) afterDrop = e.GetPosition(item).Y >= item.ActualHeight / 2;
                    else
                    {
                        var rect = page.Images.First(i => i.Photo == p).Clip;
                        afterDrop = e.GetPosition(Element("Paper")).X / displayScale > rect.X + rect.Width * .5;
                    }
                    e.Effects = DragDropEffects.Move;
                }
                if (p != dropTarget) { dropTarget = p; PaintOverlay(); }
                if (item != null && (DateTime.UtcNow - lastScroll).TotalMilliseconds > 90)
                {
                    lastScroll = DateTime.UtcNow;
                    var viewer = Child<ScrollViewer>(Photos);
                    double y = e.GetPosition(Photos).Y;
                    if (viewer != null && y < 22) viewer.LineUp();
                    if (viewer != null && y > Photos.ActualHeight - 22) viewer.LineDown();
                }
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                Txt("DropLabel").Text = doc.Example ? "Drop files to replace the sample" : "Drop photos or a project here";
                Display("DropHint", true); e.Effects = DragDropEffects.Copy;
            }
        }
        void Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (finishDetails != null) return;
            if (!busy && dragInProgress)
            {
                var selected = Selected();
                Move(doc.Photos.Where(selected.Contains).ToList(), dropTarget, afterDrop);
            }
            else if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0)
                    Window.Dispatcher.BeginInvoke(new Action(() => Receive(paths)));
            }
            EndDrag();
        }
        void EndDrag()
        {
            pressed = collapseTo = null; dropTarget = null; Highlight(null); Display("DropHint", false); PaintOverlay();
        }
    }
}
