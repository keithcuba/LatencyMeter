using System.Runtime.InteropServices;

namespace LatencyMeter;

sealed record SystemSample(
    double GpuUsagePct,    // busiest GPU engine, like Task Manager
    double CpuUsagePct,    // all cores
    double BusiestCorePct, // one maxed core = CPU bottleneck even when total is low
    double AvgGHz,
    double MaxGHz,
    double[] CoreGHz,
    double[] CoreUsagePct,
    double GpuMHz);        // graphics clock now (NVIDIA via NVML; NaN elsewhere)

/// <summary>
/// Samples GPU usage and per-core CPU clocks once a second from Windows performance
/// counters (the same ones Task Manager uses). No drivers or vendor SDKs needed.
/// </summary>
sealed class SystemMonitor : IDisposable
{
    readonly object _lock = new();
    readonly IntPtr _query;
    readonly IntPtr _gpu, _perf, _util, _baseFreq;
    readonly System.Threading.Timer? _timer;
    SystemSample? _latest;
    readonly Nvml _nvml = new();

    public SystemSample? Latest => Volatile.Read(ref _latest);

    public SystemMonitor()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) return;
        _gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
        _perf = Add(@"\Processor Information(*)\% Processor Performance");
        _util = Add(@"\Processor Information(*)\% Processor Utility");
        _baseFreq = Add(@"\Processor Information(_Total)\Processor Frequency");
        PdhCollectQueryData(_query); // rate counters need a first sample
        _timer = new System.Threading.Timer(_ => Sample(), null, 1000, 1000);
    }

    IntPtr Add(string path) =>
        PdhAddEnglishCounter(_query, path, IntPtr.Zero, out var c) == 0 ? c : IntPtr.Zero;

    void Sample()
    {
        if (!Monitor.TryEnter(_lock)) return;
        try
        {
            if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return;

            // GPU: instances are per process and engine ("pid_123_luid_..._eng_0_engtype_3D").
            // Sum over processes per engine, then take the busiest engine.
            double gpu = double.NaN;
            var engines = new Dictionary<string, double>();
            foreach (var (name, v) in Read(_gpu))
            {
                int i = name.IndexOf("luid_", StringComparison.Ordinal);
                var key = i >= 0 ? name[i..] : name;
                engines[key] = engines.GetValueOrDefault(key) + v;
            }
            if (engines.Count > 0) gpu = Math.Min(100, engines.Values.Max());

            // CPU clocks: base frequency x % Processor Performance, per core.
            double baseMHz = Read(_baseFreq).Select(x => x.Value).FirstOrDefault(double.NaN);
            var perCore = Read(_perf)
                .Where(x => !x.Name.Contains("_Total"))
                .OrderBy(x => CoreKey(x.Name))
                .ToArray();
            var cores = perCore.Select(x => baseMHz * x.Value / 100 / 1000).ToArray();

            var util = Read(_util);
            var utilByName = util.GroupBy(x => x.Name).ToDictionary(x => x.Key, x => Math.Min(100, x.First().Value));
            double total = utilByName.GetValueOrDefault("_Total", double.NaN);
            var coreUsage = perCore.Select(x => utilByName.GetValueOrDefault(x.Name, double.NaN)).ToArray();
            double busiest = coreUsage.Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Max();

            Volatile.Write(ref _latest, new SystemSample(
                gpu, total, busiest,
                cores.Length > 0 ? cores.Average() : double.NaN,
                cores.Length > 0 ? cores.Max() : double.NaN,
                cores, coreUsage, _nvml.GraphicsMHz()));
        }
        catch { }
        finally { Monitor.Exit(_lock); }
    }

    /// <summary>Sorts "group,core" instance names numerically.</summary>
    static long CoreKey(string name)
    {
        var parts = name.Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], out var g) && int.TryParse(parts[1], out var c)
            ? (long)g * 10_000 + c : long.MaxValue;
    }

    static List<(string Name, double Value)> Read(IntPtr counter)
    {
        var list = new List<(string, double)>();
        if (counter == IntPtr.Zero) return list;
        const uint fmt = PDH_FMT_DOUBLE | PDH_FMT_NOCAP100;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint size = 0;
            uint st = PdhGetFormattedCounterArray(counter, fmt, ref size, out _, IntPtr.Zero);
            if (st != PDH_MORE_DATA || size == 0) return list;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                st = PdhGetFormattedCounterArray(counter, fmt, ref size, out uint count, buf);
                if (st == PDH_MORE_DATA) continue; // instances appeared between calls
                if (st != 0) return list;
                // PDH_FMT_COUNTERVALUE_ITEM_W on x64: name ptr (8), CStatus (4) + pad (4), double (8).
                for (int i = 0; i < count; i++)
                {
                    IntPtr p = buf + i * 24;
                    uint status = (uint)Marshal.ReadInt32(p, 8);
                    if (status > 1) continue; // not VALID_DATA / NEW_DATA
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "";
                    list.Add((name, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16))));
                }
                return list;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return list;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        lock (_lock)
        {
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
            _nvml.Dispose();
        }
    }

    const uint PDH_FMT_DOUBLE = 0x00000200;
    const uint PDH_FMT_NOCAP100 = 0x00008000;
    const uint PDH_MORE_DATA = 0x800007D2;

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);
    [DllImport("pdh.dll")]
    static extern uint PdhCloseQuery(IntPtr query);
}

/// <summary>
/// NVIDIA's management library (nvml.dll ships with the driver). Loaded only if present,
/// so other GPUs just report no clock.
/// </summary>
sealed unsafe class Nvml : IDisposable
{
    readonly IntPtr _lib;
    readonly IntPtr _device;
    readonly delegate* unmanaged<IntPtr, int, uint*, int> _getClock;
    readonly delegate* unmanaged<int> _shutdown;

    public Nvml()
    {
        try
        {
            string path = Path.Combine(Environment.SystemDirectory, "nvml.dll");
            if (!NativeLibrary.TryLoad(path, out _lib) && !NativeLibrary.TryLoad("nvml.dll", out _lib)) return;
            var init = (delegate* unmanaged<int>)NativeLibrary.GetExport(_lib, "nvmlInit_v2");
            var byIndex = (delegate* unmanaged<uint, IntPtr*, int>)NativeLibrary.GetExport(_lib, "nvmlDeviceGetHandleByIndex_v2");
            _getClock = (delegate* unmanaged<IntPtr, int, uint*, int>)NativeLibrary.GetExport(_lib, "nvmlDeviceGetClockInfo");
            _shutdown = (delegate* unmanaged<int>)NativeLibrary.GetExport(_lib, "nvmlShutdown");
            if (init() != 0) { _getClock = null; return; }
            IntPtr dev;
            if (byIndex(0, &dev) != 0) { _getClock = null; return; }
            _device = dev;
        }
        catch { _getClock = null; }
    }

    /// <summary>Current graphics clock in MHz, or NaN.</summary>
    public double GraphicsMHz()
    {
        if (_getClock == null || _device == IntPtr.Zero) return double.NaN;
        uint mhz;
        return _getClock(_device, 0 /* NVML_CLOCK_GRAPHICS */, &mhz) == 0 ? mhz : double.NaN;
    }

    public void Dispose()
    {
        try { if (_device != IntPtr.Zero && _shutdown != null) _shutdown(); } catch { }
    }
}
