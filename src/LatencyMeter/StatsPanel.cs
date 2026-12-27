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
    public static readonly Color BarGray = Color.FromArgb(105, 105, 115);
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
sealed record StatRow(string Label, string Value = "", double Bar = double.NaN, bool Header = false,
                      Color? ValueColor = null, Color? BarColor = null);

/// <summary>
/// Stats list in large, easy-to-read text: label, big value, and a bar only on rows that
/// have one. Fonts are sized from the row height. With fitToHeight the rows grow to fill
/// the panel (up to rowHeight), so the text is as large as the window allows.
/// </summary>
sealed class StatsPanel : Control
{
    const float HeaderFrac = 0.6f; // section headers are shorter than metric rows

    IReadOnlyList<StatRow> _rows = [];
    string _title = "";
    readonly int _maxRow, _minRow;
    readonly bool _fit;
    Font? _label, _value, _header, _tag;
    int _fontRh = -1;

    /// <param name="rowHeight">Row height in logical pixels (the maximum when fitting).</param>
    /// <param name="fitToHeight">Shrink rows (down to minRowHeight) so they all fit the panel.</param>
    public StatsPanel(int rowHeight = 34, bool fitToHeight = false, int minRowHeight = 26)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _maxRow = rowHeight;
        _minRow = Math.Min(minRowHeight, rowHeight);
        _fit = fitToHeight;
        BackColor = Theme.Surface;
    }

    int Pad => LogicalToDeviceUnits(14);

    static float Units(IReadOnlyList<StatRow> rows) => 1 + rows.Sum(r => r.Header ? HeaderFrac : 1f);

    int RowHeightFor(IReadOnlyList<StatRow> rows)
    {
        int max = LogicalToDeviceUnits(_maxRow);
        if (!_fit) return max;
        int fit = (int)((Height - 2) / Units(rows));
        return Math.Clamp(fit, LogicalToDeviceUnits(_minRow), max);
    }

    public int PreferredHeightFor(IReadOnlyList<StatRow> rows) =>
        (int)Math.Ceiling(Units(rows) * LogicalToDeviceUnits(_maxRow)) + 2;

    void EnsureFonts(int rh)
    {
        if (rh == _fontRh && _label is not null) return;
        DisposeFonts();
        _fontRh = rh;
        _label = new Font("Segoe UI", Math.Max(11f, rh * 0.40f), GraphicsUnit.Pixel);
        _value = new Font("Segoe UI Semibold", Math.Max(12f, rh * 0.54f), GraphicsUnit.Pixel);
        _header = new Font("Segoe UI Semibold", Math.Max(10f, rh * 0.27f), GraphicsUnit.Pixel);
        _tag = new Font("Segoe UI Semibold", Math.Max(11f, rh * 0.36f), GraphicsUnit.Pixel);
    }

    /// <summary>Width that fits every label and value plus a usable bar.</summary>
    public int PreferredWidthFor(IReadOnlyList<StatRow> rows)
    {
        EnsureFonts(LogicalToDeviceUnits(_maxRow));
        var (labelW, valueW) = Columns(rows);
        int wide = rows.Where(r => r.Header || double.IsNaN(r.Bar))
                       .Select(r => TextRenderer.MeasureText(r.Value, r.Header ? _header! : _value!).Width).DefaultIfEmpty(0).Max();
        bool anyBar = rows.Any(r => !r.Header && !double.IsNaN(r.Bar));
        int barMin = anyBar ? LogicalToDeviceUnits(110) : 0;
        return Pad + labelW + Math.Max(valueW + barMin, wide + Pad) + Pad;
    }

    (int labelW, int valueW) Columns(IReadOnlyList<StatRow> rows)
    {
        int labelW = rows.Where(r => !r.Header).Select(r => TextRenderer.MeasureText(r.Label, _label!).Width)
                         .DefaultIfEmpty(60).Max() + LogicalToDeviceUnits(20);
        int valueW = rows.Where(r => !r.Header && !double.IsNaN(r.Bar)).Select(r => TextRenderer.MeasureText(r.Value, _value!).Width)
                         .DefaultIfEmpty(40).Max() + LogicalToDeviceUnits(20);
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
        int rh = RowHeightFor(_rows), pad = Pad;
        int hh = (int)(rh * HeaderFrac);
        EnsureFonts(rh);
        var (labelW, valueW) = Columns(_rows);
        int valueX = pad + labelW;
        int barX = valueX + valueW;
        int barW = Math.Max(0, Width - barX - pad);
        int barH = Math.Max(6, (int)(rh * 0.42f));

        using var border = new Pen(Theme.Border);
        using var red = new SolidBrush(Theme.Red);
        using var track = new SolidBrush(Theme.Surface2);

        // Title: red pill with the status, like a "live" tag.
        if (_title.Length > 0)
        {
            var size = TextRenderer.MeasureText(_title, _tag!);
            var tag = new Rectangle(pad - 6, (rh - size.Height) / 2 - 2, size.Width + 12, size.Height + 4);
            g.FillRectangle(_title == "IDLE" ? track : red, tag);
            TextRenderer.DrawText(g, _title, _tag!, tag, Color.White, Flags | TextFormatFlags.HorizontalCenter);
        }
        g.DrawLine(border, 0, rh - 1, Width, rh - 1);

        int y = rh;
        foreach (var row in _rows)
        {
            if (row.Header)
            {
                g.FillRectangle(track, 0, y, Width, hh);
                TextRenderer.DrawText(g, row.Label, _header!, new Rectangle(pad, y, labelW, hh), Theme.Red, Flags);
                if (row.Value.Length > 0)
                    TextRenderer.DrawText(g, row.Value, _header!, new Rectangle(valueX, y, Width - valueX - pad, hh), Theme.Text, Flags);
                g.DrawLine(border, 0, y + hh - 1, Width, y + hh - 1);
                y += hh;
                continue;
            }

            TextRenderer.DrawText(g, row.Label, _label!, new Rectangle(pad, y, labelW, rh), Theme.Muted, Flags);
            bool hasBar = !double.IsNaN(row.Bar);
            int valueRight = hasBar ? valueW : Width - valueX - pad;
            TextRenderer.DrawText(g, row.Value, _value!, new Rectangle(valueX, y, valueRight, rh), row.ValueColor ?? Theme.Text,
                                  Flags | TextFormatFlags.EndEllipsis);
            if (hasBar && barW > 8)
            {
                int by = y + (rh - barH) / 2;
                g.FillRectangle(track, barX, by, barW, barH);
                int w = (int)(Math.Clamp(row.Bar, 0, 1) * barW);
                if (w > 0)
                {
                    using var fill = new SolidBrush(row.BarColor ?? Theme.Red);
                    g.FillRectangle(fill, barX, by, w, barH);
                }
            }
            g.DrawLine(border, 0, y + rh - 1, Width, y + rh - 1);
            y += rh;
        }
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    void DisposeFonts()
    {
        _label?.Dispose(); _value?.Dispose(); _header?.Dispose(); _tag?.Dispose();
        _label = _value = _header = _tag = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DisposeFonts();
        base.Dispose(disposing);
    }
}
