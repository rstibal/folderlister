# FolderLister

Adds two commands to the Windows right-click menu for folders and drives:

- **List folder contents to file...** lists every file and subfolder, at all levels, with size and modified date.
- **List archive contents to file...** finds every archive in the folder and its subfolders, and lists what is inside each one. Nothing is extracted.

Both ask where to save. Pick the kind of file under **Save as type**:

- **CSV file for Excel**
- **Simple list, names only**: plain text, one path per line
- **Text with sizes and dates**
- **Web page**: a table to open in a browser or print

## Install

1. Download the ZIP from the [latest release](https://github.com/rstibal/folderlister/releases/latest) and extract all of it.
2. Open `FolderLister.exe` and choose **Add to right-click menu**. You can delete the extracted folder afterwards.

The program is not code-signed, so Windows may show a SmartScreen warning the first time.

It installs for your user only, without admin rights. On Windows 11 the commands are under **Show more options** (or Shift + right-click). Remove it from Windows Settings > Apps, or with the **Remove** button.

It needs only Windows 10 or 11 (64-bit).

## Build it yourself

Install the [.NET SDK](https://dotnet.microsoft.com/download) and [7-Zip](https://www.7-zip.org), then run this. The program ends up in `dist`.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## Which archives it finds

ZIP, RAR, 7z, TAR, GZ, BZ2, XZ, ZST, Z, CAB, ISO, WIM, ARJ, LZH, CPIO, RPM, DEB, XAR and SquashFS are recognised by their contents, so a renamed file is still found. LZMA and DMG files are recognised by extension.

Office documents, `.jar`, `.apk` and similar files are ZIP archives inside, so they are listed too.

## Good to know

- Archives inside other archives are listed but not opened. The exception is a TAR inside a compressed file, such as `.tar.gz`.
- `.exe` installers and self-extracting archives are not opened.
- Damaged and password-protected archives are noted in the report. If only the contents are encrypted, the file names are still listed.
- Online-only cloud files (OneDrive and similar) are not opened, because that would download them.
- Junctions and symbolic links are listed but not followed.
- In CSV files, names starting with `=`, `+`, `-` or `@` get a leading `'` so that Excel does not run them as formulas.
- Excel shows at most 1,048,576 rows. Larger CSV files are complete, but Excel will cut them off.

## Command line

Giving an output file runs without any windows. The format follows the extension (`.csv`, `.txt`, `.html`), or add `csv`, `text`, `list` or `html` at the end. The exit code is 0 on success and 1 on failure.

```
FolderLister.exe list     "C:\Some folder" "C:\Reports\files.csv"
FolderLister.exe archives "C:\Some folder" "C:\Reports\archives.txt"
FolderLister.exe list     "C:\Some folder" "C:\Reports\names.txt" list
FolderLister.exe install   --quiet
FolderLister.exe uninstall --quiet
```

## Tests

After building, `tests\run-tests.ps1` creates real archives in a temporary folder and checks the reports.

## 7-Zip

FolderLister reads archives by running [7-Zip](https://www.7-zip.org) by Igor Pavlov, which is licensed under the GNU LGPL with an unRAR restriction. The release ZIP includes unmodified copies of `7z.exe` and `7z.dll` with their license; their source code is at [7-zip.org](https://www.7-zip.org/download.html). They are not in this repository: the build script copies them from your 7-Zip installation.
