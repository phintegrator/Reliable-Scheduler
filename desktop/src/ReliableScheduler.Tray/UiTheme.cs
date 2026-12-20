using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ReliableScheduler.Tray;

/// <summary>Shared spacing, palette and typography around native Windows Forms controls.</summary>
internal static class UiTheme
{
    public static readonly Color PageBg = Color.FromArgb(244, 246, 250);
    public static readonly Color CardBg = Color.White;
    public static readonly Color CardBorder = Color.FromArgb(219, 226, 236);
    public static readonly Color Text = Color.FromArgb(23, 32, 51);
    public static readonly Color TextMuted = Color.FromArgb(100, 112, 135);
    public static readonly Color Accent = Color.FromArgb(37, 99, 235);
    public static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
    public static readonly Color AccentPressed = Color.FromArgb(30, 64, 175);
    public static readonly Color AccentSoft = Color.FromArgb(232, 241, 255);
    public static readonly Color SelBg = AccentSoft;
    public static readonly Color GridLine = Color.FromArgb(235, 239, 246);
    public static readonly Color GridHeaderBg = Color.FromArgb(247, 249, 252);
    public static readonly Color ButtonBg = Color.White;
    public static readonly Color ButtonBorder = Color.FromArgb(201, 210, 224);
    public static readonly Color ButtonHover = Color.FromArgb(238, 242, 248);
    public static readonly Color ButtonPressed = Color.FromArgb(226, 232, 241);

    public static readonly Color OkTint = Color.FromArgb(231, 246, 236);
    public static readonly Color OkText = Color.FromArgb(22, 115, 66);
    public static readonly Color WarnTint = Color.FromArgb(255, 245, 221);
    public static readonly Color WarnText = Color.FromArgb(138, 90, 0);
    public static readonly Color ErrTint = Color.FromArgb(253, 234, 235);
    public static readonly Color ErrText = Color.FromArgb(185, 28, 46);
    public static readonly Color ErrBorder = Color.FromArgb(244, 190, 195);
    public static readonly Color ErrHover = Color.FromArgb(252, 224, 227);
    public static readonly Color SkipTint = Color.FromArgb(238, 241, 246);
    public static readonly Color RunTint = Color.FromArgb(230, 241, 253);
    public static readonly Color IntTint = Color.FromArgb(242, 234, 248);
    public static readonly Color TimeoutTint = Color.FromArgb(255, 239, 222);
    public static readonly Color TimeoutText = Color.FromArgb(146, 82, 15);

    public static readonly Font Title = new("Segoe UI", 18f, FontStyle.Bold);
    public static readonly Font DialogTitle = new("Segoe UI", 13f, FontStyle.Bold);
    public static readonly Font CardTitle = new("Segoe UI", 10f, FontStyle.Bold);
    public static readonly Font Body = new("Segoe UI", 9f);
    public static readonly Font BodyBold = new("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font Small = new("Segoe UI", 8.5f);
    public static readonly Font Caption = new("Segoe UI", 8f, FontStyle.Bold);
    public static readonly Font GridHeader = new("Segoe UI", 8.5f, FontStyle.Bold);

    public static Button MakeButton(string text, bool primary = false, bool danger = false)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(88, 32),
            Margin = new Padding(0, 0, 8, 0),
            Padding = new Padding(8, 3, 8, 3),
            Font = primary || danger ? BodyBold : Body,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            FlatStyle = FlatStyle.Flat,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleCenter,
            TabStop = true,
            BackColor = primary ? Accent : danger ? CardBg : ButtonBg,
            ForeColor = primary ? Color.White : danger ? ErrText : Text,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = primary ? Accent : danger ? ErrBorder : ButtonBorder;
        button.FlatAppearance.MouseOverBackColor = primary ? AccentHover : danger ? ErrHover : ButtonHover;
        button.FlatAppearance.MouseDownBackColor = primary ? AccentPressed : danger ? ErrTint : ButtonPressed;
        return button;
    }

    public static Label MakePill(string text, Color tint, Color textColor) => new()
    {
        Text = text,
        AutoSize = true,
        BackColor = tint,
        ForeColor = textColor,
        Font = BodyBold,
        BorderStyle = BorderStyle.FixedSingle,
        Padding = new Padding(9, 4, 9, 4),
        Margin = Padding.Empty,
    };

