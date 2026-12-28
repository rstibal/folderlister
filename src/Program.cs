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
        private static readonly ReportFormat[] SaveChoices = { ReportFormat.Csv, ReportFormat.List, ReportFormat.Text, ReportFormat.Html };

        // FolderLister list|archives <folder> [output file [csv|text|list|html]]   (an output file means no windows are shown)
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
                        return Export(verb == "archives", args[1], silent ? args[2] : null, args.Length > 3 ? args[3] : null);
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

        private static int Export(bool archives, string folder, string output, string formatName)
        {
            string root = Path.GetFullPath(folder);
            if (root.Length > 3) root = root.TrimEnd('\\');
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Folder not found: " + root);

            ReportFormat format;
            if (output != null)
            {
                if (formatName == null) format = FormatFromExtension(output) ?? ReportFormat.Text;
                else if (!Enum.TryParse(formatName, true, out format) || !Enum.IsDefined(typeof(ReportFormat), format))
                    throw new ArgumentException("Unknown format: " + formatName);
                Run(new Report(root, output, format, delegate { }, CancellationToken.None), archives);
                return 0;
            }

            output = AskWhereToSave(root, archives, out format);
            if (output == null) return 0;

            using (var form = new ProgressForm(archives ? "Listing archive contents" : "Listing folder contents"))
            {
                string summary = null;
                form.Work = (progress, cancel) =>
                {
                    var report = new Report(root, output, format, progress, cancel);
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

        private static ReportFormat? FormatFromExtension(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".csv": return ReportFormat.Csv;
                case ".txt": return ReportFormat.Text;
                case ".htm":
                case ".html": return ReportFormat.Html;
                default: return null;
            }
        }

        private static string AskWhereToSave(string root, bool archives, out ReportFormat format)
        {
            string name = Path.GetFileName(root);
            if (name.Length == 0) name = "Drive " + root.Substring(0, 1); // C:\ has no folder name
            using (var dialog = new SaveFileDialog
            {
                Title = archives ? "Save archive contents list" : "Save folder contents list",
                FileName = name + (archives ? " - archive contents" : " - folder contents"),
                // Same order as SaveChoices below.
                Filter = "CSV file for Excel (*.csv)|*.csv|Simple list, names only (*.txt)|*.txt|" +
                         "Text with sizes and dates (*.txt)|*.txt|Web page (*.html)|*.html",
                DefaultExt = "csv",
                AddExtension = true,
                OverwritePrompt = true
            })
            {
                bool ok = dialog.ShowDialog() == DialogResult.OK;
                format = SaveChoices[dialog.FilterIndex - 1];

                // Someone can type "report.html" while another type is selected; the name they typed wins.
                ReportFormat? typed = ok ? FormatFromExtension(dialog.FileName) : null;
                bool isText = format == ReportFormat.List || format == ReportFormat.Text;
                if (typed.HasValue && !(typed == ReportFormat.Text && isText)) format = typed.Value;
                return ok ? dialog.FileName : null;
            }
        }

        private static void Info(string message)
        {
            MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
