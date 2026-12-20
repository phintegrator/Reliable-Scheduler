using System.Diagnostics;
using System.Net.Http;
using System.ServiceProcess;
using System.Text.Json;

namespace ReliableScheduler.Tray;

internal sealed class CadenceConnectionForm : Form
{
    private readonly TextBox _url = new() { Dock = DockStyle.Fill, Text = "http://127.0.0.1:3000", PlaceholderText = "https://cadence.example.com", AccessibleName = "Cadence server URL" };
    private readonly TextBox _key = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "cd_live_…", AccessibleName = "Agent execution key" };
    private readonly CheckBox _showKey = new() { Text = "Show key", AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
    private readonly Label _status = new() { Dock = DockStyle.Fill, Padding = new Padding(10), AutoEllipsis = false, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Connection status" };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false };
    private readonly Button _connect = UiTheme.MakeButton("Verify and connect", primary: true);
    private readonly Button _open = UiTheme.MakeButton("Open Cadence");
    private readonly Button _close = UiTheme.MakeButton("Close");
    private readonly string _config = Path.Combine(Path.GetDirectoryName(ClientRuntime.StateDirectory)!, "agent.json");

    public CadenceConnectionForm()
    {
        Text = "Cadence connection";
        Icon = UiIcons.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(580, 430);
        Font = UiTheme.Body;
        BackColor = UiTheme.PageBg;
        UiTheme.ModernizeWindow(this);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 14), ColumnCount = 1, RowCount = 9 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 8));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.Controls.Add(new Label
        {
            Text = "Connect this Windows service to your Cadence workspace to report local schedules, runs and alerts.",
            Dock = DockStyle.Fill,
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
        });
        layout.Controls.Add(new Label { Text = "Cadence server URL", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Font = UiTheme.BodyBold, ForeColor = UiTheme.Text });
        layout.Controls.Add(_url);
        layout.Controls.Add(new Label { Text = "Agent execution key", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Font = UiTheme.BodyBold, ForeColor = UiTheme.Text });
        layout.Controls.Add(_key);
        layout.Controls.Add(_showKey);
        layout.Controls.Add(_status);
        layout.Controls.Add(_progress);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
        buttons.Controls.Add(_connect);
        buttons.Controls.Add(_open);
        buttons.Controls.Add(_close);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        UiIcons.Apply(_connect, "refresh");
        UiIcons.Apply(_open, "run");
        UiIcons.Apply(_close, "cancel");
        AcceptButton = _connect;
        CancelButton = _close;
        _close.DialogResult = DialogResult.Cancel;
        _showKey.CheckedChanged += (_, _) => _key.UseSystemPasswordChar = !_showKey.Checked;
        UiTheme.ApplyInputTheme(this);
        try
        {
            using var current = JsonDocument.Parse(File.ReadAllText(_config));
            if (current.RootElement.TryGetProperty("url", out var url) && !string.IsNullOrEmpty(url.GetString())) _url.Text = url.GetString();
            var localOnly = current.RootElement.TryGetProperty("localOnly", out var local) && local.GetBoolean();
            SetStatus(localOnly ? "Local-only mode\r\nCreate an execution key in your workspace to enable reporting." : "Configuration saved\r\nChecking current reporting status…", UiTheme.WarnTint, UiTheme.WarnText);
            if (!localOnly) Shown += async (_, _) => await CheckCurrentAsync();
        }
        catch (Exception ex) { _status.Text = ex.Message; }
        _open.Click += (_, _) =>
        {
            if (TryUrl(out var url)) Process.Start(new ProcessStartInfo(url + "/dashboard/api-keys") { UseShellExecute = true });
        };
        _connect.Click += async (_, _) => await ConnectAsync();
    }

    private void SetStatus(string message, Color background, Color foreground)
    {
        _status.Text = message;
        _status.BackColor = background;
        _status.ForeColor = foreground;
        _status.AccessibleDescription = message;
    }

    private async Task CheckCurrentAsync()
    {
        try
        {
            var status = await Task.Run(() => new IpcClient().Ping());
            if (IsDisposed || !_connect.Enabled) return;
            var connected = status.ReportStatus == "connected";
            SetStatus(connected ? $"Reporting connected\r\n{status.PendingReports} pending run reports." : $"Configuration saved; reporting pending\r\n{status.ReportStatus}", connected ? UiTheme.OkTint : UiTheme.WarnTint, connected ? UiTheme.OkText : UiTheme.WarnText);
        }
        catch (Exception ex) { if (!IsDisposed && _connect.Enabled) SetStatus($"Worker unavailable\r\n{ex.Message}", UiTheme.ErrTint, UiTheme.ErrText); }
    }

    private bool TryUrl(out string url)
    {
        url = "";
        if (!Uri.TryCreate(_url.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            SetStatus("Invalid server URL\r\nEnter a valid HTTP or HTTPS URL.", UiTheme.ErrTint, UiTheme.ErrText);
            return false;
        }
        url = uri.AbsoluteUri.TrimEnd('/');
        return true;
    }

    private async Task ConnectAsync()
    {
        if (!TryUrl(out var url)) return;
        var key = _key.Text.Trim();
        if (!key.StartsWith("cd_live_", StringComparison.Ordinal)) { SetStatus("Invalid execution key\r\nPaste an Agent execution key from Cadence.", UiTheme.ErrTint, UiTheme.ErrText); _key.Focus(); return; }
        if (Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttp && !parsed.IsLoopback &&
            MessageBox.Show(this,
                "This server uses unencrypted HTTP. The Agent execution key will travel in plaintext and could be intercepted.\r\n\r\n" +
                "Use HTTPS for remote servers. Continue anyway?",
                "Unencrypted connection", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            SetStatus("Connection cancelled\r\nUse an HTTPS server URL for remote connections.", UiTheme.WarnTint, UiTheme.WarnText);
            return;
        }
        _connect.Enabled = _open.Enabled = _url.Enabled = _key.Enabled = _showKey.Enabled = _close.Enabled = false;
        ControlBox = false;
        _progress.Visible = true;
        _progress.MarqueeAnimationSpeed = 25;
        var saved = false;
        try
        {
            SetStatus("1 of 3 — Verifying credentials\r\nContacting Cadence and checking execution permissions…", SystemColors.Control, SystemColors.ControlText);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
            using var request = new HttpRequestMessage(HttpMethod.Get, url + "/api/agent/status");
            request.Headers.Add("x-api-key", key);
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Cadence rejected the connection ({(int)response.StatusCode}).");
            using var identity = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (identity.RootElement.GetProperty("scope").GetString() != "agent:execute") throw new InvalidOperationException("Unexpected server response.");
            var workspace = identity.RootElement.TryGetProperty("workspaceName", out var name) ? name.GetString() : identity.RootElement.GetProperty("workspaceId").GetString();
            SetStatus($"Credentials verified\r\nWorkspace: {workspace}. Awaiting your approval.", UiTheme.OkTint, UiTheme.OkText);
            if (MessageBox.Show(this, $"Connect to {workspace}? The service will restart, interrupting active jobs, and share local job names and run history with this workspace.", "Confirm workspace", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) { SetStatus("Connection cancelled\r\nExisting configuration is still active.", UiTheme.WarnTint, UiTheme.WarnText); return; }
            SetStatus("2 of 3 — Applying configuration\r\nSaving the verified connection and restarting the Windows service…", SystemColors.Control, SystemColors.ControlText);
            await Task.Run(() => ApplyConfiguration(url, key));
            saved = true;
            _key.Clear();
            SetStatus($"3 of 3 — Confirming reporting\r\nConfiguration saved for {workspace}. Waiting for the worker…", SystemColors.Control, SystemColors.ControlText);
            var deadline = DateTime.UtcNow.AddSeconds(40);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    var status = await Task.Run(() => new IpcClient().Ping());
                    if (status.ReportStatus == "connected")
                    {
                        var message = $"Connected to {workspace}.\r\nWindows service running. Reporting confirmed. Pending reports: {status.PendingReports}.";
                        SetStatus(message, UiTheme.OkTint, UiTheme.OkText);
                        MessageBox.Show(this, message, "Cadence connection confirmed", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
                catch (IpcClient.IpcException) { }
                await Task.Delay(1000);
            }
            var pendingMessage = $"Configuration saved for {workspace}.\r\nThe Windows service is running, but reporting has not yet been confirmed. Check the dashboard status; synchronization will retry automatically.";
            SetStatus(pendingMessage, UiTheme.WarnTint, UiTheme.WarnText);
            MessageBox.Show(this, pendingMessage, "Connection pending", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            var message = (saved ? "Configuration saved; verification failed." : "Connection setup failed.") + "\r\n" + ex.Message;
            SetStatus(message, UiTheme.ErrTint, UiTheme.ErrText);
            MessageBox.Show(this, message, "Cadence setup failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { _progress.Visible = false; _progress.MarqueeAnimationSpeed = 0; _connect.Enabled = _open.Enabled = _url.Enabled = _key.Enabled = _showKey.Enabled = _close.Enabled = true; ControlBox = true; }
    }

    private void ApplyConfiguration(string url, string key)
    {
        using var service = new ServiceController("ReliableSchedulerAgent");
        var previous = File.ReadAllBytes(_config);
        var staged = _config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var changed = false;
        try
        {
            File.WriteAllText(staged, JsonSerializer.Serialize(new { url, key, localOnly = false }));
            if (service.Status != ServiceControllerStatus.Stopped) service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(50));
            if (File.Exists(Path.Combine(ClientRuntime.StateDirectory, "pending-run.json")))
                throw new InvalidOperationException("A web run result is awaiting acknowledgement. Reconnect using the current key before changing it.");
            File.Replace(staged, _config, null);
            changed = true;
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
        }
        catch
        {
            service.Refresh();
            if (changed)
            {
                if (service.Status != ServiceControllerStatus.Stopped) service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(50));
                File.WriteAllBytes(staged, previous);
                File.Replace(staged, _config, null);
            }
            service.Refresh();
            if (service.Status == ServiceControllerStatus.Stopped) service.Start();
            throw;
        }
        finally { File.Delete(staged); }
    }
}
