using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public partial class Editor
    {
        Style Style(string key) { return (Style)Window.FindResource(key); }
        Window Dialog(string title, object content, double width)
        {
            var result = new Window { Title = title + "  ·  Proofsheet", Owner = Window,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, Background = Brushes.White, FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13, UseLayoutRounding = true, Width = width, SizeToContent = SizeToContent.Height,
                MaxHeight = Math.Max(430, SystemParameters.WorkArea.Height - 32), Content = content, Icon = Window.Icon };
            TextOptions.SetTextFormattingMode(result, TextFormattingMode.Display);
            return result;
        }
        TextBlock Label(string text, double top = 18)
        {
            return new TextBlock { Text = text, Style = Style("Label"), Margin = new Thickness(0, top, 0, 8) };
        }
        TextBlock Hint(string text, double top = 8)
        {
            return new TextBlock { Text = text, Style = Style("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
        }
        TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, FontSize = 21, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        }
        Button CommandButton(string text, string style, Action action)
        {
            var button = new Button { Style = Style(style), Content = text, MinWidth = 83 };
            button.Click += delegate { action(); };
            return button;
        }
        Button ConfirmBar(Panel root, Window dialog, string label, double top = 26)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, top, 0, 0) };
            var close = CommandButton("Cancel", "OutlineButton", () => dialog.DialogResult = false);
            close.IsCancel = true;
            buttons.Children.Add(close);
            var ok = CommandButton(label, "Primary", () => dialog.DialogResult = true);
            ok.Margin = new Thickness(10,0,0,0); ok.IsDefault = true;
            buttons.Children.Add(ok);
            root.Children.Add(buttons);
            return ok;
        }
        bool ExportDialog(out int range)
        {
            range = -1;
            var content = new StackPanel { Margin = new Thickness(26,21,26,25) };
            var dialog = Dialog("Export", new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 445);
            content.Children.Add(Heading("Export contact sheet"));
            content.Children.Add(Hint(visible.Count + (visible.Count == 1 ? " photo" : " photos") + "   ·   " + Layout.Papers[S.Paper] + "   ·   " + (S.Landscape ? "Landscape" : "Portrait")));
            content.Children.Add(Label("Format", 22));
            var strip = new UniformGrid { Columns = 3 };
            var formats = new[] { "PDF", "JPEG", "PNG" }.Select((s,i) => new RadioButton { Content = s, GroupName = "Format", Style = Style("Segment"), IsChecked = i == (int)exportKind }).ToArray();
            foreach (var r in formats) strip.Children.Add(r);
            content.Children.Add(new Border { Style = Style("SegmentWrap"), Child = strip });
            var hint = Hint("", 9); hint.MinHeight = 34;
            content.Children.Add(hint);
            content.Children.Add(Label("Pages", 14));
            var which = new ComboBox { ItemsSource = pages > 1 ? new[] { "All " + pages + " pages", "Current page (" + (pageIndex + 1) + ")" } : new[] { "All pages (1)" },
                SelectedIndex = 0, IsEnabled = pages > 1 };
            content.Children.Add(which);
            content.Children.Add(Label("Resolution"));
            var sizes = new[] { 96, 150, 300 };
            var quality = new ComboBox { ItemsSource = new[] { "96 dpi  ·  Screen", "150 dpi  ·  Draft", "300 dpi  ·  Print" }, SelectedIndex = Array.IndexOf(sizes, exportDpi) };
            content.Children.Add(quality);
            var pixels = Hint("");
            content.Children.Add(pixels);
            var ok = ConfirmBar(content, dialog, "Choose location…", 22);
            Action update = delegate
            {
                bool archive = pages > 1 && which.SelectedIndex == 0;
                bool pdf = formats[0].IsChecked == true;
                int dpi = sizes[Math.Max(0, quality.SelectedIndex)];
                string format = pdf ? "PDF" : (formats[1].IsChecked == true ? "JPEG" : "PNG");
                hint.Text = pdf ? (S.ProofBoxes ? "Printable PDF with interactive selection boxes. Use a PDF viewer that supports forms." : "One printable PDF with searchable text. Resolution controls the photos.")
                    : archive ? "One " + format + " image per page, together in a ZIP file." :
                    (format == "PNG" ? "A lossless image of the page, including your labels." : "A compact, high-quality image of the page.");
                var size = Layout.PageSize(S);
                pixels.Text = pdf ? "Page size    " + Layout.Dimensions[S.Paper]
                    : String.Format("{0:0} × {1:0} pixels per page", size.Width * dpi / 72, size.Height * dpi / 72);
                ok.Content = !pdf && archive ? "Save ZIP…" : "Save " + format + "…";
            };
            foreach (var r in formats) r.Checked += delegate { update(); };
            which.SelectionChanged += delegate { update(); };
            quality.SelectionChanged += delegate { update(); };
            update();
            if (dialog.ShowDialog() != true) return false;
            exportKind = (OutputKind)Array.FindIndex(formats, r => r.IsChecked == true);
            exportDpi = sizes[quality.SelectedIndex];
            range = which.SelectedIndex == 0 ? -1 : pageIndex;
            return true;
        }

        void GoToPage()
        {
            if (pages < 2) return;
            var panel = new StackPanel { Margin = new Thickness(23) };
            var dialog = Dialog("Go to page", panel, 315);
            panel.Children.Add(Label("Page number (1–" + pages + ")", 0));
            var box = new TextBox { Text = (pageIndex + 1).ToString(), MaxLength = 3 };
            panel.Children.Add(box);
            var ok = ConfirmBar(panel, dialog, "Go", 17);
            int n = 0;
            box.TextChanged += delegate { ok.IsEnabled = Int32.TryParse(box.Text, out n) && n >= 1 && n <= pages; };
            dialog.ContentRendered += delegate { box.Focus(); box.SelectAll(); };
            if (dialog.ShowDialog() == true && Int32.TryParse(box.Text, out n)) GoPage(n - 1);
        }

        void QuickHelp()
        {
            var content = new StackPanel { Margin = new Thickness(26,22,26,22) };
            var dialog = Dialog("Help", new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 495);
            content.Children.Add(Heading("Make a contact sheet"));
            content.Children.Add(Hint("Drop images or a folder into the window. Your first import replaces the sample. Drag to reorder. Double-click a photo to inspect it or add a note. In Fill mode, drag the crop frame to keep your subject in view."));
            content.Children.Add(Hint("A saved project remembers edits and links to local files. Keep the originals in place. Export a PDF or an image to share a finished sheet."));
            content.Children.Add(Label("Keyboard shortcuts", 19));
            string[,] commands = {
                {"New, open or save a project", "Ctrl+N / O / S"},
                {"Add photos or a folder", "Ctrl+I / Ctrl+Shift+I"},
                {"Export or print", "Ctrl+E / Ctrl+P"},
                {"Undo or redo", "Ctrl+Z / Ctrl+Y"},
                {"Select multiple photos", "Ctrl or Shift + click"},
                {"Inspect, rotate or star", "Space / R / P"},
                {"Move selected photos", "Alt+↑ / Alt+↓"},
                {"Remove from sheet", "Delete"},
                {"Previous or next page", "Page Up / Down"},
                {"Zoom or fit page", "Ctrl + wheel / Ctrl+0"},
                {"Focus view", "F11"},
                {"Toggle list or inspector", "Ctrl+1 / Ctrl+2"}
            };
            for (int i = 0; i < commands.GetLength(0); i++)
            {
                var line = new DockPanel { Margin = new Thickness(0,3,0,3) };
                var right = Hint(commands[i,1],0); DockPanel.SetDock(right, Dock.Right);
                line.Children.Add(right); line.Children.Add(new TextBlock { Text = commands[i,0] });
                content.Children.Add(line);
            }
            content.Children.Add(Hint("Up to 500 local photos. JPEG, PNG, TIFF, BMP and GIF use the first frame. WebP, HEIC, HEIF and AVIF depend on Windows codecs. Use local copies of photos in linked or network folders.", 16));
            var close = CommandButton("Done", "Primary", () => dialog.Close());
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.IsCancel = true; close.Margin = new Thickness(0,19,0,0);
            content.Children.Add(close);
            dialog.ShowDialog();
        }

        Action<bool> finishDetails;
        readonly System.Threading.SemaphoreSlim detailGate = new System.Threading.SemaphoreSlim(1,1);
        void Inspect()
        {
            if (busy || Selected().Count != 1 || finishDetails != null) return;
            HideToast();
            EndDrag();
            RefreshPage();
            int at = doc.Photos.IndexOf(FirstSelected());
            if (at < 0) return;
            var working = doc.Photos.Select(p => p.Copy()).ToList();
            var root = new DockPanel();
            var plate = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12),
                MaxWidth = 950, MaxHeight = 795, Child = root };
            var shade = new Border { Background = Brush("#A0171918"), Padding = new Thickness(30,15,30,20), Child = plate };
            Grid.SetRow(shade, 1);
            var main = Find<Grid>("MainRoot");
            var originalFocus = Keyboard.FocusedElement;
            main.Children.Add(shade);
            Element("Body").IsEnabled = false;
            foreach (var key in new[] { "FileMenu", "Print", "Export", "Undo", "Redo" }) Btn(key).IsEnabled = false;
            KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);
            var bar = new DockPanel { Margin = new Thickness(20,14,20,14) };
            DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var footer = new StackPanel { Margin = new Thickness(22,13,22,18) };
            DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
            var first = page != null && page.Images.Count > 0 ? page.Images[0] : Layout.Build(working, S, 0).Images[0];
            var image = new CropStage(first.Clip.Width / first.Clip.Height, S.Fill);
            var tools = new DockPanel { Background = Brush("#1F2122"), LastChildFill = true, Height = 37 };
            DockPanel.SetDock(tools, Dock.Bottom); root.Children.Add(tools);
            var reset = new Button { Content = "Center crop", Height = 28, Padding = new Thickness(11,0,11,0),
                Margin = new Thickness(0,0,15,5), Background = Brush("#EFF0ED"), Visibility = Show(S.Fill) };
            reset.Click += delegate { image.Center(); };
            DockPanel.SetDock(reset, Dock.Right); tools.Children.Add(reset);
            var cropHint = Hint(S.Fill ? "Drag the frame to adjust the crop. This changes the sheet only." :
                "Fit mode shows the entire photo. Choose Fill in Layout to adjust the crop.", 0);
            cropHint.Foreground = Brush("#E1E4DF"); cropHint.Margin = new Thickness(20,0,5,5);
            tools.Children.Add(cropHint);
            root.Children.Add(image);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Style = Style("Section"), TextTrimming = TextTrimming.CharacterEllipsis };
            var meta = Hint("",3); meta.TextWrapping = TextWrapping.NoWrap; meta.TextTrimming = TextTrimming.CharacterEllipsis;
            info.Children.Add(name); info.Children.Add(meta);
            var prev = new Button { Style = Style("IconButton"), Content = "\uE76B", FontFamily = new FontFamily("Segoe MDL2 Assets"), ToolTip = "Previous photo" };
            var next = new Button { Style = Style("IconButton"), Content = "\uE76C", FontFamily = new FontFamily("Segoe MDL2 Assets"), ToolTip = "Next photo" };
            var pos = Hint("",0); pos.Margin = new Thickness(5,0,5,0);
            var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16,0,0,0) };
            nav.Children.Add(prev); nav.Children.Add(pos); nav.Children.Add(next);
            DockPanel.SetDock(nav, Dock.Right); bar.Children.Add(nav); bar.Children.Add(info);
            var noteHeader = new DockPanel();
            var star = new CheckBox { Content = "Starred", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,16,0) };
            var rotate = new Button { Content = "Rotate  ↻", Height = 30, ToolTip = "Rotate clockwise 90 degrees" };
            DockPanel.SetDock(rotate, Dock.Right); DockPanel.SetDock(star, Dock.Right);
            noteHeader.Children.Add(rotate); noteHeader.Children.Add(star);
            var noteLabel = Label("Photo note", 0); noteLabel.VerticalAlignment = VerticalAlignment.Center; noteLabel.Margin = new Thickness();
            noteHeader.Children.Add(noteLabel); footer.Children.Add(noteHeader);
            var note = new TextBox { MaxLength = 512, Name = "PhotoNote", Margin = new Thickness(0,7,0,10) };
            System.Windows.Automation.AutomationProperties.SetName(note, "Photo note");
            var captions = new CheckBox { Content = "Use notes as sheet captions", IsChecked = S.Caption == 5 };
            captions.Click += delegate
            {
                var options = S.Copy();
                options.Caption = captions.IsChecked == true ? 5 : S.Caption == 5 ? 0 : S.Caption;
                var box = Layout.Build(new[]{working[at]}, options, 0).Images[0].Clip;
                image.Aspect = box.Width / box.Height;
            };
            footer.Children.Add(note); footer.Children.Add(captions);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,3,0,0) };
            var cancelBtn = CommandButton("Cancel", "OutlineButton", () => finishDetails(false));
            var applyBtn = CommandButton("Apply", "Primary", () => finishDetails(true));
            applyBtn.Margin = new Thickness(10,0,0,0);
            buttons.Children.Add(cancelBtn); buttons.Children.Add(applyBtn); footer.Children.Add(buttons);
            bool syncingNote = false, closed = false;
            int generation = 0;
            Action display = async delegate
            {
                int request = ++generation;
                var p = working[at];
                name.Text = p.Name; name.ToolTip = p.Path ?? p.Name; meta.ToolTip = null;
                pos.Text = (at + 1) + " / " + working.Count;
                bool side = p.Rotation % 180 != 0;
                meta.Text = (side ? p.PixelHeight : p.PixelWidth) + " × " + (side ? p.PixelWidth : p.PixelHeight) +
                    " px    ·    " + Layout.DateLabel(p.Taken) + "    ·    Created " + Layout.DateLabel(p.Created);
                syncingNote = true;
                note.Text = p.Note; star.IsChecked = p.Picked;
                syncingNote = false;
                prev.IsEnabled = at > 0; next.IsEnabled = at < working.Count - 1;
                image.Set(p, new PhotoRow(p, at, false).Picture);
                await detailGate.WaitAsync();
                try
                {
                    if (request != generation || closed) return;
                    var copy = p.Copy();
                    var bitmap = await Task.Run(() => copy.Decode(2200));
                    if (request == generation && !closed) image.Set(p, bitmap);
                }
                catch (Exception ex)
                {
                    if (request == generation && !closed) { meta.Text = "Showing the preview. " + ex.Message; meta.ToolTip = ex.Message; }
                }
                finally { detailGate.Release(); }
            };
            note.TextChanged += delegate { if (!syncingNote) working[at].Note = Layout.Clean(note.Text,512); };
            star.Click += delegate { if (!syncingNote) working[at].Picked = star.IsChecked == true; };
            rotate.Click += delegate { working[at].TurnClockwise(); display(); };
            prev.Click += delegate { if (at > 0) { at--; display(); } };
            next.Click += delegate { if (at < working.Count-1) { at++; display(); } };
            root.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (note.IsKeyboardFocusWithin || image.IsKeyboardFocusWithin) return;
                if (e.Key == Key.Left && at > 0) { at--; display(); e.Handled = true; }
                else if (e.Key == Key.Right && at < working.Count - 1) { at++; display(); e.Handled = true; }
            };
            finishDetails = apply =>
            {
                closed = true;
                finishDetails = null;
                main.Children.Remove(shade);
                Element("Body").IsEnabled = true;
                Btn("FileMenu").IsEnabled = true;
                Btn("Print").IsEnabled = Btn("Export").IsEnabled = visible.Count > 0;
                UpdateHeader();
                if (originalFocus != null) Keyboard.Focus(originalFocus);
                if (!apply) return;
                int captionMode = captions.IsChecked == true ? 5 : S.Caption == 5 ? 0 : S.Caption;
                bool changed = captionMode != S.Caption || working.Where((p,i) => p.Note != doc.Photos[i].Note ||
                    p.Rotation != doc.Photos[i].Rotation || p.Picked != doc.Photos[i].Picked ||
                    p.CropX != doc.Photos[i].CropX || p.CropY != doc.Photos[i].CropY).Any();
                if (changed)
                    ChangePhotos(delegate { S.Caption = captionMode; doc.Photos = working; SyncInspector(); }, new[] { working[at] }, working[at]);
                else SelectPhoto(doc.Photos[at]);
            };
            display();
            applyBtn.Focus();
        }
    }
}
