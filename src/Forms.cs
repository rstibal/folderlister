using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FolderLister
{
    /// <summary>Runs a job in the background, showing what it is doing and offering to cancel it.</summary>
    internal sealed class ProgressForm : Form
    {
        private readonly CancellationTokenSource cancel = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 150 };
        private volatile string status = "Starting...";
        private bool finished;

        public Action<Action<string>, CancellationToken> Work;
        public Exception Error { get; private set; }

        public ProgressForm(string title)
        {
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = SystemFonts.MessageBoxFont;
            Text = title;
            ClientSize = new Size(460, 130);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var label = new Label { Location = new Point(14, 12), Size = new Size(432, 40), AutoEllipsis = true, UseMnemonic = false, Text = status };
            var bar = new ProgressBar { Location = new Point(14, 58), Size = new Size(432, 18), Style = ProgressBarStyle.Marquee };
            var button = new Button { Location = new Point(356, 90), Size = new Size(90, 28), Text = "Cancel" };
            button.Click += (s, e) => Close();
            Controls.AddRange(new Control[] { label, bar, button });
            CancelButton = button;
            timer.Tick += (s, e) => label.Text = status;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            timer.Start();
            try { await Task.Run(() => Work(text => status = text, cancel.Token)); }
            catch (Exception error) { Error = error; }
            finished = true;
            timer.Stop();
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing means cancel; the window goes once the job has stopped and tidied up.
            if (!finished)
            {
                e.Cancel = true;
                status = "Cancelling...";
                cancel.Cancel();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); cancel.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Shown when the program is opened directly.</summary>
    internal sealed class SetupForm : Form
    {
        public SetupForm()
        {
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = SystemFonts.MessageBoxFont;
            Text = "FolderLister";
            ClientSize = new Size(430, 150);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var label = new Label
            {
                Location = new Point(16, 14),
                Size = new Size(398, 76),
                Text = "Adds two commands to the right-click menu of folders and drives: list folder contents, and list archive contents.\n\n" +
                       "On Windows 11 they are under \"Show more options\"."
            };
            var add = new Button { Location = new Point(16, 104), Size = new Size(190, 30), Text = "Add to right-click menu" };
            var remove = new Button { Location = new Point(224, 104), Size = new Size(190, 30), Text = "Remove" };
            add.Click += (s, e) => Do(Installer.Install, "The right-click commands have been added.");
            remove.Click += (s, e) => Do(Installer.Uninstall, "FolderLister has been removed.");
            Controls.AddRange(new Control[] { label, add, remove });
        }

        private void Do(Action action, string done)
        {
            try
            {
                action();
                MessageBox.Show(this, done, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
