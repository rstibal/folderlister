using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace FolderLister
{
    /// <summary>Adds and removes the menu commands. Everything is per-user, so no admin rights are needed.</summary>
    internal static class Installer
    {
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FolderLister";
        private static readonly string[] Files = { "FolderLister.exe", "7z.exe", "7z.dll", "7-Zip-License.txt" };

        // Folder icon, empty space inside a folder, and drive icon.
        private static readonly string[] Places =
        {
            @"Software\Classes\Directory\shell\",
            @"Software\Classes\Directory\Background\shell\",
            @"Software\Classes\Drive\shell\"
        };

        private static string InstallFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FolderLister");

        public static void Install()
        {
            string source = AppDomain.CurrentDomain.BaseDirectory;
            if (!SameFolder(source, InstallFolder))
            {
                Directory.CreateDirectory(InstallFolder);
                foreach (string file in Files)
                    if (File.Exists(Path.Combine(source, file)))
                        File.Copy(Path.Combine(source, file), Path.Combine(InstallFolder, file), true);
            }

            string exe = Path.Combine(InstallFolder, "FolderLister.exe");
            foreach (string place in Places)
            {
                AddCommand(place + "FolderLister.Contents", "List folder contents to file...", exe, "list");
                AddCommand(place + "FolderLister.Archives", "List archive contents to file...", exe, "archives");
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", "FolderLister");
                key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                key.SetValue("DisplayIcon", exe);
                key.SetValue("InstallLocation", InstallFolder);
                key.SetValue("UninstallString", "\"" + exe + "\" uninstall");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }

        public static void Uninstall()
        {
            foreach (string place in Places)
            {
                Registry.CurrentUser.DeleteSubKeyTree(place + "FolderLister.Contents", false);
                Registry.CurrentUser.DeleteSubKeyTree(place + "FolderLister.Archives", false);
            }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

            if (!Directory.Exists(InstallFolder)) return;
            if (SameFolder(AppDomain.CurrentDomain.BaseDirectory, InstallFolder))
            {
                // A running program cannot delete itself, so leave that to a command that starts after we exit.
                // The folder goes through an environment variable so that no user name can break the command.
                string command = "ping -n 3 127.0.0.1 >nul";
                foreach (string file in Files) command += " & del /q \"%FL_DIR%\\" + file + "\"";
                command += " & rmdir \"%FL_DIR%\"";
                var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c " + command)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetTempPath()
                };
                info.EnvironmentVariables["FL_DIR"] = InstallFolder;
                Process.Start(info).Dispose();
                return;
            }

            foreach (string file in Files)
                File.Delete(Path.Combine(InstallFolder, file));
            if (Directory.GetFileSystemEntries(InstallFolder).Length == 0)
                Directory.Delete(InstallFolder);
        }

        private static void AddCommand(string keyPath, string label, string exe, string verb)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                key.SetValue("MUIVerb", label);
                key.SetValue("Icon", exe);
                // "\." keeps a drive such as C:\ from ending in a backslash that would escape the closing quote.
                using (RegistryKey command = key.CreateSubKey("command"))
                    command.SetValue("", "\"" + exe + "\" " + verb + " \"%V\\.\"");
            }
        }

        private static bool SameFolder(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
    }
}
