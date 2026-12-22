using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FileExtensionChanger.Core;
using WUH.Shared;

namespace FileExtensionChanger.UI
{
    public sealed class MainForm : UtilityForm
    {
        private const int MaxListRows = 5000;

        private readonly StatusPanel _status;
        private readonly Label _folderName, _folderInfo;
        private readonly Button _chooseFolder, _cancelScan;
        private readonly CheckBox _subfolders, _hidden, _noExt;
        private readonly ComboBox _mode;
        private readonly TextBox _from, _to;
        private readonly Label _toLabel, _fromLabel;
        private readonly Label _limits;
        private readonly ThemedListView _list;
        private readonly Button _apply, _undo, _saveLog;
        private readonly System.Windows.Forms.Timer _debounce = new System.Windows.Forms.Timer { Interval = 250 };
        private readonly ToolTip _tip = new ToolTip();
        private readonly Stack<UndoRecord> _undoStack = new Stack<UndoRecord>();
        private readonly bool _sample;

        private List<string> _folders = new List<string>();
        private List<string> _files = new List<string>();
        private ScanResult _scan;
        private ChangePlan _plan;
        private readonly Dictionary<string, string> _blocked = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _checked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource _scanCts, _lockCts;
        private bool _scanning, _checking, _busy, _loading, _bannerActive;

