using System.Globalization;
using System.Text;

namespace LatencyMeter;

/// <summary>
/// Written automatically for every capture, in a "logs" folder next to the exe:
///   &lt;game&gt;_&lt;time&gt;_metrics.csv  the key metrics, once per second
/// </summary>
sealed class CaptureLog : IDisposable
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "logs");

    const string Header = "Time,Elapsed_s,FPS,OnScreen_fps,FrameTime_ms,Jitter_ms,Low1_fps,Low01_fps,Stutters_10s,Dropped_pct," +
                          "PCLatency_ms,RenderLatency_ms,CPUFrametime_ms,GPUFrametime_ms,GPUBusy_pct,Bottleneck,PresentMode,GPUUsage_pct";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly UTF8Encoding Utf8 = new(false);

    readonly object _lock = new();
    readonly StreamWriter _metrics;

    public DateTime Started { get; } = DateTime.Now;
    public string Name { get; }
    public string MetricsFile => Name + "_metrics.csv";

    /// <param name="game">Display name of the game (not used in the log).</param>
    /// <param name="exe">Exe being captured, used for the file names.</param>
    public CaptureLog(string game, string exe)
    {
        Directory.CreateDirectory(Folder);
        Name = $"{Path.GetFileNameWithoutExtension(exe)}_{Started:yyyyMMdd_HHmmss}";
        _metrics = new StreamWriter(Path.Combine(Folder, MetricsFile), false, Utf8);
        _metrics.WriteLine(Header);
    }

    /// <summary>One row per second with the logged metrics.</summary>
    public void WriteMetrics(Snapshot s, SystemSample? sys, string limiter, string presentMode)
    {
        lock (_lock)
        {
            double elapsed = (DateTime.Now - Started).TotalSeconds;
            var r = new StringBuilder();
            r.Append(DateTime.Now.ToString("HH:mm:ss", Inv)).Append(',')
             .Append(F(elapsed, "0")).Append(',')
             .Append(F(s.Fps, "0.0")).Append(',').Append(F(s.DisplayedFps, "0.0")).Append(',')
             .Append(F(s.FrameTimeMs, "0.00")).Append(',').Append(F(s.FrameTimeStdDevMs, "0.00")).Append(',')
             .Append(F(s.Low1Fps, "0.0")).Append(',').Append(F(s.Low01Fps, "0.0")).Append(',')
             .Append(s.Stutters).Append(',').Append(F(s.DroppedPct, "0.0")).Append(',')
             .Append(F(s.PcLatencyMs, "0.0")).Append(',').Append(F(s.RenderLatencyMs, "0.0")).Append(',')
             .Append(F(s.CpuFrameMs, "0.00")).Append(',').Append(F(s.GpuFrameMs, "0.00")).Append(',')
             .Append(F(s.GpuBusyPct, "0")).Append(',').Append(Q(limiter)).Append(',').Append(Q(presentMode)).Append(',')
             .Append(F(sys?.GpuUsagePct ?? double.NaN, "0"));
            _metrics.WriteLine(r);
            _metrics.Flush();
        }
    }

    /// <summary>Flushes the metrics file. The summary is no longer written anywhere.</summary>
    public void Finish(Summary x)
    {
        lock (_lock) _metrics.Flush();
    }

    static string F(double v, string fmt) => double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString(fmt, Inv);
    static string Q(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public void Dispose()
    {
        lock (_lock) _metrics.Dispose();
    }
}
