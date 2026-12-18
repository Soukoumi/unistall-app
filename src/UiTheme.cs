using System.Drawing.Drawing2D;

namespace UnistallApp;

internal static class UiTheme
{
    internal static readonly Color Canvas = Color.FromArgb(11, 13, 17);
    internal static readonly Color Surface = Color.FromArgb(20, 23, 30);
    internal static readonly Color SurfaceRaised = Color.FromArgb(27, 31, 40);
    internal static readonly Color Border = Color.FromArgb(43, 48, 60);
    internal static readonly Color Primary = Color.FromArgb(228, 62, 82);
    internal static readonly Color TextMain = Color.FromArgb(243, 244, 247);
    internal static readonly Color TextMuted = Color.FromArgb(153, 160, 174);
    internal static readonly Color Success = Color.FromArgb(100, 220, 160);
    internal static readonly Color Warning = Color.FromArgb(247, 185, 100);
    internal static readonly Color Danger = Color.FromArgb(247, 112, 126);

    internal static Button MakeButton(string text, bool primary = false, int width = 150)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(width, 36),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Primary : SurfaceRaised,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 9f),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0, 0, 8, 0)
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(239, 78, 96) : Color.FromArgb(39, 44, 55);
        return button;
    }

    internal static TextBox MakeTextBox(string placeholder = "") => new()
    {
        BackColor = SurfaceRaised,
        ForeColor = TextMain,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Segoe UI", 9.5f),
        PlaceholderText = placeholder
    };

    internal static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = SurfaceRaised;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = TextMuted;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
        grid.ColumnHeadersHeight = 38;
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = TextMain;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(50, 39, 49);
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.DefaultCellStyle.Font = new Font("Segoe UI", 9f);
        grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(23, 26, 33);
        grid.RowTemplate.Height = 35;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.MultiSelect = false;
        grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
    }

    internal static Label MakeTitle(string text, string subtitle)
    {
        var label = new Label
        {
            Text = text + Environment.NewLine + subtitle,
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 70,
            Font = new Font("Segoe UI Semibold", 15f),
            ForeColor = TextMain,
            BackColor = Canvas,
            Padding = new Padding(0, 5, 0, 0)
        };
        return label;
    }

    internal static Panel MakeToolbar(int height = 52) => new()
    {
        Dock = DockStyle.Top,
        Height = height,
        BackColor = Canvas,
        Padding = new Padding(0, 8, 0, 8)
    };

    internal static Label MakeStatus() => new()
    {
        Dock = DockStyle.Bottom,
        Height = 34,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = TextMuted,
        BackColor = Canvas,
        AutoEllipsis = true
    };

    internal static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} o";
        if (bytes < 1024 * 1024) return $"{bytes / 1024d:0.0} Ko";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024d * 1024d):0.0} Mo";
        return $"{bytes / (1024d * 1024d * 1024d):0.00} Go";
    }

    internal static void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tabs || e.Index < 0 || e.Index >= tabs.TabPages.Count) return;
        var selected = e.Index == tabs.SelectedIndex;
        var bounds = e.Bounds;
        using var background = new SolidBrush(selected ? SurfaceRaised : Canvas);
        using var text = new SolidBrush(selected ? TextMain : TextMuted);
        e.Graphics.FillRectangle(background, bounds);
        if (selected)
        {
            using var accent = new SolidBrush(Primary);
            e.Graphics.FillRectangle(accent, bounds.Left, bounds.Bottom - 3, bounds.Width, 3);
        }
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, new Font("Segoe UI Semibold", 9.5f), bounds, text.Color, flags);
    }
}
