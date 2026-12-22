using System;
using FileExtensionChanger.UI;
using WUH.Shared;

namespace FileExtensionChanger
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("File Extension Changer", () => new MainForm(args));
    }
}
