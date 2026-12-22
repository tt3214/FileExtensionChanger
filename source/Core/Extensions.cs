using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FileExtensionChanger.Core
{
    /// <summary>File name rules: splitting a name into stem and extension, validating extensions and names, executable types.</summary>
    public static class Ext
    {
        public const int MaxNameLength = 255;
        public const int MaxPathLength = 259; // MAX_PATH (260) without the terminating null
        public const int MaxExtensionLength = 32;

        private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

        private static readonly string[] CompressionSuffixes = { "gz", "bz2", "xz", "zst", "z", "lz", "lzma", "lz4", "br", "sz" };

        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>Extensions Windows can run or open as a program, script or shortcut (lower case, with the dot).</summary>
        private static readonly HashSet<string> Executable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
            ".scr", ".msi", ".msp", ".mst", ".lnk", ".pif", ".cpl", ".reg", ".jar", ".dll", ".sys", ".inf", ".url",
            ".application", ".gadget", ".appx", ".msix", ".appinstaller", ".ocx", ".msc", ".sh",
        };

        /// <summary>
        /// Splits "photo.JPG" into stem "photo" and extension ".JPG". A name with no extension (or only a leading dot,
        /// like ".gitignore", or a trailing dot) gives an empty extension. ".tar.gz" and the other tar plus compression
        /// pairs count as ONE extension, so "backup.tar.gz" becomes stem "backup" and extension ".tar.gz".
        /// </summary>
        public static void Split(string name, out string stem, out string ext)
        {
            var dot = name.LastIndexOf('.');
            if (dot <= 0 || dot == name.Length - 1) { stem = name; ext = ""; return; }
            var suffix = name.Substring(dot + 1);
            if (CompressionSuffixes.Contains(suffix, StringComparer.OrdinalIgnoreCase))
            {
                var tarDot = name.LastIndexOf('.', dot - 1);
                if (tarDot > 0 && string.Equals(name.Substring(tarDot, dot - tarDot), ".tar", StringComparison.OrdinalIgnoreCase))
                    dot = tarDot;
            }
            stem = name.Substring(0, dot);
            ext = name.Substring(dot);
        }

        /// <summary>
        /// Turns what the user typed ("jpg", ".JPG", " .jpg ") into ".JPG" form. Returns false with a plain-English error
        /// for things that cannot be an extension. Empty input is allowed and gives "".
        /// </summary>
        public static bool TryNormalize(string typed, out string ext, out string error)
        {
            ext = ""; error = null;
            var t = (typed ?? "").Trim();
            if (t.Length == 0) return true;
            if (t.StartsWith(".")) t = t.Substring(1);
            if (t.Length == 0) { error = "An extension needs letters or numbers after the dot, for example .jpg."; return false; }
            if (t.StartsWith(".")) { error = "An extension starts with just one dot, for example .jpg."; return false; }
            if (t.EndsWith(".")) { error = "An extension cannot end with a dot."; return false; }
            if (t.Any(char.IsWhiteSpace)) { error = "An extension cannot contain spaces."; return false; }
            var bad = t.Where(c => Array.IndexOf(InvalidChars, c) >= 0).Distinct().ToArray();
            if (bad.Length > 0) { error = "These characters are not allowed in an extension: " + string.Join(" ", bad.Select(c => c < ' ' ? "(control character)" : c.ToString())); return false; }
            if (t.Length + 1 > MaxExtensionLength) { error = "That extension is too long."; return false; }
            ext = "." + t;
            return true;
        }

        /// <summary>Reads a list such as ".jpeg; .jpe" (separated by ; , or spaces) into lower-case extensions with the dot.</summary>
        public static bool TryParseList(string typed, out List<string> list, out string error)
        {
            list = new List<string>(); error = null;
            foreach (var part in (typed ?? "").Split(new[] { ';', ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryNormalize(part, out var e, out error)) return false;
                var lower = e.ToLowerInvariant();
                if (!list.Contains(lower)) list.Add(lower);
            }
            return true;
        }

        /// <summary>True for extensions Windows runs or treats as a program, script or shortcut. For ".tar.exe" style values the last part counts.</summary>
        public static bool IsExecutable(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return false;
            var last = ext.Substring(ext.LastIndexOf('.'));
            return Executable.Contains(last);
        }

        /// <summary>"CON", "nul.txt" and "COM1.anything" are device names Windows will not let you use.</summary>
        public static bool IsReserved(string name)
        {
            var dot = name.IndexOf('.');
            var stem = (dot < 0 ? name : name.Substring(0, dot)).TrimEnd(' ');
            return Reserved.Contains(stem);
        }

        /// <summary>Returns a plain-English reason when a file name cannot be used in the given folder, or null.</summary>
        public static string WhyInvalid(string dir, string name)
        {
            if (string.IsNullOrEmpty(name) || name == "." || name == "..") return "The new name would be empty";
            var bad = name.Where(c => Array.IndexOf(InvalidChars, c) >= 0).Distinct().ToArray();
            if (bad.Length > 0) return "Not allowed in a file name: " + string.Join(" ", bad.Select(c => c < ' ' ? "(control character)" : c.ToString()));
            if (name.EndsWith(".") || name.EndsWith(" ")) return "The name would end with a dot or a space";
            if (IsReserved(name)) return "Reserved by Windows";
            if (name.Length > MaxNameLength) return "The name would be too long";
            if (Path.Combine(dir, name).Length > MaxPathLength) return "The path would be too long";
            return null;
        }
    }
}
