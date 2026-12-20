using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using ReliableScheduler.Core;

namespace ReliableScheduler.Tray;

/// <summary>Add/edit dialog. Saving reschedules the job from "now" unless the schedule text is unchanged.</summary>
public sealed class JobEditorForm : Form
{
    public JobDefinition? Result { get; private set; }
    private readonly Button _btnSave = UiTheme.MakeButton("Save job", primary: true);
    private readonly Label _lblValidation = new()
    {
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = UiTheme.Small,
        ForeColor = UiTheme.TextMuted,
    };
    private readonly ToolTip _tips = new();

    private readonly JobDefinition? _existing;
    private readonly TextBox _txtName = new() { Width = 360, PlaceholderText = "e.g. Nightly backup" };
    private readonly CheckBox _chkEnabled = new() { Text = "Enabled", Checked = true, AutoSize = true };

    private readonly ComboBox _cboType = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly DateTimePicker _onceAt = MakeDateTimePicker("yyyy-MM-dd HH:mm");
    private readonly NumericUpDown _numInterval = new() { Minimum = 1, Maximum = 525600, Value = 60, Width = 100 };
    private readonly DateTimePicker _intervalFirst = MakeDateTimePicker("yyyy-MM-dd HH:mm");
    private readonly DateTimePicker _dailyAt = MakeDateTimePicker("HH:mm");
    private readonly DateTimePicker _weeklyAt = MakeDateTimePicker("HH:mm");
    private readonly Dictionary<DayOfWeek, CheckBox> _dayChecks = new();
    private readonly Dictionary<ScheduleType, Panel> _panels = new();

