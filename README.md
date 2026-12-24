# File Extension Changer

Changes file extensions for many files at once (for example `.jpeg` to `.jpg`), with a live preview of every new name before anything changes.
Part of Windows Utility Hub. One small `.exe`, no administrator rights.

## What it does
Choose a folder (optionally with subfolders) or drag a folder or some files onto the window. Pick what to do:
- **Change the extension**: type the current extension(s) (`.jpeg; .jpe`) and the new one (`.jpg`). Tick *Files with no extension* to give extension-less files one.
- **Remove the extension**, **make it lowercase**, **make it UPPERCASE**. For the case modes an empty box means every file.

Matching ignores upper and lower case. `.tar.gz` (and the other tar plus compression pairs: `.tar.bz2`, `.tar.xz`, `.tar.zst`, `.tar.z`, `.tar.lz`...) is ONE extension, so type `.tar.gz` to match it; `.gz` alone matches only plain `.gz` files. A name like `.gitignore` has no extension.

The list shows Current name, New name and a status: **OK** (also "read-only file", which can still be renamed), **Unchanged**, **Name conflict**, **Invalid name**, **In use**.

## Safety
- **Renaming does not convert a file.** This is stated in the window and in the confirmation. A second, stronger warning appears when the new extension is one Windows runs (`.exe .bat .cmd .ps1 .vbs .js .scr .msi .lnk` and more).
- Existing files and folders are never overwritten. A name that already exists (any letter case, including hidden files and sub-folder names), two files that would get the same name, reserved names (CON, NUL, COM1...), characters Windows does not allow, names ending in a dot or space, and names or paths that are too long are marked and **skipped**; the rest still go ahead.
- Files open in another program are found before applying (the app asks Windows for the right to rename each file, without reading it) and are skipped.
- Hidden and system files, and hidden folders, are skipped unless you tick *Include hidden and system files*. They still count when checking for name clashes. Folder shortcuts (junctions, symbolic links) are not followed.
- Confirmation before applying. **Undo last batch** puts the old names back (kept in memory only). **Save undo log** writes a CSV (batch, time, folder, old name, new name) you can keep.
- If a rename fails while applying (a program opened the file in the meantime), that file keeps its old name, the others are changed, and the failures are listed. Undo covers everything that was changed.
- Up to 50,000 files. Reading the folders happens in the background and has a Cancel button. More than 50,000 files are refused rather than cut short.
- Only file names change; contents, dates and folders do not. Nothing is deleted, moved or uploaded. Windows, Program Files and drive roots are refused.

## Command line
`FileExtensionChanger.exe "C:\folder" [--subfolders] [--from=.jpeg] [--to=.jpg]` opens the window pre-filled. It never changes anything without the confirmation.
`WUH_SAMPLE=1` (or `exe`) shows made-up files, for website screenshots.

## Layout
`source/Core` holds all logic (extension rules, scanner, planner, rename engine, in-use check, undo log) with no UI. `source/UI/MainForm.cs` is the window.

## Build and test
```powershell
cd source; dotnet build -c Release       # bin\Release\net48\FileExtensionChanger.exe
cd ..\tests; dotnet run -c Release       # unit tests; they create and delete their own temp folders
cd ..\tests; dotnet run -c Release -- --live   # plus real in-use / junction checks
```

## Download and verify
- Download `FileExtensionChanger.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/FileExtensionChanger/releases/latest).
- Check the file before running it: `(Get-FileHash .\FileExtensionChanger.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/file-extension-changer

## Licence
[MIT](LICENSE).
