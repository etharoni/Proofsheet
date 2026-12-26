using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Proofsheet
{
    public partial class Editor
    {
        void InitInspector()
        {
            Toggle("LayoutTab").Checked += delegate { ShowPanel(false); };
            Toggle("LabelsTab").Checked += delegate { ShowPanel(true); };
            SetupCombo("PaperSize", Layout.Papers, n => S.Paper = n);
            SetupCombo("CaptionMode", Layout.Captions, n => S.Caption = n);
            SetupCombo("TypeStyle", Layout.Styles, n => S.Style = n);
            SetupSwitch("Landscape", true, () => S.Landscape = true);
            SetupSwitch("Portrait", true, () => S.Landscape = false);
            SetupSwitch("Fill", true, () => S.Fill = true);
            SetupSwitch("Fit", true, () => S.Fill = false);
            SetupSwitch("Numbers", false, () => S.Numbers = Toggle("Numbers").IsChecked == true);
            SetupSwitch("PageNumbers", false, () => S.PageNumbers = Toggle("PageNumbers").IsChecked == true);
            SetupSwitch("ProofBoxes", false, () => S.ProofBoxes = Toggle("ProofBoxes").IsChecked == true);
            SetupSwitch("OnlyPicks", false, () => { S.OnlyPicks = Toggle("OnlyPicks").IsChecked == true; pageIndex = 0; });
            Stepper("Columns", "Col", () => S.Columns, n => S.Columns = n, 10);
            Stepper("Rows", "Row", () => S.Rows, n => S.Rows = n, 12);
            SetupSlider("MarginSlider", v => S.Margin = v);
            SetupSlider("GapSlider", v => S.Gap = v);
            SetupSlider("SizeSlider", v => S.Size = v);
            SetupText("SheetTitle", v => S.Title = v);
            SetupText("Footer", v => S.Footer = v);
            ColorChoice("White", 0); ColorChoice("Cream", 1); ColorChoice("Black", 2);
            Click("Reset", delegate
            {
                BeforeChange();
                doc.Settings = new Options { Title = S.Title, Footer = S.Footer, OnlyPicks = S.OnlyPicks };
                SyncInspector();
                RefreshPage();
                Toast("Default layout restored", "Undo", () => History(false));
            });
        }

        void ShowPanel(bool labels)
        {
            Display("LayoutPanel", !labels); Display("LabelsPanel", labels);
            Find<ScrollViewer>("Inspector").ScrollToTop();
        }
        void SetupCombo(string key, string[] values, Action<int> setter)
        {
            var box = Combo(key);
            box.ItemsSource = values;
            box.SelectionChanged += delegate
            {
                if (syncing || box.SelectedIndex < 0) return;
                ModifyLayout(() => setter(box.SelectedIndex));
            };
        }
        void SetupSwitch(string key, bool radio, Action action)
        {
            var t = Toggle(key);
            RoutedEventHandler apply = delegate { if (!syncing) ModifyLayout(action); };
            t.Checked += apply;
            if (!radio) t.Unchecked += apply;
        }
        void SetupSlider(string key, Action<int> set)
        {
            var slider = Find<Slider>(key);
            slider.ValueChanged += delegate
            {
                if (syncing) return;
                BeforeChange(key);
                set((int)Math.Round(slider.Value));
                InspectorValues(); UpdateHeader(); ScheduleRefresh();
            };
        }
        void SetupText(string key, Action<string> set)
        {
            var box = Box(key);
            box.TextChanged += delegate
            {
                if (syncing) return;
                BeforeChange(key);
                set(Layout.Clean(box.Text, box.MaxLength));
                UpdateHeader(); ScheduleRefresh();
            };
            box.LostKeyboardFocus += delegate { lastGroup = ""; };
        }
        void ColorChoice(string name, int value)
        {
            Click(name, delegate
            {
                if (S.Color != value) ModifyLayout(() => S.Color = value);
            });
        }
        void Stepper(string name, string prefix, Func<int> get, Action<int> set, int max)
        {
            var box = Box(name);
            Action<int> change = n =>
            {
                int next = Math.Max(1, Math.Min(n, max));
                if (next != get()) ModifyLayout(() => set(next));
                box.Text = get().ToString();
            };
            Click(prefix + "Plus", () => change(get() + 1));
            Click(prefix + "Minus", () => change(get() - 1));
            box.GotKeyboardFocus += delegate { box.SelectAll(); };
            box.LostKeyboardFocus += delegate
            {
                int n;
                if (!syncing) change(Int32.TryParse(box.Text, out n) ? n : get());
            };
            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Up && e.Key != Key.Down) return;
                e.Handled = true;
                change(get() + (e.Key == Key.Up ? 1 : -1));
                box.SelectAll();
            };
        }
        void ModifyLayout(Action update)
        {
            if (syncing || busy) return;
            BeforeChange();
            update();
            S.Normalize();
            int i = doc.Visible().IndexOf(FirstSelected());
            if (i >= 0) pageIndex = i / (S.Columns * S.Rows);
            SyncInspector();
            RefreshPage();
        }
        void SyncInspector()
        {
            syncing = true;
            try
            {
                Combo("PaperSize").SelectedIndex = S.Paper;
                Combo("CaptionMode").SelectedIndex = S.Caption;
                Combo("TypeStyle").SelectedIndex = S.Style;
                Toggle(S.Landscape ? "Landscape" : "Portrait").IsChecked = true;
                Toggle(S.Fill ? "Fill" : "Fit").IsChecked = true;
                Toggle("Numbers").IsChecked = S.Numbers;
                Toggle("PageNumbers").IsChecked = S.PageNumbers;
                Toggle("ProofBoxes").IsChecked = S.ProofBoxes;
                Display("ProofHint", S.ProofBoxes);
                Toggle("OnlyPicks").IsChecked = S.OnlyPicks;
                Box("Columns").Text = S.Columns.ToString(); Box("Rows").Text = S.Rows.ToString();
                Btn("ColPlus").IsEnabled = S.Columns < 10; Btn("ColMinus").IsEnabled = S.Columns > 1;
                Btn("RowPlus").IsEnabled = S.Rows < 12; Btn("RowMinus").IsEnabled = S.Rows > 1;
                Find<Slider>("MarginSlider").Value = S.Margin;
                Find<Slider>("GapSlider").Value = S.Gap;
                Find<Slider>("SizeSlider").Value = S.Size;
                Box("SheetTitle").Text = S.Title; Box("Footer").Text = S.Footer;
                var colors = new[] { "White", "Cream", "Black" };
                for (int i = 0; i < colors.Length; i++)
                    Btn(colors[i]).BorderBrush = i == S.Color ? Brush("#E65121") : Brushes.Transparent;
                Txt("ColorLabel").Text = new[] { "White", "Ivory", "Charcoal" }[S.Color];
                Txt("CaptionHint").Text = new[] {
                    "Uses the original name and extension.",
                    "Reads the EXIF date. Missing dates appear as “No EXIF date”.",
                    "Uses the file creation date on this computer.",
                    "Shows the name and EXIF date on separate lines.",
                    "Shows the name and file creation date on separate lines.",
                    "Double-click a photo to add a note. Empty notes use the file name.",
                    "Numbers all photos in sheet order.",
                    "Only the photos will appear in the grid."
                }[S.Caption];
                Txt("TypeHint").Text = new[] { "Serif title and monospaced captions.", "Clean sans serif throughout.", "Monospaced title and captions." }[S.Style];
                Toggle("Numbers").IsEnabled = S.Caption < 6;
                Element("SizeSlider").IsEnabled = S.Caption != 7 || S.ProofBoxes;
                if (S.Caption == 7 && S.ProofBoxes) Txt("CaptionHint").Text = "Show a selection box with no caption.";
                InspectorValues();
            }
            finally { syncing = false; }
        }
        void InspectorValues()
        {
            Txt("Dimensions").Text = Layout.Dimensions[S.Paper];
            int n = S.Columns * S.Rows;
            Txt("PerPage").Text = n + (n == 1 ? " photo per page" : " photos per page");
            Txt("MarginValue").Text = S.Margin + " pt";
            Txt("GapValue").Text = S.Gap + " pt";
            Txt("SizeValue").Text = S.Size + " pt";
        }
        void Preset(int col, int row, bool landscape, int margin, int gap, bool fill, int size)
        {
            ModifyLayout(delegate
            {
                S.Columns = col; S.Rows = row; S.Landscape = landscape;
                S.Margin = margin; S.Gap = gap; S.Fill = fill; S.Size = size;
            });
        }
    }
}
