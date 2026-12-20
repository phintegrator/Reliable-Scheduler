using System.Diagnostics;
using System.Windows.Forms;
using ReliableScheduler.Core;

namespace ReliableScheduler.Tray;

/// <summary>Tray icon owner: context menu, dashboard lifecycle, failure-notification polling.</summary>
public sealed class TrayAppContext : ApplicationContext
{
    private readonly IpcClient _ipc = new();
    private readonly EventWaitHandle _showRequest;
    private readonly System.Windows.Forms.Timer _showTimer = new() { Interval = 250 };
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _miPause;
    private readonly ToolStripMenuItem _miMute;
    private readonly ToolStripMenuItem _miAutostart;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private DashboardForm? _dashboard;
    private long _lastEventId;
    private bool _pauseBusy;
    private bool _polling;
    private bool _exiting;

    public TrayAppContext(EventWaitHandle showRequest)
    {
        _showRequest = showRequest;
        _showTimer.Tick += (_, _) =>
        {
            if (_showRequest.WaitOne(0)) OpenDashboard();
        };
        _showTimer.Start();
        _miPause = new ToolStripMenuItem("Pause scheduler") { Image = UiIcons.Get("pause") };
        _miPause.Click += async (_, _) => await TogglePauseAsync();

        _miMute = new ToolStripMenuItem("Mute failure notifications") { Image = UiIcons.Get("mute") };
        _miMute.Click += (_, _) =>
        {
            _miMute.Checked = !_miMute.Checked;
            Settings.NotificationsMuted = _miMute.Checked;
        };

        _miAutostart = new ToolStripMenuItem("Start tray with Windows") { Image = UiIcons.Get("startup") };
        _miAutostart.Click += (_, _) =>
        {
            try
            {
                _miAutostart.Checked = !_miAutostart.Checked;
                Settings.SetTrayAutostart(_miAutostart.Checked, Environment.ProcessPath ?? Application.ExecutablePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not update autostart: {ex.Message}", "Reliable Scheduler",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        _icon = new NotifyIcon
        {
            Icon = UiIcons.AppIcon,
            Text = "Reliable Scheduler",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _icon.DoubleClick += (_, _) => OpenDashboard();

        _miMute.Checked = Settings.NotificationsMuted;
        _miAutostart.Checked = Settings.TrayAutostart;
        _miAutostart.Enabled = ClientRuntime.Standalone;

        _pollTimer = new System.Windows.Forms.Timer { Interval = 15_000 };
        _pollTimer.Tick += async (_, _) => await PollAsync();
        _pollTimer.Start();
        _ = PollAsync();
    }

    private ContextMenuStrip BuildMenu()
    {
        var miOpen = new ToolStripMenuItem("Open dashboard");
        miOpen.Font = new Font(miOpen.Font, FontStyle.Bold);
        miOpen.Image = UiIcons.Get("dashboard");
        miOpen.Click += (_, _) => OpenDashboard();

        var miLogs = new ToolStripMenuItem("Open logs folder") { Image = UiIcons.Get("folder") };
        miLogs.Click += (_, _) =>
        {
            try
            {
                var logsDir = ClientRuntime.LogDirectory;
                Directory.CreateDirectory(logsDir);
                Process.Start("explorer.exe", logsDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open logs folder: {ex.Message}", "Reliable Scheduler",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var miImport = new ToolStripMenuItem("Import legacy jobs...");
        miImport.Click += async (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "Scheduler database (*.db)|*.db|All files (*.*)|*.*", InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ReliableScheduler") };
            if (picker.ShowDialog() != DialogResult.OK) return;
            try
            {
                var result = await Task.Run(() => _ipc.ImportLegacy(picker.FileName));
                var details = result.Issues.Length == 0 ? "" : "\n\n" + string.Join(Environment.NewLine, result.Issues);
                MessageBox.Show($"Imported {result.Added} disabled jobs for review. Skipped {result.Skipped} duplicate or invalid jobs.{details}", "Import complete", MessageBoxButtons.OK, result.Issues.Length > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Import failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var miStart = new ToolStripMenuItem(ClientRuntime.Standalone ? "Start execution worker" : "Start Windows service");
        miStart.Click += async (_, _) =>
        {
            try
            {
                try { await Task.Run(() => _ipc.Ping()); MessageBox.Show("Worker heartbeat confirmed. It is already running."); return; }
                catch (Exception) { }
                await Task.Run(ClientRuntime.StartWorker);
                MessageBox.Show("Worker startup requested. The dashboard will show its confirmed heartbeat when ready.", "Reliable Scheduler");
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Start failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var miStop = new ToolStripMenuItem(ClientRuntime.Standalone ? "Stop execution worker" : "Stop Windows service");
        miStop.Click += async (_, _) =>
        {
            if (MessageBox.Show("Stop the execution worker? Active commands may be interrupted. Queued runs remain saved and interruption policies apply on recovery.", "Stop worker", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { await Task.Run(ClientRuntime.StopWorker); MessageBox.Show("Stop requested. Check the dashboard for the worker's final status.", "Reliable Scheduler"); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Stop failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var miExit = new ToolStripMenuItem("Exit") { Image = UiIcons.Get("exit") };
        miExit.Click += (_, _) => ExitApp();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([miOpen, miLogs, miImport, new ToolStripSeparator(), miStart, miStop, _miPause, _miMute, _miAutostart, new ToolStripSeparator(), miExit]);
        UiTheme.ApplyMenuTheme(menu);
        return menu;
    }

    public void OpenDashboard()
    {
        if (_dashboard is null || _dashboard.IsDisposed)
        {
            _dashboard = new DashboardForm(_ipc);
            _dashboard.Show();
        }
        else
        {
            _dashboard.WindowState = FormWindowState.Normal;
            _dashboard.Activate();
        }
    }

    private async Task TogglePauseAsync()
    {
        if (_pauseBusy) return;
        _pauseBusy = true;
        _miPause.Enabled = false;
        try
        {
            var status = await Task.Run(() => _ipc.Ping());
            if (!status.Paused)
            {
                var active = await Task.Run(() => _ipc.ListJobs().Count(job => job.RunningNow));
                var message = "Pause the scheduler?\n\nNew scheduled runs will not start until you resume. " +
                    "Jobs already running will continue. Missed slots will follow each job's catch-up policy after resume.";
                if (active > 0) message += $"\n\n{active} job(s) are running now.";
                if (MessageBox.Show(message, "Pause scheduler", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            await Task.Run(() => _ipc.SetPaused(!status.Paused));
            _miPause.Text = status.Paused ? "Pause scheduler" : "Resume scheduler";
            _miPause.Image = UiIcons.Get(status.Paused ? "pause" : "resume");
        }
        catch (Exception ex)
        {
            ShowWarning(ex.Message);
        }
        finally
        {
            _pauseBusy = false;
            _miPause.Enabled = true;
        }
    }

    private static string TrayText(string text) => text.Length <= 120 ? text : text[..117] + "…";

    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var events = await Task.Run(() => _ipc.GetEvents(_lastEventId));
            if (_exiting) return;
            var muted = Settings.NotificationsMuted;
            foreach (var e in events)
            {
                if (e.Id > _lastEventId) _lastEventId = e.Id;
                if (muted || e.Severity is not ("Error" or "Warning")) continue;
                _icon.ShowBalloonTip(6000, "Reliable Scheduler", e.Message,
                    e.Severity == "Error" ? ToolTipIcon.Error : ToolTipIcon.Warning);
            }

            var status = await Task.Run(() => _ipc.Ping());
            if (_exiting) return;
            _miPause.Text = status.Paused ? "Resume scheduler" : "Pause scheduler";
            _miPause.Image = UiIcons.Get(status.Paused ? "resume" : "pause");
            _icon.Text = TrayText(status.Paused
                ? "Reliable Scheduler: paused"
                : $"Reliable Scheduler: running ({status.JobCount} job{(status.JobCount == 1 ? "" : "s")})");
        }
        catch
        {
            if (!_exiting) _icon.Text = "Reliable Scheduler: service unreachable";
        }
        finally { _polling = false; }
    }

    private void ShowWarning(string message)
    {
        _icon.ShowBalloonTip(5000, "Reliable Scheduler", message, ToolTipIcon.Warning);
    }

    private void ExitApp()
    {
        _exiting = true;
        _pollTimer.Stop();
        _pollTimer.Dispose();
        _showTimer.Stop();
        _showTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _dashboard?.Close();
        Application.Exit();
    }
}
