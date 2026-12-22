using System;
using System.IO;
using System.Linq;

namespace FileExtensionChanger.Core
{
    /// <summary>Refuses folders where changing file names could break Windows or installed programs.</summary>
    public static class FolderGuard
    {
        /// <summary>Returns a plain-English reason when the folder should not be used, or null when it is fine.</summary>
        public static string WhyProtected(string folder)
        {
            string full;
            try { full = Path.GetFullPath(folder).TrimEnd('\\'); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return "That is not a valid folder."; }

            var root = (Path.GetPathRoot(Path.GetFullPath(folder)) ?? "").TrimEnd('\\');
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return "This is the top of a drive. Choose a folder inside it.";

            var protectedRoots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            };
            foreach (var p in protectedRoots.Where(p => !string.IsNullOrEmpty(p)).Select(p => p.TrimEnd('\\')))
                if (string.Equals(full, p, StringComparison.OrdinalIgnoreCase) || full.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))
                    return "This folder belongs to Windows or to installed programs. Changing file names here can stop them working. Choose a folder with your own files.";
            return null;
        }
    }
}
