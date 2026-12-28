using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FolderLister
{
    /// <summary>
    /// Writes the two reports, as CSV when the file name ends in .csv and as readable text otherwise.
    /// The report is built in a ".partial" file, so cancelling never damages an existing one.
    /// </summary>
    internal sealed class Report
    {
        private const string DateFormat = "yyyy-MM-dd HH:mm:ss";

        private readonly string root;
        private readonly string outputPath;
        private readonly string partialPath;
        private readonly bool csv;
        private readonly Action<string> progress;
        private readonly CancellationToken cancel;
        private TextWriter writer;

        public string Summary { get; private set; }

        public Report(string root, string outputPath, Action<string> progress, CancellationToken cancel)
        {
            this.root = root;
            this.outputPath = Path.GetFullPath(outputPath);
            partialPath = this.outputPath + ".partial";
            csv = string.Equals(Path.GetExtension(outputPath), ".csv", StringComparison.OrdinalIgnoreCase);
            this.progress = progress;
            this.cancel = cancel;
        }

        public void WriteFolderContents()
        {
            Write(() =>
            {
                long files = 0, folders = 0, bytes = 0, problems = 0;
                if (csv) Row("Type", "Path", "Name", "Extension", "Size (bytes)", "Modified", "Note");
                else Heading("Contents of " + root);

                foreach (FsEntry entry in FolderWalker.Walk(root))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (IsOwnOutput(entry)) continue;

                    string note = "";
                    if (entry.Error != null) { problems++; note = "Could not read folder: " + entry.Error; }
                    else if (entry.IsFolder) { folders++; if (entry.IsLink) note = "Link (not followed)"; }
                    else { files++; bytes += entry.Size; }

                    string path = Relative(entry.FullPath);
                    string size = entry.IsFolder ? "" : entry.Size.ToString(CultureInfo.InvariantCulture);
                    string modified = Format(entry.Modified);
                    if (csv)
                        Row(entry.IsFolder ? "Folder" : "File", path, entry.Name,
                            entry.IsFolder ? "" : Path.GetExtension(entry.Name), size, modified, note);
                    else
                        TextRow(size, modified, path + (entry.IsFolder ? "\\" : ""), note);

                    progress(files.ToString("N0") + " files listed");
                }

                Summary = Count(files, "file") + " and " + Count(folders, "folder") + ", " + bytes.ToString("N0") + " bytes"
                          + (problems > 0 ? ". " + Count(problems, "folder") + " could not be read" : "") + ".";
            });
        }

        public void WriteArchiveContents()
        {
            var sevenZip = new SevenZip();
            Write(() =>
            {
                long scanned = 0, archives = 0, items = 0, problems = 0, onlineOnly = 0;
                if (csv) Row("Archive", "Archive format", "Item type", "Item path", "Size (bytes)", "Packed size (bytes)", "Modified", "Encrypted", "Note");
                else Heading("Contents of archives in " + root);

                foreach (FsEntry entry in FolderWalker.Walk(root))
                {
                    cancel.ThrowIfCancellationRequested();
                    string path = Relative(entry.FullPath);
                    if (entry.Error != null)
                    {
                        problems++;
                        ArchiveNote(path, "", "Could not read folder: " + entry.Error);
                        continue;
                    }
                    if (entry.IsFolder || IsOwnOutput(entry)) continue;

                    scanned++;
                    progress(scanned.ToString("N0") + " files checked, " + archives.ToString("N0") + " archives found\n" + path);

                    if (entry.IsOnlineOnly)
                    {
                        // Opening the file would download it.
                        onlineOnly++;
                        if (ArchiveDetector.HasArchiveExtension(entry.Name))
                            ArchiveNote(path, "", "Online-only cloud file: not checked, to avoid downloading it");
                        continue;
                    }

                    string format;
                    try
                    {
                        format = ArchiveDetector.Detect(entry.FullPath);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        problems++;
                        ArchiveNote(path, "", "Could not read file: " + e.Message.Replace(@"\\?\", ""));
                        continue;
                    }
                    if (format == null && !ArchiveDetector.HasArchiveExtension(entry.Name)) continue;

                    archives++;
                    if (IsLaterVolume(entry.FullPath))
                    {
                        ArchiveNote(path, format, "Later part of a multi-part archive: see the first part");
                        continue;
                    }

                    if (!csv)
                    {
                        writer.WriteLine();
                        writer.WriteLine("=== " + OneLine(path) + (format == null ? "" : "  [" + format + "]"));
                    }
                    long before = items;
                    ArchiveResult result = sevenZip.List(entry.FullPath, item =>
                    {
                        items++;
                        if (csv)
                            Row(path, format ?? "", item.IsFolder ? "Folder" : "File", item.Path, item.IsFolder ? "" : item.Size,
                                item.PackedSize, item.Modified, item.Encrypted ? "Yes" : "", "");
                        else
                            TextRow(item.IsFolder ? "" : item.Size, item.Modified, item.Path + (item.IsFolder ? "\\" : ""),
                                    item.Encrypted ? "encrypted" : "");
                    }, cancel);

                    string note = result.Problem;
                    if (note != null) problems++;
                    else if (items == before) note = "Empty archive";
                    if (note != null)
                    {
                        if (csv) ArchiveNote(path, format, note);
                        else writer.WriteLine("    ** " + note);
                    }
                }

                Summary = Count(archives, "archive") + " found in " + Count(scanned, "file") + ", containing " + Count(items, "item")
                          + (problems > 0 ? ". " + Count(problems, "problem") + " noted in the report" : "")
                          + (onlineOnly > 0 ? ". " + Count(onlineOnly, "online-only cloud file") + " not checked" : "") + ".";
            });
        }

        private void Write(Action body)
        {
            try
            {
                // The byte order mark makes Excel read accented and non-Latin names correctly.
                using (writer = new StreamWriter(partialPath, false, new UTF8Encoding(true)))
                {
                    body();
                    if (!csv)
                    {
                        writer.WriteLine();
                        writer.WriteLine(Summary);
                    }
                }
                File.Delete(outputPath);
                File.Move(partialPath, outputPath);
            }
            catch
            {
                try { File.Delete(partialPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        private void ArchiveNote(string path, string format, string note)
        {
            if (csv)
            {
                Row(path, format ?? "", "", "", "", "", "", "", note);
                return;
            }
            writer.WriteLine();
            writer.WriteLine("=== " + OneLine(path));
            writer.WriteLine("    ** " + note);
        }

        private void Heading(string title)
        {
            writer.WriteLine(title);
            writer.WriteLine("Created " + DateTime.Now.ToString(DateFormat, CultureInfo.InvariantCulture));
            writer.WriteLine();
        }

        private void TextRow(string size, string modified, string path, string note)
        {
            long bytes;
            if (long.TryParse(size, out bytes)) size = bytes.ToString("N0");
            writer.WriteLine(size.PadLeft(18) + "  " + modified.PadRight(19) + "  " + OneLine(path) + (note.Length > 0 ? "  (" + note + ")" : ""));
        }

        private void Row(params string[] cells)
        {
            writer.WriteLine(string.Join(",", cells.Select(CsvCell)));
        }

        private static string CsvCell(string value)
        {
            // A name such as "=HYPERLINK(...)" inside someone else's archive would run as a formula in Excel.
            if (value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0) value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string OneLine(string value)
        {
            return value.Replace('\r', ' ').Replace('\n', ' ');
        }

        private static string Count(long count, string noun)
        {
            return count.ToString("N0") + " " + noun + (count == 1 ? "" : "s");
        }

        private static string Format(DateTime? time)
        {
            return time.HasValue ? time.Value.ToString(DateFormat, CultureInfo.InvariantCulture) : "";
        }

        private string Relative(string path)
        {
            if (path.Length <= root.Length) return ".";
            return path.Substring(root.Length).TrimStart('\\');
        }

        private bool IsOwnOutput(FsEntry entry)
        {
            return string.Equals(entry.FullPath, partialPath, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.FullPath, outputPath, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLaterVolume(string path)
        {
            Match part = Regex.Match(path, @"^(.*\.part)(\d+)(\.rar)$", RegexOptions.IgnoreCase);
            if (part.Success)
            {
                string digits = part.Groups[2].Value;
                return int.TryParse(digits, out int number) && number > 1
                    && File.Exists(FolderWalker.LongPath(part.Groups[1].Value + "1".PadLeft(digits.Length, '0') + part.Groups[3].Value));
            }
            return Regex.IsMatch(path, @"\.r\d\d$", RegexOptions.IgnoreCase)
                && File.Exists(FolderWalker.LongPath(Path.ChangeExtension(path, ".rar")));
        }
    }
}
