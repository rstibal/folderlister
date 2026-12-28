using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace FolderLister
{
    internal sealed class FsEntry
    {
        public string FullPath;
        public string Name;
        public bool IsFolder;
        public bool IsLink;         // junction or symbolic link
        public bool IsOnlineOnly;   // cloud file whose data is not on this PC
        public long Size;
        public DateTime? Modified;
        public string Error;        // set when a folder could not be read
    }

    /// <summary>
    /// Walks a folder tree with the Win32 find API. Directory.EnumerateFiles is not used because it
    /// aborts on the first unreadable folder and cannot tell a junction from a OneDrive folder.
    /// </summary>
    internal static class FolderWalker
    {
        public static IEnumerable<FsEntry> Walk(string root)
        {
            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                string folder = pending.Pop();
                string error;
                List<FsEntry> entries = ReadFolder(folder, out error);

                entries.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
                foreach (FsEntry entry in entries)
                    yield return entry;

                if (error != null)
                    yield return new FsEntry { FullPath = folder, Name = Path.GetFileName(folder), IsFolder = true, Error = error };

                // Links are listed but not followed: they can loop, or lead outside the chosen folder.
                for (int i = entries.Count - 1; i >= 0; i--)
                    if (entries[i].IsFolder && !entries[i].IsLink)
                        pending.Push(entries[i].FullPath);
            }
        }

        private static List<FsEntry> ReadFolder(string folder, out string error)
        {
            const int ErrorFileNotFound = 2, ErrorNoMoreFiles = 18;
            var entries = new List<FsEntry>();
            error = null;

            WIN32_FIND_DATA data;
            IntPtr handle = FindFirstFileEx(LongPath(Path.Combine(folder, "*")), 1, out data, 0, IntPtr.Zero, 2);
            if (handle == new IntPtr(-1))
            {
                int code = Marshal.GetLastWin32Error();
                if (code != ErrorFileNotFound) // an empty drive root has no entries at all
                    error = new Win32Exception(code).Message;
                return entries;
            }

            try
            {
                do
                {
                    if (data.cFileName != "." && data.cFileName != "..")
                        entries.Add(ToEntry(folder, ref data));
                }
                while (FindNextFile(handle, out data));

                int code = Marshal.GetLastWin32Error();
                if (code != ErrorNoMoreFiles)
                    error = new Win32Exception(code).Message;
            }
            finally
            {
                FindClose(handle);
            }
            return entries;
        }

        private static FsEntry ToEntry(string folder, ref WIN32_FIND_DATA data)
        {
            const uint Directory = 0x10, ReparsePoint = 0x400, Offline = 0x1000,
                       RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000, NameSurrogate = 0x20000000;

            long ticks = ((long)data.ftLastWriteTime.dwHighDateTime << 32) | (uint)data.ftLastWriteTime.dwLowDateTime;
            DateTime? modified = null;
            try { if (ticks > 0) modified = DateTime.FromFileTime(ticks); }
            catch (ArgumentOutOfRangeException) { }

            return new FsEntry
            {
                Name = data.cFileName,
                FullPath = Path.Combine(folder, data.cFileName),
                IsFolder = (data.dwFileAttributes & Directory) != 0,
                IsLink = (data.dwFileAttributes & ReparsePoint) != 0 && (data.dwReserved0 & NameSurrogate) != 0,
                IsOnlineOnly = (data.dwFileAttributes & (Offline | RecallOnOpen | RecallOnDataAccess)) != 0,
                Size = ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow,
                Modified = modified
            };
        }

        /// <summary>Adds the prefix that lets Windows accept paths over 260 characters.</summary>
        public static string LongPath(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public FILETIME ftCreationTime;
            public FILETIME ftLastAccessTime;
            public FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileEx(string name, int infoLevel, out WIN32_FIND_DATA data,
            int searchOp, IntPtr filter, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFile(IntPtr handle, out WIN32_FIND_DATA data);

        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr handle);
    }
}
