namespace LatencyMeter;

sealed record Snapshot(
    long Frames,
    double Fps,              // presented, last 1 s
    double DisplayedFps,     // actually shown on screen, last 1 s
    double FrameTimeMs,
    double FrameTimeStdDevMs, // frame pacing jitter, last 10 s
    double Low1Fps,          // last 10 s
    double Low01Fps,         // last 10 s
    StutterStats Stutter,
    double DroppedPct,       // last 10 s
    double PcLatencyMs,
    double RenderLatencyMs,
    double GpuBusyPct,       // GPU busy time / frame time
    double CpuBusyPct,       // CPU busy time / frame time
    double CpuFrameMs,       // CPU frame time: CPU work per frame (MsCPUBusy), last 1 s
    double GpuFrameMs);      // GPU frame time: GPU work per frame (MsGPUBusy), last 1 s

sealed record Summary(long Frames, double AvgFps, double Low1Fps, double Low01Fps,
                      double DroppedPct, double AvgPcLatencyMs, double AvgRenderLatencyMs,
                      StutterStats Stutter);

/// <summary>
/// Thread-safe rolling statistics. Windows are measured in summed frame time
/// (game time), so they stay correct even if PresentMon's output arrives in bursts.
/// </summary>
sealed class FrameStats
{
    const double RecentWindowMs = 10_000;
    const double ShortWindowMs = 1_000;

    readonly object _lock = new();
    readonly Queue<Frame> _recent = new();
    double _recentSum;

    readonly StutterDetector _stutter = new();

    readonly List<double> _allFrameTimes = new();
    double _allSum, _pclSum, _rlSum;
    long _pclCount, _rlCount, _dropped;

    public void Add(Frame f)
    {
        lock (_lock)
        {
            _recent.Enqueue(f);
            _recentSum += f.FrameTimeMs;
            while (_recent.Count > 1 && _recentSum - _recent.Peek().FrameTimeMs >= RecentWindowMs)
                _recentSum -= _recent.Dequeue().FrameTimeMs;

            _stutter.Add(f.FrameTimeMs, f.Displayed);

            _allFrameTimes.Add(f.FrameTimeMs);
            _allSum += f.FrameTimeMs;
            if (!f.Displayed) _dropped++;
            if (!double.IsNaN(f.PcLatencyMs)) { _pclSum += f.PcLatencyMs; _pclCount++; }
            double rl = RenderLatency(f);
            if (!double.IsNaN(rl)) { _rlSum += rl; _rlCount++; }
        }
    }

    /// <summary>Refresh rate of the monitor the game is on (sets the stutter limit).</summary>
    public void SetRefreshRate(double hz) { lock (_lock) _stutter.SetRefreshRate(hz); }

    /// <summary>Whether the game is in front. Stutters aren't counted while it isn't.</summary>
    public void SetGameInFront(bool inFront) { lock (_lock) _stutter.SetActive(inFront); }

    /// <summary>CPU frame start -> pixels on screen. The best latency proxy when a game has no Reflex markers.</summary>
    static double RenderLatency(Frame f) =>
        f.Displayed ? f.CpuBusyMs + f.UntilDisplayedMs : double.NaN;

    public Snapshot Snapshot()
    {
        Frame[] r;
        long frames;
        StutterStats stutter;
        lock (_lock)
        {
            stutter = _stutter.Stats();
            r = _recent.ToArray();
            frames = _allFrameTimes.Count;
        }
        if (r.Length == 0)
            return new Snapshot(frames, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
                                stutter, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

        // Last 1 s.
        double sum = 0, pclSum = 0, rlSum = 0, gpuBusy = 0, gpuFt = 0, cpuBusy = 0, cpuFt = 0;
        int n = 0, shown = 0, pclN = 0, rlN = 0, gpuN = 0, cpuN = 0;
        for (int i = r.Length - 1; i >= 0 && sum < ShortWindowMs; i--)
        {
            var f = r[i];
            sum += f.FrameTimeMs;
            n++;
            if (f.Displayed) shown++;
            if (!double.IsNaN(f.PcLatencyMs)) { pclSum += f.PcLatencyMs; pclN++; }
            double rl = RenderLatency(f);
            if (!double.IsNaN(rl)) { rlSum += rl; rlN++; }
            if (!double.IsNaN(f.GpuBusyMs)) { gpuBusy += f.GpuBusyMs; gpuFt += f.FrameTimeMs; gpuN++; }
            if (!double.IsNaN(f.CpuBusyMs)) { cpuBusy += f.CpuBusyMs; cpuFt += f.FrameTimeMs; cpuN++; }
        }
        double fps = n * 1000.0 / sum;

        // Last 10 s.
        var ft = new double[r.Length];
        double mean = 0;
        int dropped = 0;
        for (int i = 0; i < r.Length; i++)
        {
            ft[i] = r[i].FrameTimeMs;
            mean += ft[i];
            if (!r[i].Displayed) dropped++;
        }
        mean /= r.Length;
        double var = 0;
        foreach (var x in ft) var += (x - mean) * (x - mean);
        Array.Sort(ft);

        return new Snapshot(
            frames,
            fps,
            shown * 1000.0 / sum,
            1000.0 / fps,
            Math.Sqrt(var / r.Length),
            PercentileFps(ft, 0.99),
            PercentileFps(ft, 0.999),
            stutter,
            dropped * 100.0 / r.Length,
            pclN > 0 ? pclSum / pclN : double.NaN,
            rlN > 0 ? rlSum / rlN : double.NaN,
            gpuFt > 0 ? Math.Min(100, gpuBusy * 100 / gpuFt) : double.NaN,
            cpuFt > 0 ? Math.Min(100, cpuBusy * 100 / cpuFt) : double.NaN,
            cpuN > 0 ? cpuBusy / cpuN : double.NaN,
            gpuN > 0 ? gpuBusy / gpuN : double.NaN);
    }

    public Summary Summary()
    {
        double[] all;
        lock (_lock) all = _allFrameTimes.ToArray();
        Array.Sort(all);
        lock (_lock)
        {
            long n = _allFrameTimes.Count;
            return new Summary(
                n,
                n > 0 ? n * 1000.0 / _allSum : double.NaN,
                PercentileFps(all, 0.99),
                PercentileFps(all, 0.999),
                n > 0 ? _dropped * 100.0 / n : double.NaN,
                _pclCount > 0 ? _pclSum / _pclCount : double.NaN,
                _rlCount > 0 ? _rlSum / _rlCount : double.NaN,
                _stutter.Stats());
        }
    }

    /// <summary>"1% low" style FPS: the given percentile of frame time (sorted ascending), as FPS.</summary>
    static double PercentileFps(double[] sorted, double p)
    {
        if (sorted.Length == 0) return double.NaN;
        int idx = Math.Clamp((int)Math.Ceiling(sorted.Length * p) - 1, 0, sorted.Length - 1);
        return 1000.0 / sorted[idx];
    }
}
