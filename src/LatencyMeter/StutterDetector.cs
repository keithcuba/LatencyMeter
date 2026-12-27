namespace LatencyMeter;

/// <summary>Stutter figures. "Recent" values cover the last 10 s; totals cover the whole capture.</summary>
readonly record struct StutterStats(
    int Recent,              // stutters, severe ones included
    int RecentSevere,
    double MicroPerSecond,   // NaN until there's a second of baseline
    int Total,
    int TotalSevere,
    int TotalFpsDrops);

/// <summary>
/// Finds stutters as they happen, tuned for fast shooters.
///
///   normal  = median frame time of the previous second
///   limit   = 1.8 x the longer of normal and one monitor refresh
///
///   frame >= limit                    slow frame: the picture visibly held still
///   frame >= 2 x normal, under limit  micro-stutter: too short to see alone, reported as a rate
///
/// Slow frames within 100 ms of each other are one stutter, severe if any of them reached 50 ms.
/// Ten or more slow frames in a row are an FPS drop instead.
/// 1.8 rather than 2 because one skipped refresh lands right on 2x, so an exact 2x cutoff misses
/// about half of them.
///
/// Not thread-safe; FrameStats calls it under its lock.
/// </summary>
sealed class StutterDetector
{
    const double LimitFactor = 1.8;
    const double MicroFactor = 2.0;
    const double SevereMs = 50;
    const double MergeMs = 100;
    const int DropFrames = 10;

    const double BaselineMs = 1_000;
    const int BaselineMinFrames = 30;
    const double RecentMs = 10_000;
    const double FreezeMs = 500;    // counted once, then "normal" is relearned
    const double PauseMs = 5_000;   // longer than this isn't play: minimized or loading
    const double DefaultRefreshMs = 1000.0 / 60;

    sealed class Hitch
    {
        public double EndMs, WorstMs;
        public int LongestRun;
        public bool IsDrop => LongestRun >= DropFrames;
        public bool IsSevere => !IsDrop && WorstMs >= SevereMs;
    }

    // The previous second of frames, in arrival order and sorted (for the median).
    readonly Queue<double> _order = new();
    readonly List<double> _sorted = new();
    double _baselineSum;

    readonly List<Hitch> _hitches = new();
    readonly Queue<double> _micro = new(); // when each recent micro-stutter happened
    double _now;            // game time: the sum of all frame times
    double _learningSince;  // when the current baseline was started
    double _undisplayedMs;  // time since the last frame that reached the screen
    int _run;
    double _refreshMs = DefaultRefreshMs;
    bool _active = true;

    /// <summary>Refresh rate of the game's monitor. Values that make no sense are ignored.</summary>
    public void SetRefreshRate(double hz)
    {
        if (hz >= 20 && hz <= 2000) _refreshMs = 1000 / hz;
    }

    /// <summary>False while the game isn't in front, so alt-tabbing never counts.</summary>
    public void SetActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        Relearn();
    }

    public void Add(double frameTimeMs, bool displayed)
    {
        _now += frameTimeMs;
        if (!_active) return;

        // A frame that never reached the screen just makes the previous picture stay up longer.
        _undisplayedMs += frameTimeMs;
        if (!displayed) return;
        double ft = _undisplayedMs;
        _undisplayedMs = 0;
        if (ft >= PauseMs) { Relearn(); return; }

        if (Ready) Classify(ft);
        if (ft >= FreezeMs) Relearn();
        else AddToBaseline(ft);
    }

    bool Ready => _sorted.Count >= BaselineMinFrames && _now - _learningSince >= BaselineMs;

    void Classify(double ft)
    {
        double normal = _sorted[_sorted.Count / 2];
        if (ft >= LimitFactor * Math.Max(normal, _refreshMs))
        {
            _run++;
            var last = _hitches.Count > 0 ? _hitches[^1] : null;
            if (last is null || _now - ft - last.EndMs > MergeMs) _hitches.Add(last = new Hitch());
            last.EndMs = _now;
            last.WorstMs = Math.Max(last.WorstMs, ft);
            last.LongestRun = Math.Max(last.LongestRun, _run);
            return;
        }
        _run = 0;
        if (ft >= MicroFactor * normal) _micro.Enqueue(_now);
        while (_micro.Count > 0 && _now - _micro.Peek() > RecentMs) _micro.Dequeue();
    }

    void AddToBaseline(double ft)
    {
        _order.Enqueue(ft);
        int at = _sorted.BinarySearch(ft);
        _sorted.Insert(at < 0 ? ~at : at, ft);
        _baselineSum += ft;
        while (_order.Count > BaselineMinFrames && _baselineSum - _order.Peek() >= BaselineMs)
        {
            double old = _order.Dequeue();
            _baselineSum -= old;
            _sorted.RemoveAt(_sorted.BinarySearch(old));
        }
    }

    void Relearn()
    {
        _order.Clear();
        _sorted.Clear();
        _micro.Clear();
        _baselineSum = 0;
        _undisplayedMs = 0;
        _run = 0;
        _learningSince = _now;
    }

    public StutterStats Stats()
    {
        int recent = 0, recentSevere = 0, total = 0, severe = 0, drops = 0;
        foreach (var h in _hitches)
        {
            if (h.IsDrop) { drops++; continue; }
            bool isRecent = _now - h.EndMs <= RecentMs;
            total++;
            if (isRecent) recent++;
            if (!h.IsSevere) continue;
            severe++;
            if (isRecent) recentSevere++;
        }

        // Micro-stutters are only looked for once the baseline second is over.
        double watchedMs = Math.Min(RecentMs, _now - _learningSince - BaselineMs);
        double rate = _active && Ready && watchedMs >= BaselineMs
            ? _micro.Count(t => _now - t <= watchedMs) * 1000 / watchedMs
            : double.NaN;
        return new StutterStats(recent, recentSevere, rate, total, severe, drops);
    }
}
