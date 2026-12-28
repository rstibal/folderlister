using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FolderLister
{
    internal sealed class ArchiveItem
    {
        public string Path = "";
        public bool IsFolder;
        public bool Encrypted;
        public string Size = "";
        public string PackedSize = "";
        public string Modified = "";
    }

    internal sealed class ArchiveResult
    {
        public string Format;
        public string Problem;   // null when the archive was read without trouble
    }

    /// <summary>Lists archives by running 7z.exe. Nothing is ever extracted to disk.</summary>
    internal sealed class SevenZip
    {
        // Any password stops 7z from waiting for one to be typed.
        private const string Common = " -sccUTF-8 -spd -pnone ";
        private static readonly string[] SingleFileFormats = { "gzip", "bzip2", "xz", "zstd", "lzma", "Z" };

        private readonly string exe;

        public SevenZip()
        {
            string[] candidates =
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "7z.exe"),
                Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? "", "7-Zip", "7z.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe")
            };
            exe = candidates.FirstOrDefault(p => Path.IsPathRooted(p) && File.Exists(p));
            if (exe == null)
                throw new FileNotFoundException("7z.exe was not found next to FolderLister. Reinstall FolderLister, or install 7-Zip.");
        }

        public ArchiveResult List(string archive, Action<ArchiveItem> onItem, CancellationToken cancel)
        {
            // The first layer of a .tar.gz is just "something.tar", so hold single items back until
            // we know whether there is a tar inside.
            var held = new List<ArchiveItem>();
            bool holding = true;
            Action<ArchiveItem> receive = item =>
            {
                if (holding && held.Count == 0) { held.Add(item); return; }
                Release(held, onItem);
                holding = false;
                onItem(item);
            };

            ArchiveResult result;
            using (Process process = Start("l -slt" + Common + "-- " + Quote(archive), false))
                result = ReadListing(process, archive, receive, cancel);

            if (held.Count == 1 && result.Problem == null && SingleFileFormats.Contains(result.Format))
            {
                ArchiveResult inner = ListInnerTar(archive, onItem, cancel);
                if (inner != null)
                {
                    inner.Format = result.Format + " + tar";
                    return inner;
                }
            }
            if (held.Count == 1 && held[0].Path.Length == 0) held[0].Path = Path.GetFileNameWithoutExtension(archive);
            Release(held, onItem);
            return result;
        }

        private static void Release(List<ArchiveItem> held, Action<ArchiveItem> onItem)
        {
            foreach (ArchiveItem item in held) onItem(item);
            held.Clear();
        }

        /// <summary>Unpacks to a pipe and lists the tar inside; returns null if it is not a tar.</summary>
        private ArchiveResult ListInnerTar(string archive, Action<ArchiveItem> onItem, CancellationToken cancel)
        {
            using (Process unpack = Start("x -so" + Common + "-- " + Quote(archive), false))
            using (cancel.Register(() => Kill(unpack)))
            {
                try
                {
                    unpack.ErrorDataReceived += delegate { };
                    unpack.BeginErrorReadLine();

                    Stream source = unpack.StandardOutput.BaseStream;
                    var head = new byte[512];
                    int length = ArchiveDetector.ReadFully(source, head);
                    cancel.ThrowIfCancellationRequested();
                    if (!ArchiveDetector.IsTar(head, length)) return null;

                    using (Process list = Start("l -slt -ttar -si" + Common, true))
                    {
                        Task feed = Task.Run(() =>
                        {
                            try
                            {
                                using (Stream target = list.StandardInput.BaseStream)
                                {
                                    target.Write(head, 0, length);
                                    source.CopyTo(target);
                                }
                            }
                            catch (IOException) { } // the reader stopped early; it reports why
                        });
                        ArchiveResult result = ReadListing(list, archive, onItem, cancel);
                        feed.Wait();
                        unpack.WaitForExit();
                        if (result.Problem == null && unpack.ExitCode != 0)
                            result.Problem = "Damaged archive: the list may be incomplete";
                        return result;
                    }
                }
                finally
                {
                    Kill(unpack);
                }
            }
        }

        private static ArchiveResult ReadListing(Process process, string archive, Action<ArchiveItem> onItem, CancellationToken cancel)
        {
            var errors = new StringBuilder();
            process.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data) && errors.Length < 2000) errors.AppendLine(e.Data.Trim());
            };
            process.BeginErrorReadLine();

            var result = new ArchiveResult();
            try
            {
                using (cancel.Register(() => Kill(process)))
                {
                    bool inItems = false;
                    ArchiveItem item = null;
                    string line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        if (!inItems)
                        {
                            if (line.StartsWith("Type = ", StringComparison.Ordinal)) result.Format = line.Substring(7);
                            if (line == "----------") inItems = true;
                            continue;
                        }
                        if (line.StartsWith("Path = ", StringComparison.Ordinal))
                        {
                            if (item != null) onItem(item);
                            item = new ArchiveItem();
                        }
                        // Formats that store no name, such as xz, have no Path line.
                        if (item == null && line.Length > 0) item = new ArchiveItem();
                        if (item != null) ReadProperty(item, line);
                    }
                    if (item != null) onItem(item);
                    process.WaitForExit();
                }
                cancel.ThrowIfCancellationRequested();
            }
            finally
            {
                Kill(process);
            }

            if (process.ExitCode != 0 || errors.Length > 0)
                result.Problem = Explain(errors.ToString(), archive);
            return result;
        }

        private static void ReadProperty(ArchiveItem item, string line)
        {
            int split = line.IndexOf(" = ", StringComparison.Ordinal);
            if (split < 0) return;
            string value = line.Substring(split + 3);
            switch (line.Substring(0, split))
            {
                case "Path": item.Path = value; break;
                case "Folder": item.IsFolder = value == "+"; break;
                case "Attributes": if (value.StartsWith("D", StringComparison.Ordinal)) item.IsFolder = true; break;
                case "Size": item.Size = value; break;
                case "Packed Size": item.PackedSize = value; break;
                case "Encrypted": item.Encrypted = value == "+"; break;
                case "Modified": item.Modified = value.Length > 19 ? value.Substring(0, 19) : value; break;
            }
        }

        private static string Explain(string errors, string archive)
        {
            if (errors.IndexOf("encrypted archive", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Password-protected: even the file names are encrypted";
            if (errors.IndexOf("Cannot open the file as", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Could not be opened: damaged, or not really an archive";

            IEnumerable<string> lines = errors.Replace(archive, "").Split('\n')
                .Select(l => l.Trim(' ', '\r', ':'))
                .Where(l => l.Length > 0 && !l.Equals("ERRORS", StringComparison.OrdinalIgnoreCase)
                            && !l.Equals("WARNINGS", StringComparison.OrdinalIgnoreCase))
                .Distinct();
            string detail = string.Join("; ", lines);
            return "Problem while reading" + (detail.Length > 0 ? ": " + detail : "; the list may be incomplete");
        }

        private Process Start(string arguments, bool withInput)
        {
            return Process.Start(new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = withInput,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            });
        }

        // Windows file names cannot contain quotes, and archives are files, so never end in a backslash.
        private static string Quote(string path)
        {
            return "\"" + (path.Length >= 250 ? FolderWalker.LongPath(path) : path) + "\"";
        }

        private static void Kill(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { } // already exiting
        }
    }
}
