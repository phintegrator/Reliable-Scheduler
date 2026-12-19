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
                var logsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "ReliableScheduler", "logs");
                Directory.CreateDirectory(logsDir);
                Process.Start("explorer.exe", logsDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open logs folder: {ex.Message}", "Reliable Scheduler",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var miExit = new ToolStripMenuItem("Exit") { Image = UiIcons.Get("exit") };
        miExit.Click += (_, _) => ExitApp();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([miOpen, miLogs, new ToolStripSeparator(), _miPause, _miMute, _miAutostart, new ToolStripSeparator(), miExit]);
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

    private async Task PollAsync()
    {
        try
        {
            var events = await Task.Run(() => _ipc.GetEvents(_lastEventId));
            var muted = Settings.NotificationsMuted;
            foreach (var e in events)
            {
                if (e.Id > _lastEventId) _lastEventId = e.Id;
                if (muted || e.Severity is not ("Error" or "Warning")) continue;
                _icon.ShowBalloonTip(6000, "Reliable Scheduler", e.Message,
                    e.Severity == "Error" ? ToolTipIcon.Error : ToolTipIcon.Warning);
            }

            var status = await Task.Run(() => _ipc.Ping());
            _miPause.Text = status.Paused ? "Resume scheduler" : "Pause scheduler";
            _miPause.Image = UiIcons.Get(status.Paused ? "resume" : "pause");
            _icon.Text = status.Paused
                ? "Reliable Scheduler: paused"
                : $"Reliable Scheduler: running ({status.JobCount} job{(status.JobCount == 1 ? "" : "s")})";
        }
        catch
        {
            _icon.Text = "Reliable Scheduler: service unreachable";
        }
    }

    private void ShowWarning(string message)
    {
        _icon.ShowBalloonTip(5000, "Reliable Scheduler", message, ToolTipIcon.Warning);
    }

    private void ExitApp()
    {
        _pollTimer.Stop();
        _showTimer.Stop();
        _showTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _dashboard?.Close();
        Application.Exit();
    }
}
