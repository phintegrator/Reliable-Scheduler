using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using ReliableScheduler.Core;

namespace ReliableScheduler.Tray;

public sealed class RunHistoryForm : Form
{
    private readonly JobDefinition _job;
    private readonly IpcClient _ipc;
    private readonly DataGridView _grid = new();
    private readonly List<RunRow> _rows = new();
    private bool _loading;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 2000 };
    private readonly Label _hint = new();

    public RunHistoryForm(JobDefinition job, IpcClient ipc)
    {
        _job = job;
        _ipc = ipc;
        Text = $"Run history — {job.Name}";
        Icon = UiIcons.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(960, 520);
        MinimumSize = new Size(700, 360);
        BackColor = UiTheme.PageBg;
        Font = UiTheme.Body;
        UiTheme.ModernizeWindow(this);

        // ---- header: job identity + Refresh (right) ----
        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = UiTheme.CardBg };
        header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = UiTheme.CardBorder });
        var title = new Label
        {
            Text = "Run history",
            AutoSize = true,
            Font = UiTheme.DialogTitle,
            ForeColor = UiTheme.Text,
            Location = new Point(22, 12),
        };
        header.Controls.Add(title);
        var jobLabel = new Label
        {
            Text = $"{job.Name}  ·  {ScheduleDescriber.Describe(job.Schedule)}  ·  {(job.Enabled ? "enabled" : "disabled")}",
            AutoSize = false,
            AutoEllipsis = true,
            Font = UiTheme.Small,
            ForeColor = UiTheme.TextMuted,
            Location = new Point(24, 46),
            Size = new Size(640, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        header.Controls.Add(jobLabel);
        var btnRefresh = UiTheme.MakeButton("Refresh");
        UiIcons.Apply(btnRefresh, "refresh");
        header.Controls.Add(btnRefresh);
        btnRefresh.Location = new Point(header.Width - btnRefresh.Width - 22, 18);
        btnRefresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnRefresh.Click += async (_, _) => await LoadAsync();
        header.Resize += (_, _) => jobLabel.Width = Math.Max(120, btnRefresh.Left - jobLabel.Left - 16);

        // ---- grid ----
        _grid.AutoGenerateColumns = false;
        UiTheme.ApplyGridTheme(_grid);
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.CellFormatting += Grid_CellFormatting;
        _grid.CellDoubleClick += Grid_DoubleClick;
        _grid.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                await ShowRunDetailsAsync();
            }
            else if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                await LoadAsync();
            }
        };
        _grid.Columns.Add(Col("colSlot", "Scheduled for", "Slot", 140));
        _grid.Columns.Add(Col("colStarted", "Started", "Started", 140));
        _grid.Columns.Add(Col("colFinished", "Finished", "Finished", 140));
        _grid.Columns.Add(Col("colStatus", "Status", "Status", 100, center: true));
        _grid.Columns.Add(Col("colExit", "Exit code", "Exit", 75, center: true));
        _grid.Columns.Add(Col("colAttempts", "Attempts", "Attempts", 75, center: true));
        _grid.Columns.Add(Col("colDetail", "Detail", "Detail", fill: true));

        // ---- grid inside a rounded card ----
        var gridCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(8) };
        _grid.Dock = DockStyle.Fill;
        gridCard.Controls.Add(_grid);
        var gridWrap = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PageBg, Padding = new Padding(20, 10, 20, 8) };
        gridWrap.Controls.Add(gridCard);

        // ---- bottom hint strip ----
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 34, BackColor = UiTheme.PageBg };
        _hint.Text = "Last 200 runs · Enter or double-click a run for attempt details and captured output · F5 refresh";
        _hint.AutoSize = true;
        _hint.Font = UiTheme.Small;
        _hint.ForeColor = UiTheme.TextMuted;
        _hint.Location = new Point(24, 10);
        bottom.Controls.Add(_hint);

        Controls.Add(gridWrap);
        Controls.Add(bottom);
        Controls.Add(header);

        Load += async (_, _) => await LoadAsync();
        _refresh.Tick += async (_, _) => await LoadAsync();
        _refresh.Start();
        FormClosed += (_, _) => { _refresh.Stop(); _refresh.Dispose(); };
    }

    private static DataGridViewTextBoxColumn Col(string name, string header, string dataProperty, int width = 0, bool fill = false, bool center = false)
    {
        var col = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            DataPropertyName = dataProperty,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        };
        if (center) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        if (fill) col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        else { col.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; col.Width = width; }
        return col;
    }

    private void Grid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (_grid.Columns[e.ColumnIndex].Name != "colStatus") return;
        (e.CellStyle.BackColor, e.CellStyle.ForeColor) = e.Value switch
        {
            "Success" => (UiTheme.OkTint, UiTheme.OkText),
            "Failed" => (UiTheme.ErrTint, UiTheme.ErrText),
            "Timeout" => (UiTheme.TimeoutTint, UiTheme.TimeoutText),
            "Running" or "Queued" or "RetryWaiting" => (UiTheme.RunTint, UiTheme.WarnText),
            "Skipped" => (UiTheme.SkipTint, UiTheme.TextMuted),
            "Interrupted" => (UiTheme.IntTint, UiTheme.Text),
            _ => (UiTheme.CardBg, UiTheme.Text),
        };
    }

    private async void Grid_DoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        await ShowRunDetailsAsync(e.RowIndex);
    }

    private async Task ShowRunDetailsAsync(int? rowIndex = null)
    {
        var index = rowIndex ?? _grid.CurrentRow?.Index ?? -1;
        if (index < 0 || index >= _rows.Count) return;
        var run = _rows[index].Run;
        try
        {
            var attempts = await Task.Run(() => _ipc.GetAttempts(run.Id));
            using var detail = new Form
            {
                Text = $"Execution details — {_job.Name}",
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(900, 580),
                MinimumSize = new Size(680, 420),
                Font = UiTheme.Body,
                Icon = UiIcons.AppIcon,
                KeyPreview = true,
            };
            UiTheme.ModernizeWindow(detail);

            var header = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = UiTheme.CardBg };
            header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = UiTheme.CardBorder });
            var runTitle = new Label
            {
                Text = $"{run.Status} · {run.Trigger}",
                AutoSize = true,
                Font = UiTheme.DialogTitle,
                ForeColor = run.Status switch
                {
                    RunStatus.Success => UiTheme.OkText,
                    RunStatus.Failed or RunStatus.Timeout => UiTheme.ErrText,
                    RunStatus.Interrupted => UiTheme.WarnText,
                    _ => UiTheme.Accent,
                },
                Location = new Point(20, 14),
            };
            header.Controls.Add(runTitle);
            var runSummary = new Label
            {
                Text = $"{run.Id.ToString()[..Math.Min(8, run.Id.ToString().Length)]}  ·  {run.Attempts} attempt(s)  ·  {run.Detail}",
                AutoEllipsis = true,
                Font = UiTheme.Small,
                ForeColor = UiTheme.TextMuted,
                Location = new Point(22, 48),
                Size = new Size(840, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            header.Controls.Add(runSummary);

            var output = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 10),
                BorderStyle = BorderStyle.None,
                BackColor = UiTheme.CardBg,
                ForeColor = UiTheme.Text,
            };
            output.Text = attempts.Length == 0 ? "No process attempt has been recorded yet." : string.Join(Environment.NewLine + Environment.NewLine, attempts.Select(a =>
                $"Attempt {a.Attempt}: {a.Status} | Exit {a.ExitCode?.ToString() ?? "pending"}{Environment.NewLine}" +
                $"Started {a.StartedUtc.ToLocalTime():G} | Finished {a.FinishedUtc?.ToLocalTime().ToString("G") ?? "pending"}{Environment.NewLine}" +
                $"STDOUT{Environment.NewLine}{a.Stdout}{Environment.NewLine}STDERR{Environment.NewLine}{a.Stderr}"));

            var body = new Card { Dock = DockStyle.Fill, Padding = new Padding(12) };
            body.Controls.Add(output);
            var bodyWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 8), BackColor = UiTheme.PageBg };
            bodyWrap.Controls.Add(body);

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = UiTheme.PageBg, Padding = new Padding(20, 10, 20, 10) };
            var btnCopy = UiTheme.MakeButton("Copy logs", primary: true);
            btnCopy.Click += (_, _) =>
            {
                if (output.TextLength > 0) Clipboard.SetText(output.Text);
                btnCopy.Text = "Copied";
            };
            var btnClose = UiTheme.MakeButton("Close");
            btnClose.DialogResult = DialogResult.OK;
            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
            };
            actions.Controls.Add(btnClose);
            actions.Controls.Add(btnCopy);
            footer.Controls.Add(actions);

            detail.Controls.Add(bodyWrap);
            detail.Controls.Add(footer);
            detail.Controls.Add(header);
            detail.CancelButton = btnClose;
            detail.Shown += (_, _) => { output.SelectionStart = 0; output.SelectionLength = 0; };
            detail.Resize += (_, _) => runSummary.Width = Math.Max(120, detail.ClientSize.Width - runSummary.Left - 20);
            detail.ShowDialog(this);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to retrieve execution details", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private async Task LoadAsync()
    {
        if (_loading || IsDisposed) return;
        _loading = true;
        try
        {
            var runs = await Task.Run(() => _ipc.GetRuns(_job.Id, 200));
            if (IsDisposed) return;
            var selectedId = (_grid.CurrentRow?.DataBoundItem as RunRow)?.Run.Id;
            _rows.Clear();
            foreach (var r in runs) _rows.Add(RunRow.From(r));
            _grid.DataSource = null;
            _grid.DataSource = _rows;
            _grid.ClearSelection();
            if (selectedId is { } id) foreach (DataGridViewRow row in _grid.Rows) if ((row.DataBoundItem as RunRow)?.Run.Id == id) { row.Selected = true; _grid.CurrentCell = row.Cells[0]; break; }
            _hint.Text = $"Updated {DateTime.Now:HH:mm:ss} · Last 200 runs · Enter or double-click a run for attempt details and captured output · F5 refresh";
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _hint.Text = $"Could not refresh runs: {ex.Message}";
        }
        finally { _loading = false; }
    }

    public sealed class RunRow
    {
        public string Slot { get; init; } = "";
        public string Started { get; init; } = "";
        public string Finished { get; init; } = "";
        public string Status { get; init; } = "";
        public string Exit { get; init; } = "";
        public int Attempts { get; init; }
        public string Detail { get; init; } = "";
        public RunRecord Run { get; init; } = null!;

        public static RunRow From(RunRecord r)
        {
            static string Fmt(DateTimeOffset? t) => t?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—";
            var duration = r.StartedUtc is { } s && r.FinishedUtc is { } f
                ? $" ({(f - s).TotalSeconds:F0}s)"
                : "";
            return new RunRow
            {
                Slot = Fmt(r.ScheduledForUtc),
                Started = Fmt(r.StartedUtc),
                Finished = Fmt(r.FinishedUtc),
                Status = r.Status.ToString(),
                Exit = r.ExitCode?.ToString() ?? "—",
                Attempts = r.Attempts,
                Detail = r.Status == RunStatus.RetryWaiting && r.RetryAtUtc is { } retry ? $"Retry at {retry.ToLocalTime():HH:mm:ss}" : r.Detail + duration,
                Run = r,
            };
        }
    }
}
