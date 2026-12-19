using System.Drawing;
using System.Windows.Forms;
using ReliableScheduler.Core;

namespace ReliableScheduler.Tray;

public sealed class DashboardForm : Form
{
    private readonly IpcClient _ipc;
    private readonly DataGridView _grid = new();
    private readonly Label _pill = UiTheme.MakePill("OFFLINE", UiTheme.ErrTint, UiTheme.ErrText);
    private readonly Label _detailLabel = new();
    private readonly Label _summaryLabel = new();
    private readonly Label _selectionName = new();
    private readonly Label _selectionState = new();
    private readonly Label _selectionSchedule = new();
    private readonly Label _selectionNext = new();
    private readonly Label _selectionLast = new();
    private readonly Label _selectionResult = new();
    private readonly Label _selectionProgram = new();
    private readonly Label _selectionPolicy = new();
    private readonly Button _btnPause = UiTheme.MakeButton("Pause", primary: true);
    private readonly Button _btnAdd = UiTheme.MakeButton("Add job", primary: true);
    private readonly Button _btnEdit = UiTheme.MakeButton("Edit job");
    private readonly Button _btnDelete = UiTheme.MakeButton("Delete job");
    private readonly Button _btnRunNow = UiTheme.MakeButton("Run now");
    private readonly Button _btnEnable = UiTheme.MakeButton("Disable job");
    private readonly Button _btnHistory = UiTheme.MakeButton("History");
    private readonly Button _btnRefresh = UiTheme.MakeButton("Refresh");
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 2_000 };
    private Guid? _selectedJobId;
    private bool _paused;
    private int _activeRuns;
    private bool _serviceReachable;
    private bool _refreshing;
    private JobSummary[] _lastJobs = [];
    private readonly Label _emptyLabel = new();
    private readonly ToolTip _tips = new();
    private bool _actionBusy;
    private readonly MetricTile _metricJobs = new("TOTAL JOBS", UiTheme.Accent);
    private readonly MetricTile _metricRunning = new("ACTIVE NOW", UiTheme.OkText);
    private readonly MetricTile _metricAttention = new("NEEDS ATTENTION", UiTheme.ErrText);
    private readonly MetricTile _metricNext = new("NEXT EXECUTION", UiTheme.WarnText);

    public DashboardForm(IpcClient ipc)
    {
        _ipc = ipc;
        Text = "Reliable Scheduler";
        Icon = UiIcons.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1040, 650);
        MinimumSize = new Size(980, 620);
        BackColor = UiTheme.PageBg;
        Font = UiTheme.Body;
        KeyPreview = true;
        KeyDown += DashboardKeyDown;
        UiTheme.ModernizeWindow(this);

        BuildUi();

        _refreshTimer.Tick += async (_, _) => await RefreshAsync();
        _refreshTimer.Start();
        Load += async (_, _) => await RefreshAsync();
    }

    private void BuildUi()
    {
        // ---- header: title, status pill, detail, Pause ----
        var header = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = UiTheme.CardBg };

        var title = new Label
        {
            Text = "Reliable Scheduler",
            AutoSize = true,
            Font = UiTheme.Title,
            ForeColor = UiTheme.Text,
            Location = new Point(24, 22),
        };
        header.Controls.Add(title);
        header.Controls.Add(new Label
        {
            Text = "TASKS AND AUTOMATION",
            AutoSize = true,
            Font = UiTheme.Caption,
            ForeColor = UiTheme.Accent,
            Location = new Point(26, 9),
        });

        _pill.Location = new Point(24, 58);
        header.Controls.Add(_pill);

        _detailLabel.AutoSize = false;
        _detailLabel.ForeColor = UiTheme.TextMuted;
        _detailLabel.Font = UiTheme.Small;
        _detailLabel.Location = new Point(150, 61);
        _detailLabel.Size = new Size(520, 22);
        _detailLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _detailLabel.AutoEllipsis = true;
        _detailLabel.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(_detailLabel);

        header.Controls.Add(_btnPause);
        _btnPause.Location = new Point(910, 21);
        _btnPause.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnPause.Click += async (_, _) => await TogglePauseAsync();
        header.Resize += (_, _) =>
        {
            _btnPause.Left = header.ClientSize.Width - _btnPause.Width - 28;
            _detailLabel.Width = Math.Max(100, _btnPause.Left - _detailLabel.Left - 24);
        };

        // ---- toolbar: two grouped action sets ----
        var toolbar = new Panel { Dock = DockStyle.Top, Height = 62, BackColor = UiTheme.PageBg };
        var managePanel = ButtonGroup("MANAGE JOBS", _btnAdd, _btnEdit, _btnDelete);
        var runPanel = ButtonGroup("RUN AND INSPECT", _btnRunNow, _btnEnable, _btnHistory, _btnRefresh);
        var groups = new FlowLayoutPanel
        {
            Location = new Point(24, 6),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
        };
        groups.Controls.Add(managePanel);
        groups.Controls.Add(UiTheme.MakeSeparator(40));
        groups.Controls.Add(runPanel);
        toolbar.Controls.Add(groups);

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 96,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = UiTheme.PageBg,
            Padding = new Padding(24, 2, 24, 6),
        };
        for (var i = 0; i < 4; i++) metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        var tiles = new[] { _metricJobs, _metricRunning, _metricAttention, _metricNext };
        for (var i = 0; i < tiles.Length; i++)
        {
            var slot = new Panel { Dock = DockStyle.Fill, Padding = new Padding(i == 0 ? 0 : 5, 0, i == 3 ? 0 : 5, 0) };
            tiles[i].Dock = DockStyle.Fill;
            slot.Controls.Add(tiles[i]);
            metrics.Controls.Add(slot, i, 0);
        }

        // ---- jobs grid inside a rounded card ----
        _grid.AutoGenerateColumns = false; // only the hand-built columns; prevents duplicate Id/Summary columns
        UiTheme.ApplyGridTheme(_grid);
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.CellFormatting += Grid_CellFormatting;
        _grid.SelectionChanged += (_, _) => { UpdateButtonStates(); UpdateSelectionDetails(); };
        _grid.CellDoubleClick += async (_, _) => await EditJobAsync(SelectedJob());
        _grid.Columns.Add(MakeCol("colName", "Name", "Name", fill: true));
        _grid.Columns.Add(MakeCol("colSchedule", "Schedule", "Schedule", 110));
        _grid.Columns.Add(MakeCol("colNext", "Next run", "NextRun", 120));
        _grid.Columns.Add(MakeCol("colResult", "Last result", "Result", 90, center: true));
        _grid.Columns.Add(MakeCol("colLastRun", "Last run", "LastRun", 120));
        _grid.Columns.Add(MakeCol("colEnabled", "Enabled", "Enabled", 65, center: true));

        var gridCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(1) };
        _grid.Dock = DockStyle.Fill;
        gridCard.Controls.Add(_grid);
        _emptyLabel.Dock = DockStyle.Fill;
        _emptyLabel.TextAlign = ContentAlignment.MiddleCenter;
        _emptyLabel.Font = UiTheme.CardTitle;
        _emptyLabel.ForeColor = UiTheme.TextMuted;
        _emptyLabel.BackColor = UiTheme.CardBg;
        _emptyLabel.Visible = false;
        gridCard.Controls.Add(_emptyLabel);

        var details = new GroupBox
        {
            Text = "Selected job",
            Dock = DockStyle.Fill,
            Font = UiTheme.BodyBold,
            BackColor = UiTheme.PageBg,
            Padding = new Padding(10, 8, 10, 10),
        };
        var detailRows = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(8, 8, 8, 0),
        };
        _selectionName.Font = UiTheme.CardTitle;
        _selectionName.ForeColor = UiTheme.Text;
        AddDetail(detailRows, _selectionName, 28, heading: true);
        AddDetail(detailRows, _selectionState, 24);
        AddDetail(detailRows, _selectionSchedule, 36);
        AddDetail(detailRows, _selectionNext, 26);
        AddDetail(detailRows, _selectionLast, 26);
        AddDetail(detailRows, _selectionResult, 26);
        AddDetail(detailRows, _selectionProgram, 45);
        AddDetail(detailRows, _selectionPolicy, 36);
        details.Controls.Add(detailRows);

        var workspace = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.PageBg,
        };
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        var listSlot = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 7, 0) };
        listSlot.Controls.Add(gridCard);
        var detailSlot = new Panel { Dock = DockStyle.Fill, Padding = new Padding(7, 0, 0, 0) };
        detailSlot.Controls.Add(details);
        workspace.Controls.Add(listSlot, 0, 0);
        workspace.Controls.Add(detailSlot, 1, 0);

        var gridWrap = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PageBg, Padding = new Padding(24, 2, 24, 6) };
        gridWrap.Controls.Add(workspace);
        var section = new Panel { Dock = DockStyle.Top, Height = 25, BackColor = UiTheme.PageBg };
        section.Controls.Add(new Label
        {
            Text = "SCHEDULED JOBS",
            AutoSize = true,
            Font = UiTheme.Caption,
            ForeColor = UiTheme.Accent,
            Location = new Point(2, 5),
        });
        section.Controls.Add(new Label
        {
            Text = "Double-click a job to edit",
            AutoSize = true,
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(700, 5),
        });
        gridWrap.Controls.Add(section);

        // ---- bottom summary ----
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 30, BackColor = UiTheme.PageBg };
        _summaryLabel.AutoSize = true;
        _summaryLabel.ForeColor = UiTheme.TextMuted;
        _summaryLabel.Font = UiTheme.Small;
        _summaryLabel.Location = new Point(24, 6);
        bottom.Controls.Add(_summaryLabel);

        // dock order: fill first, then bottom, then top panels (later-added docks first)
        Controls.Add(gridWrap);
        Controls.Add(bottom);
        Controls.Add(metrics);
        Controls.Add(toolbar);
        Controls.Add(header);

        _btnAdd.Click += async (_, _) => await EditJobAsync(null);
        _btnEdit.Click += async (_, _) => await EditJobAsync(SelectedJob());
        _btnDelete.Click += async (_, _) => await DeleteSelectedAsync();
        _btnRunNow.Click += async (_, _) => await RunSelectedNowAsync();
        _btnEnable.Click += async (_, _) => await ToggleSelectedEnabledAsync();
        _btnHistory.Click += (_, _) => OpenHistory();
        _btnRefresh.Click += async (_, _) => await RefreshAsync();
        UiIcons.Apply(_btnAdd, "add");
        UiIcons.Apply(_btnEdit, "edit");
        UiIcons.Apply(_btnDelete, "delete");
        UiIcons.Apply(_btnRunNow, "run");
        UiIcons.Apply(_btnEnable, "disable");
        UiIcons.Apply(_btnHistory, "history");
        UiIcons.Apply(_btnRefresh, "refresh");
        UiIcons.Apply(_btnPause, "pause");
        _tips.SetToolTip(_btnAdd, "Create a scheduled job");
        _tips.SetToolTip(_btnEdit, "Edit the selected job");
        _tips.SetToolTip(_btnDelete, "Delete the selected job after confirmation");
        _tips.SetToolTip(_btnRunNow, "Run the selected job once immediately");
        _tips.SetToolTip(_btnHistory, "Inspect attempts and logs for the selected job");
    }

    private static Panel ButtonGroup(string caption, params Button[] buttons)
    {
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
        };
        panel.Controls.Add(UiTheme.MakeCaption(caption));
        var row = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 3, 0, 0),
        };
        foreach (var b in buttons) row.Controls.Add(b);
        panel.Controls.Add(row);
        return panel;
    }

    private static DataGridViewTextBoxColumn MakeCol(string name, string header, string dataProperty, int width = 0, bool fill = false, bool center = false)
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
        if (_grid.Columns[e.ColumnIndex].Name != "colResult" || e.Value is not string text) return;
        (e.CellStyle.BackColor, e.CellStyle.ForeColor) = text switch
        {
            "SUCCESS" => (UiTheme.OkTint, UiTheme.OkText),
            "FAILED" => (UiTheme.ErrTint, UiTheme.ErrText),
            "TIMEOUT" => (UiTheme.TimeoutTint, UiTheme.TimeoutText),
            "RUNNING" => (UiTheme.RunTint, UiTheme.WarnText),
            "SKIPPED" => (UiTheme.SkipTint, UiTheme.TextMuted),
            "INTERRUPTED" => (UiTheme.IntTint, UiTheme.Text),
            _ => (UiTheme.CardBg, UiTheme.TextMuted),
        };
    }

    private JobSummary? SelectedJob()
    {
        if (_grid.CurrentRow?.DataBoundItem is JobRow row) return row.Summary;
        return null;
    }

    private async Task RefreshAsync()
    {
        if (_refreshing || IsDisposed) return;
        _refreshing = true;
        try { await RefreshCoreAsync(); }
        finally { _refreshing = false; if (!IsDisposed) UpdateButtonStates(); }
    }

    private async Task RefreshCoreAsync()
    {
        PingResult? status = null;
        JobSummary[] jobs = [];
        string? error = null;
        try
        {
            (status, jobs) = await Task.Run(() =>
            {
                var st = _ipc.Ping();
                var js = _ipc.ListJobs();
                return (st, js);
            });
            _serviceReachable = true;
            _paused = status.Paused;
            _lastJobs = jobs;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _serviceReachable = false;
            jobs = _lastJobs;
        }

        if (IsDisposed) return;

        _selectedJobId = SelectedJob()?.Job.Id;

        var firstVisible = _grid.FirstDisplayedScrollingRowIndex;
        var rows = jobs.Select(JobRow.From).ToList();
        _grid.DataSource = rows;
        _emptyLabel.Text = _serviceReachable
            ? "No jobs yet. Select Add to schedule your first job."
            : "Scheduler is offline. Start the service, then select Refresh.";
        _emptyLabel.Visible = rows.Count == 0;

        // Restore selection
        if (_selectedJobId is not null)
        {
            foreach (DataGridViewRow r in _grid.Rows)
            {
                if (r.DataBoundItem is JobRow jr && jr.Id == _selectedJobId)
                {
                    _grid.CurrentCell = r.Cells[0];
                    break;
                }
            }
        }

        if (firstVisible >= 0 && firstVisible < _grid.Rows.Count)
            _grid.FirstDisplayedScrollingRowIndex = firstVisible;

        // Status area
        if (status is not null)
        {
            _pill.Text = _paused ? "●  PAUSED" : "●  RUNNING";
            _pill.BackColor = _paused ? UiTheme.WarnTint : UiTheme.OkTint;
            _pill.ForeColor = _paused ? UiTheme.WarnText : UiTheme.OkText;
            var mode = status.Mode == "Service" ? "service" : "console";
            _detailLabel.Text = _paused
                ? $"Scheduler paused ({mode}) — schedules are not evaluated. Version {status.Version}"
                : $"Scheduler running ({mode}) — every tick checks due jobs. Version {status.Version}";
            if (status.LastTickUtc is { } tick) _detailLabel.Text += $" | Heartbeat {Math.Max(0, (DateTimeOffset.UtcNow - tick).TotalSeconds):F0}s ago";
            _tips.SetToolTip(_detailLabel, $"Rust worker | Reporting: {status.ReportStatus ?? "local only / not checked"} | Pending results: {status.PendingReports}");
            _btnPause.Text = _paused ? "Resume" : "Pause";
            UiIcons.Apply(_btnPause, _paused ? "resume" : "pause");
        }
        else
        {
            _pill.Text = "●  OFFLINE";
            _pill.BackColor = UiTheme.ErrTint;
            _pill.ForeColor = UiTheme.ErrText;
            _detailLabel.Text = $"Worker unreachable. Showing last known job state. {error}";
            _btnPause.Text = "Pause";
        }

        // Bottom summary
        var runningCount = jobs.Count(j => j.RunningNow);
        _activeRuns = runningCount;
        var attentionCount = jobs.Count(j => j.ValidationError is not null || j.Job.LastStatus is RunStatus.Failed or RunStatus.Timeout or RunStatus.Interrupted);
        _metricJobs.SetValue(jobs.Length.ToString());
        _metricRunning.SetValue(runningCount.ToString());
        _metricAttention.SetValue(attentionCount.ToString(), attentionCount == 0 ? UiTheme.OkText : UiTheme.ErrText);
        var soonest = jobs.Where(j => j.Job.Enabled && j.NextRunLocal is not null)
                           .Min(j => j.NextRunLocal);
        _metricNext.SetValue(soonest is null ? "--:--" : soonest.Value.ToString("HH:mm"));
        var reporting = status?.ReportStatus switch { "local only" => "Local only", "connected" => $"Reporting connected ({status?.PendingReports ?? 0} pending)", _ => $"Reporting pending ({status?.PendingReports ?? 0})" };
        _summaryLabel.Text = _serviceReachable
            ? $"Updated {DateTime.Now:HH:mm:ss}   |   {reporting}   |   Refresh every 2s   |   F5 refresh   |   Ctrl+N add job"
            : "Worker offline | Displayed values are from the last successful refresh | Use the tray menu to start the worker";

        UpdateButtonStates();
        UpdateSelectionDetails();
    }

    private static void AddDetail(TableLayoutPanel layout, Label label, int height, bool heading = false)
    {
        label.Dock = DockStyle.Fill;
        label.AutoEllipsis = true;
        label.Height = height;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.Font = heading ? UiTheme.CardTitle : UiTheme.Body;
        label.Margin = Padding.Empty;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.Controls.Add(label, 0, layout.RowCount++);
    }

    private void UpdateSelectionDetails()
    {
        var selected = SelectedJob();
        if (selected is null)
        {
            _selectionName.Text = "No job selected";
            _selectionState.Text = "Select a row to inspect its details.";
            _selectionSchedule.Text = _selectionNext.Text = _selectionLast.Text =
                _selectionResult.Text = _selectionProgram.Text = _selectionPolicy.Text = "";
            return;
        }
        var job = selected.Job;
        _selectionName.Text = job.Name;
        _selectionState.Text = selected.ValidationError is not null ? "Configuration needs review" : selected.RunningNow ? (selected.LastStatus?.ToString() ?? "Pending")
            : job.Enabled ? "Enabled" : "Disabled";
        _selectionState.ForeColor = selected.ValidationError is not null ? UiTheme.ErrText : selected.RunningNow ? UiTheme.WarnText
            : job.Enabled ? UiTheme.OkText : UiTheme.TextMuted;
        _selectionSchedule.Text = $"Schedule: {selected.ScheduleText}";
        _selectionNext.Text = $"Next run: {(selected.NextRunLocal is { } next && job.Enabled ? next.ToString("g") : "None")}";
        _selectionLast.Text = $"Last run: {(selected.LastRunLocal is { } last ? last.ToString("g") : "None")}";
        _selectionResult.Text = $"Last result: {(job.LastStatus?.ToString() ?? "None")}";
        _selectionResult.ForeColor = job.LastStatus switch
        {
            RunStatus.Success => UiTheme.OkText,
            RunStatus.Failed or RunStatus.Timeout => UiTheme.ErrText,
            RunStatus.Interrupted => UiTheme.WarnText,
            _ => UiTheme.TextMuted,
        };
        _selectionProgram.Text = $"Program: {job.ExePath}";
        _tips.SetToolTip(_selectionProgram, job.ExePath);
        _selectionPolicy.Text = $"Timeout {job.TimeoutSeconds}s   |   Retries {job.RetryAttempts}   |   {job.CatchUp}";
        if (selected.ValidationError is { } issue) {
            _selectionResult.Text = issue;
            _selectionResult.ForeColor = UiTheme.ErrText;
            _tips.SetToolTip(_selectionResult, issue);
        } else _tips.SetToolTip(_selectionResult, null);
    }

    private async void DashboardKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F5)
        {
            e.Handled = true;
            await RefreshAsync();
        }
        else if (e.Control && e.KeyCode == Keys.N)
        {
            e.Handled = true;
            await EditJobAsync(null);
        }
    }

    private void UpdateButtonStates()
    {
        var sel = SelectedJob();
        var has = _serviceReachable && !_actionBusy && sel is not null;
        _btnEdit.Enabled = has;
        _btnDelete.Enabled = has && !sel!.RunningNow;
        _btnRunNow.Enabled = has && !sel!.RunningNow && sel.ValidationError is null;
        _btnEnable.Enabled = has && (sel!.Job.Enabled || sel.ValidationError is null);
        _btnHistory.Enabled = has;
        _btnPause.Enabled = _serviceReachable && !_actionBusy;
        _btnAdd.Enabled = _serviceReachable && !_actionBusy;
        _btnRefresh.Enabled = !_refreshing && !_actionBusy;
        if (sel is not null)
        {
            _btnEnable.Text = sel.Job.Enabled ? "Disable job" : "Enable job";
            UiIcons.Apply(_btnEnable, sel.Job.Enabled ? "disable" : "enable");
        }
        _tips.SetToolTip(_btnRunNow, sel?.ValidationError ?? (sel?.RunningNow == true ? "This job already has pending or active work" : "Run the selected job once immediately"));
    }

    private async Task EditJobAsync(JobSummary? existing)
    {
        if (!_serviceReachable || _actionBusy) return;
        using var editor = new JobEditorForm(existing?.Job);
        if (editor.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _actionBusy = true; UpdateButtonStates();
            var saved = await Task.Run(() => _ipc.SaveJob(editor.Result!));
            await RefreshAsync();
            SelectJob(saved.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save job: {ex.Message}", "Reliable Scheduler", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { _actionBusy = false; UpdateButtonStates(); }
    }

    private async Task DeleteSelectedAsync()
    {
        var job = SelectedJob();
        if (job is null || job.RunningNow || _actionBusy) return;
        var runningNote = job.RunningNow
            ? "\n\nThis job is RUNNING right now — the active process will be left to finish."
            : "";
        var nextRunNote = job.Job.Enabled && job.NextRunLocal is not null
            ? $" Next run was scheduled for {job.NextRunLocal:yyyy-MM-dd HH:mm}."
            : "";
        var answer = MessageBox.Show(this,
            $"Delete job '{job.Job.Name}'? Run history is kept.{runningNote}{nextRunNote}",
            "Confirm delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        try
        {
            _actionBusy = true; UpdateButtonStates();
            await Task.Run(() => _ipc.DeleteJob(job.Job.Id));
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not delete job: {ex.Message}", "Reliable Scheduler", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { _actionBusy = false; UpdateButtonStates(); }
    }

    private async Task RunSelectedNowAsync()
    {
        var job = SelectedJob();
        if (job is null || job.RunningNow || _actionBusy) return;
        if ((!job.Job.Enabled || _paused) && MessageBox.Show(this,
            $"{job.Job.Name} is {(job.Job.Enabled ? "paused" : "disabled")}. Run it once anyway?",
            "Confirm manual run", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            _actionBusy = true; UpdateButtonStates();
            await Task.Run(() => _ipc.RunNow(job.Job.Id));
            await RefreshAsync();
            using var history = new RunHistoryForm(job.Job, _ipc);
            history.ShowDialog(this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not start job: {ex.Message}", "Reliable Scheduler", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _actionBusy = false; UpdateButtonStates(); }
    }

    private async Task ToggleSelectedEnabledAsync()
    {
        var job = SelectedJob();
        if (job is null || _actionBusy) return;
        try
        {
            _actionBusy = true; UpdateButtonStates();
            var target = !job.Job.Enabled;
            await Task.Run(() => _ipc.SetEnabled(job.Job.Id, target));
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not update job: {ex.Message}", "Reliable Scheduler", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _actionBusy = false; UpdateButtonStates(); }
    }

    private async Task TogglePauseAsync()
    {
        if (_actionBusy || !_serviceReachable) return;
        _actionBusy = true;
        UpdateButtonStates();
        try
        {
            var current = await Task.Run(() => _ipc.Ping());
            if (current.Paused != _paused)
            {
                await RefreshAsync();
                return;
            }
            if (!current.Paused)
            {
                _activeRuns = await Task.Run(() => _ipc.ListJobs().Count(job => job.RunningNow));
                var message = "Pause the scheduler?\n\nNew scheduled runs will not start until you resume. Manual runs and retries can still execute. " +
                    "Jobs already running will continue. Missed slots will follow each job's catch-up policy after resume.";
                if (_activeRuns > 0) message += $"\n\n{_activeRuns} job(s) are running now.";
                if (MessageBox.Show(this, message, "Pause scheduler",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }
            await Task.Run(() => _ipc.SetPaused(!current.Paused));
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Reliable Scheduler", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _actionBusy = false; UpdateButtonStates(); }
    }

    private void OpenHistory()
    {
        var job = SelectedJob();
        if (job is null) return;
        using var history = new RunHistoryForm(job.Job, _ipc);
        history.ShowDialog(this);
    }

    private void SelectJob(Guid id)
    {
        foreach (DataGridViewRow r in _grid.Rows)
        {
            if (r.DataBoundItem is JobRow jr && jr.Id == id)
            {
                _grid.CurrentCell = r.Cells[0];
                return;
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _refreshTimer.Stop();
        _refreshTimer.Dispose();
        _tips.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>Row DTO for the grid.</summary>
    public sealed class JobRow
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public string Schedule { get; init; } = "";
        public string NextRun { get; init; } = "";
        public string Result { get; init; } = "";
        public string LastRun { get; init; } = "";
        public string Enabled { get; init; } = "";
        public JobSummary Summary { get; init; } = null!;

        public static JobRow From(JobSummary s)
        {
            static string Fmt(DateTimeOffset? t) => t?.ToString("yyyy-MM-dd HH:mm") ?? "—";
            return new JobRow
            {
                Id = s.Job.Id,
                Name = s.Job.Name,
                Schedule = s.ScheduleText,
                NextRun = s.Job.Enabled ? Fmt(s.NextRunLocal) : "—",
                Result = s.ValidationError is not null ? "NEEDS REVIEW" : s.Job.LastStatus?.ToString().ToUpperInvariant() ?? "-",
                LastRun = Fmt(s.LastRunLocal),
                Enabled = s.Job.Enabled ? "Yes" : "No",
                Summary = s,
            };
        }
    }
}