    private readonly TextBox _txtExe = new() { Width = 390, PlaceholderText = @"C:\Tools\backup.exe" };
    private readonly TextBox _txtArgs = new() { Width = 390, PlaceholderText = "Optional command arguments" };
    private readonly TextBox _txtWorkDir = new() { Width = 390, PlaceholderText = "Optional working folder" };
    private readonly NumericUpDown _numTimeout = new() { Minimum = 1, Maximum = 86_400, Value = 3600, Width = 110 };
    private readonly NumericUpDown _numRetries = new() { Minimum = 0, Maximum = 10, Value = 0, Width = 110 };
    private readonly NumericUpDown _numDelay = new() { Minimum = 0, Maximum = 86_400, Value = 60, Width = 110 };
    private readonly RadioButton _rbCatchUp = new() { Text = "Run missed runs once", Checked = true, AutoSize = true };
    private readonly RadioButton _rbSkip = new() { Text = "Skip missed runs", AutoSize = true };
    private readonly ComboBox _cboInterrupted = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };

    public JobEditorForm(JobDefinition? existing)
    {
        _existing = existing;
        Text = existing is null ? "Add job" : $"Edit job — {existing.Name}";
        Icon = UiIcons.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 700);
        BackColor = UiTheme.PageBg;
        Font = UiTheme.Body;
        UiTheme.ModernizeWindow(this);

        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = false,
            AutoScroll = true,
            Padding = new Padding(16, 14, 16, 4),
        };

        // --- General ---
        var general = MakeGroup("General", out var generalFlow);
        var generalTable = MakeTable();
        AddRow(generalTable, "Name:", _txtName, _chkEnabled);
        generalFlow.Controls.Add(generalTable);
        general.Height = 76;

        // --- Schedule ---
        var schedule = MakeGroup("Schedule", out var scheduleFlow);
        var scheduleTable = MakeTable();
        AddRow(scheduleTable, "Type:", _cboType);
        _cboType.Items.AddRange([ScheduleType.Once, ScheduleType.Interval, ScheduleType.Daily, ScheduleType.Weekly]);

        _panels[ScheduleType.Once] = MakePanel(
            Row("At:", _onceAt),
            Hint("Past times fire once on the next tick (catch-up)."));
        _panels[ScheduleType.Interval] = MakePanel(
            Row("Every", _numInterval, "minutes between runs"),
            Row("First run:", _intervalFirst));
        _panels[ScheduleType.Daily] = MakePanel(
            Row("At:", _dailyAt),
            Hint("Local time; DST-safe (skipped times shift forward, ambiguous times fire first)."));
        var weeklyFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
        {
            var cb = new CheckBox { Text = day.ToString()[..3], AutoSize = true, Margin = new Padding(2, 6, 2, 2) };
            _dayChecks[day] = cb;
            weeklyFlow.Controls.Add(cb);
        }
        _panels[ScheduleType.Weekly] = MakePanel(weeklyFlow, Row("At:", _weeklyAt));

        // Hidden panels must not take space: FlowLayoutPanel excludes invisible children,
        // TableLayoutPanel does not — so host them in a flow panel.
        var scheduleHost = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0),
        };
        foreach (var p in _panels.Values) { p.Visible = false; scheduleHost.Controls.Add(p); }
        scheduleTable.Controls.Add(scheduleHost, 0, scheduleTable.RowCount++);
        scheduleTable.SetColumnSpan(scheduleHost, 2);
        _cboType.SelectedIndexChanged += (_, _) => ShowSchedulePanel();
        scheduleFlow.Controls.Add(scheduleTable);
        schedule.Height = 132;

        // --- What to run ---
        var action = MakeGroup("What to run", out var actionFlow);
        var actionTable = MakeTable();
        AddRow(actionTable, "Program:", _txtExe, MakeBrowse(_txtExe, file: true));
        AddRow(actionTable, "Arguments:", _txtArgs);
        AddRow(actionTable, "Working dir:", _txtWorkDir, MakeBrowse(_txtWorkDir, file: false));
        actionFlow.Controls.Add(actionTable);
        action.Height = 140;

        // --- Reliability ---
        var reliability = MakeGroup("Reliability", out var reliabilityFlow);
        var reliabilityTable = MakeTable();
        AddRow(reliabilityTable, "Timeout:", _numTimeout, "seconds, then the process tree is killed");
        AddRow(reliabilityTable, "Retries:", _numRetries, "extra attempts after a failure");
        AddRow(reliabilityTable, "Retry delay:", _numDelay, "seconds between attempts");
        AddRow(reliabilityTable, "Catch-up:", _rbCatchUp, _rbSkip);
        _cboInterrupted.Items.AddRange(["Require review", "Retry after restart", "Skip interrupted run"]);
        _cboInterrupted.SelectedIndex = 0;
        AddRow(reliabilityTable, "Interrupted:", _cboInterrupted);
        reliabilityFlow.Controls.Add(reliabilityTable);
        reliability.Height = 192;

        root.Controls.Add(general);
        root.Controls.Add(schedule);
        root.Controls.Add(action);
        root.Controls.Add(reliability);

        // --- Footer: live validation + actions ---
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 58,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.PageBg,
            Padding = new Padding(16, 10, 16, 10),
            Margin = Padding.Empty,
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 224));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        var btnCancel = UiTheme.MakeButton("Cancel");
        btnCancel.DialogResult = DialogResult.Cancel;
        UiIcons.Apply(btnCancel, "cancel");
        var btnOk = _btnSave;
        UiIcons.Apply(btnOk, "save");
        btnOk.Click += (_, _) => Save();
        buttons.Controls.Add(btnCancel);
        buttons.Controls.Add(btnOk);
        footer.Controls.Add(_lblValidation, 0, 0);
        footer.Controls.Add(buttons, 1, 0);
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        Controls.Add(root);
        Controls.Add(footer);

        if (existing is not null) FillFrom(existing);
        else _cboType.SelectedIndex = 1; // interval
        ShowSchedulePanel();
        _txtName.TextChanged += (_, _) => UpdateSaveState();
        _txtExe.TextChanged += (_, _) => UpdateSaveState();
        _txtWorkDir.TextChanged += (_, _) => UpdateSaveState();
        _cboType.SelectedIndexChanged += (_, _) => UpdateSaveState();
        foreach (var day in _dayChecks.Values) day.CheckedChanged += (_, _) => UpdateSaveState();
        UpdateSaveState();
        UiTheme.ApplyInputTheme(this);
    }

    private static GroupBox MakeGroup(string title, out FlowLayoutPanel content)
    {
        var group = new GroupBox
        {
            Text = title,
            Width = 704,
            Height = 100,
            Font = UiTheme.CardTitle,
            ForeColor = UiTheme.Text,
            BackColor = UiTheme.CardBg,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 12),
        };
        content = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            WrapContents = false,
            Location = new Point(14, 25),
            Margin = Padding.Empty,
            Font = UiTheme.Body,
            BackColor = Color.Transparent,
        };
        group.Controls.Add(content);
        return group;
    }

    private static TableLayoutPanel MakeTable()
    {
        var t = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            Font = UiTheme.Body,
            Margin = new Padding(0),
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    /// <summary>Label-aligned row: fixed-width label cell + flow of controls (+ optional gray hint text).</summary>
    private static void AddRow(TableLayoutPanel t, string labelText, params object[] parts)
    {
        var row = t.RowCount++;
        var lbl = new Label
        {
            Text = labelText,
            AutoSize = false,
            Width = 108,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 8, 4, 2),
            ForeColor = UiTheme.Text,
        };
        t.Controls.Add(lbl, 0, row);

        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0),
        };
        foreach (var part in parts)
        {
            switch (part)
            {
                case Control c:
                    if (c.Margin == new Padding(3)) c.Margin = new Padding(0, 5, 12, 3);
                    flow.Controls.Add(UiTheme.WrapInput(c));
                    break;
                case string hint:
                    flow.Controls.Add(new Label
                    {
                        Text = hint,
                        AutoSize = true,
                        ForeColor = UiTheme.TextMuted,
                        Margin = new Padding(0, 9, 0, 0),
                    });
                    break;
            }
        }
        t.Controls.Add(flow, 1, row);
    }

    private static Panel MakePanel(params Control[] rows)
    {
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        foreach (var row in rows) panel.Controls.Add(row);
        return panel;
    }

    private static FlowLayoutPanel Row(params object[] parts)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        var first = true;
        foreach (var part in parts)
        {
            switch (part)
            {
                case string text when first:
                    row.Controls.Add(new Label { Text = text, AutoSize = false, Width = 110, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 6, 0, 0) });
                    break;
                case string text:
                    row.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = new Padding(4, 8, 0, 0) });
                    break;
                case Control ctl:
                    if (ctl.Margin == new Padding(3)) ctl.Margin = new Padding(0, 4, 12, 3);
                    row.Controls.Add(UiTheme.WrapInput(ctl));
                    break;
            }
            first = false;
        }
        return row;
    }

    private static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = UiTheme.TextMuted,
        Margin = new Padding(0, 2, 0, 0),
    };

    private static DateTimePicker MakeDateTimePicker(string format) => new()
    {
        Format = DateTimePickerFormat.Custom,
        CustomFormat = format,
        ShowUpDown = true,
        Width = 170,
        Value = DateTime.Now.AddHours(1),
    };

    private static Button MakeBrowse(TextBox target, bool file)
    {
        var btn = UiTheme.MakeButton("Browse…");
        btn.Click += (_, _) =>
        {
            if (file)
            {
                using var dlg = new OpenFileDialog { Title = "Select a program", CheckFileExists = true, Filter = "Programs and scripts (*.exe;*.cmd;*.bat;*.ps1)|*.exe;*.cmd;*.bat;*.ps1|All files (*.*)|*.*" };
                if (dlg.ShowDialog() == DialogResult.OK) target.Text = dlg.FileName;
            }
            else
            {
                using var dlg = new FolderBrowserDialog { Description = "Select the working folder" };
                if (dlg.ShowDialog() == DialogResult.OK) target.Text = dlg.SelectedPath;
            }
        };
        return btn;
    }

    private void ShowSchedulePanel()
    {
        if (_cboType.SelectedItem is not ScheduleType type) return;
        foreach (var (t, p) in _panels) p.Visible = t == type;
    }

    private void FillFrom(JobDefinition job)
    {
        _txtName.Text = job.Name;
        _chkEnabled.Checked = job.Enabled;
        _txtExe.Text = job.ExePath;
        _txtArgs.Text = job.Arguments;
        _txtWorkDir.Text = job.WorkingDirectory;
        _numTimeout.Value = Clamp(job.TimeoutSeconds, _numTimeout);
        _numRetries.Value = Clamp(job.RetryAttempts, _numRetries);
        _numDelay.Value = Clamp(job.RetryDelaySeconds, _numDelay);
        (_rbCatchUp.Checked, _rbSkip.Checked) = job.CatchUp == CatchUpPolicy.RunOnce ? (true, false) : (false, true);
        _cboInterrupted.SelectedIndex = (int)job.InterruptedRun;

        switch (job.Schedule)
        {
            case OnceSchedule once:
                _cboType.SelectedItem = ScheduleType.Once;
                _onceAt.Value = Clamp(once.AtUtc.LocalDateTime, _onceAt);
                break;
            case IntervalSchedule interval:
                _cboType.SelectedItem = ScheduleType.Interval;
                _numInterval.Value = Clamp(interval.IntervalMinutes, _numInterval);
                _intervalFirst.Value = Clamp((interval.FirstRunUtc ?? DateTimeOffset.UtcNow).LocalDateTime, _intervalFirst);
                break;
            case DailySchedule daily:
                _cboType.SelectedItem = ScheduleType.Daily;
                _dailyAt.Value = Clamp(DateTime.Today + daily.LocalTime.ToTimeSpan(), _dailyAt);
                break;
            case WeeklySchedule weekly:
                _cboType.SelectedItem = ScheduleType.Weekly;
                _weeklyAt.Value = Clamp(DateTime.Today + weekly.LocalTime.ToTimeSpan(), _weeklyAt);
                foreach (var (day, cb) in _dayChecks) cb.Checked = weekly.Days.Contains(day);
                break;
        }
    }

    private static decimal Clamp(int value, NumericUpDown n) => Math.Clamp((decimal)value, n.Minimum, n.Maximum);
    private static DateTime Clamp(DateTime value, DateTimePicker p) =>
        value < DateTimePicker.MinDateTime ? DateTimePicker.MinDateTime : (value > DateTimePicker.MaxDateTime ? DateTimePicker.MaxDateTime : value);

    private void UpdateSaveState()
    {
        var reason = string.IsNullOrWhiteSpace(_txtName.Text) ? "Enter a job name"
            : string.IsNullOrWhiteSpace(_txtExe.Text) ? "Choose a program"
            : !Path.IsPathRooted(_txtExe.Text.Trim()) ? "Use an absolute program path"
            : _txtWorkDir.Text.Trim().Length > 0 && !Directory.Exists(_txtWorkDir.Text.Trim())
                ? "Choose an existing working directory"
            : _cboType.SelectedItem is ScheduleType.Weekly && !_dayChecks.Values.Any(d => d.Checked)
                ? "Select at least one weekday"
            : null;
        _btnSave.Enabled = reason is null;
        _tips.SetToolTip(_btnSave, reason ?? "Save this job and its schedule");
        _lblValidation.Text = reason ?? "Ready to save. The schedule takes effect when you save.";
        _lblValidation.ForeColor = reason is null ? UiTheme.OkText : UiTheme.TextMuted;
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_txtName.Text))
        {
            MessageBox.Show(this, "Please enter a job name.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(_txtExe.Text))
        {
            MessageBox.Show(this, "Please choose the program to run.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // ---- poka-yoke: catch common mistakes before they cost a run ----
        var exePath = _txtExe.Text.Trim();
        var workDir = _txtWorkDir.Text.Trim();

        if (!Path.IsPathRooted(exePath))
        {
            MessageBox.Show(this,
                "The program path must be absolute (e.g. C:\\Tools\\backup.cmd).\n\n" +
                "Jobs run under the service account — bare names like \"powershell.exe\" or relative paths " +
                "resolve differently there and would fail at run time.",
                "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (workDir.Length > 0 && !Directory.Exists(workDir))
        {
            MessageBox.Show(this,
                $"The working directory does not exist:\n{workDir}\n\n" +
                "Create it first, or clear the field (jobs then default to the program's own folder).",
                "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!File.Exists(exePath))
        {
            MessageBox.Show(this, "Select an existing program file.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (_txtArgs.Text.Count(c => c == '"') % 2 == 1 &&
            MessageBox.Show(this,
                "The arguments contain an odd number of double-quote characters (\"), which usually means " +
                "an unbalanced quote — the command line will be split in unexpected places.\n\nSave anyway?",
                "Suspicious arguments", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }
        if (Path.GetFileName(exePath).Contains("powershell", StringComparison.OrdinalIgnoreCase)
            && System.Text.RegularExpressions.Regex.IsMatch(_txtArgs.Text, @"-File\s+'[^']*'")
            && MessageBox.Show(this,
                "Single quotes around a -File path are passed to PowerShell LITERALLY and break the call " +
                "(a failed run in this app was caused by exactly this).\n\n" +
                "Remove the single quotes or use double quotes instead. Save anyway?",
                "PowerShell quoting trap", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        ScheduleSpec schedule;
        switch (_cboType.SelectedItem)
        {
            case ScheduleType.Once:
                schedule = new OnceSchedule(new DateTimeOffset(_onceAt.Value));
                break;
            case ScheduleType.Interval:
                schedule = new IntervalSchedule((int)_numInterval.Value, new DateTimeOffset(_intervalFirst.Value));
                break;
            case ScheduleType.Daily:
                schedule = new DailySchedule(TimeOnly.FromDateTime(_dailyAt.Value));
                break;
            case ScheduleType.Weekly:
            {
                var days = _dayChecks.Where(kv => kv.Value.Checked).Select(kv => kv.Key).ToArray();
                if (days.Length == 0)
                {
                    MessageBox.Show(this, "Pick at least one weekday.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                schedule = new WeeklySchedule(TimeOnly.FromDateTime(_weeklyAt.Value), days);
                break;
            }
            default:
                return;
        }

        if (schedule is OnceSchedule past && past.AtUtc <= DateTimeOffset.UtcNow)
        {
            if (MessageBox.Show(this,
                    "This time is in the past. The missed-slot policy will determine whether this run executes or is skipped.\n\nContinue?",
                    "Past schedule", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
        }

        // Preserve the next slot when the schedule itself was not changed (e.g. only renamed).
        var scheduleUnchanged = _existing is not null &&
            JsonSerializer.Serialize(_existing.Schedule, JsonDefaults.Options) == JsonSerializer.Serialize(schedule, JsonDefaults.Options);

        Result = new JobDefinition
        {
            Id = _existing?.Id ?? Guid.NewGuid(),
            Name = _txtName.Text.Trim(),
            Enabled = _chkEnabled.Checked,
            Schedule = schedule,
            ExePath = _txtExe.Text.Trim(),
            Arguments = _txtArgs.Text,
            WorkingDirectory = _txtWorkDir.Text.Trim(),
            TimeoutSeconds = (int)_numTimeout.Value,
            RetryAttempts = (int)_numRetries.Value,
            RetryDelaySeconds = (int)_numDelay.Value,
            CatchUp = _rbCatchUp.Checked ? CatchUpPolicy.RunOnce : CatchUpPolicy.Skip,
            InterruptedRun = (InterruptedRunPolicy)_cboInterrupted.SelectedIndex,
            NextRunUtc = scheduleUnchanged ? _existing!.NextRunUtc : null,
            CreatedUtc = _existing?.CreatedUtc ?? DateTimeOffset.UtcNow,
            LastRunUtc = _existing?.LastRunUtc,
            LastStatus = _existing?.LastStatus,
        };
        DialogResult = DialogResult.OK;
    }
}
