using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FolderLister
{
    internal static class Program
    {
        private const string Title = "FolderLister";

        // FolderLister list|archives <folder> [output file]   (an output file means no windows are shown)
        // FolderLister install|uninstall [--quiet]
        // FolderLister                                        (shows the setup window)
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            bool silent = args.Contains("--quiet") || ((verb == "list" || verb == "archives") && args.Length > 2);
            try
            {
                switch (verb)
                {
                    case "":
                        Application.Run(new SetupForm());
                        return 0;
                    case "install":
                        Installer.Install();
                        if (!silent) Info("The right-click commands have been added.");
                        return 0;
                    case "uninstall":
                        if (!silent && MessageBox.Show("Remove FolderLister and its right-click commands?", Title,
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 0;
                        Installer.Uninstall();
                        if (!silent) Info("FolderLister has been removed.");
                        return 0;
                    case "list":
                    case "archives":
                        if (args.Length < 2) throw new ArgumentException("No folder was given.");
                        return Export(verb == "archives", args[1], silent ? args[2] : null);
                    default:
                        throw new ArgumentException("Unknown command: " + args[0]);
                }
            }
            catch (Exception e)
            {
                if (silent) Console.Error.WriteLine(e.Message);
                else MessageBox.Show(e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int Export(bool archives, string folder, string output)
        {
            string root = Path.GetFullPath(folder);
            if (root.Length > 3) root = root.TrimEnd('\\');
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Folder not found: " + root);

            if (output != null)
            {
                Run(new Report(root, output, delegate { }, CancellationToken.None), archives);
                return 0;
            }

            output = AskWhereToSave(root, archives);
            if (output == null) return 0;

            using (var form = new ProgressForm(archives ? "Listing archive contents" : "Listing folder contents"))
            {
                string summary = null;
                form.Work = (progress, cancel) =>
                {
                    var report = new Report(root, output, progress, cancel);
                    Run(report, archives);
                    summary = report.Summary;
                };
                form.ShowDialog();
                if (form.Error is OperationCanceledException) return 0;
                if (form.Error != null) throw new IOException(form.Error.Message, form.Error);

                if (MessageBox.Show(summary + "\n\nSaved to:\n" + output + "\n\nOpen it now?", Title,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    Process.Start(output);
                return 0;
            }
        }

        private static void Run(Report report, bool archives)
        {
            if (archives) report.WriteArchiveContents();
            else report.WriteFolderContents();
        }

        private static string AskWhereToSave(string root, bool archives)
        {
            string name = Path.GetFileName(root);
            if (name.Length == 0) name = "Drive " + root.Substring(0, 1); // C:\ has no folder name
            using (var dialog = new SaveFileDialog
            {
                Title = archives ? "Save archive contents list" : "Save folder contents list",
                FileName = name + (archives ? " - archive contents" : " - folder contents"),
                Filter = "CSV file for Excel (*.csv)|*.csv|Text file (*.txt)|*.txt",
                DefaultExt = "csv",
                AddExtension = true,
                OverwritePrompt = true
            })
                return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
        }

        private static void Info(string message)
        {
            MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