        public MainForm(string[] args) : base("File Extension Changer", "Change file endings such as .jpeg to .jpg for many files at once. You see every new name before anything changes.", 940)
        {
            Subtitle.MaximumSize = new Size(ContentWidth - S(52), 0);

            // ── source row ──
            var folderRow = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Margin = new Padding(0, 0, 0, S(4)), MinimumSize = new Size(ContentWidth, 0) };
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(150)));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(110)));
            _chooseFolder = SecondaryButton("Choose folder…", 140);
            _chooseFolder.Margin = Padding.Empty;
            _chooseFolder.Click += (s, e) => ChooseFolder();
            var texts = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _folderName = new Label { Text = "No folder chosen", AutoSize = true, AutoEllipsis = true, MaximumSize = new Size(ContentWidth - S(290), 0), Font = new Font("Segoe UI Semibold", 9.75f), Margin = Padding.Empty, UseMnemonic = false };
            _folderInfo = new Label { Text = "Drag a folder or some files onto this window, or choose a folder.", AutoSize = true, MaximumSize = new Size(ContentWidth - S(290), 0), ForeColor = Theme.MutedText, Margin = Padding.Empty, UseMnemonic = false };
            texts.Controls.Add(_folderName);
            texts.Controls.Add(_folderInfo);
            _cancelScan = SecondaryButton("Cancel", 90);
            _cancelScan.Margin = Padding.Empty;
            _cancelScan.Visible = false;
            _cancelScan.Click += (s, e) => _scanCts?.Cancel();
            folderRow.Controls.Add(_chooseFolder, 0, 0);
            folderRow.Controls.Add(texts, 1, 0);
            folderRow.Controls.Add(_cancelScan, 2, 0);
            Root.Controls.Add(folderRow);

            _subfolders = Option("Include subfolders");
            _hidden = Option("Include hidden and system files");
            Root.Controls.Add(Row(_subfolders, _hidden));

            // ── what to do ──
            _mode = Drop(250, new[] { "Change the extension", "Remove the extension", "Make the extension lowercase", "Make the extension UPPERCASE" }, "What to do");
            _fromLabel = Lab("Files that end in");
            _from = Input(170, "Current extension, for example .jpeg");
            _noExt = Option("Files with no extension");
            _toLabel = Lab("Change it to");
            _to = Input(100, "New extension, for example .jpg");
            Root.Controls.Add(Row(Lab("What to do"), _mode, _fromLabel, _from, _noExt));
            Root.Controls.Add(Row(_toLabel, _to, Hint("Several current extensions are fine, for example .jpeg; .jpe. Upper and lower case are treated the same.")));
            _limits = new Label
            {
                Text = "Changing an extension only renames the file. It does NOT convert it: renaming photo.png to photo.jpg does not make a JPEG, and programs may then fail to open it.",
                AutoSize = true, MaximumSize = new Size(ContentWidth, 0), ForeColor = Theme.Text,
                Font = new Font("Segoe UI Semibold", 9f), Margin = new Padding(0, S(4), 0, S(4)), UseMnemonic = false,
            };
            Root.Controls.Add(_limits);

            foreach (var t in new[] { _from, _to }) t.TextChanged += (s, e) => UserChanged();
            _noExt.CheckedChanged += (s, e) => { _from.Enabled = !_noExt.Checked; UserChanged(); };
            _mode.SelectedIndexChanged += (s, e) => { UpdateModeControls(); UserChanged(); };
            _subfolders.CheckedChanged += (s, e) => { if (!_loading) StartScan(); };
            _hidden.CheckedChanged += (s, e) => { if (!_loading) StartScan(); };
            _debounce.Tick += (s, e) => { _debounce.Stop(); Replan(); };

            // ── preview list ──
            _list = new ThemedListView(Theme)
            {
                Width = ContentWidth,
                Height = S(210),
                Margin = new Padding(0, S(2), 0, 0),
                AccessibleName = "Preview of the new names",
            };
            _list.Columns.Add("Current name", S(290));
            _list.Columns.Add("New name", S(290));
            _list.Columns.Add("Status", S(340));
            Root.Controls.Add(_list);

            _status = NewStatusPanel();
            _status.Margin = new Padding(0, S(10), 0, S(10));
            Root.Controls.Add(_status);

            _apply = PrimaryButton("Change extensions", 200);
            _undo = SecondaryButton("Undo last batch", 150);
            _saveLog = SecondaryButton("Save undo log…", 150);
            _apply.Enabled = false; _undo.Enabled = false; _saveLog.Enabled = false;
            _apply.Click += async (s, e) => await ApplyAsync();
            _undo.Click += async (s, e) => await UndoAsync();
            _saveLog.Click += (s, e) => SaveLog();
            _tip.SetToolTip(_saveLog, "Saves a CSV listing every file changed since the app was opened (old and new names), so you can reverse it by hand later.");
            Root.Controls.Add(ButtonRow(_apply, _undo, _saveLog));
            Root.Controls.Add(FooterLabel("Version " + Version + "  ·  Only file names change. Nothing is deleted, moved, overwritten or uploaded."));
            AcceptButton = null;

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => HandleDrop(e.Data.GetData(DataFormats.FileDrop) as string[]);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F5 && HasSource && !_sample && !_scanning && !_busy) { StartScan(); e.Handled = true; } };
            FormClosing += (s, e) => { _scanCts?.Cancel(); _lockCts?.Cancel(); };

            UpdateModeControls();

            // ── start-up ──
            var sampleKind = Environment.GetEnvironmentVariable("WUH_SAMPLE");
            _sample = !string.IsNullOrEmpty(sampleKind);
            if (_sample)
            {
                var o = Samples.Options(sampleKind);
                _loading = true;
                _mode.SelectedIndex = (int)o.Mode; _from.Text = o.CurrentExtensions; _to.Text = o.NewExtension;
                _loading = false;
                _scan = Samples.Scan();
                _blocked[Samples.InUsePath] = "open in another program";
                _checked.Add(Samples.InUsePath);
                _folderName.Text = Samples.FolderName;
                _folderInfo.Text = _scan.Files.Count + " files  ·  1 hidden or system file left alone  ·  subfolders included";
                _subfolders.Checked = true;
                Replan();
            }
            else
            {
                _status.Show(StatusKind.Info, "Choose a folder to start.", "Drag a folder or some files onto this window, or select Choose folder.");
                ApplyCommandLine(args ?? new string[0]);
            }
        }


        private bool HasSource => _folders.Count > 0 || _files.Count > 0;

        // ───────────────────────── building blocks ─────────────────────────

        private FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, S(2)) };
            foreach (var c in controls) row.Controls.Add(c);
            return row;
        }

        private Label Lab(string text) => new Label { Text = text, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, S(7), S(6), 0), UseMnemonic = false };
        private Label Hint(string text) => new Label { Text = text, AutoSize = true, ForeColor = Theme.MutedText, Font = new Font("Segoe UI", 8.75f), Margin = new Padding(S(6), S(8), 0, 0), UseMnemonic = false };

        private TextBox Input(int width, string accessibleName) => new TextBox
        {
            Width = S(width), BackColor = Theme.InputBackground, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, S(3), S(14), S(3)), AccessibleName = accessibleName,
        };

        private ComboBox Drop(int width, string[] items, string accessibleName)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = S(width),
                FlatStyle = Theme.IsDark ? FlatStyle.Flat : FlatStyle.System,
                BackColor = Theme.InputBackground, ForeColor = Theme.Text,
                Margin = new Padding(0, S(3), S(14), S(3)), AccessibleName = accessibleName,
            };
            c.Items.AddRange(items);
            c.SelectedIndex = 0;
            return c;
        }

        private void UpdateModeControls()
        {
            var change = _mode.SelectedIndex == (int)ChangeMode.Change;
            _to.Visible = change; _toLabel.Visible = change;
            var needsFrom = _mode.SelectedIndex == (int)ChangeMode.Change || _mode.SelectedIndex == (int)ChangeMode.Remove;
            _fromLabel.Text = needsFrom ? "Files that end in" : "Files that end in (empty = all)";
            _noExt.Enabled = _mode.SelectedIndex == (int)ChangeMode.Change;
            if (!_noExt.Enabled && _noExt.Checked) _noExt.Checked = false;
        }

        private ChangeOptions ReadOptions() => new ChangeOptions
        {
            Mode = (ChangeMode)_mode.SelectedIndex,
            CurrentExtensions = _from.Text,
            OnlyNoExtension = _noExt.Checked,
            NewExtension = _to.Text,
        };

        private void UserChanged()
        {
            if (_loading) return;
            _bannerActive = false;
            _debounce.Stop();
            _debounce.Start();
        }

        private void ApplyCommandLine(string[] args)
        {
            // FileExtensionChanger.exe "C:\folder" [--subfolders] [--from=.jpeg] [--to=.jpg]
            string folder = null;
            _loading = true;
            foreach (var a in args)
            {
                if (a.Equals("--subfolders", StringComparison.OrdinalIgnoreCase)) _subfolders.Checked = true;
                else if (a.StartsWith("--from=", StringComparison.OrdinalIgnoreCase)) _from.Text = a.Substring(7);
                else if (a.StartsWith("--to=", StringComparison.OrdinalIgnoreCase)) _to.Text = a.Substring(5);
                else if (!a.StartsWith("--") && Directory.Exists(a)) folder = a;
            }
            _loading = false;
            if (folder != null) Shown += (s, e) => SetSource(new[] { folder }, new string[0]);
        }

        // ───────────────────────── source and scan ─────────────────────────

        private void ChooseFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose the folder that contains the files.", ShowNewFolderButton = false })
            {
                if (_folders.Count == 1 && _files.Count == 0 && Directory.Exists(_folders[0])) dialog.SelectedPath = _folders[0];
                if (dialog.ShowDialog(this) == DialogResult.OK) SetSource(new[] { dialog.SelectedPath }, new string[0]);
            }
        }

        private void HandleDrop(string[] paths)
        {
            if (_busy || _sample || paths == null || paths.Length == 0) return;
            SetSource(paths.Where(Directory.Exists).ToArray(), paths.Where(File.Exists).ToArray());
        }

        private void SetSource(string[] folders, string[] files)
        {
            if (_busy) return;
            foreach (var p in folders.Concat(files.Select(f => Path.GetDirectoryName(f) ?? "")))
            {
                var why = p.Length == 0 ? "That is not a valid location." : FolderGuard.WhyProtected(p);
                if (why != null) { _status.Show(StatusKind.Warning, why); return; }
            }
            if (folders.Length == 0 && files.Length == 0) { _status.Show(StatusKind.Warning, "Nothing usable was dropped.", "Drop a folder, or some files."); return; }
            _folders = folders.ToList();
            _files = files.ToList();
            StartScan();
        }

        private string SourceDescription()
        {
            if (_folders.Count == 1 && _files.Count == 0) return new DirectoryInfo(_folders[0]).Name;
            if (_folders.Count == 0) return _files.Count == 1 ? "1 dropped file" : _files.Count + " dropped files";
            return _folders.Count + " folders" + (_files.Count > 0 ? " and " + _files.Count + " files" : "");
        }

        private void StartScan()
        {
            if (!HasSource || _sample) return;
            _scanCts?.Cancel();
            _lockCts?.Cancel();
            var cts = _scanCts = new CancellationTokenSource();
            _blocked.Clear(); _checked.Clear();
            _scanning = true; _checking = false;
            _scan = null; _plan = null;
            _list.Items.Clear();
            _folderName.Text = SourceDescription();
            _folderInfo.Text = "Reading the files…";
            _cancelScan.Visible = true;
            _status.Show(StatusKind.Progress, "Loading the file list…", "You can cancel if the folder is very large.");
            UpdateButtons();

            var folders = _folders.ToList(); var files = _files.ToList();
            var sub = _subfolders.Checked; var hid = _hidden.Checked;
            Action<int> progress = n => { try { BeginInvoke((Action)(() => { if (!cts.IsCancellationRequested && _scanning) _folderInfo.Text = "Reading the files… " + n.ToString("N0") + " found so far"; })); } catch (InvalidOperationException) { } };
            Task.Run(() => FolderScanner.Scan(folders, files, sub, hid, cts.Token, progress)).ContinueWith(t =>
            {
                if (IsDisposed || cts != _scanCts) return;
                BeginInvoke((Action)(() => ScanFinished(t, cts)));
            });
        }

        private void ScanFinished(Task<ScanResult> t, CancellationTokenSource cts)
        {
            if (IsDisposed || cts != _scanCts) return;
            _scanning = false;
            _cancelScan.Visible = false;
            if (t.IsFaulted || t.IsCanceled)
            {
                var cancelled = t.IsCanceled || t.Exception.InnerExceptions.OfType<OperationCanceledException>().Any();
                _folderInfo.Text = cancelled ? "Cancelled." : "Could not read this folder.";
                if (cancelled) _status.Show(StatusKind.Info, "Cancelled. Nothing was changed.", "Choose a folder again, or turn off Include subfolders for a smaller list.");
                else _status.Show(StatusKind.Error, "That folder could not be opened.", "It may have been removed, or you may not have permission to open it.");
                UpdateButtons();
                return;
            }
            _scan = t.Result;
            UpdateSourceLabels();
            Replan();
        }

        private void UpdateSourceLabels()
        {
            if (_scan == null) return;
            if (_scan.TooMany) { _folderInfo.Text = "More than " + FolderScanner.MaxFiles.ToString("N0") + " files."; return; }
            var info = Plural(_scan.Files.Count, "file");
            if (_scan.FoldersScanned > 1) info += " in " + Plural(_scan.FoldersScanned, "folder");
            if (_scan.HiddenSkipped > 0) info += "  ·  " + Plural(_scan.HiddenSkipped, "hidden or system file") + " left alone";
            if (_scan.FoldersUnreadable > 0) info += "  ·  " + Plural(_scan.FoldersUnreadable, "folder") + " could not be read";
            _folderInfo.Text = info;
        }

        // ───────────────────────── preview ─────────────────────────

        private void Replan()
        {
            if (_scan == null) return;
            _plan = ExtensionPlanner.Build(_scan, ReadOptions(), _blocked);

            _list.BeginUpdate();
            _list.Items.Clear();
            var shown = 0;
            foreach (var row in _plan.Rows)
            {
                if (shown++ >= MaxListRows) break;
                var prefix = row.RelDir.Length > 0 ? row.RelDir + "\\" : "";
                var note = row.Blocked ? "\u2715  " + row.Note : row.Note;
                _list.Items.Add(new ListViewItem(new[] { prefix + row.OldName, row.Status == RowStatus.Unchanged ? row.OldName : row.NewName, note }));
            }
            _list.EndUpdate();
            SizeLastColumn();

            if (_plan.RulesError == null && _plan.TooManyError == null) StartLockCheck();
            UpdateButtons();
            if (!_bannerActive) ShowPlanStatus();
        }

        /// <summary>Last column = the free width, so there is no horizontal scrollbar. Not tied to any Resize event.</summary>
        private void SizeLastColumn()
        {
            var w = _list.ClientSize.Width;
            if (w <= 0) w = _list.Width - S(4);
            var others = _list.Columns[0].Width + _list.Columns[1].Width;
            var last = Math.Max(S(80), w - others - 1);
            if (_list.Columns[2].Width != last) _list.Columns[2].Width = last;
        }

        private void StartLockCheck()
        {
            if (_sample) return;
            var todo = _plan.Rows.Where(r => r.Status == RowStatus.Ok && !_checked.Contains(r.Source.FullPath)).Select(r => r.Source.FullPath).ToList();
            if (todo.Count == 0) { _checking = false; return; }
            _lockCts?.Cancel();
            var cts = _lockCts = new CancellationTokenSource();
            _checking = true;
            Task.Run(() => LockChecker.Check(todo, cts.Token)).ContinueWith(t =>
            {
                if (IsDisposed || cts.IsCancellationRequested) return;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || cts != _lockCts) return;
                    _checking = false;
                    if (t.IsFaulted || t.IsCanceled) return;
                    foreach (var p in todo) _checked.Add(p);
                    foreach (var kv in t.Result) _blocked[kv.Key] = kv.Value;
                    Replan();
                }));
            });
        }

        private void ShowPlanStatus()
        {
            if (_plan.RulesError != null) { _status.Show(StatusKind.Warning, _plan.RulesError); return; }
            if (_plan.TooManyError != null) { _status.Show(StatusKind.Error, _plan.TooManyError); return; }
            var ok = _plan.OkCount;
            if (_plan.Rows.Count == 0)
            {
                _status.Show(StatusKind.Info, _scan.Files.Count == 0 ? "There are no files here." : "No files match those extensions.",
                    _scan.Files.Count == 0 ? "Hidden and system files are left alone unless you tick Include hidden and system files." : "Check the spelling of the current extension, or tick Include subfolders.");
                return;
            }
            if (ok == 0)
            {
                _status.Show(_plan.ProblemCount > 0 ? StatusKind.Error : StatusKind.Info,
                    _plan.ProblemCount > 0 ? "Nothing can be changed: every matching file has a problem." : "Nothing would change.",
                    _plan.ProblemCount > 0 ? FirstProblem() : "Those files already have that extension.");
                return;
            }
            var skipped = _plan.ProblemCount;
            var detail = skipped > 0 ? Plural(skipped, "file") + " with a problem will be skipped. " + FirstProblem() : "Nothing changes until you select Change extensions. You can undo it straight afterwards.";
            if (_plan.ExecutableWarning)
                _status.Show(StatusKind.Warning, "Careful: " + _plan.NewExtension + " files are programs or scripts that Windows can run.",
                    "Only do this if you are sure. Renaming a document to " + _plan.NewExtension + " does not make it a working program. " + (_checking ? "" : Plural(ok, "file") + " will change."));
            else if (_checking) _status.Show(StatusKind.Progress, "Checking which files are in use…", Plural(ok, "file") + " look ready to change.");
            else _status.Show(StatusKind.Success, "Ready: " + Plural(ok, "file") + " will change.", detail);
        }

        private string FirstProblem()
        {
            var first = _plan.Rows.FirstOrDefault(r => r.Blocked);
            return first == null ? "" : "For example \"" + first.OldName + "\": " + first.Note + ".";
        }

        private void UpdateButtons()
        {
            var ready = _plan != null && _plan.CanApply && !_busy && !_scanning && !_checking;
            _apply.Enabled = ready;
            _apply.Text = _plan != null && _plan.CanApply ? "Change " + Plural(_plan.OkCount, "extension") : "Change extensions";
            _undo.Enabled = _undoStack.Count > 0 && !_busy && !_scanning;
            _saveLog.Enabled = _undoStack.Count > 0 && !_busy;
            _tip.SetToolTip(_undo, _undoStack.Count == 0 ? "Nothing to undo yet."
                : "Puts back the old names of the last " + Plural(_undoStack.Peek().Ops.Count, "file") + " that were changed" +
                  (_undoStack.Count > 1 ? " (" + (_undoStack.Count - 1) + " earlier batch" + (_undoStack.Count == 2 ? "" : "es") + " can be undone after that)." : "."));
        }

        // ───────────────────────── apply, undo, log ─────────────────────────

        private async Task ApplyAsync()
        {
            if (_plan == null || !_plan.CanApply || _busy) return;
            var ops = _plan.Ops();
            if (_sample)
            {
                MessageBox.Show(this, "This is sample data, so nothing was changed.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var example = ops[0];
            var text = new StringBuilder();
            text.Append("Change the extension of " + Plural(ops.Count, "file") + "?\n\n");
            text.Append("For example:  " + example.OldName + "  \u2192  " + example.NewName + "\n\n");
            if (_plan.ProblemCount > 0) text.Append(Plural(_plan.ProblemCount, "file") + " with a problem will be skipped.\n\n");
            text.Append("This only renames the files. It does not convert them to another format.\n");
            if (_plan.ExecutableWarning)
                text.Append("\nWARNING: " + _plan.NewExtension + " is an extension Windows treats as a program or script. Only continue if you are sure.\n");
            text.Append("\nYou can undo this straight afterwards with Undo last batch.");
            var answer = MessageBox.Show(this, text.ToString(), "File Extension Changer", MessageBoxButtons.YesNo,
                _plan.ExecutableWarning ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            SetBusy(true);
            _status.Show(StatusKind.Progress, "Changing " + Plural(ops.Count, "file") + "…");
            BatchResult result;
            try { result = await Task.Run(() => Renamer.Execute(ops)); }
            finally { SetBusy(false); }
            if (IsDisposed) return;

            if (result.Completed.Count > 0) _undoStack.Push(new UndoRecord(DateTime.Now, result.Completed));
            _bannerActive = true;
            ReportResult("Changed", result);
            StartScan();
        }

        private async Task UndoAsync()
        {
            if (_undoStack.Count == 0 || _busy) return;
            var record = _undoStack.Peek();
            var reverse = record.Ops.Select(o => o.Reverse()).ToList();
            SetBusy(true);
            _status.Show(StatusKind.Progress, "Putting back " + Plural(reverse.Count, "name") + "…");
            BatchResult result;
            try { result = await Task.Run(() => Renamer.Execute(reverse)); }
            finally { SetBusy(false); }
            if (IsDisposed) return;

            _undoStack.Pop();
            // Files that could not be put back stay in the undo list so they can be tried again.
            if (result.Failed.Count > 0) _undoStack.Push(new UndoRecord(record.Time, result.Failed.Select(f => f.Key.Reverse())));
            _bannerActive = true;
            ReportResult("Put back", result);
            StartScan();
        }

        private void ReportResult(string verb, BatchResult r)
        {
            if (r.Failed.Count == 0)
            {
                _status.Show(StatusKind.Success, verb + " " + Plural(r.Completed.Count, "file") + ".",
                    verb == "Changed" ? "Not what you wanted? Select Undo last batch to put the old names back." : null);
                return;
            }
            var lines = r.Failed.Take(8).Select(f => "\"" + f.Key.OldName + "\": " + f.Value + ".").ToList();
            if (r.Failed.Count > 8) lines.Add("…and " + (r.Failed.Count - 8) + " more.");
            var head = verb + " " + Plural(r.Completed.Count, "file") + ". " + Plural(r.Failed.Count, "file") + " could not be changed and keep" + (r.Failed.Count == 1 ? "s" : "") + " the old name.";
            _status.Show(StatusKind.Error, head, string.Join("\n", lines));
            MessageBox.Show(this, head + "\n\n" + string.Join("\n", lines), "File Extension Changer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void SaveLog()
        {
            if (_undoStack.Count == 0) return;
            using (var dialog = new SaveFileDialog
            {
                Title = "Save undo log", FileName = "extension-changes", DefaultExt = "csv", AddExtension = true,
                Filter = "CSV file for Excel (*.csv)|*.csv", OverwritePrompt = true,
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dialog.FileName, UndoLog.ToCsv(_undoStack.Reverse()), new UTF8Encoding(true));
                    _bannerActive = true;
                    _status.Show(StatusKind.Success, "Undo log saved.", dialog.FileName);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _status.Show(StatusKind.Error, "The log could not be saved.", "Choose another folder, or check that you may write there.");
                }
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            Root.Enabled = !busy;
            UpdateButtons();
        }

        private static string Plural(int n, string word) => n.ToString("N0") + " " + word + (n == 1 ? "" : "s");

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy) { e.Cancel = true; return; } // never close in the middle of renaming
            base.OnFormClosing(e);
        }
    }
}
