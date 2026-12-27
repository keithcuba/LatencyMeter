using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LatencyMeter;

sealed class MainForm : Form
{
    // One ETW session per running copy, so two copies never stop each other's capture.
    static readonly string SessionName = $"LatencyMeter_{Environment.ProcessId}";
    const string PresentMonArgs = "--track_pc_latency";
    const double OverlayOpacity = 0.9;
    const int HotkeyStart = 1, HotkeyStop = 2;

    // Info card (top)
    readonly Label _infoStatus = new() { AutoSize = true };
    readonly Label _infoGame = new() { AutoSize = true };
    readonly Label _infoPm = new() { AutoSize = true };
    readonly Label _infoLog = new() { AutoSize = true };
    readonly Button _openLogs = new() { Text = "Open Logs", AutoSize = true };

    // Controls (left)
    readonly Label _gameValue = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    readonly GameDetector _detector = new();
    readonly Button _start = new() { Text = "START", Dock = DockStyle.Fill };
    readonly Button _stop = new() { Text = "STOP", Dock = DockStyle.Fill };
    readonly Button _overlayBtn = new() { Text = "Overlay", Dock = DockStyle.Fill };
    readonly Button _openLogs2 = new() { Text = "Logs", Dock = DockStyle.Fill };
    readonly Label _keyStart = new() { Text = "Ctrl+Alt+1\nStart", Dock = DockStyle.Fill };
    readonly Label _keyStop = new() { Text = "Ctrl+Alt+0\nStop", Dock = DockStyle.Fill };
    readonly Label _sideNote = new() { Dock = DockStyle.Fill };

    // Stats (right)
    // Big text like FrameView: rows grow to fill the window, up to 64 px each.
    readonly StatsPanel _ladder = new(rowHeight: 64, fitToHeight: true, minRowHeight: 28) { Dock = DockStyle.Fill };

