using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Proofsheet
{
    public partial class Editor
    {
        public readonly Window Window;
        internal Project doc;
        Options S { get { return doc.Settings; } }
        readonly List<Project> undo = new List<Project>(), redo = new List<Project>();
        int nextRevision, savedRevision;
        string lastGroup = "", savedPath;
        bool savedExample;
        // Undo can cross from a saved sample to a different project. Never reuse the other file’s path.
        string ProjectPath { get { return doc.Example == savedExample ? savedPath : null; } }
        void BindFile(string path, DateTime? timestamp)
        {
            savedPath = path;
            savedExample = doc.Example;
            lastProjectWrite = timestamp;
        }
        void LeaveSample()
        {
            if (!doc.Example) return;
            doc.Example = false;
            if (S.Title == Samples.Title) S.Title = "";
            if (S.Footer == Samples.Footer || S.Footer == Samples.ProofFooter) S.Footer = "";
        }
        DateTime lastChange;
        bool syncing, updating, started, busy, closeAfterCancel;
        int pageIndex, pages;
        double zoom = 1, displayScale = 1;
        bool leftShown = true, rightShown = true, focus;
        SheetPage page;
        List<Photo> visible = new List<Photo>();
        readonly DispatcherTimer toastTimer = new DispatcherTimer(), refreshTimer = new DispatcherTimer();
        Action toastAction;
        CancellationTokenSource cancel;
        CancellationTokenSource previewSource;
        readonly SemaphoreSlim previewGate = new SemaphoreSlim(1,1);
        public T Find<T>(string key) where T : class
        {
            T obj = Window.FindName(key) as T;
            if (obj == null) throw new InvalidOperationException("Missing UI control " + key);
            return obj;
        }
        Button Btn(string name) { return Find<Button>(name); }
        TextBlock Txt(string name) { return Find<TextBlock>(name); }
        TextBox Box(string name) { return Find<TextBox>(name); }
        ComboBox Combo(string name) { return Find<ComboBox>(name); }
        ToggleButton Toggle(string name) { return Find<ToggleButton>(name); }
        FrameworkElement Element(string name) { return Find<FrameworkElement>(name); }
        ListBox Photos { get { return Find<ListBox>("PhotoList"); } }
        ScrollViewer View { get { return Find<ScrollViewer>("Viewport"); } }
        static Visibility Show(bool b) { return b ? Visibility.Visible : Visibility.Collapsed; }
        void Display(string name, bool value) { Element(name).Visibility = Show(value); }
        static SolidColorBrush Brush(string value)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            return brush;
        }
        void Click(string key, Action action)
        {
            Btn(key).Click += delegate { if ((!busy && finishDetails == null) || key == "CancelWork" || key == "Close" || key == "Minimize" || key == "Maximize") action(); };
        }

        public Editor()
        {
            Window = Program.Resource<Window>("Main");
            using (var icon = Samples.Asset("Proofsheet.ico"))
                Window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var area = SystemParameters.WorkArea;
            Window.MinWidth = Math.Min(845, area.Width);
            Window.MinHeight = Math.Min(540, area.Height);
            Window.Width = Math.Min(1520, Math.Max(1000, area.Width * .934));
            Window.Height = Math.Min(977, Math.Max(685, area.Height * .92));
            if (area.Width < 1120 || area.Height < 710) Window.WindowState = WindowState.Maximized;
            Window.StateChanged += delegate { WindowStateChanged(); };
            WindowStateChanged();
            Window.Closing += OnClosing;
            Window.PreviewKeyDown += KeyboardCommand;
            Window.SizeChanged += delegate { UpdatePanels(); };
            View.SizeChanged += delegate { SizePaper(); SharpenPreview(); };
            Window.Closed += delegate
            {
                if (previewSource != null) previewSource.Cancel();
                toastTimer.Stop(); refreshTimer.Stop();
            };
            View.PreviewMouseWheel += OnMouseWheel;
            Window.Deactivated += delegate { EndDrag(); };
            Click("Close", Window.Close);
            Click("Minimize", delegate { Window.WindowState = WindowState.Minimized; });
            Click("Maximize", delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
            Click("FileMenu", FileMenu);
            Click("Sort", SortMenu);
            Click("MorePhotos", PhotoMenu);
            Click("Presets", PresetsMenu);
            Click("Previous", delegate { GoPage(pageIndex - 1); });
            Click("Next", delegate { GoPage(pageIndex + 1); });
            Click("PageNumber", GoToPage);
            Click("Undo", delegate { History(false); });
            Click("Redo", delegate { History(true); });
            Click("TogglePhotos", () => TogglePanel(true));
            Click("ToggleSettings", () => TogglePanel(false));
            Click("FocusView", ToggleFocus);
            Click("ZoomDown", delegate { ZoomBy(-1); });
            Click("ZoomUp", delegate { ZoomBy(1); });
            Click("ZoomReset", delegate { SetZoom(1); });
            Click("ToastAction", delegate { var a = toastAction; HideToast(); if (a != null) a(); });
            toastTimer.Interval = TimeSpan.FromSeconds(4.8);
            toastTimer.Tick += delegate { HideToast(); };
            refreshTimer.Interval = TimeSpan.FromMilliseconds(32);
            refreshTimer.Tick += delegate { refreshTimer.Stop(); RefreshPage(); };
            InitInspector();
            InitPhotos();
            InitFiles();
            AccessibleLabels();
            if (area.Width < 825) leftShown = false;
            ReplaceProject(Samples.Example(), null);
        }
        void AccessibleLabels()
        {
            foreach (var name in new[] { "Undo","Redo","Minimize","Maximize","Close","MorePhotos","Sort","Folder","TogglePhotos",
                "ToggleSettings","Previous","Next","Rotate","Star","Remove","Inspect","ZoomDown","ZoomUp","FocusView","White","Cream","Black" })
                System.Windows.Automation.AutomationProperties.SetName(Element(name), Btn(name).ToolTip.ToString().Split('·')[0].Trim());
            string[,] labels = {
                {"ColMinus","Fewer columns"},{"ColPlus","More columns"},{"RowMinus","Fewer rows"},{"RowPlus","More rows"},
                {"MarginSlider","Margins in points"},{"GapSlider","Spacing in points"},{"SizeSlider","Caption size in points"},
                {"SheetTitle","Sheet title"},{"Footer","Sheet footer"},{"Columns","Columns"},{"Rows","Rows"},
                {"TypeStyle","Typography"},{"PaperSize","Paper size"},{"CaptionMode","Photo captions"},
                {"PageImage","Contact sheet preview"},{"PhotoList","Photos in sheet order"},{"OnlyPicks","Starred photos only"}
            };
            for(int i=0; i<labels.GetLength(0); i++)
                System.Windows.Automation.AutomationProperties.SetName(Element(labels[i,0]), labels[i,1]);
        }
        void TogglePanel(bool left)
        {
            if (focus)
            {
                focus = false;
                leftShown = left;
                rightShown = !left;
            }
            else if (left) leftShown = !leftShown;
            else rightShown = !rightShown;
            if (Window.ActualWidth < 825 && leftShown && rightShown)
            {
                leftShown = left;
                rightShown = !left;
            }
            UpdatePanels();
        }

        void WindowStateChanged()
        {
            bool max = Window.WindowState == WindowState.Maximized;
            Element("Outer").Margin = new Thickness(max ? 7 : 0);
            Btn("Maximize").Content = max ? "\uE923" : "\uE922";
            Btn("Maximize").ToolTip = max ? "Restore down" : "Maximize";
            System.Windows.Automation.AutomationProperties.SetName(Btn("Maximize"), Btn("Maximize").ToolTip.ToString());
        }

        void UpdatePanels()
        {
            double w = Window.ActualWidth > 0 ? Window.ActualWidth : Window.Width;
            bool left = !focus && leftShown, right = !focus && rightShown;
            Display("PhotosPane", left); Display("SettingsPane", right);
            Find<ColumnDefinition>("LeftColumn").Width = new GridLength(left ? (w < 1060 ? 216 : w < 1330 ? 230 : w >= 1500 ? 246 : 236) : 0);
            Find<ColumnDefinition>("RightColumn").Width = new GridLength(right ? (w < 1060 ? 244 : w < 1320 ? 263 : w >= 1500 ? 302 : 281) : 0);
            Display("PrintText", w > 975);
            Txt("FocusIcon").Text = focus ? "\uE73F" : "\uE740";
            Btn("FocusView").ToolTip = focus ? "Exit focus view  ·  F11" : "Focus view  ·  F11";
            UpdateSelectionBar();
        }
        void ToggleFocus() { focus = !focus; UpdatePanels(); }
        void GoPage(int ix)
        {
            int target = Math.Min(pages - 1, Math.Max(0, ix));
            if (target == pageIndex) return;
            Photos.UnselectAll();
            pageIndex = target;
            RefreshPage();
            View.ScrollToTop();
            if (page != null && page.Images.Count > 0) ScrollToPhoto(page.Images[0].Photo);
        }
        void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                ZoomBy(e.Delta > 0 ? 1 : -1);
                e.Handled = true;
            }
        }
        void ZoomBy(int sign) { SetZoom(zoom + sign * .25); }
        void SetZoom(double value)
        {
            double cx = (View.HorizontalOffset + View.ViewportWidth * .5) / Math.Max(1, View.ExtentWidth);
            double cy = (View.VerticalOffset + View.ViewportHeight * .5) / Math.Max(1, View.ExtentHeight);
            zoom = Math.Max(.5, Math.Min(4, value));
            View.VerticalScrollBarVisibility = View.HorizontalScrollBarVisibility =
                zoom <= 1 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            SizePaper();
            View.UpdateLayout();
            View.ScrollToHorizontalOffset(cx * View.ExtentWidth - View.ViewportWidth * .5);
            View.ScrollToVerticalOffset(cy * View.ExtentHeight - View.ViewportHeight * .5);
            ScheduleRefresh();
        }
        void SizePaper()
        {
            if (page == null || View.ActualWidth <= 0 || View.ActualHeight <= 0) return;
            double fit = Math.Max(.01, Math.Min((View.ActualWidth - 48) / page.Width, (View.ActualHeight - 38) / page.Height));
            displayScale = fit * zoom;
            Element("PaperFrame").Width = Math.Max(2, page.Width * displayScale);
            Element("PaperFrame").Height = Math.Max(2, page.Height * displayScale);
            Txt("ZoomPct").Text = zoom == 1 ? "Fit" : (zoom * 100).ToString("0") + "%";
            Btn("ZoomUp").IsEnabled = zoom < 4;
            Btn("ZoomDown").IsEnabled = zoom > .5;
            UpdateSelectionBar();
            PaintOverlay();
        }
        void ScheduleRefresh()
        {
            if (!refreshTimer.IsEnabled) refreshTimer.Start();
        }
        void RefreshPage()
        {
            if (previewSource != null) previewSource.Cancel();
            refreshTimer.Stop();
            visible = doc.Visible();
            pages = Layout.Count(visible.Count, S);
            pageIndex = Math.Max(0, Math.Min(pageIndex, pages - 1));
            bool notEmpty = visible.Count > 0;
            Display("Empty", !notEmpty);
            Display("Viewport", notEmpty); Display("ZoomTools", notEmpty);
            Display("SeeExample", !S.OnlyPicks);
            Txt("EmptyTitle").Text = S.OnlyPicks ? "No starred photos" : "Drop your photos here";
            Txt("EmptyHelp").Text = S.OnlyPicks ? "Star photos on the left to include them." : "Or choose images from your computer.";
            Btn("EmptyImport").Content = S.OnlyPicks ? "Show all photos" : "Choose photos";
            Txt("PageText").Text = notEmpty ? String.Format("Page {0} of {1}", pageIndex + 1, pages) : "No pages";
            Btn("Previous").IsEnabled = pageIndex > 0;
            Btn("Next").IsEnabled = pageIndex < pages - 1;
            Btn("PageNumber").IsHitTestVisible = pages > 1;
            Btn("PageNumber").Focusable = pages > 1;
            Btn("Print").IsEnabled = Btn("Export").IsEnabled = notEmpty;
            Txt("PhotoCount").Text = doc.Photos.Count.ToString();
            Txt("PickCount").Text = doc.Photos.Count(x => x.Picked).ToString() + " / " + doc.Photos.Count;
            Txt("ImportText").Text = doc.Example ? "Use my photos" : "Add photos";
            Btn("Import").ToolTip = doc.Example ? "Replace the sample with your photos  ·  Ctrl+I" : "Add photos  ·  Ctrl+I";
            Btn("Folder").ToolTip = doc.Example ? "Replace the sample with a folder of photos" : "Add photos from a folder";
            Txt("SheetInfo").Text = notEmpty ? Layout.Papers[S.Paper] + "    ·    " + S.Columns + " × " + S.Rows + " grid    ·    " + visible.Count + (visible.Count == 1 ? " photo" : " photos") : "";
            page = notEmpty ? Layout.Build(visible, S, pageIndex) : null;
            if (page != null)
            {
                SizePaper();
                int dpi = (int)Math.Min(240, Math.Max(138, displayScale * 110));
                Find<Image>("PageImage").Source = SheetRenderer.Bitmap(page, dpi, true);
                SharpenPreview();
            }
            else Find<Image>("PageImage").Source = null;
            UpdateSelectionBar();
            UpdateHeader();
        }

        async void SharpenPreview()
        {
            if (previewSource != null) previewSource.Cancel();
            if (page == null || busy || finishDetails != null || !Window.IsVisible || displayScale <= 0) return;
            var presentation = PresentationSource.FromVisual(Window);
            double density = presentation == null ? 1 : presentation.CompositionTarget.TransformToDevice.M11;
            double scale = displayScale * density;
            if (!page.Images.Any(x => x.Photo.Path != null && Math.Max(x.Draw.Width,x.Draw.Height) * scale > 350 &&
                Math.Max(x.Photo.PixelHeight, x.Photo.PixelWidth) > 380)) return;
            int cap = (int)(72 * Math.Sqrt(12000000.0 / (page.Width * page.Height)));
            int dpi = Math.Max(96, Math.Min(360, Math.Min(cap, (int)Math.Ceiling(scale * 85))));
            var owner = previewSource = new CancellationTokenSource();
            var token = owner.Token;
            try
            {
                await Task.Delay(270, token);
                await previewGate.WaitAsync(token);
                try
                {
                    if (busy || finishDetails != null || token.IsCancellationRequested) return;
                    int index = pageIndex;
                    var snapshot = doc.Copy();
                    var bitmap = await Task.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        var p = Layout.Build(snapshot.Visible(), snapshot.Settings, index);
                        return SheetRenderer.Bitmap(p, dpi, false, token);
                    }, token);
                    if (!token.IsCancellationRequested) Find<Image>("PageImage").Source = bitmap;
                }
                finally { previewGate.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested && !busy && Window.IsVisible)
                    Toast("Using thumbnails. " + error.Message);
            }
            finally
            {
                if (previewSource == owner) previewSource = null;
                owner.Dispose();
            }
        }
        void UpdateHeader()
        {
            string title = String.IsNullOrWhiteSpace(S.Title) ? (ProjectPath == null ? "Untitled sheet" : Path.GetFileNameWithoutExtension(ProjectPath)) : S.Title.Trim();
            Txt("ProjectName").Text = title + (Dirty ? "  •" : "");
            Txt("ProjectName").ToolTip = ProjectPath ?? (doc.Example ? "Built-in sample project" : "Unsaved project");
            Window.Title = (Dirty ? "* " : "") + title + " — Proofsheet";
            Display("SampleTag", doc.Example);
            Btn("Undo").IsEnabled = undo.Count > 0; Btn("Redo").IsEnabled = redo.Count > 0;
        }
        void PaintOverlay()
        {
            var layer = Find<Canvas>("Overlay");
            layer.Children.Clear();
            if (page == null) return;
            var selected = new HashSet<Photo>(Selected());
            foreach (var item in page.Images)
            {
                bool target = item.Photo == dropTarget;
                if (!target && !selected.Contains(item.Photo)) continue;
                var r = item.Clip;
                var box = new Rectangle { Width = r.Width * displayScale + 4, Height = r.Height * displayScale + 4,
                    Stroke = Brush(target ? "#1B7F66" : "#EB511C"), StrokeThickness = 2, RadiusX = 1, RadiusY = 1 };
                Canvas.SetLeft(box, r.X * displayScale - 2); Canvas.SetTop(box, r.Y * displayScale - 2);
                layer.Children.Add(box);
            }
        }
        void Toast(string message, string actionTitle = null, Action action = null)
        {
            toastTimer.Stop();
            Txt("ToastText").Text = message;
            Display("ToastAction", action != null);
            Btn("ToastAction").Content = actionTitle;
            toastAction = action;
            Display("Toast", true);
            toastTimer.Start();
        }
        void HideToast()
        {
            toastTimer.Stop(); toastAction = null; Display("Toast", false);
        }

        bool Dirty { get { return doc != null && doc.Revision != savedRevision; } }
        void ReplaceProject(Project project, string path)
        {
            doc = project; doc.Settings.Normalize();
            savedRevision = doc.Revision = ++nextRevision;
            BindFile(path, null);
            undo.Clear(); redo.Clear(); lastGroup = "";
            pageIndex = 0; zoom = 1;
            View.VerticalScrollBarVisibility = View.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            HideToast();
            SyncInspector();
            Populate(null);
            RefreshPage();
            UpdatePanels();
        }
        void BeforeChange(string group = null)
        {
            HideToast();
            DateTime now = DateTime.UtcNow;
            if (String.IsNullOrEmpty(group) || lastGroup != group || (now - lastChange).TotalMilliseconds > 675)
            {
                undo.Add(doc.Copy());
                if (undo.Count > 40) undo.RemoveAt(0);
            }
            redo.Clear();
            lastChange = now; lastGroup = group;
            doc.Revision = ++nextRevision;
        }
        void History(bool forward)
        {
            if (busy) return;
            var source = forward ? redo : undo;
            if (source.Count == 0) return;
            HideToast();
            var target = forward ? undo : redo;
            target.Add(doc);
            doc = source[source.Count - 1]; source.RemoveAt(source.Count - 1);
            lastGroup = "";
            SyncInspector();
            Populate(null);
            RefreshPage();
        }
    }
}
