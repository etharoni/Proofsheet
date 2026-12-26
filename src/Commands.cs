using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Proofsheet
{
    public partial class Editor
    {
        void Menu(FrameworkElement target, Action<ContextMenu> setup, PlacementMode placement = PlacementMode.Bottom)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = placement,
                VerticalOffset = placement == PlacementMode.Top ? -4 : 4 };
            setup(menu);
            menu.IsOpen = true;
        }
        static void Item(ContextMenu menu, string label, string icon, Action action, string shortcut = "", bool enabled = true)
        {
            var item = new MenuItem { Header = label, InputGestureText = shortcut, Tag = icon, IsEnabled = enabled };
            item.Click += delegate { action(); };
            menu.Items.Add(item);
        }
        static void Divide(ContextMenu menu)
        {
            menu.Items.Add(new Separator { Margin = new Thickness(4,3,4,3), Height = 1, Background = Brush("#E4E6E3") });
        }
        void FileMenu()
        {
            Menu(Btn("FileMenu"), menu =>
            {
                Item(menu, "New sheet", "\uE7C3", NewProject, "Ctrl+N");
                Item(menu, "Open project…", "\uE8E5", ChooseProject, "Ctrl+O");
                Item(menu, "Save project", "\uE74E", () => Save(false), "Ctrl+S");
                Item(menu, "Save project as…", "\uE792", () => Save(true), "Ctrl+Shift+S");
                Divide(menu);
                Item(menu, "Choose photos…", "\uEB9F", ChooseFiles, "Ctrl+I");
                Item(menu, "Add folder…", "\uE8B7", ChooseFolder, "Ctrl+Shift+I");
                Item(menu, "Open sample", "\uE8B9", Example);
                Divide(menu);
                Item(menu, "Print…", "\uE749", Print, "Ctrl+P", visible.Count > 0);
                Item(menu, "Export…", "\uE896", Export, "Ctrl+E", visible.Count > 0);
                Divide(menu);
                Item(menu, "Help and shortcuts", "\uE897", QuickHelp, "F1");
            });
        }
        void PresetsMenu()
        {
            Menu(Btn("Presets"), menu =>
            {
                Item(menu, "Full page", "\uE8A5", () => Preset(1,1,false,30,0,false,12), "1 × 1");
                Item(menu, "Large proofs", "\uECA5", () => Preset(2,2,true,28,16,false,11), "2 × 2");
                Item(menu, "Portfolio", "\uE8A9", () => Preset(3,3,true,32,14,true,10), "3 × 3");
                Item(menu, "Contact sheet", "\uE8A9", () => Preset(4,3,true,30,12,true,10), "4 × 3");
                Item(menu, "Portrait grid", "\uE8A9", () => Preset(4,5,false,24,9,false,9), "4 × 5");
                Item(menu, "Photo index", "\uE8A9", () => Preset(5,8,false,24,6,false,8), "5 × 8");
            }, PlacementMode.Top);
        }
        void SortMenu()
        {
            Menu(Btn("Sort"), menu =>
            {
                Item(menu, "File name", "\uE8CB", () => SortPhotos(Photo.CompareNames), "A – Z");
                Item(menu, "File name", "\uE8CB", () => SortPhotos((a,b) => Photo.CompareNames(b,a)), "Z – A");
                Divide(menu);
                Item(menu, "Date taken", "\uE787", () => SortPhotos((a,b) => (a.Taken ?? DateTime.MaxValue).CompareTo(b.Taken ?? DateTime.MaxValue)), "Oldest");
                Item(menu, "Date taken", "\uE787", () => SortPhotos((a,b) => (b.Taken ?? DateTime.MinValue).CompareTo(a.Taken ?? DateTime.MinValue)), "Newest");
                Item(menu, "Date created", "\uE823", () => SortPhotos((a,b) => a.Created.CompareTo(b.Created)), "Oldest");
                Item(menu, "Starred first", "\uE734", () => SortPhotos((a,b) => b.Picked.CompareTo(a.Picked)));
                Divide(menu);
                Item(menu, "Reverse order", "\uE8AB", delegate
                {
                    var group = Selected();
                    if (doc.Photos.Count > 1) ChangePhotos(() => doc.Photos.Reverse(), group, group.FirstOrDefault());
                });
            });
        }
        void SelectionItems(ContextMenu menu)
        {
            int n = Photos.SelectedItems.Count;
            Item(menu, "Inspect and edit note", "\uE8A7", Inspect, "Space", n == 1);
            Item(menu, "Toggle star", "\uE734", StarSelection, "P", n > 0);
            Item(menu, "Rotate clockwise", "\uE7AD", RotateSelection, "R", n > 0);
            Divide(menu);
            Item(menu, "Move up", "\uE74A", () => MoveSelected(-1), "Alt+↑", n > 0);
            Item(menu, "Move down", "\uE74B", () => MoveSelected(1), "Alt+↓", n > 0);
            Divide(menu);
            Item(menu, "Remove from sheet", "\uE74D", RemoveSelected, "Delete", n > 0);
        }
        void SelectionMenu(FrameworkElement el) { Menu(el, SelectionItems, PlacementMode.MousePoint); }
        void PhotoMenu()
        {
            Menu(Btn("MorePhotos"), menu =>
            {
                Item(menu, "Select all", "\uE8B3", () => Photos.SelectAll(), "Ctrl+A", doc.Photos.Count > 0);
                Item(menu, "Deselect", "\uE8E6", () => Photos.UnselectAll(), "Esc", Photos.SelectedItems.Count > 0);
                Divide(menu);
                SelectionItems(menu);
                Item(menu, "Clear sheet", "\uE894", ClearSheet, "", doc.Photos.Count > 0);
            });
        }
        void KeyboardCommand(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            var box = Keyboard.FocusedElement as TextBox;
            if (finishDetails != null)
            {
                if (key == Key.Escape) { finishDetails(false); e.Handled = true; }
                else if (key == Key.Enter && box != null) { finishDetails(true); e.Handled = true; }
                return;
            }
            if (busy)
            {
                if (key == Key.Escape) CancelWork();
                if (!alt && key != Key.Tab && key != Key.Enter && key != Key.Space) e.Handled = true;
                return;
            }
            if (box != null)
            {
                if (key == Key.Escape || key == Key.Enter)
                {
                    if (key == Key.Escape && (box.Name == "Columns" || box.Name == "Rows"))
                        box.Text = (box.Name == "Columns" ? S.Columns : S.Rows).ToString();
                    Keyboard.ClearFocus();
                    e.Handled = true;
                    return;
                }
                if (!ctrl || alt || !(key == Key.N || key == Key.O || key == Key.I || key == Key.S || key == Key.E ||
                    key == Key.P || key == Key.D0 || key == Key.NumPad0 || key == Key.D1 || key == Key.D2 ||
                    key == Key.OemPlus || key == Key.Add || key == Key.OemMinus || key == Key.Subtract))
                    return;
                Keyboard.ClearFocus();
            }
            if (alt)
            {
                if (key == Key.Up || key == Key.Down)
                {
                    if (Keyboard.FocusedElement is ComboBox) return;
                    MoveSelected(key == Key.Up ? -1 : 1); e.Handled = true;
                }
                return;
            }
            if (ctrl)
            {
                switch (key)
                {
                    case Key.N: NewProject(); break;
                    case Key.O: ChooseProject(); break;
                    case Key.I: if (shift) ChooseFolder(); else ChooseFiles(); break;
                    case Key.S: Save(shift); break;
                    case Key.E: Export(); break;
                    case Key.P: Print(); break;
                    case Key.Z: History(shift); break;
                    case Key.Y: History(true); break;
                    case Key.A: Photos.SelectAll(); break;
                    case Key.D0: case Key.NumPad0: SetZoom(1); break;
                    case Key.D1: TogglePanel(true); break;
                    case Key.D2: TogglePanel(false); break;
                    case Key.OemPlus: case Key.Add: ZoomBy(1); break;
                    case Key.OemMinus: case Key.Subtract: ZoomBy(-1); break;
                    default: return;
                }
            }
            else
            {
                var focused = Keyboard.FocusedElement;
                if (focused is ComboBox || focused is ComboBoxItem || focused is MenuItem) return;
                switch (key)
                {
                    case Key.Escape:
                        if (focus) ToggleFocus();
                        else { Photos.UnselectAll(); HideToast(); }
                        break;
                    case Key.F1: QuickHelp(); break;
                    case Key.F11: ToggleFocus(); break;
                    case Key.R: RotateSelection(); break;
                    case Key.P: StarSelection(); break;
                    case Key.Delete: RemoveSelected(); break;
                    case Key.Space:
                        if (focused is ButtonBase && !Photos.IsKeyboardFocusWithin) return;
                        Inspect(); break;
                    case Key.PageUp: GoPage(pageIndex - 1); break;
                    case Key.PageDown: GoPage(pageIndex + 1); break;
                    default: return;
                }
            }
            e.Handled = true;
        }
    }
}
