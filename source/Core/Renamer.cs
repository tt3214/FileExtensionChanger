using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FileExtensionChanger.Core
{
    public sealed class RenameOp
    {
        public readonly string Dir;
        public readonly string OldName;
        public readonly string NewName;
        public RenameOp(string dir, string oldName, string newName) { Dir = dir; OldName = oldName; NewName = newName; }
        public RenameOp Reverse() => new RenameOp(Dir, NewName, OldName);
    }

    public sealed class BatchResult
    {
        public List<RenameOp> Completed = new List<RenameOp>();
        /// <summary>Operations that could not be done, each with a plain-English reason. Those files keep their old names.</summary>
        public List<KeyValuePair<RenameOp, string>> Failed = new List<KeyValuePair<RenameOp, string>>();
        public bool Cancelled;
    }

    /// <summary>One batch that was applied, kept in memory so it can be undone.</summary>
    public sealed class UndoRecord
    {
        public readonly DateTime Time;
        public readonly List<RenameOp> Ops;
        public UndoRecord(DateTime time, IEnumerable<RenameOp> ops) { Time = time; Ops = ops.ToList(); }
    }

    /// <summary>
    /// Renames files one by one. Never overwrites an existing file or folder, never deletes, never moves a file out of its folder.
    /// A file that cannot be renamed is reported and left as it was; the others still go ahead.
    /// </summary>
    public static class Renamer
    {
        public static BatchResult Execute(IEnumerable<RenameOp> requested, Action<int> progress = null)
        {
            var result = new BatchResult();
            var done = 0;
            foreach (var op in requested)
            {
                var reason = Rename(op);
                if (reason == null) result.Completed.Add(op);
                else result.Failed.Add(new KeyValuePair<RenameOp, string>(op, reason));
                if (progress != null && ++done % 250 == 0) progress(done);
            }
            return result;
        }

        /// <summary>Returns null on success, or a plain-English reason.</summary>
        private static string Rename(RenameOp op)
        {
            if (op.NewName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || op.OldName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || op.NewName.Length == 0)
                return "not a valid file name";
            var from = Path.Combine(op.Dir, op.OldName);
            var to = Path.Combine(op.Dir, op.NewName);
            try
            {
                if (!File.Exists(from)) return "the file is no longer there";
                var caseOnly = string.Equals(op.OldName, op.NewName, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly)
                {
                    if (File.Exists(to) || Directory.Exists(to)) return "a file or folder with the new name already exists";
                    File.Move(from, to);
                    return null;
                }
                // Same name apart from letter case (photo.JPG to photo.jpg): go through a temporary name.
                var temp = Path.Combine(op.Dir, "~wuh" + Guid.NewGuid().ToString("N").Substring(0, 10) + ".tmp");
                File.Move(from, temp);
                try { File.Move(temp, to); }
                catch
                {
                    try { File.Move(temp, from); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return "the file is now called " + Path.GetFileName(temp); }
                    throw;
                }
                return null;
            }
            catch (UnauthorizedAccessException) { return "Windows did not allow it (the file or folder is protected)"; }
            catch (PathTooLongException) { return "the path would be too long"; }
            catch (IOException) { return "it may be open in another program"; }
            catch (System.Security.SecurityException) { return "Windows did not allow it"; }
            catch (NotSupportedException) { return "not a valid file name"; }
        }
    }

    public static class UndoLog
    {
        /// <summary>CSV the user can keep: one line per renamed file, so any batch can be reversed by hand. Values that Excel could read as formulas get a leading apostrophe.</summary>
        public static string ToCsv(IEnumerable<UndoRecord> batches)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Batch,Time,Folder,Old name,New name");
            var n = 0;
            foreach (var b in batches)
            {
                n++;
                foreach (var op in b.Ops)
                    sb.AppendLine(string.Join(",", new[] { n.ToString(), b.Time.ToString("yyyy-MM-dd HH:mm:ss"), Cell(op.Dir), Cell(op.OldName), Cell(op.NewName) }));
            }
            return sb.ToString();
        }

        public static string Cell(string value)
        {
            if (value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
