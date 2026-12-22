# File Extension Changer: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-21 |

## Automated tests
`cd tests; dotnet run -c Release`: 84 passed, 0 failed (also run by `tools/Build-Release.ps1`).
`dotnet run -c Release -- --live`: 90 passed, 0 failed (adds the six live checks below).
All file tests use temp folders the test creates and deletes (`WUH_TEST_FileExtensionChanger-*`).
- Extension splitting: plain, case, no extension, dotfiles, trailing dot, `.tar.gz` and the other tar pairs as one extension, a lone `.gz`.
- Extension input: normalising `jpg` / `.JPG`, rejecting bad characters, spaces, double dots, too long; lists separated by `; , space`.
- Planner: change, remove, lowercase and uppercase modes; case-insensitive matching; several current extensions; files with no extension; required fields; double extensions (`.tar.gz` whole, `.gz` does not match it); conflicts with existing files (any case, hidden files, folder names), conflicts inside the batch, same name in different folders; invalid names (trailing space or dot, reserved CON/NUL, too-long name and path); in-use list; read-only note; the 50,000-file refusal; executable-extension warning; 50,000-file plan under 5 s.
- Executable detection: list of program/script extensions, case-insensitive, last part of a double extension decides.
- Scanner: subfolders on and off, hidden and system files and hidden folders (skipped, still count for conflicts), read-only flag, dropped files, duplicates, cancel, exactly 50,000 files accepted and 50,001 flagged, folder guard (Windows, Program Files, drive root), sample data.
- Apply and undo on real files: simple, with subfolders, case-only change (JPG to jpg) with no temp files left, remove and restore, files with no extension, `.tar.gz`, conflicts skipped with nothing overwritten, a file that appears after the preview is not overwritten, a folder with the new name is not overwritten, a file that disappears, a locked file (others still change), path characters refused, modified date kept, read-only files, undo refused when the old name is taken, two batches undone in reverse order, 2,000 files in 20 subfolders and undo.
- Undo log CSV: columns, quoting, formula-looking names get a leading apostrophe, batch numbers.

## Live checks (`--live`, real Windows file sharing)
- [x] A file opened without sharing is flagged "open in another program"; a file opened with read/write/delete sharing is not.
- [x] A file opened with `FileShare.Read` (like many viewers) really blocks the rename, and the checker flags it; once closed it is clear.
- [x] A read-only file is not flagged and can be renamed.
- [x] A file deleted after the scan is reported.
- [x] Cancelling a check stops it.
- [x] A junction pointing back at its own folder is not followed.

## Real app (2026-12-21, release exe)
- [x] Started with a temp folder of dummy files on the command line (`--subfolders --from=.jpeg --to=.jpg`): the window did not show "Not responding" at any of 60 samples over 6 s, and CPU was 0 ms over the next 3 s (no layout loop).
- [x] The window read "6 files in 2 folders" and "Ready: 3 files will change", with "1 file with a problem will be skipped" (two.jpeg clashed with an existing two.jpg). The button read "Change 3 extensions". Nothing on disk was changed (the Apply button was not pressed).
- [x] Light and dark mode, with sample data (screenshots reviewed): normal batch with conflicts, in-use and read-only rows; and the executable-extension warning.

## Not tested
- [ ] Pressing Change extensions, the confirmation dialog and Undo in the real window (the same code paths are covered by the engine tests; the window part was not driven).
- [ ] Dragging a folder or files onto the window, the Choose folder dialog, the Save undo log dialog, F5 refresh.
- [ ] Real scans of very large folders in the window (50,000 files were scanned by the tests, not in the UI), network drives, OneDrive folders, paths near 260 characters on disk.
- [ ] Locked files found at apply time inside the real window (tested in the engine).
- [ ] Windows 10. High DPI (150 % and above). Screen readers. Small screens (the window is about 1000 by 650 pixels).
- [ ] Files that only the owner or an administrator may rename (access denied is handled and reported, but was not reproduced on real protected files).
