using System.Runtime.InteropServices;

namespace LatencyMeter;

/// <summary>Small always-on-top stats list that never takes focus from the game.</summary>
sealed class OverlayForm : Form
{
    readonly StatsPanel _panel = new(rowHeight: 34) { Dock = DockStyle.Fill };

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        Icon = Program.AppIcon;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(20, 20);
        BackColor = Theme.Surface;
        Controls.Add(_panel);
        _panel.MouseDown += PanelMouseDown;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x80 /* WS_EX_TOOLWINDOW */ | 0x8 /* WS_EX_TOPMOST */;
            return cp;
        }
    }

    public void SetRows(string title, IReadOnlyList<StatRow> rows)
    {
        _panel.SetRows(title, rows);
        var want = new Size(Math.Max(LogicalToDeviceUnits(300), _panel.PreferredWidthFor(rows)), _panel.PreferredHeightFor(rows));
        if (ClientSize != want) ClientSize = want;
    }

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    void PanelMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right || e.Clicks == 2) { Hide(); return; }
        if (e.Button == MouseButtons.Left)
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, 2 /* HTCAPTION */, IntPtr.Zero);
        }
    }
}
