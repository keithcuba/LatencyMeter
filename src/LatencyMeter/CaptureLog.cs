using System.Globalization;
using System.Text;

namespace LatencyMeter;

/// <summary>
/// Written automatically for every capture, in a "logs" folder next to the exe:
///   &lt;game&gt;_&lt;time&gt;_metrics.csv  the key metrics, once per second.
/// When the capture ends, an "Average" row is inserted right under the header.
/// </summary>
sealed class CaptureLog : IDisposable
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "logs");

    const string Header = "Time,FPS,FrameTime_ms,Jitter_ms,Low1_fps,Low01_fps,Stutters_10s," +
                          "PCLatency_ms,RenderLatency_ms,CPUFrametime_ms,GPUFrametime_ms,Bottleneck,PresentMode,GPUUsage_pct";
    static readonly int ColCount = Header.Split(',').Length;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly UTF8Encoding Utf8 = new(false);

    readonly object _lock = new();
    readonly StreamWriter _metrics;

    // Running totals for the Average row: numeric columns are averaged over the rows that had a value,
    // text columns (Bottleneck, PresentMode) show the most common value.
    readonly double[] _sum = new double[ColCount];
    readonly int[] _count = new int[ColCount];
    readonly string?[] _fmt = new string?[ColCount];
    readonly Dictionary<string, int>?[] _text = new Dictionary<string, int>?[ColCount];
    int _rows;
    bool _finished;

    public DateTime Started { get; } = DateTime.Now;
    public string Name { get; }
    public string MetricsFile => Name + "_metrics.csv";
    string MetricsPath => Path.Combine(Folder, MetricsFile);

    /// <param name="game">Display name of the game (not used in the log).</param>
    /// <param name="exe">Exe being captured, used for the file names.</param>
    public CaptureLog(string game, string exe)
    {
        Directory.CreateDirectory(Folder);
        Name = $"{Path.GetFileNameWithoutExtension(exe)}_{Started:yyyyMMdd_HHmmss}";
        _metrics = new StreamWriter(MetricsPath, false, Utf8);
        _metrics.WriteLine(Header);
    }

    /// <summary>One row per second with the logged metrics.</summary>
    public void WriteMetrics(Snapshot s, SystemSample? sys, string limiter, string presentMode)
    {
        lock (_lock)
        {
            if (_finished) return;
            var r = new StringBuilder(DateTime.Now.ToString("HH:mm:ss", Inv));
            int i = 1;
            void Num(double v, string fmt, string? avgFmt = null)
            {
                _fmt[i] = avgFmt ?? fmt;
                if (!double.IsNaN(v) && !double.IsInfinity(v)) { _sum[i] += v; _count[i]++; }
                r.Append(',').Append(F(v, fmt));
                i++;
            }
            void Text(string v)
            {
                if (v.Length > 0)
                {
                    var d = _text[i] ??= new Dictionary<string, int>();
                    d[v] = d.GetValueOrDefault(v) + 1;
                }
                r.Append(',').Append(Q(v));
                i++;
            }
            Num(s.Fps, "0.0");
            Num(s.FrameTimeMs, "0.00");
            Num(s.FrameTimeStdDevMs, "0.00");
            Num(s.Low1Fps, "0.0");
            Num(s.Low01Fps, "0.0");
            Num(s.Stutter.Recent, "0", "0.0");
            Num(s.PcLatencyMs, "0.0");
            Num(s.RenderLatencyMs, "0.0");
            Num(s.CpuFrameMs, "0.00");
            Num(s.GpuFrameMs, "0.00");
            Text(limiter);
            Text(presentMode);
            Num(sys?.GpuUsagePct ?? double.NaN, "0");
            _rows++;
            _metrics.WriteLine(r);
            _metrics.Flush();
        }
    }

    /// <summary>Closes the metrics file and inserts the Average row under the header.</summary>
    public void Finish(Summary x)
    {
        lock (_lock)
        {
            if (_finished) return;
            _finished = true;
            _metrics.Dispose();
            if (_rows == 0) return;
            var lines = File.ReadAllLines(MetricsPath, Utf8);
            var output = new List<string>(lines.Length + 1) { lines[0], AverageRow() };
            output.AddRange(lines.Skip(1));
            File.WriteAllLines(MetricsPath, output, Utf8);
        }
    }

    string AverageRow()
    {
        var r = new StringBuilder("Average");
        for (int i = 1; i < ColCount; i++)
        {
            r.Append(',');
            if (_text[i] is { Count: > 0 } d)
                r.Append(Q(d.MaxBy(kv => kv.Value).Key));
            else if (_count[i] > 0)
                r.Append((_sum[i] / _count[i]).ToString(_fmt[i] ?? "0.00", Inv));
        }
        return r.ToString();
    }

    static string F(double v, string fmt) => double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString(fmt, Inv);
    static string Q(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public void Dispose()
    {
        lock (_lock) _metrics.Dispose();
    }
}
