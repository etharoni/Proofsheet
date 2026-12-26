using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Proofsheet
{
    public static class TestRunner
    {
        static int suites;
        static void Check(string name, Action test)
        {
            var timer = Stopwatch.StartNew();
            test();
            suites++;
            Console.WriteLine("PASS {0,-24} {1,5} ms", name, timer.ElapsedMilliseconds);
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Contains("--scale-only"))
                {
                    Check("500-photo export", () => Task.Run(new Action(ScaleTests.Run)).GetAwaiter().GetResult());
                    return 0;
                }
                Program.Initialize();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                Directory.CreateDirectory("work/checks");
                Check("Image decoders", PhotosTests.Run);
                Check("Project persistence", ProjectTests.Run);
                Check("Page layout", LayoutTests.Run);
                Check("Renderer and print", RenderTests.Run);
                Check("PDF writer", PdfTests.Run);
                Check("Atomic export", OutputTests.Run);
                Check("Editor integration", Editor.Tests);
                if (args.Contains("--proofs")) Check("Proof export", Proofs);
                if (args.Contains("--scale")) Check("500-photo export", ScaleTests.Run);
                Console.WriteLine("{0} suites passed", suites);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }
        static void Proofs()
        {
            var p = Samples.Example();
            const string folder = "work/checks/";
            Output.Export(p, folder + "Amalfi.pdf", OutputKind.Pdf, 300, -1, null, CancellationToken.None);
            Output.Export(p, folder + "Amalfi.png", OutputKind.Png, 150, -1, null, CancellationToken.None);
            var q = p.Copy();
            q.Settings.Paper = 1; q.Settings.Landscape = false; q.Settings.Columns = 2; q.Settings.Rows = 3;
            q.Settings.Caption = 3; q.Settings.Fill = false; q.Settings.Color = 2; q.Settings.Style = 1;
            q.Photos[2].Rotation = 90;
            q.Settings.ProofBoxes = true;
            Output.Export(q, folder + "Dates.pdf", OutputKind.Pdf, 300, -1, null, CancellationToken.None);
            Output.Export(q, folder + "Dates.zip", OutputKind.Jpeg, 150, -1, null, CancellationToken.None);
            var file = Path.GetFullPath(folder + "Amalfi.proofsheet");
            Output.Atomic(file, p.Photos, ".proofsheet", CancellationToken.None, s => ProjectFile.Save(s,p,file));

            var client = p.Copy();
            client.Settings.ProofBoxes = true;
            client.Settings.Caption = 5;
            client.Settings.Footer = Samples.ProofFooter;
            string[] labels = { "Positano hillside", "The red scooter", "Boats at anchor", "Open shutters",
                "Market lemons", "Beach umbrellas", "Through the arch", "On the coast road",
                "Afternoon stairs", "Sea spray", "A table for two", "Last light" };
            for(int i=0; i<labels.Length; i++) client.Photos[i].Note = labels[i];
            client.Photos[0].CropY = .88; client.Photos[1].CropY = .84;
            string project = Path.GetFullPath(folder + "Amalfi Coast.proofsheet");
            Output.Atomic(project, client.Photos, ".proofsheet", CancellationToken.None, s => ProjectFile.Save(s, client, project));
            var restored = ProjectFile.Open(project, Samples.Get, null, CancellationToken.None, null);
            if (!restored.Settings.ProofBoxes || restored.Photos[1].CropY != .84 || restored.Photos[10].Note!=labels[10])
                throw new Exception("The example project lost an edit.");
            Output.Export(restored, folder + "Amalfi Coast.pdf", OutputKind.Pdf, 300, -1, null, CancellationToken.None);
        }
    }

    public partial class Editor
    {
        static void Expect(bool condition, string text)
        {
            if (!condition) throw new InvalidOperationException("Editor test failed: " + text);
        }
        void Snapshot(string name, int width, int height)
        {
            Window.Width = width; Window.Height = height;
            var content = (FrameworkElement)Window.Content;
            UpdatePanels();
            content.Measure(new Size(width,height));
            content.Arrange(new Rect(0,0,width,height));
            content.UpdateLayout();
            RefreshPage();
            content.UpdateLayout();
            var r = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            r.Render(content);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(r));
            using (var s = File.Create("work/checks/" + name + ".png")) enc.Save(s);
        }
        public static void Tests()
        {
            var editor = new Editor();
            editor.Exercise();
        }
        void Exercise()
        {
            Expect(!Dirty && doc.Example && doc.Photos.Count == 12 && pages == 1, "loaded sample");
            Snapshot("Editor", 1440, 880);
            SelectPhoto(doc.Photos[3]);
            StarSelection();
            Expect(doc.Photos[3].Picked && Dirty, "starred");
            RotateSelection();
            Expect(doc.Photos[3].Rotation == 90, "rotate");
            Toggle("OnlyPicks").IsChecked = true;
            Expect(visible.Count == 1 && visible[0].Rotation == 90, "picks filter");
            History(false);
            Expect(visible.Count == 12, "undo filter");
            History(false);
            Expect(doc.Photos[3].Rotation == 0, "undo rotation");
            History(true);
            Expect(doc.Photos[3].Rotation == 90, "redo");
            ToggleStars(new [] { doc.Photos[0] });
            Toggle("OnlyPicks").IsChecked = true;
            SelectPhoto(doc.Photos[0]);
            SelectPhoto(doc.Photos[3], false, true);
            Expect(Selected().Count == 2 && Selected().All(p => p.Picked), "range includes visible picks only");
            Toggle("OnlyPicks").IsChecked = false;
            SelectPhoto(doc.Photos[0]); SelectPhoto(doc.Photos[3],true);
            var group = Selected();
            MoveSelected(1);
            Expect(doc.Photos[1]==group[0] && doc.Photos[4]==group[1], "move distinct rows down one");
            MoveSelected(-1);
            Expect(doc.Photos[0]==group[0] && doc.Photos[3]==group[1], "move distinct rows up one");
            SelectPhoto(doc.Photos[3]);
            Inspect();
            Expect(finishDetails != null && !Element("Body").IsEnabled, "inspect overlay");
            Snapshot("Details", 1376, 870);
            var root = Find<Grid>("MainRoot");
            FrameworkElement shade = (FrameworkElement)root.Children[root.Children.Count-1];
            var stage = Child<CropStage>(shade);
            var note = Child<TextBox>(shade);
            Expect(stage != null && note!=null, "crop stage and note");
            note.Text = "Prova 01";
            stage.Reposition(new Point(1300,1300));
            finishDetails(true);
            Expect(doc.Photos[3].Note=="Prova 01" && (doc.Photos[3].CropX==1 || doc.Photos[3].CropY==1), "apply note and crop");
            Inspect();
            var details = (FrameworkElement)root.Children[root.Children.Count-1];
            Child<TextBox>(details).Text = "Discard this note";
            finishDetails(false);
            Expect(doc.Photos[3].Note=="Prova 01", "cancel detail edits");
            History(false);
            Expect(doc.Photos[3].Note=="", "undo note");
            Toggle("LabelsTab").IsChecked = true;
            Box("SheetTitle").Text = "A close-up of the Amalfi Coast";
            Combo("CaptionMode").SelectedIndex = 3;
            Toggle("Portrait").IsChecked = true;
            Preset(2,2,false,28,10,false,11);
            GoPage(1);
            Expect(pageIndex == 1 && pages == 3 && page.Images[0].Index == 4, "pagination");
            Snapshot("Portrait", 1120, 735);
            Toggle("ProofBoxes").IsChecked = true;
            Expect(page.Checks.Count==4 && page.Checks[0].Name=="Pick_0005","optional proof boxes follow pagination");
            Combo("CaptionMode").SelectedIndex = 7;
            Expect(page.Checks.Count==4 && page.Checks.All(c => !c.Tooltip.Contains(".jpg")),"blank proof boxes do not disclose filenames");
            ReplaceProject(Samples.Example(),null);
            Toggle("LayoutTab").IsChecked = true;
            var first = doc.Photos[0];
            SelectPhoto(first);
            MoveSelected(1);
            Expect(doc.Photos[1] == first, "move down");
            MoveSelected(-1);
            Expect(doc.Photos[0] == first, "move up");
            RemoveSelected();
            Expect(doc.Photos.Count == 11, "remove");
            History(false);
            Expect(doc.Photos.Count == 12, "undo removal");
            ClearSheet();
            Expect(visible.Count == 0 && !Btn("Export").IsEnabled && page == null, "empty sheet");
            Expect(S.Title == "" && S.Footer == "" && !doc.Example, "clear removes the sample's labels");
            Snapshot("Empty", 1000, 670);
            History(false);
            SelectPhoto(doc.Photos[2]); StarSelection();
            Snapshot("Compact", 890, 565);
            focus = true; UpdatePanels();
            Snapshot("Focus", 1220, 768);
            focus = false;
            var custom = Samples.Example();
            custom.Settings.Title = "Workshop";
            custom.Settings.Footer = "Day 2";
            ReplaceProject(custom, Path.GetFullPath("work/checks/Workshop.proofsheet"));
            SelectPhoto(doc.Photos[1]);
            RemoveSelected();
            Expect(ProjectPath != null && doc.Example && doc.Photos.Count == 11, "partial removal remains a sample");
            Photos.SelectAll();
            RemoveSelected();
            Expect(ProjectPath == null && !doc.Example && S.Title == "Workshop" && S.Footer == "Day 2", "last removal preserves custom captions but detaches saved sample");
            var example = Samples.Example();
            example.Settings.Footer = Samples.ProofFooter;
            string samplePath = Path.GetFullPath("work/checks/Template.proofsheet");
            ReplaceProject(example,samplePath);
            Import(new[]{Path.GetFullPath("assets/Amalfi.png")});
            Drain();
            Expect(!doc.Example && doc.Photos.Count==1 && doc.Photos[0].Path!=null,"async file import");
            Expect(ProjectPath == null && S.Title == "assets" && S.Footer == "", "a saved sample becomes an untitled file with fresh labels");
            History(false);
            Expect(!Dirty && doc.Example && ProjectPath == samplePath && S.Footer == Samples.ProofFooter, "undo restores saved sample");
            History(true);
            Expect(Dirty && ProjectPath == null && !doc.Example, "redo cannot overwrite a saved sample");
            string local = Path.GetFullPath("work/checks/Local.proofsheet");
            BindFile(local,null);
            Expect(Save(false) && !Dirty, "save a real linked photo");
            History(false);
            Expect(Dirty && ProjectPath == null && doc.Example, "undo to sample cannot overwrite a linked project");
            History(true);
            Expect(!Dirty && ProjectPath == local && !doc.Example, "redo restores the saved project binding");
            ReplaceProject(new Project(),null);
            OpenProject(local);
            Drain();
            Expect(doc.Photos.Count==1 && !Dirty && doc.Photos[0].Name=="Amalfi.png","async real project open");
            ReplaceProject(new Project(),null);
            Window.Close();
        }
        void Drain()
        {
            var elapsed = Stopwatch.StartNew();
            while (busy && elapsed.ElapsedMilliseconds < 15000)
            {
                var frame = new DispatcherFrame();
                Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(() => frame.Continue=false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(2);
            }
            Expect(!busy, "background work finished");
        }
    }
}
