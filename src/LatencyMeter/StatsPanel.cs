namespace LatencyMeter;

/// <summary>Black and red: grays for structure, one red accent for bars, alerts and the active state.</summary>
static class Theme
{
    public static readonly Color Bg = Color.FromArgb(11, 11, 13);
    public static readonly Color Surface = Color.FromArgb(19, 19, 22);
    public static readonly Color Surface2 = Color.FromArgb(28, 28, 32);
    public static readonly Color Border = Color.FromArgb(44, 44, 50);
    public static readonly Color Text = Color.FromArgb(232, 232, 235);
    public static readonly Color Muted = Color.FromArgb(135, 135, 145);
    public static readonly Color Red = Color.FromArgb(226, 30, 44);
    public static readonly Color RedHover = Color.FromArgb(245, 55, 68);
    public static readonly Color RedDim = Color.FromArgb(92, 18, 24);
    public static readonly Color StopBg = Color.FromArgb(70, 12, 18);       // dark red behind red text
    public static readonly Color StopBgHover = Color.FromArgb(96, 18, 26);
    public static readonly Color Green = Color.FromArgb(22, 163, 74);
    public static readonly Color GreenHover = Color.FromArgb(34, 190, 92);
    public static readonly Color GreenDim = Color.FromArgb(14, 100, 46);

    // Semantic aliases used by the rows.
    public static Color GoodText => Text;
    public static Color BadText => Red;
    public static Color MutedText => Muted;
}

/// <summary>One stats row. Bar is 0..1 (NaN = no bar).</summary>
sealed record StatRow(string Label, string Value = "", double Bar = double.NaN, bool Header = false, Color? ValueColor = null);

/// <summary>
/// Stats list: label, value, then a thin red bar. Columns are sized from the text itself,
/// so labels and values are never cut off.
/// </summary>
sealed class StatsPanel : Control
{
    IReadOnlyList<StatRow> _rows = [];
    string _title = "";
    readonly Font _bold, _small;

    public StatsPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Font = new Font("Segoe UI", 9f);
        _bold = new Font("Segoe UI Semibold", 9f);
        _small = new Font("Segoe UI Semibold", 7.5f);
        BackColor = Theme.Surface;
    }

    int Pad => LogicalToDeviceUnits(10);
    public int RowHeight => Font.Height + LogicalToDeviceUnits(8);
    public int PreferredHeightFor(int rows) => (rows + 1) * RowHeight + 2;

    /// <summary>Width that fits every label and value plus a usable bar.</summary>
    public int PreferredWidthFor(IReadOnlyList<StatRow> rows)
    {
        var (labelW, valueW) = Columns(rows);
        int wide = rows.Where(r => r.Header || double.IsNaN(r.Bar))
                       .Select(r => TextRenderer.MeasureText(r.Value, _bold).Width).DefaultIfEmpty(0).Max();
        return Pad + labelW + Math.Max(valueW + LogicalToDeviceUnits(90), wide + Pad) + Pad;
    }

    (int labelW, int valueW) Columns(IReadOnlyList<StatRow> rows)
    {
        int labelW = rows.Where(r => !r.Header).Select(r => TextRenderer.MeasureText(r.Label, Font).Width)
                         .DefaultIfEmpty(60).Max() + LogicalToDeviceUnits(14);
        int valueW = rows.Where(r => !r.Header && !double.IsNaN(r.Bar)).Select(r => TextRenderer.MeasureText(r.Value, _bold).Width)
                         .DefaultIfEmpty(40).Max() + LogicalToDeviceUnits(12);
        return (labelW, valueW);
    }

    public void SetRows(string title, IReadOnlyList<StatRow> rows)
    {
        _title = title;
        _rows = rows;
        Invalidate();
    }

    const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        int rh = RowHeight, pad = Pad;
        var (labelW, valueW) = Columns(_rows);
        int valueX = pad + labelW;
        int barX = valueX + valueW;
        int barW = Math.Max(0, Width - barX - pad);
        int barH = Math.Max(4, LogicalToDeviceUnits(6));

        using var border = new Pen(Theme.Border);
        using var red = new SolidBrush(Theme.Red);
        using var track = new SolidBrush(Theme.Surface2);

        // Title: red pill with the status, like a "live" tag.
        if (_title.Length > 0)
        {
            var size = TextRenderer.MeasureText(_title, _bold);
            var tag = new Rectangle(pad - 4, (rh - size.Height) / 2 - 1, size.Width + 8, size.Height + 2);
            g.FillRectangle(_title == "IDLE" ? track : red, tag);
            TextRenderer.DrawText(g, _title, _bold, tag, Color.White, Flags | TextFormatFlags.HorizontalCenter);
        }
        g.DrawLine(border, 0, rh - 1, Width, rh - 1);

        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            int y = (i + 1) * rh;

            if (row.Header)
            {
                g.FillRectangle(track, 0, y, Width, rh);
                TextRenderer.DrawText(g, row.Label, _small, new Rectangle(pad, y, labelW, rh), Theme.Red, Flags);
                if (row.Value.Length > 0)
                    TextRenderer.DrawText(g, row.Value, _bold, new Rectangle(valueX, y, Width - valueX - pad, rh), Theme.Text, Flags);
            }
            else
            {
                TextRenderer.DrawText(g, row.Label, Font, new Rectangle(pad, y, labelW, rh), Theme.Muted, Flags);
                bool hasBar = !double.IsNaN(row.Bar);
                int valueRight = hasBar ? valueW : Width - valueX - pad;
                TextRenderer.DrawText(g, row.Value, _bold, new Rectangle(valueX, y, valueRight, rh), row.ValueColor ?? Theme.Text, Flags);
                if (hasBar && barW > 8)
                {
                    int by = y + (rh - barH) / 2;
                    g.FillRectangle(track, barX, by, barW, barH);
                    int w = (int)(Math.Clamp(row.Bar, 0, 1) * barW);
                    if (w > 0) g.FillRectangle(red, barX, by, w, barH);
                }
            }
            g.DrawLine(border, 0, y + rh - 1, Width, y + rh - 1);
        }
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _bold.Dispose(); _small.Dispose(); }
        base.Dispose(disposing);
    }
}