    readonly Label _statusBar = new() { Dock = DockStyle.Bottom, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    readonly OverlayForm _overlay = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    readonly SystemMonitor _sys = new();

    string _pmPath = "";
    Process? _pm;
    FrameStats _data = new();
    CsvFrameParser _parser = new();
    CaptureLog? _log;
    string _lastLogName = "";
    Game? _target;
    volatile string _lastMessage = "";
    volatile bool _stopping;
    double _peakGpuMHz;
    long _frontCheckedAt;

    public MainForm()
    {
        Text = "Latency Meter";
        Icon = Program.AppIcon;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(S(1000), S(860));
        MinimumSize = new Size(S(720), S(700));
        Padding = new Padding(S(12), S(10), S(12), S(4));

        var info = BuildInfoCard();
        var monitor = BuildMonitor();
        _statusBar.Height = S(26);
        _statusBar.ForeColor = Theme.Muted;

        Controls.Add(monitor);
        Controls.Add(Spacer(S(10)));
        Controls.Add(info);
        Controls.Add(_statusBar);

        _start.Click += (_, _) => Start(_detector.Detected);
        _stop.Click += (_, _) => Stop("Stopped.");
        _keyStart.Click += (_, _) => Start(_detector.Detected);
        _keyStop.Click += (_, _) => Stop("Stopped.");
        _overlayBtn.Click += (_, _) => ToggleOverlay();
        _openLogs.Click += (_, _) => OpenLogs();
        _openLogs2.Click += (_, _) => OpenLogs();
        _timer.Tick += (_, _) => Render();

        LoadSettings();
        _detector.Update(refreshRunning: true);
        SetRunning(false);
        _timer.Start();
        Render();
        Status(File.Exists(_pmPath)
            ? "Switch to your game to detect it, then press START or Ctrl+Alt+1."
            : "PresentMon not found next to the app. You'll be asked to locate it when you press START.");
    }

    int S(int px) => LogicalToDeviceUnits(px);

    static Control Spacer(int h) => new Panel { Dock = DockStyle.Top, Height = h };

    // ---------------------------------------------------------------- layout

    Card BuildInfoCard()
    {
        var card = new Card { Caption = "INFO", Dock = DockStyle.Top, Height = S(84), Padding = new Padding(S(10), S(24), S(10), S(8)) };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 2, BackColor = Theme.Surface };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        void Cell(string label, Label value, int col, int row)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Muted, Margin = new Padding(0, 0, S(8), 0) }, col, row);
            value.Anchor = AnchorStyles.Left;
            value.ForeColor = Theme.Text;
            t.Controls.Add(value, col + 1, row);
        }
        Cell("Status", _infoStatus, 0, 0);
        Cell("PresentMon", _infoPm, 2, 0);
        Cell("Game", _infoGame, 0, 1);
        Cell("Log", _infoLog, 2, 1);
        _openLogs.Anchor = AnchorStyles.Right;
        StyleButton(_openLogs, primary: false);
        _openLogs.Padding = new Padding(S(8), S(2), S(8), S(2));
        t.Controls.Add(_openLogs, 4, 0);
        t.SetRowSpan(_openLogs, 2);
        card.Controls.Add(t);
        return card;
    }

    Control BuildMonitor()
    {
        var monitor = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        var side = new Card { Dock = DockStyle.Left, Width = S(256), Padding = new Padding(S(10)) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Surface };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        void Row(int height, Control a, Control? b = null)
        {
            int r = grid.RowCount++;
            grid.RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, S(height)) : new RowStyle(SizeType.Percent, 100));
            grid.Controls.Add(a, 0, r);
            if (b is null) grid.SetColumnSpan(a, 2); else grid.Controls.Add(b, 1, r);
        }
        Row(22, new Label { Text = "Detected game", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, ForeColor = Theme.Muted });
        Row(46, _gameValue);
        Row(10, new Panel());
        Row(48, _start, _stop);
        Row(38, _overlayBtn, _openLogs2);
        Row(10, new Panel());
        Row(46, _keyStart, _keyStop);
        Row(0, _sideNote);
        side.Controls.Add(grid);

        StyleButton(_start, primary: true, bold: true);
        StyleButton(_stop, primary: false, bold: true);
        SetStartColors(_start, active: true);
        SetStopColors(_stop, active: false);
        StyleButton(_overlayBtn, primary: false);
        StyleButton(_openLogs2, primary: false);
        foreach (var k in new[] { _keyStart, _keyStop })
        {
            k.BackColor = Theme.Surface2;
            k.ForeColor = k == _keyStart ? Color.White : Theme.RedHover;
            k.TextAlign = ContentAlignment.MiddleCenter;
            k.Margin = new Padding(S(3));
            k.Cursor = Cursors.Hand;
            k.Font = new Font("Segoe UI", 8.25f);
        }
        _gameValue.BackColor = Theme.Surface2;
        _gameValue.Font = new Font("Segoe UI Semibold", 9.5f);
        _gameValue.Padding = new Padding(S(8), 0, S(4), 0);
        _gameValue.Margin = new Padding(S(3));
        _sideNote.Text =
            "The game is detected when it's the window in front. Only that game is ever captured.\n\n" +
            "Captures start only when you press START or Ctrl+Alt+1.\n\n" +
            "Logs are saved automatically for every capture.\n\n" +
            "Overlay: drag to move, right-click to hide.";
        _sideNote.ForeColor = Theme.Muted;
        _sideNote.Padding = new Padding(0, S(12), 0, 0);

        monitor.Controls.Add(_ladder);
        monitor.Controls.Add(new Panel { Dock = DockStyle.Left, Width = S(8) });
        monitor.Controls.Add(side);
        return monitor;
    }

    void StyleButton(Button b, bool primary, bool bold = false)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.Cursor = Cursors.Hand;
        b.Margin = new Padding(S(3));
        b.Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", bold ? 10f : 9f);
        SetButtonColors(b, primary);
    }

    /// <summary>Primary = solid red (the action you'd take next). Secondary = dark with a gray border.</summary>
    static void SetButtonColors(Button b, bool primary)
    {
        b.BackColor = primary ? Theme.Red : Theme.Surface2;
        b.ForeColor = primary ? Color.White : Theme.Text;
        b.FlatAppearance.BorderColor = primary ? Theme.Red : Theme.Border;
        b.FlatAppearance.MouseOverBackColor = primary ? Theme.RedHover : Color.FromArgb(38, 38, 44);
        b.FlatAppearance.MouseDownBackColor = primary ? Theme.RedDim : Theme.Border;
    }

    // Dark title bar (Windows 10 20H1+ / 11).
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    void ApplyDarkTitleBar()
    {
        int on = 1;
        DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, 4);
        int caption = Theme.Bg.R | Theme.Bg.G << 8 | Theme.Bg.B << 16;
        DwmSetWindowAttribute(Handle, 35 /* DWMWA_CAPTION_COLOR */, ref caption, 4);
        int border = Theme.Border.R | Theme.Border.G << 8 | Theme.Border.B << 16;
        DwmSetWindowAttribute(Handle, 34 /* DWMWA_BORDER_COLOR */, ref border, 4);
    }

    // ---------------------------------------------------------------- hotkeys

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    const int WM_HOTKEY = 0x0312;
    bool _hotkeysOk = true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDarkTitleBar();
        _hotkeysOk = RegisterHotKey(Handle, HotkeyStart, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x31 /* 1 */)
                   & RegisterHotKey(Handle, HotkeyStop, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x30 /* 0 */);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, HotkeyStart);
        UnregisterHotKey(Handle, HotkeyStop);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            if (m.WParam == HotkeyStart && _pm is null) StartFromHotkey();
            else if (m.WParam == HotkeyStop && _pm is not null) Stop("Stopped.");
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Ctrl+Alt+1: capture the window in front, only if it's a game.</summary>
    void StartFromHotkey()
    {
        _detector.Update(refreshRunning: true);
        var game = GameDetector.ForegroundGame();
        if (game is null)
        {
            Status("Ctrl+Alt+1: the window in front isn't a game. Nothing was captured.");
            return;
        }
        Start(game);
    }

    // ---------------------------------------------------------------- capture

    void Start(Game? game)
    {
        if (_pm is not null) return;
        if (game is null) { Status("No game detected. Switch to your game first, then press START or Ctrl+Alt+1."); return; }

        // Only the detected game, and only when running.
        var running = game.RunningExes();
        if (running.Length == 0) { Status($"{game.Name} is no longer running."); return; }

        if (!File.Exists(_pmPath) && !LocatePresentMon()) { Status("PresentMon is needed to capture. Press START to locate it."); return; }

        _target = game;
        _data = new FrameStats();
        _parser = new CsvFrameParser();
        _lastMessage = "";
        _stopping = false;
        _peakGpuMHz = 0;
        _frontCheckedAt = 0;

        var psi = new ProcessStartInfo(_pmPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var exe in game.Exes) { psi.ArgumentList.Add("--process_name"); psi.ArgumentList.Add(exe); }
        foreach (var a in new[] { "--output_stdout", "--session_name", SessionName, "--stop_existing_session",
                                  "--terminate_on_proc_exit", PresentMonArgs })
            psi.ArgumentList.Add(a);

        try { _log = new CaptureLog(game.Name, running[0]); _lastLogName = _log.Name; }
        catch (Exception ex) { _log = null; Status("Could not create log files: " + ex.Message); }

        var pm = new Process { StartInfo = psi, EnableRaisingEvents = true };
        pm.OutputDataReceived += (_, e) => OnLine(e.Data);
        pm.ErrorDataReceived += (_, e) =>
        {
            // Keep real errors; skip PresentMon's informational warnings and their indented continuation lines.
            if (string.IsNullOrWhiteSpace(e.Data) || e.Data.StartsWith("warning", StringComparison.OrdinalIgnoreCase) || char.IsWhiteSpace(e.Data[0])) return;
            _lastMessage = e.Data.Trim();
        };
        pm.Exited += (_, _) =>
        {
            try { pm.WaitForExit(); } catch { } // drain remaining output
            if (!_stopping && !IsDisposed) BeginInvoke(() => OnPresentMonExited(pm));
        };

        try
        {
            pm.Start();
        }
        catch (Exception ex)
        {
            _log?.Dispose();
            _log = null;
            Status("Could not start PresentMon: " + ex.Message);
            return;
        }
        pm.BeginOutputReadLine();
        pm.BeginErrorReadLine();
        _pm = pm;
        SetRunning(true);
        Status($"Capturing {game.Name}…");
    }

    void OnLine(string? line)
    {
        if (line is null) return;
        if (_parser.HasHeader)
        {
            if (_parser.TryParse(line, out var f))
            {
                CheckGameInFront();
                _data.Add(f);
            }
            return;
        }
        _parser.TryParse(line, out _);
        if (_parser.HasHeader) return;
        if (!string.IsNullOrWhiteSpace(line)) _lastMessage = line.Trim();
    }

    /// <summary>Ten times a second while frames arrive, so alt-tabbing isn't counted as stutter.</summary>
    void CheckGameInFront()
    {
        long now = Environment.TickCount64;
        if (now - _frontCheckedAt < 100 || _target is not { } game) return;
        _frontCheckedAt = now;
        _data.SetGameInFront(GameDetector.IsInFront(game));
    }

    void OnPresentMonExited(Process pm)
    {
        if (!ReferenceEquals(pm, _pm)) return;
        var frames = _data.Snapshot().Frames;
        int code = SafeExitCode(pm);
        Finish();
        Status(frames > 0
            ? $"{_target?.Name} closed. " + SummaryText()
            : $"PresentMon exited (code {code}) without frames. {_lastMessage}".Trim());
    }

    void Stop(string reason)
    {
        if (_pm is null) return;
        _stopping = true;
        try { if (!_pm.HasExited) _pm.Kill(); _pm.WaitForExit(2000); } catch { }
        // Make sure the ETW session is gone even if PresentMon was killed mid-trace.
        try
        {
            using var cleanup = Process.Start(new ProcessStartInfo(_pmPath,
                ["--terminate_existing_session", "--session_name", SessionName])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            cleanup?.WaitForExit(3000);
        }
        catch { }
        Finish();
        Status((reason + " " + SummaryText()).Trim());
    }

    void Finish()
    {
        _pm?.Dispose();
        _pm = null;
        if (_log is not null)
        {
            try { _log.Finish(_data.Summary()); } catch { }
            _log.Dispose();
            _log = null;
        }
        SetRunning(false);
        Render();
    }

    void SetRunning(bool running)
    {
        // START is always green and STOP always red; the one you can't use right
        // now is dimmed. They stay enabled so Windows doesn't gray out the colors
        // (Start/Stop already ignore a click that doesn't apply).
        SetStartColors(_start, active: !running);
        SetStopColors(_stop, active: running);
        UpdateInfo();
    }

    /// <summary>START: green background, white text.</summary>
    static void SetStartColors(Button b, bool active)
    {
        b.BackColor = active ? Theme.Green : Theme.GreenDim;
        b.ForeColor = active ? Color.White : Color.FromArgb(170, 210, 185);
        b.FlatAppearance.BorderColor = b.BackColor;
        b.FlatAppearance.MouseOverBackColor = active ? Theme.GreenHover : Theme.GreenDim;
        b.FlatAppearance.MouseDownBackColor = Theme.GreenDim;
    }

    /// <summary>STOP: dark red background, bright red text.</summary>
    static void SetStopColors(Button b, bool active)
    {
        b.BackColor = Theme.StopBg;
        b.ForeColor = active ? Theme.RedHover : Color.FromArgb(150, 50, 58);
        b.FlatAppearance.BorderColor = active ? Theme.Red : Theme.StopBg;
        b.FlatAppearance.MouseOverBackColor = active ? Theme.StopBgHover : Theme.StopBg;
        b.FlatAppearance.MouseDownBackColor = Theme.RedDim;
    }

    static int SafeExitCode(Process p) { try { return p.ExitCode; } catch { return -1; } }

    // ---------------------------------------------------------------- display

    void Render()
    {
        // Polls once a second: foreground check and running-process scan.
        _detector.Update(refreshRunning: true);

        if (_pm is not null && _target is { } target && GameDetector.ForegroundGame() is { } front && front.Exes.Intersect(target.Exes, StringComparer.OrdinalIgnoreCase).Any())
            _data.SetRefreshRate(GameDetector.FrontMonitorHz());

        var s = _data.Snapshot();
        var sys = _sys.Latest;
        string name = _target?.Name ?? "";
        string title = _pm is not null ? $"● LIVE  {name}" : s.Frames > 0 ? $"STOPPED  {name}" : "IDLE";

        _ladder.SetRows(title, BuildRows(s, sys, compact: false));
        if (_overlay.Visible) _overlay.SetRows(_pm is not null ? $"● {name}" : title, BuildRows(s, sys, compact: true));

        // Every tick (once a second): metrics log row, status and game-running check.
        if (_pm is not null && s.Frames > 0)
            _log?.WriteMetrics(s, sys, Limiter(s, sys), _parser.PresentMode);
        if (_pm is not null)
            Status($"Capturing {name}  ·  {s.Frames:N0} frames" + (s.Frames == 0 && _lastMessage.Length > 0 ? "  ·  " + _lastMessage : ""));
        UpdateInfo();
    }

    List<StatRow> BuildRows(Snapshot s, SystemSample? sys, bool compact)
    {
        var rows = new List<StatRow>();
        bool have = s.Frames > 0;
        if (sys is not null && sys.GpuMHz > _peakGpuMHz) _peakGpuMHz = sys.GpuMHz;
        void Add(StatRow r, bool inCompact = true) { if (!compact || inCompact) rows.Add(r); }

        if (have)
        {
            Add(new("SMOOTHNESS", Header: true), false);
            Add(new("FPS", $"{Fmt(s.Fps, "0.0")}  ({Fmt(s.FrameTimeMs, "0.00")} ms)"));
            Add(new("1% low", Fmt(s.Low1Fps, "0.0") + " fps"));
            Add(new("0.1% low", Fmt(s.Low01Fps, "0.0") + " fps"), false);
            Add(new("Jitter", "± " + Fmt(s.FrameTimeStdDevMs, "0.00") + " ms"), false);
            var st = s.Stutter;
            Add(new("Stutters (10 s)", st.RecentSevere > 0 ? $"{st.Recent}  ({st.RecentSevere} severe)" : st.Recent.ToString(),
                ValueColor: st.Recent > 0 ? Theme.BadText : null));
            Add(new("Micro-stutters", Fmt(st.MicroPerSecond, "0") + " /s"), false);

            // The only bars: CPU and GPU frame time, scaled to the total frame time, so the
            // longer one (red) is the bottleneck and the gap between them is easy to see.
            var limiter = Limiter(s, sys);
            bool cpuLonger = !(s.GpuFrameMs > s.CpuFrameMs);
            Add(new("BOTTLENECK", Header: true, Value: limiter), false);
            Add(new("Bottleneck", limiter, ValueColor: Theme.Red), compact);
            Add(new("CPU frametime", Fmt(s.CpuFrameMs, "0.00") + " ms", Ratio(s.CpuFrameMs, s.FrameTimeMs),
                BarColor: cpuLonger ? Theme.Red : Theme.BarGray));
            Add(new("GPU frametime", Fmt(s.GpuFrameMs, "0.00") + " ms", Ratio(s.GpuFrameMs, s.FrameTimeMs),
                BarColor: cpuLonger ? Theme.BarGray : Theme.Red));

            Add(new("LATENCY", Header: true), false);
            if (!double.IsNaN(s.PcLatencyMs))
                Add(new("PC Latency", Fmt(s.PcLatencyMs, "0.0") + " ms"));
            else
                Add(new("PC Latency", "n/a (enable Reflex in the game)", ValueColor: Theme.Muted), false);
            Add(new("Render latency", Fmt(s.RenderLatencyMs, "0.0") + " ms"), compact && double.IsNaN(s.PcLatencyMs));
            var mode = _parser.PresentMode;
            Add(new("Present mode", Shorten(mode),
                ValueColor: mode.StartsWith("Hardware:", StringComparison.Ordinal) ? Theme.Text : mode.Length > 0 ? Theme.Red : null), false);

            Add(new("LOAD", Header: true), false);
        }
        else
        {
            Add(new("LOAD", Header: true,
                Value: _pm is not null ? "waiting for frames (the game must be drawing)" : "start a capture for game metrics"), false);
        }

        if (sys is not null)
        {
            Add(new("GPU usage", Fmt(sys.GpuUsagePct, "0") + " %"));
            Add(new("CPU usage", Fmt(sys.CpuUsagePct, "0") + " %"));
            Add(new("CPU clock", $"{Fmt(sys.AvgGHz, "0.00")} GHz"));
            // Highest GPU graphics clock seen during this capture (NVIDIA only).
            Add(new("GPU clock max", _peakGpuMHz > 0 ? $"{_peakGpuMHz:0} MHz" : "n/a",
                ValueColor: _peakGpuMHz > 0 ? null : Theme.Muted), false);
        }
        else
        {
            Add(new("GPU / CPU", "reading…", ValueColor: Theme.Muted));
        }
        return rows;
    }

    static double Ratio(double v, double max) =>
        double.IsNaN(v) || double.IsNaN(max) || max <= 0 ? double.NaN : Math.Clamp(v / max, 0, 1);

    /// <summary>
    /// What is holding the frame rate back, from CPU and GPU frame time vs. total frame time:
    /// - GPU busy for ~all of the frame: GPU-bound.
    /// - CPU busy for ~all of it: CPU-bound, unless the game caps FPS itself (an in-game limiter's
    ///   sleep counts as CPU time), so a maxed core confirms it.
    /// - Both have idle time: something else sets the pace (V-Sync, a driver cap or Reflex).
    /// </summary>
    static string Limiter(Snapshot s, SystemSample? sys)
    {
        if (double.IsNaN(s.GpuBusyPct)) return "–";
        if (s.GpuBusyPct >= 90) return "GPU-bound";
        if (s.CpuBusyPct >= 90)
            return sys?.BusiestCorePct >= 95 ? "CPU-bound (core maxed)" : "CPU-bound or in-game cap";
        return "Frame cap / V-Sync";
    }

    static string Shorten(string mode) => mode.Length == 0 ? "–" : mode
        .Replace("Hardware: Independent Flip", "Independent Flip")
        .Replace("Hardware Composed: Independent Flip", "Composed Independent Flip")
        .Replace("Composed: Flip", "Composed Flip (adds latency)")
        .Replace("Composed: Copy with GPU GDI", "Composed Copy (adds latency)")
        .Replace(" (tearing allowed)", ", tearing");

    string SummaryText()
    {
        var x = _data.Summary();
        if (x.Frames == 0) return "";
        var t = $"{x.Frames:N0} frames · avg {x.AvgFps:0.0} fps · 1% low {x.Low1Fps:0.0}";
        if (!double.IsNaN(x.AvgPcLatencyMs)) t += $" · PC Latency {x.AvgPcLatencyMs:0.0} ms";
        else if (!double.IsNaN(x.AvgRenderLatencyMs)) t += $" · render latency {x.AvgRenderLatencyMs:0.0} ms";
        var st = x.Stutter;
        t += $" · {st.Total} stutter{(st.Total == 1 ? "" : "s")}";
        if (st.TotalSevere > 0) t += $" ({st.TotalSevere} severe)";
        if (st.TotalFpsDrops > 0) t += $" · {st.TotalFpsDrops} FPS drop{(st.TotalFpsDrops == 1 ? "" : "s")}";
        return t + " · saved to logs";
    }

    static string Fmt(double v, string f) => double.IsNaN(v) || double.IsInfinity(v) ? "–" : v.ToString(f);

    void Status(string text) => _statusBar.Text = text;

    void UpdateInfo()
    {
        bool running = _pm is not null;
        _infoStatus.Text = running ? "● Capturing" : "Idle";
        _infoStatus.ForeColor = running ? Theme.Red : Theme.Text;
        var game = running ? _target : _detector.Detected;
        _infoGame.Text = game?.Name ?? "none detected";
        _gameValue.Text = game?.Name ?? "None. Switch to your game.";
        _gameValue.ForeColor = game is null ? Theme.Muted : Theme.Text;
        _infoLog.Text = running && _log is not null ? _log.Name : _lastLogName.Length > 0 ? _lastLogName : "automatic on start";
        _infoPm.Text = PresentMonVersion(_pmPath);
        if (!_hotkeysOk) _keyStart.Text = _keyStop.Text = "hotkey in use";
    }

    static string PresentMonVersion(string path)
    {
        if (!File.Exists(path)) return "not found";
        var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(path), @"\d+\.\d+(\.\d+)?");
        return m.Success ? m.Value : Path.GetFileNameWithoutExtension(path);
    }

    // ---------------------------------------------------------------- actions

    void ToggleOverlay()
    {
        if (_overlay.Visible) { _overlay.Hide(); return; }
        _overlay.Opacity = OverlayOpacity;
        _overlay.Show();
        Render();
    }

    void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(CaptureLog.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{CaptureLog.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Status("Could not open logs folder: " + ex.Message); }
    }

    bool LocatePresentMon()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Locate PresentMon (console version, PresentMon-2.x-x64.exe)",
            Filter = "PresentMon|PresentMon*.exe|Programs|*.exe",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        _pmPath = dlg.FileName;
        UpdateInfo();
        return true;
    }

    static string FindPresentMon()
    {
        foreach (var dir in new[] { AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "PresentMon") })
        {
            if (!Directory.Exists(dir)) continue;
            var hit = Directory.GetFiles(dir, "PresentMon*.exe")
                .Where(f => !Path.GetFileName(f).Contains("Service", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f)
                .FirstOrDefault();
            if (hit is not null) return hit;
        }
        return "";
    }

    // Kept next to the exe (with logs and crash.log) so the whole app folder is portable.
    static string SettingsPath => Path.Combine(AppContext.BaseDirectory, "settings.ini");

    void LoadSettings()
    {
        var map = new Dictionary<string, string>();
        try
        {
            foreach (var line in File.ReadAllLines(SettingsPath))
            {
                int i = line.IndexOf('=');
                if (i > 0) map[line[..i]] = line[(i + 1)..];
            }
        }
        catch { }
        // PresentMon next to the app wins; a remembered location is the fallback.
        _pmPath = FindPresentMon();
        if (_pmPath.Length == 0 && map.TryGetValue("presentmon", out var pm) && File.Exists(pm)) _pmPath = pm;
        if (int.TryParse(map.GetValueOrDefault("overlay_x"), out var x) && int.TryParse(map.GetValueOrDefault("overlay_y"), out var y))
            _overlay.Location = new Point(x, y);
        // Apps to always treat as the game, or never: comma-separated exe names.
        _include = map.GetValueOrDefault("include") ?? "";
        _exclude = map.GetValueOrDefault("exclude") ?? "";
        Games.SetUserLists(_include, _exclude);
    }

    string _include = "", _exclude = "";

    void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllLines(SettingsPath,
            [
                "presentmon=" + _pmPath,
                "overlay_x=" + _overlay.Location.X,
                "overlay_y=" + _overlay.Location.Y,
                "include=" + _include,
                "exclude=" + _exclude,
            ]);
        }
        catch { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason != CloseReason.UserClosing)
            Program.LogError("Window closed: " + e.CloseReason, Environment.StackTrace);
        Stop("");
        SaveSettings();
        _timer.Stop();
        _sys.Dispose();
        _overlay.Close();
        base.OnFormClosing(e);
    }
}
