using System.Drawing;
using System.Windows.Forms;

namespace ReliableScheduler.Tray;

/// <summary>Shared spacing and typography around native Windows Forms controls.</summary>
internal static class UiTheme
{
    public static readonly Color PageBg = SystemColors.Control;
    public static readonly Color CardBg = SystemColors.Window;
    public static readonly Color CardBorder = SystemColors.ControlDark;
    public static readonly Color Text = SystemColors.ControlText;
    public static readonly Color TextMuted = SystemColors.GrayText;
    public static readonly Color Accent = SystemColors.Highlight;
    public static readonly Color SelBg = SystemColors.Highlight;
    public static readonly Color GridLine = SystemColors.ControlLight;

    public static readonly Color OkTint = Color.FromArgb(232, 246, 235);
    public static readonly Color OkText = Color.FromArgb(24, 104, 51);
    public static readonly Color WarnTint = Color.FromArgb(255, 245, 220);
    public static readonly Color WarnText = Color.FromArgb(134, 88, 0);
    public static readonly Color ErrTint = Color.FromArgb(253, 233, 233);
    public static readonly Color ErrText = Color.FromArgb(170, 40, 50);
    public static readonly Color SkipTint = SystemColors.ControlLight;
    public static readonly Color RunTint = Color.FromArgb(232, 242, 252);
    public static readonly Color IntTint = Color.FromArgb(242, 233, 247);
    public static readonly Color TimeoutTint = Color.FromArgb(255, 239, 222);
    public static readonly Color TimeoutText = Color.FromArgb(146, 82, 15);

    public static readonly Font Title = new("Segoe UI", 16f, FontStyle.Bold);
    public static readonly Font DialogTitle = new("Segoe UI", 12f, FontStyle.Bold);
    public static readonly Font CardTitle = new("Segoe UI", 10f, FontStyle.Bold);
    public static readonly Font Body = new("Segoe UI", 9f);
    public static readonly Font BodyBold = new("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font Small = new("Segoe UI", 8.5f);
    public static readonly Font Caption = new("Segoe UI", 8f, FontStyle.Bold);
    public static readonly Font GridHeader = new("Segoe UI", 8.5f, FontStyle.Bold);

    public static Button MakeButton(string text, bool primary = false) => new()
    {
        Text = text,
        AutoSize = true,
        MinimumSize = new Size(80, 30),
        Margin = new Padding(0, 0, 8, 0),
        Padding = new Padding(6, 2, 6, 2),
        Font = primary ? BodyBold : Body,
        UseVisualStyleBackColor = true,
    };

    public static Label MakePill(string text, Color tint, Color textColor) => new()
    {
        Text = text,
        AutoSize = true,
        BackColor = tint,
        ForeColor = textColor,
        Font = BodyBold,
        BorderStyle = BorderStyle.FixedSingle,
        Padding = new Padding(7, 3, 7, 3),
        Margin = Padding.Empty,
    };

    public static Card MakeCard(int radius = 0) => new() { Margin = new Padding(0, 0, 0, 12) };

    public static Label MakeCaption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Caption,
        ForeColor = TextMuted,
        Margin = new Padding(2, 0, 0, 2),
    };

    public static Panel MakeSeparator(int height) => new()
    {
        Width = 1,
        Height = height,
        BackColor = SystemColors.ControlDark,
        Margin = new Padding(16, 2, 16, 0),
    };

    public static void ApplyGridTheme(DataGridView grid)
    {
        grid.BorderStyle = BorderStyle.FixedSingle;
        grid.BackgroundColor = SystemColors.Window;
        grid.GridColor = SystemColors.ControlLight;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.EnableHeadersVisualStyles = true;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = 34;
        grid.DefaultCellStyle.Font = Body;
        grid.DefaultCellStyle.Padding = new Padding(5, 2, 5, 2);
        grid.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
        grid.DefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
        grid.RowHeadersVisible = false;
        grid.RowTemplate.Height = 32;
    }

    public static Control WrapInput(Control control) => control;

    public static void ApplyInputTheme(Control root)
    {
        foreach (Control control in root.Controls)
        {
            if (control is TextBox box) box.BorderStyle = BorderStyle.FixedSingle;
            if (control is NumericUpDown number) number.BorderStyle = BorderStyle.FixedSingle;
            if (control is ComboBox combo) combo.FlatStyle = FlatStyle.Standard;
            ApplyInputTheme(control);
        }
    }

    public static void ApplyMenuTheme(ContextMenuStrip menu)
    {
        menu.RenderMode = ToolStripRenderMode.System;
        menu.Font = Body;
    }

    public static void ModernizeWindow(Form form) { }
}

/// <summary>Native panel used to group related content.</summary>
internal sealed class Card : Panel
{
    public Card()
    {
        BackColor = SystemColors.Window;
        BorderStyle = BorderStyle.FixedSingle;
    }
}

/// <summary>Native group box with a prominent value for dashboard summaries.</summary>
internal sealed class MetricTile : GroupBox
{
    private readonly Color _signal;
    private readonly Label _value = new()
    {
        Dock = DockStyle.Fill,
        Font = UiTheme.DialogTitle,
        ForeColor = UiTheme.Text,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(12, 0, 0, 0),
        Text = "--",
    };

    public MetricTile(string caption, Color signal)
    {
        _signal = signal;
        Text = caption;
        Font = UiTheme.Caption;
        ForeColor = UiTheme.TextMuted;
        BackColor = UiTheme.PageBg;
        Controls.Add(_value);
    }

    public void SetValue(string value, Color? signal = null)
    {
        _value.Text = value;
        _value.ForeColor = signal ?? _signal;
    }
}
