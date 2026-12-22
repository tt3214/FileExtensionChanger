using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Threading;

namespace FileExtensionChanger.Core
{
    /// <summary>
    /// Finds files that cannot be renamed right now. It opens each file asking only for the right to rename or delete it
    /// (the right a rename needs), without reading or changing it, so it fails exactly when a program has the file open
    /// in a way that blocks renaming. Throws OperationCanceledException when cancelled.
    /// </summary>
    public static class LockChecker
    {
        /// <summary>Returns full path to reason for files that cannot be renamed. Files that are fine are not in the result.</summary>
        public static Dictionary<string, string> Check(IEnumerable<string> paths, CancellationToken ct)
        {
            var blocked = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in paths)
            {
                ct.ThrowIfCancellationRequested();
                var why = WhyBlocked(p);
                if (why != null) blocked[p] = why;
            }
            return blocked;
        }

        public static string WhyBlocked(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileSystemRights.Delete, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None)) { }
                return null;
            }
            catch (FileNotFoundException) { return "the file is no longer there"; }
            catch (DirectoryNotFoundException) { return "the folder is no longer there"; }
            catch (UnauthorizedAccessException) { return "Windows does not allow changing this file"; }
            catch (PathTooLongException) { return "the path is too long"; }
            catch (IOException ex)
            {
                var code = ex.HResult & 0xFFFF;
                return code == 32 || code == 33 ? "open in another program" : "the file cannot be opened";
            }
        }
    }
}
