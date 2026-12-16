using System.Globalization;

namespace LatencyMeter;

/// <summary>One presented frame. Missing values are NaN.</summary>
readonly record struct Frame(
    double FrameTimeMs,      // MsBetweenPresents
    bool Displayed,          // false if the frame never reached the screen (dropped)
    double UntilDisplayedMs, // Present() call -> on screen
    double CpuBusyMs,        // CPU frame start -> Present() call
    double GpuBusyMs,        // time the GPU was actually working on this frame
    double PcLatencyMs);     // Reflex / PC Latency markers

/// <summary>
/// Parses PresentMon's CSV stream. Columns are found by name from the header,
/// so it works with both v1 and v2 metric layouts.
/// </summary>
sealed class CsvFrameParser
{
    int _ft = -1, _pcl = -1, _until = -1, _cpu = -1, _gpu = -1, _mode = -1, _tearing = -1;
    string? _modeRaw, _tearRaw;

    public bool HasHeader { get; private set; }
    public bool HasPcLatencyColumn => _pcl >= 0;

    /// <summary>Present mode of the latest frame, e.g. "Hardware: Independent Flip".</summary>
    public volatile string PresentMode = "";

    /// <summary>
    /// Feeds one line. Returns true and a frame for data rows. The header row
    /// sets <see cref="HasHeader"/> and returns false; so does any other text.
    /// </summary>
    public bool TryParse(string line, out Frame frame)
    {
        frame = default;
        if (string.IsNullOrWhiteSpace(line)) return false;
        var cols = line.Split(',');

        if (!HasHeader)
        {
            if (cols.Length > 3 && cols[0].Trim().Equals("Application", StringComparison.OrdinalIgnoreCase))
            {
                _ft = Find(cols, "MsBetweenPresents", "FrameTime", "MsBetweenAppStart");
                _pcl = Find(cols, "MsPCLatency", "PCLatency");
                _until = Find(cols, "MsUntilDisplayed");
                _cpu = Find(cols, "MsCPUBusy");
                _gpu = Find(cols, "MsGPUBusy");
                _mode = Find(cols, "PresentMode");
                _tearing = Find(cols, "AllowsTearing");
                HasHeader = _ft >= 0;
            }
            return false;
        }

        double ft = Num(cols, _ft);
        if (!(ft > 0)) return false;
        double until = Num(cols, _until);
        frame = new Frame(
            ft,
            _until < 0 || !double.IsNaN(until),
            until,
            Num(cols, _cpu),
            Num(cols, _gpu),
            Positive(Num(cols, _pcl)));

        UpdatePresentMode(cols);
        return true;
    }

    void UpdatePresentMode(string[] cols)
    {
        if (_mode < 0 || _mode >= cols.Length) return;
        var mode = cols[_mode];
        var tear = _tearing >= 0 && _tearing < cols.Length ? cols[_tearing] : "";
        if (mode == _modeRaw && tear == _tearRaw) return;
        _modeRaw = mode;
        _tearRaw = tear;
        PresentMode = tear == "1" ? mode + " (tearing allowed)" : mode;
    }

    static int Find(string[] cols, params string[] names)
    {
        foreach (var name in names)
            for (int i = 0; i < cols.Length; i++)
                if (cols[i].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                    return i;
        return -1;
    }

    static double Num(string[] cols, int i) =>
        i >= 0 && i < cols.Length &&
        double.TryParse(cols[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v : double.NaN;

    static double Positive(double v) => v > 0 ? v : double.NaN;
}
