using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Proofsheet
{
    public partial class Editor
    {
        const int Limit = 500;
        const string ProjectFilter = "Proofsheet project (*.proofsheet)|*.proofsheet";
        const string PhotosFilter = "Image files|*.jpg;*.jpeg;*.jfif;*.png;*.tif;*.tiff;*.bmp;*.gif;*.webp;*.heif;*.heic;*.avif|All files|*.*";
        OutputKind exportKind = OutputKind.Pdf;
        int exportDpi = 300;
        DateTime? lastProjectWrite;
        void InitFiles()
        {
            Click("Import", ChooseFiles);
            Click("Folder", ChooseFolder);
            Click("EmptyImport", delegate { if (S.OnlyPicks) Toggle("OnlyPicks").IsChecked = false; else ChooseFiles(); });
            Click("SeeExample", Example);
            Click("CancelWork", CancelWork);
            Click("Export", Export);
            Click("Print", Print);
        }
        public void StartWith(string[] args)
        {
            if (started || args == null || args.Length == 0) return;
            started = true;
            Receive(args);
        }
        void Receive(string[] files)
        {
            if (busy || files == null || files.Length == 0) return;
            try
            {
                var project = files.FirstOrDefault(f => String.Equals(Path.GetExtension(f), ".proofsheet", StringComparison.OrdinalIgnoreCase));
                if (project != null)
                {
                    if (files.Length > 1) { Notify("Open one .proofsheet file at a time. Add photos after the project opens."); return; }
                    OpenProject(project);
                }
                else Import(files);
            }
            catch (Exception ex) { Error(ex); }
        }
        void ChooseFiles()
        {
            var d = new OpenFileDialog { Multiselect = true, Filter = PhotosFilter, CheckFileExists = true, Title = "Add photos to Proofsheet" };
            if (d.ShowDialog(Window) == true) Receive(d.FileNames);
        }
        void ChooseFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Add photos from this folder. Subfolders are skipped.", ShowNewFolderButton = false })
            {
                if (d.ShowDialog(new DialogOwner(Window)) == System.Windows.Forms.DialogResult.OK) Import(new[] { d.SelectedPath });
            }
        }
        sealed class DialogOwner : System.Windows.Forms.IWin32Window
        {
            readonly Window owner;
            public DialogOwner(Window w) { owner = w; }
            public IntPtr Handle { get { return new System.Windows.Interop.WindowInteropHelper(owner).Handle; } }
        }

        void SetBusy(string message)
        {
            if (previewSource != null) previewSource.Cancel();
            busy = true; HideToast(); EndDrag();
            cancel = new CancellationTokenSource();
            Display("BusyLayer", true);
            Element("Body").IsEnabled = false;
            foreach (var key in new[] { "FileMenu", "Print", "Export", "Undo", "Redo" }) Btn(key).IsEnabled = false;
            Btn("CancelWork").Content = "Cancel"; Btn("CancelWork").IsEnabled = true;
            Txt("BusyTitle").Text = message; Txt("ProgressText").Text = "Preparing…";
            var bar = Find<ProgressBar>("Progress"); bar.IsIndeterminate = true; bar.Value = 0;
        }
        void ClearBusy()
        {
            busy = false; cancel.Dispose(); cancel = null;
            Element("Body").IsEnabled = true; Display("BusyLayer", false);
            Btn("FileMenu").IsEnabled = true;
            Btn("Print").IsEnabled = Btn("Export").IsEnabled = visible.Count > 0;
            UpdateHeader();
        }
        void CancelWork()
        {
            if (cancel == null) return;
            cancel.Cancel();
            Btn("CancelWork").IsEnabled = false; Btn("CancelWork").Content = "Canceling…";
        }
        async Task<bool> Work(string title, Action<CancellationToken, Action<int, int>> work)
        {
            if (busy) return false;
            SetBusy(title);
            var source = cancel;
            bool ok = false;
            string message = null;
            try
            {
                var token = source.Token;
                var timer = Stopwatch.StartNew();
                Action<int, int> report = (done, total) =>
                {
                    if (timer.ElapsedMilliseconds < 45 && done < total && done > 1) return;
                    timer.Restart();
                    Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        if (cancel != source || !busy || source.IsCancellationRequested) return;
                        var bar = Find<ProgressBar>("Progress");
                        bar.IsIndeterminate = false;
                        bar.Maximum = Math.Max(1, total); bar.Value = done;
                        Txt("ProgressText").Text = String.Format("{0} of {1}", done, total);
                    }));
                };
                await Task.Run(() => work(token, report));
                ok = true;
            }
            catch (OperationCanceledException) { message = "Canceled"; }
            catch (Exception ex) { Error(ex); }
            finally
            {
                ClearBusy();
                if (closeAfterCancel)
                {
                    closeAfterCancel = false;
                    RequestClose();
                }
            }
            if (message != null) Toast(message);
            return ok;
        }
        void RequestClose() { Window.Dispatcher.BeginInvoke(new Action(Window.Close)); }

        async void Import(string[] files)
        {
            if (busy) return;
            bool replace = doc.Example;
            int capacity = Limit - (replace ? 0 : doc.Photos.Count);
            if (capacity <= 0) { Notify("This sheet has reached the 500-photo limit. Start a new sheet or remove some photos."); return; }
            var warnings = new List<string>();
            var incoming = new List<Photo>();
            var existing = new HashSet<string>(doc.Photos.Where(p => p.Path != null).Select(p => p.Path), StringComparer.OrdinalIgnoreCase);
            int duplicates = 0;
            bool truncated = false;
            bool result = await Work("Adding photos", (token, report) =>
            {
                var candidates = new List<string>();
                Action<string> add = path =>
                {
                    if (!Photo.Supports(path)) return;
                    string absolute = Path.GetFullPath(path);
                    if (!existing.Add(absolute)) { duplicates++; return; }
                    if (candidates.Count >= 10000) { truncated = true; return; }
                    candidates.Add(absolute);
                };
                foreach (string file in files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (Directory.Exists(file))
                        {
                            foreach (string entry in Directory.EnumerateFiles(file))
                            {
                                token.ThrowIfCancellationRequested();
                                add(entry);
                                if (truncated) break;
                            }
                        }
                        else if (Photo.Supports(file)) add(file);
                        else warnings.Add(Path.GetFileName(file) + " — unsupported file type.");
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { warnings.Add(Path.GetFileName(file) + " — " + ex.Message); }
                    if (truncated) break;
                }
                for (int i = 0; i < candidates.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (incoming.Count >= capacity) { truncated = true; break; }
                    try { ProjectFile.CheckPhotoPath(candidates[i]); incoming.Add(Photo.Load(candidates[i])); }
                    catch (Exception e) { warnings.Add(Path.GetFileName(candidates[i]) + " — " + e.Message); }
                    report(Math.Min(i + 1, capacity), Math.Min(candidates.Count, capacity));
                }
                token.ThrowIfCancellationRequested();
                incoming.Sort(Photo.CompareNames);
            });
            if (!result) return;
            if (truncated) warnings.Add(incoming.Count == capacity ? "The sheet holds 500 photos. Additional files were skipped." : "Only the first 10,000 candidate files were checked.");
            if (incoming.Count == 0)
            {
                if (warnings.Count > 0) ShowWarnings(warnings);
                else Toast(duplicates > 0 ? "Those photos are already on the sheet." : "No supported images found in this folder.");
                return;
            }
            BeforeChange();
            if (replace)
            {
                doc.Photos.Clear();
                LeaveSample();
            }
            if (String.IsNullOrWhiteSpace(S.Title) && doc.Photos.Count == 0)
            {
                string parent = Path.GetDirectoryName(incoming[0].Path);
                if (parent != null && incoming.All(p => String.Equals(parent, Path.GetDirectoryName(p.Path), StringComparison.OrdinalIgnoreCase)))
                    S.Title = Layout.Clean(Path.GetFileName(parent), 100);
            }
            doc.Photos.AddRange(incoming); S.OnlyPicks = false;
            pageIndex = (doc.Photos.Count - incoming.Count) / (S.Columns * S.Rows);
            SyncInspector(); Populate(null); RefreshPage();
            ScrollToPhoto(incoming[0]);
            if (warnings.Count > 0) ShowWarnings(warnings);
            else Toast(incoming.Count + (incoming.Count == 1 ? " photo added" : " photos added") +
                (duplicates == 0 ? "" : "  ·  " + duplicates + " already added"), "Undo", () => History(false));
        }
        void ShowWarnings(List<string> messages)
        {
            var body = String.Join("\n", messages.Take(6));
            if (messages.Count > 6) body += "\nAnd " + (messages.Count - 6) + " more.";
            MessageBox.Show(Window, body, "Some items could not be added", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        void Notify(string text) { MessageBox.Show(Window, text, "Proofsheet", MessageBoxButton.OK, MessageBoxImage.Information); }
        void Error(Exception error)
        {
            var msg = error.Message;
            if (error is AggregateException || error is System.Reflection.TargetInvocationException)
                msg = error.GetBaseException().Message;
            MessageBox.Show(Window, msg, "Proofsheet couldn't complete that action", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        bool MayLeave()
        {
            if (!Dirty) return true;
            var answer = MessageBox.Show(Window, "Save your layout and photo order before continuing?\n\nThe project keeps references to your original photos. They will stay in place.",
                "Save changes to this sheet?", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Cancel) return false;
            return answer == MessageBoxResult.No || Save(false);
        }
        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (finishDetails != null) finishDetails(true);
            if (busy)
            {
                var operation = cancel;
                e.Cancel = true;
                if (MessageBox.Show(Window, "Cancel the current operation and close Proofsheet?", "Work in progress",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                {
                    if (operation == cancel) { closeAfterCancel = true; CancelWork(); }
                    else RequestClose();
                }
                return;
            }
            if (!MayLeave()) e.Cancel = true;
        }
        void NewProject()
        {
            if (!MayLeave()) return;
            ReplaceProject(new Project { Settings = new Options { Fill = false } }, null);
        }
        void Example()
        {
            if (MayLeave()) ReplaceProject(Samples.Example(), null);
        }
        void ChooseProject()
        {
            var d = new OpenFileDialog { Filter = ProjectFilter, Title = "Open a Proofsheet project", CheckFileExists = true };
            if (d.ShowDialog(Window) == true) OpenProject(d.FileName);
        }
        async void OpenProject(string path)
        {
            if (busy || !MayLeave()) return;
            Project loaded = null;
            var warnings = new List<string>();
            DateTime openedVersion = default(DateTime);
            if (!await Work("Opening project", (token, progress) =>
            {
                openedVersion = File.GetLastWriteTimeUtc(path);
                loaded = ProjectFile.Open(path, Samples.Get, progress, token, warnings);
            })) return;
            if (warnings.Count > 0)
            {
                ShowWarnings(warnings);
                if (loaded.Photos.Count == 0) return;
                if (MessageBox.Show(Window, "Open the available photos as a new project? Your original project will be preserved.",
                    "Missing photos", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }
            if (loaded.Photos.Any(p => p.Path != null)) loaded.Example = false;
            ReplaceProject(loaded, warnings.Count == 0 ? path : null);
            if (warnings.Count > 0) { doc.Revision = ++nextRevision; UpdateHeader(); }
            lastProjectWrite = ProjectPath == null ? (DateTime?)null : openedVersion;
        }
        bool Save(bool saveAs)
        {
            if (busy) return false;
            string file = ProjectPath;
            try
            {
                if (!saveAs && file != null && lastProjectWrite != null && File.Exists(file) && File.GetLastWriteTimeUtc(file) != lastProjectWrite)
                {
                    Notify("The project changed outside Proofsheet. Choose a new name to preserve both versions.");
                    saveAs = true;
                }
                if (saveAs || file == null)
                {
                    var d = new SaveFileDialog { Filter = ProjectFilter, Title = "Save project", DefaultExt = ".proofsheet", AddExtension = true,
                        FileName = Output.SafeName(S.Title) + ".proofsheet", OverwritePrompt = true };
                    if (d.ShowDialog(Window) != true) return false;
                    file = d.FileName;
                }
                Output.Atomic(file, doc.Photos, ".proofsheet", CancellationToken.None, stream => ProjectFile.Save(stream, doc, file));
                BindFile(file, File.GetLastWriteTimeUtc(file));
                savedRevision = doc.Revision; lastGroup = "";
                UpdateHeader(); Toast("Project saved");
                return true;
            }
            catch (Exception ex) { Error(ex); return false; }
        }

        async void Export()
        {
            if (busy) return;
            RefreshPage();
            if (visible.Count == 0) { Toast("Add photos to export a sheet."); return; }
            int range;
            if (!ExportDialog(out range)) return;
            int count = range == -1 ? pages : 1;
            string ext = Output.Extension(exportKind, count);
            string desc = ext == ".zip" ? "ZIP archive" : exportKind == OutputKind.Pdf ? "PDF document" : exportKind == OutputKind.Png ? "PNG image" : "JPEG image";
            string suggested = Output.SafeName(S.Title) + (range < 0 ? "" : " - " + (range + 1).ToString("D2")) + ext;
            var dialog = new SaveFileDialog { Title = "Export " + desc, Filter = desc + " (*" + ext + ")|*" + ext,
                FileName = suggested, DefaultExt = ext, AddExtension = true, OverwritePrompt = true };
            if (dialog.ShowDialog(Window) != true) return;
            string file = dialog.FileName;
            var project = doc.Copy();
            var format = exportKind;
            var quality = exportDpi;
            if (await Work("Exporting " + desc, (token, progress) => Output.Export(project, file, format, quality, range, progress, token)))
            {
                Toast(count == 1 ? "1 page exported" : count + " pages exported", "Show in folder", delegate
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "/select,\"" + file + "\"", UseShellExecute = true });
                    }
                    catch (Exception ex) { Error(ex); }
                });
            }
        }

        void Print()
        {
            if (busy) return;
            RefreshPage();
            if (visible.Count == 0) { Toast("Add photos to print a sheet."); return; }
            try
            {
                var dialog = new PrintDialog { UserPageRangeEnabled = pages > 1, MinPage = 1, MaxPage = (uint)pages, PageRange = new PageRange(1, pages) };
                var orientation = S.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
                if (dialog.PrintTicket != null) dialog.PrintTicket.PageOrientation = orientation;
                if (dialog.ShowDialog() != true) return;
                var all = Layout.All(doc);
                if (dialog.PageRangeSelection == PageRangeSelection.UserPages)
                {
                    var range = dialog.PageRange;
                    all = all.Skip(range.PageFrom - 1).Take(range.PageTo - range.PageFrom + 1).ToList();
                }
                if (all.Count == 0) { Notify("Choose an available page."); return; }
                var caps = dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket);
                var area = caps.PageImageableArea;
                double w = caps.OrientedPageMediaWidth ?? dialog.PrintableAreaWidth;
                double h = caps.OrientedPageMediaHeight ?? dialog.PrintableAreaHeight;
                var usable = area != null ? new Rect(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight)
                    : new Rect(0, 0, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
                var paginator = new SheetPaginator(all, new Size(w, h), usable);
                Mouse.OverrideCursor = Cursors.Wait;
                dialog.PrintDocument(paginator, Output.SafeName(S.Title));
                Toast("Sent to printer");
            }
            catch (System.Printing.PrintSystemException e) { Error(e); }
            catch (Exception ex) { Error(ex); }
            finally { Mouse.OverrideCursor = null; }
        }
    }
}
