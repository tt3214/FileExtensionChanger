using System;
using System.Collections.Generic;

namespace FileExtensionChanger.Core
{
    /// <summary>
    /// Made-up files and options used when the environment variable WUH_SAMPLE is set (for website screenshots,
    /// so no real file names from the PC are shown). Never touches the disk.
    /// </summary>
    public static class Samples
    {
        public const string FolderName = "Camera uploads";
        public const string FolderPath = @"C:\Sample\Camera uploads";

        public static ScanResult Scan()
        {
            var s = new ScanResult();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string rel, string name, bool ro = false)
            {
                var dir = rel.Length == 0 ? FolderPath : FolderPath + "\\" + rel;
                s.Files.Add(new ScanFile { Dir = dir, Name = name, RelDir = rel, ReadOnly = ro });
                if (!s.NamesByDir.TryGetValue(dir, out var set)) s.NamesByDir[dir] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(name);
            }
            Add("", "beach sunset.jpeg"); Add("", "harbour at night.JPEG"); Add("", "market stalls.jpeg"); Add("", "old town.jpeg"); Add("", "old town.jpg");
            Add("", "hotel view.jpeg", true); Add("", "dinner.jpeg"); Add("", "trip notes.txt"); Add("", "route.txt"); Add("", "README");
            Add("Day 2", "castle.jpeg"); Add("Day 2", "castle tour.jpeg"); Add("Day 2", "castle tour.JPG"); Add("Day 2", "ticket.pdf");
            s.HiddenSkipped = 1; s.FoldersScanned = 2;
            return s;
        }

        /// <summary>Full path of the one sample file shown as "in use".</summary>
        public static readonly string InUsePath = FolderPath + @"\dinner.jpeg";

        public static ChangeOptions Options(string kind)
        {
            if (string.Equals(kind, "exe", StringComparison.OrdinalIgnoreCase))
                return new ChangeOptions { Mode = ChangeMode.Change, CurrentExtensions = ".txt", NewExtension = ".bat" };
            return new ChangeOptions { Mode = ChangeMode.Change, CurrentExtensions = ".jpeg", NewExtension = ".jpg" };
        }
    }
}
