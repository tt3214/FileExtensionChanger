using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FileExtensionChanger.Core;

namespace FileExtensionChanger.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private static string _root;

        private static int Main(string[] args)
        {
            var live = args.Contains("--live");
            // Every file operation below happens inside this folder, which is created here and deleted at the end.
            _root = Path.Combine(Path.GetTempPath(), "WUH_TEST_FileExtensionChanger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            try
            {
                SplitTests();
                ExtensionTests();
                PlannerTests();
                ExecutableTests();
                ScannerTests();
                EngineTests();
                UndoLogTests();
                if (live) LiveTests();
            }
            finally { Directory.Delete(_root, true); }
            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed" + (live ? " (including live checks)" : ""));
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        // ───────────────────────── helpers ─────────────────────────

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool ok, string message = "assertion failed") { if (!ok) throw new Exception(message); }

        private static void Eq<T>(T expected, T actual) { if (!Equals(expected, actual)) throw new Exception("expected [" + expected + "] but got [" + actual + "]"); }

        private static string NewFolder()
        {
            var p = Path.Combine(_root, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(p);
            return p;
        }

        /// <summary>Makes files whose content is their own original name, so we can prove each ended up with the right name.</summary>
        private static string MakeFiles(params string[] names)
        {
            var dir = NewFolder();
            foreach (var n in names)
            {
                var path = Path.Combine(dir, n);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "content of " + n);
            }
            return dir;
        }

        private static string[] Names(string dir) => Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories)
            .Select(p => p.Substring(dir.Length + 1)).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        private static string Joined(string dir) => string.Join("|", Names(dir));

        private static ScanResult FakeScan(params string[] names) => FakeScanIn(@"C:\x", names);

        private static ScanResult FakeScanIn(string dir, string[] names, string[] extraExisting = null)
        {
            var s = new ScanResult();
            var set = new HashSet<string>(names.Concat(extraExisting ?? new string[0]), StringComparer.OrdinalIgnoreCase);
            s.NamesByDir[dir] = set;
            foreach (var n in names) s.Files.Add(new ScanFile { Dir = dir, Name = n });
            return s;
        }

        private static ChangeOptions Change(string from, string to) => new ChangeOptions { Mode = ChangeMode.Change, CurrentExtensions = from, NewExtension = to };

        private static RowStatus StatusOf(ChangePlan p, string oldName) => p.Rows.Single(r => r.OldName == oldName).Status;
        private static string NewOf(ChangePlan p, string oldName) => p.Rows.Single(r => r.OldName == oldName).NewName;

        private static void SplitIs(string name, string stem, string ext)
        {
            Ext.Split(name, out var s, out var e);
            if (s != stem || e != ext) throw new Exception(name + " gave [" + s + "][" + e + "]");
        }

        // ───────────────────────── splitting ─────────────────────────

        private static void SplitTests()
        {
            Run("Split: plain extension", () => SplitIs("photo.jpeg", "photo", ".jpeg"));
            Run("Split: keeps the case of the extension", () => SplitIs("photo.JPG", "photo", ".JPG"));
            Run("Split: no extension", () => SplitIs("README", "README", ""));
            Run("Split: only the last dot counts for ordinary names", () => SplitIs("report.v2.final.docx", "report.v2.final", ".docx"));
            Run("Split: dotfile has no extension", () => SplitIs(".gitignore", ".gitignore", ""));
            Run("Split: trailing dot means no extension", () => SplitIs("name.", "name.", ""));
            Run("Split: .tar.gz is one extension", () => SplitIs("backup.tar.gz", "backup", ".tar.gz"));
            Run("Split: .TAR.BZ2 in capitals is one extension", () => SplitIs("Backup.TAR.BZ2", "Backup", ".TAR.BZ2"));
            Run("Split: other tar pairs", () => { SplitIs("a.tar.xz", "a", ".tar.xz"); SplitIs("a.tar.zst", "a", ".tar.zst"); SplitIs("a.tar.z", "a", ".tar.z"); });
            Run("Split: a lone .gz is an ordinary extension", () => SplitIs("notes.gz", "notes", ".gz"));
            Run("Split: a name that is only .tar.gz stays safe", () => SplitIs(".tar.gz", ".tar", ".gz"));
            Run("Split: file.tar (no compression) is a plain .tar", () => SplitIs("a.b.tar", "a.b", ".tar"));
        }

        private static void ExtensionTests()
        {
            Run("Normalize: adds the dot and keeps case", () =>
            {
                Assert(Ext.TryNormalize("jpg", out var e, out _)); Eq(".jpg", e);
                Assert(Ext.TryNormalize("  .JPG ", out e, out _)); Eq(".JPG", e);
                Assert(Ext.TryNormalize(".tar.gz", out e, out _)); Eq(".tar.gz", e);
                Assert(Ext.TryNormalize("", out e, out _)); Eq("", e);
            });
            Run("Normalize: rejects bad extensions with a message", () =>
            {
                foreach (var bad in new[] { ".", "..jpg", "jpg.", "j pg", "a/b", "a\\b", "a:b", "a*", "a?", "a\"b", "a<b", "a|b", new string('x', 40) })
                {
                    Assert(!Ext.TryNormalize(bad, out _, out var err), "accepted [" + bad + "]");
                    Assert(!string.IsNullOrEmpty(err));
                }
            });
            Run("List: separators and case", () =>
            {
                Assert(Ext.TryParseList(".JPEG; jpe, .Jpeg  png", out var l, out _));
                Eq(".jpeg|.jpe|.png", string.Join("|", l));
            });
            Run("List: a bad token is reported", () => Assert(!Ext.TryParseList(".jpg; a/b", out _, out var err) && err.Contains("not allowed")));
            Run("Reserved names", () =>
            {
                Assert(Ext.IsReserved("CON")); Assert(Ext.IsReserved("nul.txt")); Assert(Ext.IsReserved("com1.tar.gz")); Assert(Ext.IsReserved("LPT9.x"));
                Assert(!Ext.IsReserved("console.txt")); Assert(!Ext.IsReserved("com10.txt"));
            });
            Run("WhyInvalid: trailing space or dot, too long, bad characters", () =>
            {
                Assert(Ext.WhyInvalid(@"C:\x", "a ") != null);
                Assert(Ext.WhyInvalid(@"C:\x", "a.") != null);
                Assert(Ext.WhyInvalid(@"C:\x", new string('a', 252) + ".jpg") != null);
                Assert(Ext.WhyInvalid(@"C:\" + new string('d', 240), new string('a', 30) + ".jpg") != null, "path too long");
                Assert(Ext.WhyInvalid(@"C:\x", "a?b") != null);
                Assert(Ext.WhyInvalid(@"C:\x", "fine name.jpg") == null);
            });
        }

        // ───────────────────────── planner ─────────────────────────

        private static void PlannerTests()
        {
            Run("Change: matches case-insensitively and keeps the stem", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.jpeg", "B.JPEG", "c.Jpeg", "d.png"), Change(".jpeg", ".jpg"));
                Eq(3, p.Rows.Count); Eq(1, p.NotMatched);
                Eq("a.jpg", NewOf(p, "a.jpeg")); Eq("B.jpg", NewOf(p, "B.JPEG")); Eq("c.jpg", NewOf(p, "c.Jpeg"));
                Assert(p.CanApply); Eq(3, p.OkCount);
            });
            Run("Change: the extension can be typed with or without a dot, and in any case", () =>
                Eq("a.jpg", NewOf(ExtensionPlanner.Build(FakeScan("a.jpeg"), Change("JPEG", "jpg")), "a.jpeg")));
            Run("Change: several current extensions", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.jpeg", "b.jpe", "c.jfif", "d.gif"), Change(".jpeg; .jpe, .jfif", ".jpg"));
                Eq(3, p.OkCount); Eq(1, p.NotMatched);
            });
            Run("Change: a file that already has the new extension is unchanged", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.jpg", "b.jpeg"), Change(".jpg; .jpeg", ".jpg"));
                Eq(RowStatus.Unchanged, StatusOf(p, "a.jpg")); Eq(RowStatus.Ok, StatusOf(p, "b.jpeg"));
            });
            Run("Change: new extension in different case counts as a change (JPG to jpg)", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.JPG"), Change(".jpg", ".jpg"));
                Eq(RowStatus.Ok, StatusOf(p, "a.JPG")); Eq("a.jpg", NewOf(p, "a.JPG"));
            });
            Run("Change: files with no extension get one", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("README", "notes", "a.txt", ".gitignore"), new ChangeOptions { Mode = ChangeMode.Change, OnlyNoExtension = true, NewExtension = "txt" });
                Eq("README.txt", NewOf(p, "README")); Eq("notes.txt", NewOf(p, "notes")); Eq(".gitignore.txt", NewOf(p, ".gitignore"));
                Eq(3, p.Rows.Count); Eq(1, p.NotMatched);
            });
            Run("Change: the no-extension option wins over typed extensions", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("README", "a.txt"), new ChangeOptions { Mode = ChangeMode.Change, OnlyNoExtension = true, CurrentExtensions = ".txt", NewExtension = ".md" });
                Eq(1, p.Rows.Count); Eq("README", p.Rows[0].OldName);
            });
            Run("Change needs both a current and a new extension", () =>
            {
                Assert(ExtensionPlanner.Build(FakeScan("a.txt"), Change("", ".jpg")).RulesError != null);
                Assert(ExtensionPlanner.Build(FakeScan("a.txt"), Change(".txt", "")).RulesError != null);
                Assert(ExtensionPlanner.Build(FakeScan("a.txt"), Change(".txt", "a/b")).RulesError.Contains("New extension"));
                Assert(ExtensionPlanner.Build(FakeScan("a.txt"), Change("a*", ".b")).RulesError.Contains("Current extension"));
                Assert(!ExtensionPlanner.Build(FakeScan("a.txt"), Change("", ".jpg")).CanApply);
            });
            Run("Remove: takes the extension off, files without one are skipped", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.bak", "b.BAK", "c.txt", "d"), new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".bak" });
                Eq("a", NewOf(p, "a.bak")); Eq("b", NewOf(p, "b.BAK")); Eq(2, p.Rows.Count); Eq(2, p.NotMatched);
            });
            Run("Remove needs a current extension, and not the no-extension option", () =>
            {
                Assert(ExtensionPlanner.Build(FakeScan("a.bak"), new ChangeOptions { Mode = ChangeMode.Remove }).RulesError != null);
                Assert(ExtensionPlanner.Build(FakeScan("a.bak"), new ChangeOptions { Mode = ChangeMode.Remove, OnlyNoExtension = true }).RulesError != null);
            });
            Run("Lowercase and uppercase modes: empty filter means every file with an extension", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.JPG", "b.Png", "c.txt", "README"), new ChangeOptions { Mode = ChangeMode.Lowercase });
                Eq("a.jpg", NewOf(p, "a.JPG")); Eq("b.png", NewOf(p, "b.Png"));
                Eq(RowStatus.Unchanged, StatusOf(p, "c.txt")); Eq(RowStatus.Unchanged, StatusOf(p, "README")); Eq(2, p.OkCount);
                var u = ExtensionPlanner.Build(FakeScan("a.jpg", "B.Png"), new ChangeOptions { Mode = ChangeMode.Uppercase });
                Eq("a.JPG", NewOf(u, "a.jpg")); Eq("B.PNG", NewOf(u, "B.Png"));
            });
            Run("Lowercase with a filter only touches those extensions", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.JPG", "b.PNG"), new ChangeOptions { Mode = ChangeMode.Lowercase, CurrentExtensions = ".png" });
                Eq(1, p.Rows.Count); Eq("b.png", NewOf(p, "b.PNG"));
            });
            Run("Lowercase: the case-only change is allowed and is not a conflict with itself", () =>
                Eq(RowStatus.Ok, StatusOf(ExtensionPlanner.Build(FakeScan("Photo.JPG"), new ChangeOptions { Mode = ChangeMode.Lowercase }), "Photo.JPG")));
            Run("Lowercase with the no-extension option is refused", () =>
                Assert(ExtensionPlanner.Build(FakeScan("a"), new ChangeOptions { Mode = ChangeMode.Lowercase, OnlyNoExtension = true }).RulesError != null));
            Run("Double extension: .tar.gz is replaced as a whole", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("backup.tar.gz", "other.gz"), Change(".tar.gz", ".tgz"));
                Eq("backup.tgz", NewOf(p, "backup.tar.gz")); Eq(1, p.Rows.Count);
            });
            Run("Double extension: a filter of .gz does not match .tar.gz (it is one extension)", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("backup.tar.gz", "other.gz"), Change(".gz", ".zip"));
                Eq(1, p.Rows.Count); Eq("other.zip", NewOf(p, "other.gz"));
            });
            Run("Double extension: removing and lowercasing", () =>
            {
                var r = ExtensionPlanner.Build(FakeScan("backup.TAR.GZ"), new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".tar.gz" });
                Eq("backup", NewOf(r, "backup.TAR.GZ"));
                var l = ExtensionPlanner.Build(FakeScan("backup.TAR.GZ"), new ChangeOptions { Mode = ChangeMode.Lowercase });
                Eq("backup.tar.gz", NewOf(l, "backup.TAR.GZ"));
            });
            Run("Double extension: ordinary dotted names keep their middle dots", () =>
                Eq("report.v2.final.jpg", NewOf(ExtensionPlanner.Build(FakeScan("report.v2.final.jpeg"), Change(".jpeg", ".jpg")), "report.v2.final.jpeg")));
            Run("Conflict with an existing file (case-insensitive)", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.jpeg", "A.JPG", "b.jpeg"), Change(".jpeg", ".jpg"));
                Eq(RowStatus.Conflict, StatusOf(p, "a.jpeg")); Eq(RowStatus.Ok, StatusOf(p, "b.jpeg"));
                Eq(1, p.ProblemCount); Assert(p.CanApply);
                Assert(p.Rows[0].Blocked && p.Rows[0].Note.Contains("already exists"), "problems are listed first");
                Eq(1, p.Ops().Count);
            });
            Run("Conflict with a hidden file or folder that is not in the list", () =>
            {
                var s = FakeScanIn(@"C:\x", new[] { "a.jpeg", "b.jpeg" }, new[] { "a.jpg", "B.jpg" });
                var p = ExtensionPlanner.Build(s, Change(".jpeg", ".jpg"));
                Eq(RowStatus.Conflict, StatusOf(p, "a.jpeg")); Eq(RowStatus.Conflict, StatusOf(p, "b.jpeg")); Assert(!p.CanApply);
            });
            Run("Conflict inside the batch: Remove makes two names the same", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.bak", "a.old", "b.bak"), new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".bak; .old" });
                Eq(RowStatus.Conflict, StatusOf(p, "a.bak")); Eq(RowStatus.Conflict, StatusOf(p, "a.old")); Eq(RowStatus.Ok, StatusOf(p, "b.bak"));
                Assert(p.Rows.Single(r => r.OldName == "a.old").Note.Contains("two files"));
            });
            Run("Conflict: removing the extension when a file without one exists", () =>
                Eq(RowStatus.Conflict, StatusOf(ExtensionPlanner.Build(FakeScan("notes", "notes.txt"), new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".txt" }), "notes.txt")));
            Run("Same name in different folders is not a conflict", () =>
            {
                var s = FakeScanIn(@"C:\x", new[] { "a.jpeg" });
                s.NamesByDir[@"C:\y"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a.jpeg" };
                s.Files.Add(new ScanFile { Dir = @"C:\y", Name = "a.jpeg" });
                Eq(2, ExtensionPlanner.Build(s, Change(".jpeg", ".jpg")).OkCount);
            });
            Run("Invalid names: Remove leaves a trailing space or dot", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a .txt", "b..txt", "c.txt"), new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".txt" });
                Eq(RowStatus.Invalid, StatusOf(p, "a .txt")); Eq(RowStatus.Invalid, StatusOf(p, "b..txt")); Eq(RowStatus.Ok, StatusOf(p, "c.txt"));
            });
            Run("Invalid names: reserved device names such as CON", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("CON.txt", "nul.log", "console.txt"), new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".txt; .log" });
                Eq(RowStatus.Invalid, StatusOf(p, "CON.txt")); Eq(RowStatus.Invalid, StatusOf(p, "nul.log")); Eq(RowStatus.Ok, StatusOf(p, "console.txt"));
                Assert(p.Rows.First(r => r.OldName == "CON.txt").Note.Contains("Reserved"));
            });
            Run("Invalid names: a name that would be too long", () =>
            {
                var name = new string('a', 250) + ".jpeg";
                Eq(RowStatus.Invalid, StatusOf(ExtensionPlanner.Build(FakeScan(name), Change(".jpeg", ".jpegxyz")), name));
            });
            Run("Invalid names: a path that would be too long", () =>
            {
                var dir = @"C:\" + new string('d', 236);
                Eq(RowStatus.Invalid, ExtensionPlanner.Build(FakeScanIn(dir, new[] { new string('n', 15) + ".jpeg" }), Change(".jpeg", ".jpeg2")).Rows[0].Status);
            });
            Run("Files in use or protected come from the blocked list and are not applied", () =>
            {
                var blocked = new Dictionary<string, string> { { @"C:\x\a.jpeg", "open in another program" } };
                var p = ExtensionPlanner.Build(FakeScan("a.jpeg", "b.jpeg"), Change(".jpeg", ".jpg"), blocked);
                Eq(RowStatus.InUse, StatusOf(p, "a.jpeg")); Eq(RowStatus.Ok, StatusOf(p, "b.jpeg"));
                Assert(p.Rows[0].Note.Contains("open in another program")); Eq(1, p.Ops().Count);
            });
            Run("Read-only files are marked but can be changed", () =>
            {
                var s = FakeScan("a.jpeg"); s.Files[0].ReadOnly = true;
                var p = ExtensionPlanner.Build(s, Change(".jpeg", ".jpg"));
                Eq(RowStatus.Ok, p.Rows[0].Status); Assert(p.Rows[0].Note.Contains("read-only"));
            });
            Run("Nothing matching gives an empty plan that cannot be applied", () =>
            {
                var p = ExtensionPlanner.Build(FakeScan("a.txt"), Change(".jpeg", ".jpg"));
                Eq(0, p.Rows.Count); Assert(!p.CanApply);
            });
            Run("Too many files: the plan refuses to run", () =>
            {
                var s = FakeScan("a.jpeg"); s.TooMany = true;
                var p = ExtensionPlanner.Build(s, Change(".jpeg", ".jpg"));
                Assert(p.TooManyError != null && !p.CanApply);
            });
            Run("Executable new extension sets the warning (and only then)", () =>
            {
                Assert(ExtensionPlanner.Build(FakeScan("a.txt"), Change(".txt", ".bat")).ExecutableWarning);
                Assert(ExtensionPlanner.Build(FakeScan("a.txt"), Change(".txt", "EXE")).ExecutableWarning);
                Assert(!ExtensionPlanner.Build(FakeScan("a.txt"), Change(".txt", ".md")).ExecutableWarning);
                Assert(!ExtensionPlanner.Build(FakeScan("a.exe"), Change(".exe", ".exe")).ExecutableWarning, "exe stays exe");
            });
            Run("Large plan (50,000 files) is fast", () =>
            {
                var names = Enumerable.Range(0, 50000).Select(i => "file" + i + (i % 2 == 0 ? ".jpeg" : ".png")).ToArray();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var p = ExtensionPlanner.Build(FakeScan(names), Change(".jpeg", ".jpg"));
                Eq(25000, p.OkCount); Assert(sw.ElapsedMilliseconds < 5000, "took " + sw.ElapsedMilliseconds + " ms");
            });
        }

        private static void ExecutableTests()
        {
            Run("Executable extensions are detected, in any case", () =>
            {
                foreach (var e in new[] { ".exe", ".BAT", ".cmd", ".ps1", ".vbs", ".js", ".scr", ".msi", ".lnk", ".com", ".hta", ".jar", ".reg", ".dll" })
                    Assert(Ext.IsExecutable(e), e);
            });
            Run("Ordinary extensions are not flagged", () =>
            {
                foreach (var e in new[] { ".jpg", ".txt", ".docx", ".tar.gz", ".json", ".png", ".mp3", "" }) Assert(!Ext.IsExecutable(e), e);
            });
            Run("Double extensions: the last part decides", () => Assert(Ext.IsExecutable(".tar.exe") && !Ext.IsExecutable(".exe.txt")));
        }

        // ───────────────────────── scanning ─────────────────────────

        private static ScanResult ScanOf(string dir, bool sub = false, bool hidden = false) => FolderScanner.Scan(new[] { dir }, null, sub, hidden, CancellationToken.None);

        private static void ScannerTests()
        {
            Run("Scan: one folder, sub-folders only when asked", () =>
            {
                var dir = MakeFiles("a.jpeg", "b.txt", @"sub\c.jpeg", @"sub\deep\d.jpeg");
                Eq(2, ScanOf(dir).Files.Count);
                var deep = ScanOf(dir, true);
                Eq(4, deep.Files.Count);
                Assert(deep.Files.Any(f => f.Name == "d.jpeg" && f.RelDir == @"sub\deep"));
                Assert(deep.Files.Any(f => f.Name == "a.jpeg" && f.RelDir == ""));
                Assert(deep.NamesByDir[dir].Contains("sub"), "sub-folder names count for conflicts");
            });
            Run("Scan: hidden and system files are skipped by default, included on request", () =>
            {
                var dir = MakeFiles("a.jpeg", "h.jpeg", "s.jpeg");
                File.SetAttributes(Path.Combine(dir, "h.jpeg"), FileAttributes.Hidden);
                File.SetAttributes(Path.Combine(dir, "s.jpeg"), FileAttributes.System);
                var r = ScanOf(dir);
                Eq(1, r.Files.Count); Eq(2, r.HiddenSkipped); Assert(r.NamesByDir[dir].Contains("h.jpeg"), "hidden names still count for conflicts");
                var all = ScanOf(dir, false, true);
                Eq(3, all.Files.Count); Eq(0, all.HiddenSkipped);
                foreach (var n in new[] { "h.jpeg", "s.jpeg" }) File.SetAttributes(Path.Combine(dir, n), FileAttributes.Normal);
            });
            Run("Scan: a hidden file is never renamed by default, and still blocks a clashing name", () =>
            {
                var dir = MakeFiles("a.jpeg", "a.jpg");
                File.SetAttributes(Path.Combine(dir, "a.jpg"), FileAttributes.Hidden);
                var p = ExtensionPlanner.Build(ScanOf(dir), Change(".jpeg", ".jpg"));
                Eq(RowStatus.Conflict, p.Rows.Single().Status);
                File.SetAttributes(Path.Combine(dir, "a.jpg"), FileAttributes.Normal);
            });
            Run("Scan: hidden folders are not entered by default", () =>
            {
                var dir = MakeFiles("a.jpeg", @"hid\x.jpeg");
                File.SetAttributes(Path.Combine(dir, "hid"), FileAttributes.Hidden | FileAttributes.Directory);
                Eq(1, ScanOf(dir, true).Files.Count);
                Eq(2, ScanOf(dir, true, true).Files.Count);
                File.SetAttributes(Path.Combine(dir, "hid"), FileAttributes.Directory);
            });
            Run("Scan: read-only flag is reported", () =>
            {
                var dir = MakeFiles("a.jpeg", "b.jpeg");
                File.SetAttributes(Path.Combine(dir, "a.jpeg"), FileAttributes.ReadOnly);
                var r = ScanOf(dir);
                Assert(r.Files.Single(f => f.Name == "a.jpeg").ReadOnly && !r.Files.Single(f => f.Name == "b.jpeg").ReadOnly);
                File.SetAttributes(Path.Combine(dir, "a.jpeg"), FileAttributes.Normal);
            });
            Run("Scan: dropped files only, with the rest of their folder counted for conflicts", () =>
            {
                var dir = MakeFiles("a.jpeg", "a.jpg", "b.jpeg");
                var r = FolderScanner.Scan(null, new[] { Path.Combine(dir, "a.jpeg") }, false, false, CancellationToken.None);
                Eq(1, r.Files.Count); Assert(r.NamesByDir[dir].Contains("a.jpg"));
                Eq(RowStatus.Conflict, ExtensionPlanner.Build(r, Change(".jpeg", ".jpg")).Rows[0].Status);
            });
            Run("Scan: the same file given twice is listed once", () =>
            {
                var dir = MakeFiles("a.jpeg");
                Eq(1, FolderScanner.Scan(new[] { dir }, new[] { Path.Combine(dir, "a.jpeg") }, false, false, CancellationToken.None).Files.Count);
            });
            Run("Scan: cancel stops it", () =>
            {
                var dir = MakeFiles("a.jpeg", "b.jpeg");
                var cts = new CancellationTokenSource(); cts.Cancel();
                try { FolderScanner.Scan(new[] { dir }, null, true, false, cts.Token); throw new Exception("no cancel"); }
                catch (OperationCanceledException) { }
            });
            Run("Scan: exactly 50,000 files is accepted, one more is flagged (not silently cut)", () =>
            {
                var dir = NewFolder();
                for (var i = 0; i < FolderScanner.MaxFiles; i++) File.WriteAllBytes(Path.Combine(dir, "f" + i + ".jpeg"), new byte[0]);
                var ok = ScanOf(dir);
                Assert(!ok.TooMany); Eq(FolderScanner.MaxFiles, ok.Files.Count);
                File.WriteAllBytes(Path.Combine(dir, "one-more.jpeg"), new byte[0]);
                var r = ScanOf(dir);
                Assert(r.TooMany);
                Assert(!ExtensionPlanner.Build(r, Change(".jpeg", ".jpg")).CanApply);
            });
            Run("Folder guard refuses Windows, Program Files and drive roots", () =>
            {
                Assert(FolderGuard.WhyProtected(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) != null);
                Assert(FolderGuard.WhyProtected(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "x")) != null);
                Assert(FolderGuard.WhyProtected(Path.GetPathRoot(_root)) != null);
                Assert(FolderGuard.WhyProtected(_root) == null);
            });
            Run("Sample data builds a plan with a conflict, an in-use file and a read-only file", () =>
            {
                var s = Samples.Scan();
                var p = ExtensionPlanner.Build(s, Samples.Options("1"), new Dictionary<string, string> { { Samples.InUsePath, "open in another program" } });
                Assert(p.Rows.Any(r => r.Status == RowStatus.Conflict) && p.Rows.Any(r => r.Status == RowStatus.InUse) && p.CanApply);
                Assert(p.Rows.Any(r => r.Source.ReadOnly && r.Status == RowStatus.Ok));
                Assert(ExtensionPlanner.Build(s, Samples.Options("exe")).ExecutableWarning);
            });
        }

        // ───────────────────────── apply and undo on real files ─────────────────────────

        private static BatchResult ApplyPlan(string dir, ChangeOptions o, bool subfolders = false)
        {
            var plan = ExtensionPlanner.Build(ScanOf(dir, subfolders), o);
            return Renamer.Execute(plan.Ops());
        }

        private static BatchResult Undo(BatchResult r) => Renamer.Execute(r.Completed.Select(o => o.Reverse()));

        private static void EngineTests()
        {
            Run("Apply: renames the right files and keeps content", () =>
            {
                var dir = MakeFiles("a.jpeg", "b.JPEG", "c.txt");
                var r = ApplyPlan(dir, Change(".jpeg", ".jpg"));
                Eq(2, r.Completed.Count); Eq(0, r.Failed.Count);
                Eq("a.jpg|b.jpg|c.txt", Joined(dir));
                Eq("content of a.jpeg", File.ReadAllText(Path.Combine(dir, "a.jpg")));
                Eq("content of b.JPEG", File.ReadAllText(Path.Combine(dir, "b.jpg")));
            });
            Run("Apply with sub-folders, then undo restores every name and content", () =>
            {
                var dir = MakeFiles("a.jpeg", @"s\b.jpeg", @"s\t\c.jpeg", "keep.txt");
                var before = Joined(dir);
                var r = ApplyPlan(dir, Change(".jpeg", ".jpg"), true);
                Eq(3, r.Completed.Count);
                Eq("a.jpg|keep.txt|s|s\\b.jpg|s\\t|s\\t\\c.jpg", Joined(dir));
                var u = Undo(r);
                Eq(3, u.Completed.Count); Eq(0, u.Failed.Count);
                Eq(before, Joined(dir));
                Eq("content of s\\t\\c.jpeg", File.ReadAllText(Path.Combine(dir, "s", "t", "c.jpeg")));
            });
            Run("Apply: case-only change (JPG to jpg) works and undo restores the case", () =>
            {
                var dir = MakeFiles("a.JPG", "B.Jpg");
                var r = ApplyPlan(dir, new ChangeOptions { Mode = ChangeMode.Lowercase });
                Eq(2, r.Completed.Count);
                Eq("B.jpg|a.jpg", Joined(dir));
                Undo(r);
                Eq("B.Jpg|a.JPG", Joined(dir));
                Assert(!Directory.GetFiles(dir, "~wuh*").Any(), "no temp files left");
            });
            Run("Apply: remove the extension, undo adds it back", () =>
            {
                var dir = MakeFiles("a.bak", "b.bak");
                var r = ApplyPlan(dir, new ChangeOptions { Mode = ChangeMode.Remove, CurrentExtensions = ".bak" });
                Eq("a|b", Joined(dir));
                Undo(r);
                Eq("a.bak|b.bak", Joined(dir));
            });
            Run("Apply: files with no extension get one, undo removes it again", () =>
            {
                var dir = MakeFiles("README", "notes", "a.txt");
                var r = ApplyPlan(dir, new ChangeOptions { Mode = ChangeMode.Change, OnlyNoExtension = true, NewExtension = ".txt" });
                Eq(2, r.Completed.Count);
                Assert(File.Exists(Path.Combine(dir, "README.txt")) && File.Exists(Path.Combine(dir, "notes.txt")) && File.Exists(Path.Combine(dir, "a.txt")));
                Undo(r);
                Eq("README|a.txt|notes", Joined(dir));
            });
            Run("Apply: .tar.gz handled as one extension on real files", () =>
            {
                var dir = MakeFiles("x.tar.gz", "y.gz");
                ApplyPlan(dir, Change(".tar.gz", ".tgz"));
                Eq("x.tgz|y.gz", Joined(dir));
            });
            Run("Apply: conflicts in the plan are skipped and nothing is overwritten", () =>
            {
                var dir = MakeFiles("a.jpeg", "a.jpg", "b.jpeg");
                var r = ApplyPlan(dir, Change(".jpeg", ".jpg"));
                Eq(1, r.Completed.Count);
                Eq("a.jpeg|a.jpg|b.jpg", Joined(dir));
                Eq("content of a.jpg", File.ReadAllText(Path.Combine(dir, "a.jpg")));
                Eq("content of a.jpeg", File.ReadAllText(Path.Combine(dir, "a.jpeg")));
            });
            Run("Engine refuses to overwrite a file that appeared after the preview", () =>
            {
                var dir = MakeFiles("a.jpeg");
                var ops = ExtensionPlanner.Build(ScanOf(dir), Change(".jpeg", ".jpg")).Ops();
                File.WriteAllText(Path.Combine(dir, "a.jpg"), "someone else's file");
                var r = Renamer.Execute(ops);
                Eq(0, r.Completed.Count); Eq(1, r.Failed.Count); Assert(r.Failed[0].Value.Contains("already exists"));
                Eq("someone else's file", File.ReadAllText(Path.Combine(dir, "a.jpg")));
                Eq("content of a.jpeg", File.ReadAllText(Path.Combine(dir, "a.jpeg")));
            });
            Run("Engine refuses to overwrite a folder with the new name", () =>
            {
                var dir = MakeFiles("a.jpeg", @"a.jpg\inner.txt");
                var r = Renamer.Execute(new[] { new RenameOp(dir, "a.jpeg", "a.jpg") });
                Eq(1, r.Failed.Count); Assert(File.Exists(Path.Combine(dir, "a.jpeg")));
            });
            Run("Engine: a file that disappeared is reported, the rest still go ahead", () =>
            {
                var dir = MakeFiles("a.jpeg", "b.jpeg");
                var ops = new[] { new RenameOp(dir, "a.jpeg", "a.jpg"), new RenameOp(dir, "b.jpeg", "b.jpg") };
                File.Delete(Path.Combine(dir, "a.jpeg"));
                var r = Renamer.Execute(ops);
                Eq(1, r.Completed.Count); Eq(1, r.Failed.Count); Assert(r.Failed[0].Value.Contains("no longer"));
                Assert(File.Exists(Path.Combine(dir, "b.jpg")));
            });
            Run("Engine: a locked file fails, others are changed, the locked one is untouched", () =>
            {
                var dir = MakeFiles("a.jpeg", "b.jpeg", "c.jpeg");
                using (new FileStream(Path.Combine(dir, "b.jpeg"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var r = ApplyPlan(dir, Change(".jpeg", ".jpg"));
                    Eq(2, r.Completed.Count); Eq(1, r.Failed.Count); Eq("b.jpeg", r.Failed[0].Key.OldName);
                    Assert(r.Failed[0].Value.Contains("open in another program"));
                    Eq("a.jpg|b.jpeg|c.jpg", Joined(dir));
                }
            });
            Run("Engine: invalid names and path characters are refused", () =>
            {
                var dir = MakeFiles("a.jpeg");
                var r = Renamer.Execute(new[] { new RenameOp(dir, "a.jpeg", @"..\evil.jpg"), new RenameOp(dir, "a.jpeg", "") });
                Eq(0, r.Completed.Count); Eq(2, r.Failed.Count); Eq("a.jpeg", Names(dir).Single());
            });
            Run("Engine: the date modified is kept", () =>
            {
                var dir = MakeFiles("a.jpeg");
                var t = new DateTime(2020, 5, 17, 10, 0, 0);
                File.SetLastWriteTime(Path.Combine(dir, "a.jpeg"), t);
                ApplyPlan(dir, Change(".jpeg", ".jpg"));
                Eq(t, File.GetLastWriteTime(Path.Combine(dir, "a.jpg")));
            });
            Run("Engine: read-only files can be renamed and stay read-only", () =>
            {
                var dir = MakeFiles("a.jpeg");
                File.SetAttributes(Path.Combine(dir, "a.jpeg"), FileAttributes.ReadOnly);
                var r = ApplyPlan(dir, Change(".jpeg", ".jpg"));
                Eq(1, r.Completed.Count);
                Assert((File.GetAttributes(Path.Combine(dir, "a.jpg")) & FileAttributes.ReadOnly) != 0);
                File.SetAttributes(Path.Combine(dir, "a.jpg"), FileAttributes.Normal);
            });
            Run("Undo refuses to overwrite if the old name is taken again", () =>
            {
                var dir = MakeFiles("a.jpeg");
                var r = ApplyPlan(dir, Change(".jpeg", ".jpg"));
                File.WriteAllText(Path.Combine(dir, "a.jpeg"), "new file");
                var u = Undo(r);
                Eq(0, u.Completed.Count); Eq(1, u.Failed.Count);
                Eq("new file", File.ReadAllText(Path.Combine(dir, "a.jpeg"))); Assert(File.Exists(Path.Combine(dir, "a.jpg")));
            });
            Run("Two batches can be undone in reverse order", () =>
            {
                var dir = MakeFiles("a.jpeg");
                var b1 = ApplyPlan(dir, Change(".jpeg", ".jpg"));
                var b2 = ApplyPlan(dir, Change(".jpg", ".png"));
                Eq("a.png", Names(dir).Single());
                Undo(b2); Eq("a.jpg", Names(dir).Single());
                Undo(b1); Eq("a.jpeg", Names(dir).Single());
            });
            Run("Apply 2,000 files in sub-folders and undo them all", () =>
            {
                var dir = NewFolder();
                for (var d = 0; d < 20; d++)
                {
                    Directory.CreateDirectory(Path.Combine(dir, "d" + d));
                    for (var i = 0; i < 100; i++) File.WriteAllText(Path.Combine(dir, "d" + d, "f" + i + (i % 3 == 0 ? ".JPEG" : ".txt")), "x" + d + "_" + i);
                }
                var before = Joined(dir);
                var r = ApplyPlan(dir, Change("jpeg", "jpg"), true);
                Eq(20 * 34, r.Completed.Count);
                Eq(20 * 34, Directory.GetFiles(dir, "*.jpg", SearchOption.AllDirectories).Length);
                Undo(r);
                Eq(before, Joined(dir));
            });
        }

        private static void UndoLogTests()
        {
            Run("Undo log CSV lists every change and is safe for Excel", () =>
            {
                var ops = new[] { new RenameOp(@"C:\x", "=cmd.jpeg", "=cmd.jpg"), new RenameOp(@"C:\x", "say \"hi\".jpeg", "say \"hi\".jpg") };
                var csv = UndoLog.ToCsv(new[] { new UndoRecord(new DateTime(2026, 12, 21, 9, 30, 0), ops) });
                var lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                Eq(3, lines.Length); Eq("Batch,Time,Folder,Old name,New name", lines[0]);
                Assert(lines[1].Contains("\"'=cmd.jpeg\"") && lines[1].Contains("\"'=cmd.jpg\""), lines[1]);
                Assert(lines[2].Contains("\"say \"\"hi\"\".jpeg\""), lines[2]);
                Assert(lines[1].StartsWith("1,2026-12-21 09:30:00,"));
            });
            Run("Undo log numbers the batches", () =>
            {
                var a = new UndoRecord(DateTime.Now, new[] { new RenameOp(@"C:\x", "a.x", "a.y") });
                var b = new UndoRecord(DateTime.Now, new[] { new RenameOp(@"C:\x", "b.x", "b.y") });
                var lines = UndoLog.ToCsv(new[] { a, b }).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                Assert(lines[1].StartsWith("1,") && lines[2].StartsWith("2,"));
            });
        }

        // ───────────────────────── live checks (--live) ─────────────────────────

        private static void LiveTests()
        {
            Console.WriteLine("Live checks (real files and the real Windows sharing rules):");
            Run("LIVE: in-use detection flags a file open without sharing, not one opened with sharing", () =>
            {
                var dir = MakeFiles("locked.jpeg", "shared.jpeg", "free.jpeg");
                using (new FileStream(Path.Combine(dir, "locked.jpeg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                using (new FileStream(Path.Combine(dir, "shared.jpeg"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var blocked = LockChecker.Check(Directory.GetFiles(dir), CancellationToken.None);
                    Eq(1, blocked.Count);
                    Assert(blocked.ContainsKey(Path.Combine(dir, "locked.jpeg")));
                    Assert(blocked.Values.Single().Contains("another program"));
                }
            });
            Run("LIVE: a file opened with FileShare.Read blocks renaming, and the checker agrees", () =>
            {
                var dir = MakeFiles("a.jpeg");
                using (new FileStream(Path.Combine(dir, "a.jpeg"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert(LockChecker.WhyBlocked(Path.Combine(dir, "a.jpeg")) != null);
                    Eq(1, ApplyPlan(dir, Change(".jpeg", ".jpg")).Failed.Count);
                }
                Assert(LockChecker.WhyBlocked(Path.Combine(dir, "a.jpeg")) == null);
            });
            Run("LIVE: a read-only file is not reported as in use (rename works)", () =>
            {
                var dir = MakeFiles("a.jpeg");
                File.SetAttributes(Path.Combine(dir, "a.jpeg"), FileAttributes.ReadOnly);
                var why = LockChecker.WhyBlocked(Path.Combine(dir, "a.jpeg"));
                File.SetAttributes(Path.Combine(dir, "a.jpeg"), FileAttributes.Normal);
                Assert(why == null, why);
            });
            Run("LIVE: a file removed after the scan is reported by the checker", () =>
            {
                var dir = MakeFiles("a.jpeg"); var p = Path.Combine(dir, "a.jpeg"); File.Delete(p);
                Assert(LockChecker.WhyBlocked(p).Contains("no longer"));
            });
            Run("LIVE: cancelling a lock check stops it", () =>
            {
                var cts = new CancellationTokenSource(); cts.Cancel();
                try { LockChecker.Check(new[] { @"C:\nope" }, cts.Token); throw new Exception("no cancel"); } catch (OperationCanceledException) { }
            });
            Run("LIVE: a folder junction pointing back up is not followed (no endless scan)", () =>
            {
                var dir = MakeFiles("a.jpeg");
                var junction = Path.Combine(dir, "loop");
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + junction + "\" \"" + dir + "\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
                using (var pr = System.Diagnostics.Process.Start(psi)) pr.WaitForExit();
                if (!Directory.Exists(junction)) { Console.WriteLine("       (junction could not be created, skipped)"); return; }
                try { Eq(1, ScanOf(dir, true).Files.Count); }
                finally { Directory.Delete(junction); }
            });
        }
    }
}
