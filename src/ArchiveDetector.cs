using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FolderLister
{
    /// <summary>Recognises archives by their contents, so a renamed extension makes no difference.</summary>
    internal static class ArchiveDetector
    {
        // Used only when the contents are not recognised: some formats have no reliable signature, and a
        // damaged ".zip" should be reported rather than silently left out.
        private static readonly HashSet<string> KnownExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".zip", ".zipx", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".tbz2", ".xz", ".txz",
            ".zst", ".tzst", ".lzma", ".cab", ".iso", ".arj", ".lzh", ".lha", ".cpio", ".rpm", ".deb",
            ".wim", ".dmg", ".xar"
        };

        public static bool HasArchiveExtension(string path)
        {
            return KnownExtensions.Contains(Path.GetExtension(path));
        }

        /// <summary>Returns the format name, or null when the contents are not a recognised archive.</summary>
        public static string Detect(string path)
        {
            using (var stream = new FileStream(FolderWalker.LongPath(path), FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete, 4096))
            {
                var head = new byte[512];
                int length = ReadFully(stream, head);

                string format = DetectHeader(head, length);
                if (format != null) return format;

                // Disc images carry their signature 32 KB in.
                if (stream.Length > 0x8006)
                {
                    stream.Position = 0x8001;
                    var id = new byte[5];
                    if (ReadFully(stream, id) == 5)
                    {
                        string text = Encoding.ASCII.GetString(id);
                        if (text == "CD001") return "iso";
                        if (text == "BEA01") return "udf";
                    }
                }
                return null;
            }
        }

        public static bool IsTar(byte[] head, int length)
        {
            return Has(head, length, 257, "ustar");
        }

        public static int ReadFully(Stream stream, byte[] buffer)
        {
            int total = 0, read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
                total += read;
            return total;
        }

        private static string DetectHeader(byte[] h, int n)
        {
            if (Has(h, n, 0, "PK\x03\x04") || Has(h, n, 0, "PK\x05\x06") || Has(h, n, 0, "PK\x07\x08")) return "zip";
            if (Has(h, n, 0, "Rar!\x1A\x07")) return "rar";
            if (Has(h, n, 0, "7z\u00BC\u00AF\x27\x1C")) return "7z";
            if (Has(h, n, 0, "\x1F\u008B\x08")) return "gzip";
            if (Has(h, n, 0, "BZh") && (Has(h, n, 4, "1AY&SY") || Has(h, n, 4, "\x17\x72\x45\x38\x50\u0090"))) return "bzip2";
            if (Has(h, n, 0, "\u00FD7zXZ\0")) return "xz";
            if (Has(h, n, 0, "\x28\u00B5\x2F\u00FD")) return "zstd";
            if (Has(h, n, 0, "\x1F\u009D")) return "Z";
            if (Has(h, n, 0, "MSCF\0\0\0\0")) return "cab";
            if (Has(h, n, 0, "MSWIM\0\0\0")) return "wim";
            if (Has(h, n, 0, "070701") || Has(h, n, 0, "070702") || Has(h, n, 0, "070707")) return "cpio";
            if (Has(h, n, 0, "\u00ED\u00AB\u00EE\u00DB")) return "rpm";
            if (Has(h, n, 0, "!<arch>\ndebian-binary")) return "deb";
            if (Has(h, n, 0, "xar!")) return "xar";
            if (Has(h, n, 0, "hsqs")) return "squashfs";
            if ((Has(h, n, 2, "-lh") || Has(h, n, 2, "-lz")) && Has(h, n, 6, "-")) return "lzh";
            if (IsArj(h, n)) return "arj";
            if (IsTar(h, n)) return "tar";
            return null;
        }

        // ARJ's own signature is only two bytes, so the header fields are checked as well.
        private static bool IsArj(byte[] h, int n)
        {
            if (n < 34 || h[0] != 0x60 || h[1] != 0xEA) return false;
            int size = h[2] | (h[3] << 8);
            return size >= 30 && size <= 2600 && h[4] >= 30 && h[4] <= size && h[10] == 2;
        }

        private static bool Has(byte[] head, int length, int offset, string signature)
        {
            if (offset + signature.Length > length) return false;
            for (int i = 0; i < signature.Length; i++)
                if (head[offset + i] != (byte)signature[i]) return false;
            return true;
        }
    }
}
