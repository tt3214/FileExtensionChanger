using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace FileExtensionChanger.Core
{
    public sealed class ScanFile
    {
        public string Dir;
        public string Name;
        /// <summary>Folder shown in the list, relative to the chosen folder ("" for the chosen folder itself).</summary>
        public string RelDir = "";
        public bool ReadOnly;
        public string FullPath => Path.Combine(Dir, Name);
    }

    public sealed class ScanResult
    {
        public List<ScanFile> Files = new List<ScanFile>();
        /// <summary>Every name (files, hidden files, sub-folders) in each folder that holds a file, to spot name clashes.</summary>
        public Dictionary<string, HashSet<string>> NamesByDir = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        public int HiddenSkipped;
        public int FoldersScanned;
        public int FoldersUnreadable;
        /// <summary>More than <see cref="FolderScanner.MaxFiles"/> files were found. The result is incomplete and must not be used.</summary>
        public bool TooMany;
    }

    public static class FolderScanner
    {
        public const int MaxFiles = 50000;

        /// <summary>
        /// Reads folders (optionally with their sub-folders) and individually chosen files. Never changes anything.
        /// Symbolic links and junctions are not followed. Throws OperationCanceledException when cancelled.
        /// </summary>
        public static ScanResult Scan(IEnumerable<string> folders, IEnumerable<string> files, bool subfolders, bool includeHidden,
            CancellationToken ct, Action<int> progress = null)
        {
            var result = new ScanResult();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folderList = folders?.ToList() ?? new List<string>();
            var multiple = folderList.Count > 1;
            var total = 0;

            foreach (var root in folderList)
            {
                var rootFull = Path.GetFullPath(root).TrimEnd('\\');
                var stack = new Stack<string>();
                stack.Push(rootFull);
                while (stack.Count > 0)
                {
                    var dir = stack.Pop();
                    if (!visitedDirs.Add(dir)) continue;
                    ct.ThrowIfCancellationRequested();
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var any = false;
                    var subs = new List<string>();
                    try
                    {
                        foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                        {
                            ct.ThrowIfCancellationRequested();
                            names.Add(entry.Name);
                            var attrs = entry.Attributes;
                            var hidden = (attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                            if (entry is DirectoryInfo)
                            {
                                if (subfolders && (attrs & FileAttributes.ReparsePoint) == 0 && (includeHidden || !hidden)) subs.Add(entry.FullName);
                                continue;
                            }
                            if (hidden && !includeHidden) { result.HiddenSkipped++; continue; }
                            if (++total > MaxFiles) { result.TooMany = true; return result; }
                            if (!seen.Add(entry.FullName)) continue;
                            any = true;
                            result.Files.Add(new ScanFile
                            {
                                Dir = dir, Name = entry.Name, ReadOnly = (attrs & FileAttributes.ReadOnly) != 0,
                                RelDir = RelativeTo(rootFull, dir, multiple),
                            });
                            if (progress != null && total % 500 == 0) progress(total);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                    {
                        result.FoldersUnreadable++;
                        if (dir.Equals(rootFull, StringComparison.OrdinalIgnoreCase) && result.Files.Count == 0) throw;
                        continue;
                    }
                    result.FoldersScanned++;
                    if (any || names.Count > 0) result.NamesByDir[dir] = names;
                    foreach (var s in subs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)) stack.Push(s);
                }
            }

            foreach (var group in (files ?? new string[0]).GroupBy(f => Path.GetDirectoryName(Path.GetFullPath(f)) ?? "", StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var dir = group.Key;
                if (dir.Length == 0) continue;
                if (!result.NamesByDir.TryGetValue(dir, out var names))
                {
                    names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try { foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos()) names.Add(e.Name); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { result.FoldersUnreadable++; continue; }
                    result.NamesByDir[dir] = names;
                    result.FoldersScanned++;
                }
                foreach (var f in group)
                {
                    var info = new FileInfo(f);
                    if (!info.Exists || !seen.Add(info.FullName)) continue;
                    if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 && !includeHidden) { result.HiddenSkipped++; continue; }
                    if (++total > MaxFiles) { result.TooMany = true; return result; }
                    result.Files.Add(new ScanFile { Dir = dir, Name = info.Name, ReadOnly = (info.Attributes & FileAttributes.ReadOnly) != 0, RelDir = dir });
                }
            }
            return result;
        }

        private static string RelativeTo(string root, string dir, bool fullPath)
        {
            if (fullPath) return dir;
            if (dir.Length <= root.Length) return "";
            return dir.Substring(root.Length).TrimStart('\\');
        }
    }
}
