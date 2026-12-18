using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TabTDownloader
{
    internal sealed class Program : Form
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Program());
        }

        private readonly TextBox user = new TextBox();
        private readonly TextBox password = new TextBox { UseSystemPasswordChar = true };
        private readonly TextBox diest = new TextBox();
        private readonly NumericUpDown limit = new NumericUpDown { Minimum = 2, Maximum = 1000, Value = 25 };
        private readonly CheckBox opponents = new CheckBox { Text = "Also fetch opponents’ rosters (more requests)", AutoSize = true };
        private readonly Button start = new Button { Text = "Log in and resume", AutoSize = true };
        private readonly Button stop = new Button { Text = "Stop", Enabled = false, AutoSize = true };
        private readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private readonly string root;
        private CancellationTokenSource? run;

        private Program()
        {
            Text = "ScoreSheet  |  TabT fixture downloader";
            Font = new Font("Segoe UI", 10);
            MinimumSize = new Size(680, 600);
            ClientSize = new Size(760, 640);
            StartPosition = FormStartPosition.CenterScreen;
            var repo = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (repo != null && !File.Exists(Path.Combine(repo.FullName, "src", "gui", "PieterP.ScoreSheet.sln")))
                repo = repo.Parent;
            root = repo == null ? "" : Path.Combine(repo.FullName, "fixtures", "TabT");

            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(panel);
            void Row(string caption, Control control)
            {
                var row = panel.RowCount++;
                panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                panel.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                control.Dock = DockStyle.Fill;
                panel.Controls.Add(control, 1, row);
            }

            Row("Current season", new Label { Text = "Sokah · Diest · Logis · Hasselt United · Rooigem", AutoSize = true });
            Row("VTTL account", user);
            Row("Password", password);
            Row("Diest club ID", diest);
            Row("", new Label { Text = "Leave blank to find Diest by name in the current club list.", AutoSize = true });
            Row("Max. calls this run", limit);
            Row("Extra data", opponents);
            var actions = new FlowLayoutPanel { AutoSize = true };
            actions.Controls.AddRange(new Control[] { start, stop });
            Row("", actions);
            panel.Controls.Add(log, 0, panel.RowCount++);
            panel.SetColumnSpan(log, 2);
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            log.Dock = DockStyle.Fill;

            start.Enabled = repo != null;
            Log(repo == null ? "Run from the repository build directory." : "Output: " + root);
            Log("Login uses one request. You can review quota before continuing.");
            Log("A fresh download uses 16 calls before rosters. Resume uses cached files.");
            start.Click += Start;
            stop.Click += (_, __) => run?.Cancel();
            FormClosing += (_, e) =>
            {
                if (run == null) return;
                e.Cancel = true;
                run.Cancel();
                Log("Waiting for the current request to finish. Close again once stopped.");
            };
        }

        private void Log(string message) => log.AppendText(message + Environment.NewLine);

        private async void Start(object sender, EventArgs args)
        {
            if (string.IsNullOrWhiteSpace(user.Text) || password.Text.Length == 0)
            {
                Log("Enter your username and password first.");
                return;
            }
            if (diest.Text.Contains("/"))
            {
                Log("Enter a club ID, or leave Diest blank for automatic lookup.");
                return;
            }
            start.Enabled = user.Enabled = password.Enabled = diest.Enabled = limit.Enabled = opponents.Enabled = false;
            stop.Enabled = true;
            run = new CancellationTokenSource();
            try
            {
                Directory.CreateDirectory(root);
                using var download = new Download(user.Text.Trim(), password.Text, (int)limit.Value, run.Token, Log);
                password.Clear();
                await download.Run(root, diest.Text.Trim(), opponents.Checked, quota =>
                    MessageBox.Show(this, quota + $"\nContinue with up to {limit.Value - 1} more requests?\n" +
                        "Quota units can differ from the request count.", "Confirm download",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            }
            catch (OperationCanceledException) { Log("Stopped. Completed files are available for reuse."); }
            catch (Exception ex) { Log("Stopped: " + ex.Message); }
            finally
            {
                run.Dispose();
                run = null;
                start.Enabled = user.Enabled = password.Enabled = diest.Enabled = limit.Enabled = opponents.Enabled = true;
                stop.Enabled = false;
            }
        }
    }
}
