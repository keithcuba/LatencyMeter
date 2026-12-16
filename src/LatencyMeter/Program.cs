namespace LatencyMeter;

static class Program
{
    /// <summary>The icon built into the exe (app.ico), for the window title bars.</summary>
    public static Icon? AppIcon { get; } = LoadIcon();

    static Icon? LoadIcon()
    {
        try { return Environment.ProcessPath is { } p ? Icon.ExtractAssociatedIcon(p) : null; }
        catch { return null; }
    }

    static string CrashLog => Path.Combine(AppContext.BaseDirectory, "crash.log");

    public static void LogError(string what, object? detail)
    {
        try { File.AppendAllText(CrashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {what}{Environment.NewLine}{detail}{Environment.NewLine}{Environment.NewLine}"); }
        catch { }
    }

    [STAThread]
    static void Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            LogError("UI error", e.Exception);
            MessageBox.Show(e.Exception.Message + "\n\nDetails were written to crash.log.", "Latency Meter", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError("Fatal error", e.ExceptionObject);

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
