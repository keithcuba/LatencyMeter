namespace LatencyMeter;

/// <summary>Panel with a 1 px border and an optional small red caption.</summary>
sealed class Card : Panel
{
    public string Caption { get; set; } = "";

    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        if (Caption.Length > 0)
        {
            using var f = new Font("Segoe UI Semibold", 7.5f);
            TextRenderer.DrawText(e.Graphics, Caption, f, new Point(LogicalToDeviceUnits(10), LogicalToDeviceUnits(6)), Theme.Red);
        }
    }
}
