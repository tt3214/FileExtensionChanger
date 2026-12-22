using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FileExtensionChanger.Core
{
    public enum ChangeMode { Change, Remove, Lowercase, Uppercase }

    public enum RowStatus { Ok, Unchanged, Conflict, Invalid, InUse }

    public sealed class ChangeOptions
    {
        public ChangeMode Mode;
        /// <summary>Extensions to look for, such as ".jpeg; .jpe". Empty means every file (only allowed for the lowercase and uppercase modes).</summary>
        public string CurrentExtensions = "";
        /// <summary>Only files that have no extension.</summary>
        public bool OnlyNoExtension;
        /// <summary>For <see cref="ChangeMode.Change"/>: the extension to give the files.</summary>
        public string NewExtension = "";
    }

    public sealed class PlanRow
    {
        public ScanFile Source;
        public string Dir => Source.Dir;
        public string RelDir => Source.RelDir;
        public string OldName => Source.Name;
        public string NewName;
        public RowStatus Status;
        public string Detail = "";
        public bool Blocked => Status == RowStatus.Conflict || Status == RowStatus.Invalid || Status == RowStatus.InUse;

        /// <summary>Short plain-English status for the list.</summary>
        public string Note
        {
            get
            {
                switch (Status)
                {
                    case RowStatus.Ok: return Source.ReadOnly ? "OK (read-only file)" : "OK";
                    case RowStatus.Unchanged: return "Unchanged";
                    case RowStatus.Conflict: return "Name conflict: " + Detail;
                    case RowStatus.Invalid: return "Invalid name: " + Detail;
                    default: return "In use: " + Detail;
                }
            }
        }
    }

    public sealed class ChangePlan
    {
        public List<PlanRow> Rows = new List<PlanRow>();
        /// <summary>Set when the options cannot be used (bad extension, missing field). No rows are made then.</summary>
        public string RulesError;
        public string TooManyError;
        public int NotMatched;
        public int OkCount => Rows.Count(r => r.Status == RowStatus.Ok);
        public int UnchangedCount => Rows.Count(r => r.Status == RowStatus.Unchanged);
        public int ProblemCount => Rows.Count(r => r.Blocked);
        public bool CanApply => RulesError == null && TooManyError == null && OkCount > 0;
        /// <summary>True when the new extension is one Windows runs as a program or script (and some file did not already have it).</summary>
        public bool ExecutableWarning;
        public string NewExtension = "";

        public List<RenameOp> Ops() => Rows.Where(r => r.Status == RowStatus.Ok).Select(r => new RenameOp(r.Dir, r.OldName, r.NewName)).ToList();
    }

    public static class ExtensionPlanner
    {
        /// <param name="blocked">Full path to reason, for files known to be in use or protected. May be null.</param>
        public static ChangePlan Build(ScanResult scan, ChangeOptions o, IDictionary<string, string> blocked = null)
        {
            var plan = new ChangePlan();
            if (scan.TooMany)
            {
                plan.TooManyError = "More than " + FolderScanner.MaxFiles.ToString("N0") + " files were found. Choose a smaller folder, or turn off Include subfolders.";
                return plan;
            }

            List<string> from;
            if (!Ext.TryParseList(o.CurrentExtensions, out from, out var err)) { plan.RulesError = "Current extension: " + err; return plan; }
            if (o.OnlyNoExtension) from = new List<string>();
            string newExt = "";
            if (o.Mode == ChangeMode.Change)
            {
                if (!Ext.TryNormalize(o.NewExtension, out newExt, out err)) { plan.RulesError = "New extension: " + err; return plan; }
                if (newExt.Length == 0) { plan.RulesError = "Type the new extension, for example .jpg. To take the extension off instead, choose Remove the extension."; return plan; }
            }
            if (o.OnlyNoExtension && (o.Mode == ChangeMode.Remove || o.Mode == ChangeMode.Lowercase || o.Mode == ChangeMode.Uppercase))
            {
                plan.RulesError = "Files without an extension have nothing to " + (o.Mode == ChangeMode.Remove ? "remove" : "change the case of") + ". Untick Files with no extension.";
                return plan;
            }
            if (!o.OnlyNoExtension && from.Count == 0 && (o.Mode == ChangeMode.Change || o.Mode == ChangeMode.Remove))
            {
                plan.RulesError = "Type the current extension to look for, for example .jpeg, or tick Files with no extension.";
                return plan;
            }
            plan.NewExtension = newExt;

            foreach (var file in scan.Files)
            {
                Ext.Split(file.Name, out var stem, out var ext);
                var matches = o.OnlyNoExtension ? ext.Length == 0 : from.Count == 0 || (ext.Length > 0 && from.Contains(ext.ToLowerInvariant()));
                if (!matches) { plan.NotMatched++; continue; }

                string newName;
                switch (o.Mode)
                {
                    case ChangeMode.Change: newName = stem + newExt; break;
                    case ChangeMode.Remove: newName = stem; break;
                    case ChangeMode.Lowercase: newName = stem + ext.ToLowerInvariant(); break;
                    default: newName = stem + ext.ToUpperInvariant(); break;
                }
                var row = new PlanRow { Source = file, NewName = newName };
                if (string.Equals(newName, file.Name, StringComparison.Ordinal)) row.Status = RowStatus.Unchanged;
                else
                {
                    var invalid = Ext.WhyInvalid(file.Dir, newName);
                    if (invalid != null) { row.Status = RowStatus.Invalid; row.Detail = invalid; }
                    else row.Status = RowStatus.Ok;
                    if (o.Mode == ChangeMode.Change && Ext.IsExecutable(newExt) && !Ext.IsExecutable(ext)) plan.ExecutableWarning = true;
                }
                plan.Rows.Add(row);
            }

            // Name clashes: with another file already in the folder, and between files of this batch.
            var targets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in plan.Rows.Where(r => r.Status == RowStatus.Ok))
                targets[r.Dir + "\\" + r.NewName] = targets.TryGetValue(r.Dir + "\\" + r.NewName, out var c) ? c + 1 : 1;
            foreach (var r in plan.Rows.Where(r => r.Status == RowStatus.Ok))
            {
                var caseOnly = string.Equals(r.NewName, r.OldName, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && scan.NamesByDir.TryGetValue(r.Dir, out var names) && names.Contains(r.NewName))
                {
                    r.Status = RowStatus.Conflict; r.Detail = "that name already exists";
                }
                else if (targets[r.Dir + "\\" + r.NewName] > 1)
                {
                    r.Status = RowStatus.Conflict; r.Detail = "two files would get this name";
                }
                else if (blocked != null && blocked.TryGetValue(r.Source.FullPath, out var why))
                {
                    r.Status = RowStatus.InUse; r.Detail = why;
                }
            }
            // Problems first, then files that will change, then unchanged ones. Order inside each group is kept.
            plan.Rows = plan.Rows.OrderBy(r => r.Blocked ? 0 : r.Status == RowStatus.Ok ? 1 : 2).ToList();
            return plan;
        }
    }
}