    public static Card MakeCard() => new();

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
        BackColor = CardBorder,
        Margin = new Padding(16, 2, 16, 0),
    };

    public static void ApplyGridTheme(DataGridView grid)
    {
        grid.BorderStyle = BorderStyle.None;
        grid.BackgroundColor = CardBg;
        grid.GridColor = GridLine;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = 38;
        grid.ColumnHeadersDefaultCellStyle.BackColor = GridHeaderBg;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = TextMuted;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = GridHeaderBg;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = TextMuted;
        grid.ColumnHeadersDefaultCellStyle.Font = GridHeader;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grid.DefaultCellStyle.Font = Body;
        grid.DefaultCellStyle.BackColor = CardBg;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.Padding = new Padding(8, 2, 8, 2);
        grid.DefaultCellStyle.SelectionBackColor = AccentSoft;
        grid.DefaultCellStyle.SelectionForeColor = Text;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 251, 253);
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.RowTemplate.Height = 34;
    }

    public static Control WrapInput(Control control) => control;

    public static void ApplyInputTheme(Control root)
    {
        foreach (Control control in root.Controls)
        {
            switch (control)
            {
                case TextBox box:
                    box.BorderStyle = BorderStyle.FixedSingle;
                    box.BackColor = CardBg;
                    box.ForeColor = Text;
                    break;
                case NumericUpDown number:
                    number.BorderStyle = BorderStyle.FixedSingle;
                    number.BackColor = CardBg;
                    number.ForeColor = Text;
                    break;
                case ComboBox combo:
                    combo.FlatStyle = FlatStyle.Flat;
                    combo.BackColor = CardBg;
                    combo.ForeColor = Text;
                    break;
                case DateTimePicker picker:
                    picker.CalendarForeColor = Text;
                    picker.CalendarMonthBackground = CardBg;
                    picker.CalendarTitleBackColor = Accent;
                    picker.CalendarTitleForeColor = Color.White;
                    break;
                case FlowLayoutPanel or TableLayoutPanel:
                    control.BackColor = Color.Transparent;
                    break;
            }
            ApplyInputTheme(control);
        }
    }

    public static void ApplyMenuTheme(ContextMenuStrip menu)
    {
        menu.RenderMode = ToolStripRenderMode.System;
        menu.Font = Body;
        menu.BackColor = CardBg;
        menu.ForeColor = Text;
        menu.Padding = new Padding(4);
    }

    public static void ModernizeWindow(Form form)
    {
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.BackColor = PageBg;
        if (form.Font is null) form.Font = Body;
    }

    public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 1 || bounds.Height <= 1) return path;
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 1)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>Native panel used to group related content with subtle rounded corners.</summary>
internal class Card : Panel
{
    private readonly int _radius;

    public Card(int radius = 12)
    {
        _radius = radius;
        BackColor = UiTheme.CardBg;
        Margin = new Padding(0, 0, 0, 12);
        Padding = new Padding(1);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateRegion();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateRegion();
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        using var path = UiTheme.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), _radius);
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 2 || Height <= 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = UiTheme.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), _radius);
        using var pen = new Pen(UiTheme.CardBorder, 1f);
        e.Graphics.DrawPath(pen, path);
    }
}

/// <summary>Card with a caption and a prominent value for dashboard summaries.</summary>
internal sealed class MetricTile : Card
{
    private readonly Label _value = new()
    {
        Dock = DockStyle.Fill,
        Font = UiTheme.DialogTitle,
        ForeColor = UiTheme.Text,
        TextAlign = ContentAlignment.MiddleLeft,
        BackColor = Color.Transparent,
        AutoEllipsis = true,
        Text = "--",
    };

    public MetricTile(string caption, Color signal)
    {
        Padding = new Padding(14, 10, 14, 10);
        Margin = new Padding(0);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var captionLabel = new Label
        {
            Text = caption,
            Dock = DockStyle.Fill,
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
        };
        _value.ForeColor = signal;
        layout.Controls.Add(captionLabel, 0, 0);
        layout.Controls.Add(_value, 0, 1);
        Controls.Add(layout);
    }

    public void SetValue(string value, Color? signal = null)
    {
        _value.Text = value;
        _value.ForeColor = signal ?? _value.ForeColor;
    }
}
