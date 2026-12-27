using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LatencyMeter;

/// <summary>A detected game and the exe names its rendering process can have.</summary>
sealed record Game(string Name, string[] Exes)
{
    public override string ToString() => Name;

    /// <summary>Exe names of this game that are running right now.</summary>
    public string[] RunningExes() => Exes.Where(e =>
    {
        var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(e));
        bool any = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return any;
    }).ToArray();
}

/// <summary>
/// Decides whether the app in front is a game. There is no list of supported games; an app counts
/// as a game when it isn't a known non-game app or part of Windows, and either:
///  - it shows a game sign: it's installed in a game library folder (Steam, Epic, Riot, Xbox, GOG,
///    Ubisoft, EA...), it's built on a game engine (Unreal "-Shipping" exe, Unity, Steam/Epic game
///    SDKs), or an anti-cheat blocks reading it; or
///  - its window covers the whole screen (exclusive fullscreen or borderless) and it renders with
///    Direct3D, Vulkan or OpenGL.
/// settings.ini can force apps in or out: include=a.exe,b.exe and exclude=c.exe,d.exe.
/// </summary>
static class Games
{
    /// <summary>Apps that are never the game, even fullscreen. Exe names, case doesn't matter.</summary>
    public static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows shell
        "explorer.exe", "dwm.exe", "SearchHost.exe", "SearchApp.exe", "StartMenuExperienceHost.exe",
        "ShellExperienceHost.exe", "ShellHost.exe", "TextInputHost.exe", "LockApp.exe", "ApplicationFrameHost.exe",
        "SystemSettings.exe", "Taskmgr.exe", "SnippingTool.exe", "ScreenClippingHost.exe", "Widgets.exe",
        "WidgetBoard.exe", "PhoneExperienceHost.exe", "GameBar.exe", "GameBarFTServer.exe", "XboxGameBarWidgets.exe",
        "WindowsTerminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "OpenConsole.exe",
        // Browsers
        "chrome.exe", "msedge.exe", "msedgewebview2.exe", "firefox.exe", "brave.exe", "opera.exe", "opera_gx.exe",
        "vivaldi.exe", "iexplore.exe", "Arc.exe", "librewolf.exe", "waterfox.exe", "thorium.exe", "zen.exe",
        "chromium.exe", "floorp.exe", "browser.exe",
        // Chat and calls
        "discord.exe", "DiscordPTB.exe", "DiscordCanary.exe", "Slack.exe", "Teams.exe", "ms-teams.exe", "Zoom.exe",
        "Skype.exe", "Telegram.exe", "WhatsApp.exe", "Signal.exe", "Element.exe", "TeamSpeak.exe", "ts3client_win64.exe",
        "Mumble.exe", "Guilded.exe", "Revolt.exe",
        // Streaming, recording, overlays and GPU tools
        "obs.exe", "obs64.exe", "obs32.exe", "Streamlabs OBS.exe", "Streamlabs Desktop.exe", "XSplit.Core.exe",
        "NVIDIA Share.exe", "NVIDIA App.exe", "NVIDIA Overlay.exe", "nvcontainer.exe", "RadeonSoftware.exe",
        "AMDRSSrcExt.exe", "Medal.exe", "Outplayed.exe", "Overwolf.exe", "MSIAfterburner.exe", "RTSS.exe",
        "HWiNFO64.exe", "cpuz.exe", "GPU-Z.exe", "PresentMon.exe", "LatencyMeter.exe", "wallpaper32.exe",
        "wallpaper64.exe", "Lively.exe", "SignalRgb.exe", "iCUE.exe", "lghub.exe", "Razer Synapse 3.exe",
        // Media
        "Spotify.exe", "vlc.exe", "mpc-hc.exe", "mpc-hc64.exe", "mpc-be.exe", "mpc-be64.exe", "mpv.exe",
        "PotPlayer.exe", "PotPlayer64.exe", "PotPlayerMini.exe", "PotPlayerMini64.exe", "wmplayer.exe",
        "Microsoft.Media.Player.exe", "Video.UI.exe", "Music.UI.exe", "Plex.exe", "Kodi.exe", "Netflix.exe",
        "Photos.exe", "Microsoft.Photos.exe", "iTunes.exe", "AppleMusic.exe", "Stremio.exe",
        // Game launchers and stores
        "steam.exe", "steamwebhelper.exe", "EpicGamesLauncher.exe", "EpicWebHelper.exe", "Battle.net.exe",
        "Battle.net Launcher.exe", "Agent.exe", "RiotClientServices.exe", "RiotClientUx.exe", "RiotClientUxRender.exe",
        "Riot Client.exe", "EADesktop.exe", "EABackgroundService.exe", "Origin.exe", "upc.exe", "UbisoftConnect.exe",
        "UbisoftGameLauncher.exe", "UbisoftGameLauncher64.exe", "GalaxyClient.exe", "Playnite.DesktopApp.exe",
        "Playnite.FullscreenApp.exe", "XboxPcApp.exe", "XboxApp.exe", "GamingServices.exe", "Launcher.exe",
        "LauncherPatcher.exe", "RockstarService.exe", "Amazon Games UI.exe", "itch.exe", "HoYoPlay.exe",
        "LeagueClient.exe", "LeagueClientUx.exe", "LeagueClientUxRender.exe", "BsgLauncher.exe",
        // Office, documents, creative and dev tools
        "WINWORD.EXE", "EXCEL.EXE", "POWERPNT.EXE", "OUTLOOK.EXE", "olk.exe", "ONENOTE.EXE", "MSACCESS.EXE",
        "notepad.exe", "notepad++.exe", "Acrobat.exe", "AcroRd32.exe", "SumatraPDF.exe", "Code.exe",
        "Cursor.exe", "devenv.exe", "rider64.exe", "idea64.exe", "pycharm64.exe", "Claude.exe", "ChatGPT.exe",
        "Notion.exe", "Obsidian.exe", "Figma.exe", "Photoshop.exe", "Illustrator.exe", "AfterFX.exe",
        "Adobe Premiere Pro.exe", "Resolve.exe", "blender.exe", "Unity.exe", "Unity Hub.exe", "UnrealEditor.exe",
        "UE4Editor.exe", "Godot.exe", "mstsc.exe", "msrdc.exe", "vmware.exe", "VirtualBoxVM.exe", "parsecd.exe",
        "Moonlight.exe", "AnyDesk.exe", "TeamViewer.exe",
        // Helpers that live next to games: crash reporters, store overlays, anti-cheat bootstrappers
        "CrashReportClient.exe", "UnityCrashHandler64.exe", "UnityCrashHandler32.exe", "EpicOnlineServicesUserInterface.exe",
        "EpicOnlineServicesUIHelper.exe", "start_protected_game.exe", "EasyAntiCheat_EOS_Setup.exe", "EasyAntiCheat_Setup.exe",
        "BEService.exe", "BELauncher.exe", "vgtray.exe", "UnrealCEFSubProcess.exe", "CefSharp.BrowserSubprocess.exe",
    };

    /// <summary>Extra apps from settings.ini: forced to count as the game, or never to.</summary>
    public static readonly HashSet<string> UserIncluded = new(StringComparer.OrdinalIgnoreCase);
    public static readonly HashSet<string> UserExcluded = new(StringComparer.OrdinalIgnoreCase);

    public static void SetUserLists(string? include, string? exclude)
    {
        Fill(UserIncluded, include);
        Fill(UserExcluded, exclude);
        lock (_cache) _cache.Clear();

        static void Fill(HashSet<string> set, string? csv)
        {
            set.Clear();
            foreach (var s in (csv ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                set.Add(s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : s + ".exe");
        }
    }

    public static bool IsExcluded(string exe) => !UserIncluded.Contains(exe) && (Excluded.Contains(exe) || UserExcluded.Contains(exe));

    // Folders that game stores install games into. Their launchers also live in some of these,
    // which is why the launchers are on the excluded list.
    static readonly string[] GameFolders =
    [
        @"\steamapps\common\", @"\epic games\", @"\riot games\", @"\xboxgames\", @"\gog galaxy\games\",
        @"\gog games\", @"\ubisoft game launcher\games\", @"\ea games\", @"\origin games\", @"\rockstar games\",
        @"\amazon games\library\", @"\battlestate games\", @"\call of duty\", @"\hoyoplay\games\",
    ];

    // DLLs that only games load: engines and store SDKs.
    static readonly HashSet<string> GameModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "UnityPlayer.dll", "GameAssembly.dll", "steam_api.dll", "steam_api64.dll", "EOSSDK-Win64-Shipping.dll",
        "EOSSDK-Win32-Shipping.dll", "Galaxy.dll", "Galaxy64.dll", "uplay_r1_loader64.dll", "upc_r2_loader64.dll",
        "GFSDK_Aftermath_Lib.x64.dll", "NvLowLatencyVk.dll", "amd_ags_x64.dll", "bink2w64.dll", "binkw64.dll",
        "fmod.dll", "fmodstudio.dll", "fmodL.dll", "wwise.dll", "discord_game_sdk.dll", "sl.interposer.dll",
        "nvngx_dlss.dll", "nvngx_dlssg.dll", "libxess.dll", "ffx_fsr2_api_x64.dll", "amd_fidelityfx_dx12.dll",
    };

    // DLLs that render 3D.
    static readonly HashSet<string> GraphicsModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "d3d9.dll", "d3d10.dll", "d3d10_1.dll", "d3d11.dll", "d3d12.dll", "vulkan-1.dll", "opengl32.dll",
    };

    sealed class Info
    {
        public string Exe = "", Path = "";
        public bool Excluded, GameSign, Graphics;
        public long CheckedAt;
        public Game? Game;
    }

    static readonly Dictionary<(uint, string), Info> _cache = new();
    const long RecheckMs = 3000; // games load their renderer after a splash screen, so look again

    /// <summary>The game whose window this is, or null when it isn't a game.</summary>
    public static Game? Classify(IntPtr hwnd, uint pid)
    {
        if (pid == 0 || pid == Environment.ProcessId) return null;
        var path = ImagePath(pid);
        if (path.Length == 0) return null;
        var info = Lookup(pid, path);
        if (info.Excluded) return null;
        if (UserIncluded.Contains(info.Exe) || info.GameSign) return info.Game;
        return info.Graphics && CoversMonitor(hwnd) ? info.Game : null;
    }

    static Info Lookup(uint pid, string path)
    {
        lock (_cache)
        {
            if (_cache.Count > 500) _cache.Clear();
            if (!_cache.TryGetValue((pid, path), out var info))
            {
                info = new Info { Path = path, Exe = System.IO.Path.GetFileName(path) };
                info.Excluded = IsExcluded(info.Exe) || IsWindowsPath(path) && !UserIncluded.Contains(info.Exe);
                if (!info.Excluded)
                {
                    var lower = path.ToLowerInvariant();
                    var name = System.IO.Path.GetFileNameWithoutExtension(info.Exe);
                    info.GameSign = GameFolders.Any(lower.Contains)
                        || name.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase);
                    info.Game = new Game(FriendlyName(path, info.Exe), [info.Exe]);
                }
                _cache[(pid, path)] = info;
            }
            if (!info.Excluded && !info.GameSign && !info.Graphics && Environment.TickCount64 - info.CheckedAt >= RecheckMs)
            {
                info.CheckedAt = Environment.TickCount64;
                ScanModules(pid, info);
            }
            return info;
        }
    }

    static void ScanModules(uint pid, Info info)
    {
        var h = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, pid);
        if (h == IntPtr.Zero)
        {
            // We run as admin, so only a protected process (an anti-cheat) refuses this.
            if (Marshal.GetLastWin32Error() == 5) info.GameSign = true;
            return;
        }
        try
        {
            var mods = new IntPtr[1024];
            if (!K32EnumProcessModulesEx(h, mods, (uint)(mods.Length * IntPtr.Size), out uint needed, LIST_MODULES_ALL)) return;
            int n = Math.Min(mods.Length, (int)(needed / IntPtr.Size));
            var sb = new StringBuilder(260);
            for (int i = 0; i < n; i++)
            {
                sb.Clear();
                if (K32GetModuleBaseNameW(h, mods[i], sb, (uint)sb.Capacity) == 0) continue;
                var m = sb.ToString();
                if (GameModules.Contains(m)) { info.GameSign = true; return; }
                if (GraphicsModules.Contains(m)) info.Graphics = true;
            }
        }
        finally { CloseHandle(h); }
    }

    static bool IsWindowsPath(string path)
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return win.Length > 0 && path.StartsWith(win.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the window fills its whole monitor: exclusive fullscreen or borderless.</summary>
    static bool CoversMonitor(IntPtr hwnd)
    {
        var root = GetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        if (!GetWindowRect(root, out var r)) return false;
        var mon = MonitorFromWindow(root, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return false;
        var m = mi.rcMonitor;
        if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return false;
        // A normal maximized window with a title bar can also fill the screen when the taskbar auto-hides.
        long style = GetWindowLongPtr(root, GWL_STYLE).ToInt64();
        bool titleBar = (style & WS_CAPTION) == WS_CAPTION;
        return !(titleBar && IsZoomed(root));
    }

    public static double RefreshRate(IntPtr hwnd)
    {
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfoEx(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref mi)) return 0;
        // 0 and 1 mean "the hardware's default rate", so the real one isn't known.
        var hdc = CreateDCW(mi.szDevice, null, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero) return 0;
        try { return GetDeviceCaps(hdc, VREFRESH) is > 1 and var hz ? hz : 0; }
        finally { DeleteDC(hdc); }
    }

    static string FriendlyName(string path, string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var desc = (info.FileDescription ?? "").Trim();
            if (desc.Length == 0) desc = (info.ProductName ?? "").Trim();
            if (desc.Length > 0 && !desc.Equals(exe, StringComparison.OrdinalIgnoreCase)
                && !desc.Equals(System.IO.Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase))
                return $"{desc} ({exe})";
        }
        catch { }
        return exe;
    }

    public static string ImagePath(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : "";
        }
        finally { CloseHandle(h); }
    }

    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_VM_READ = 0x0010;
    const uint LIST_MODULES_ALL = 3, GA_ROOT = 2, MONITOR_DEFAULTTONEAREST = 2;
    const int GWL_STYLE = -16, VREFRESH = 116;
    const long WS_CAPTION = 0x00C00000;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoEx(IntPtr mon, ref MONITORINFOEX mi);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDCW(string? driver, string? device, string? port, IntPtr mode);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr hdc, int index);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll")] static extern bool K32EnumProcessModulesEx(IntPtr h, [Out] IntPtr[] mods, uint cb, out uint needed, uint filter);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint K32GetModuleBaseNameW(IntPtr h, IntPtr mod, StringBuilder name, uint size);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
}

/// <summary>
/// Detects the game by watching the foreground window (see <see cref="Games"/> for what counts as a
/// game). A game becomes "detected" when it's in front, and stays detected while it keeps running,
/// so you can switch to this app (or a browser, Discord...) and click START.
/// </summary>
sealed class GameDetector
{
    readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);
    Game? _last;

    public Game? Detected => _last;

    public void Update(bool refreshRunning)
    {
        var fg = ForegroundGame();
        if (fg is not null) _last = fg;

        if (refreshRunning)
        {
            _running.Clear();
            foreach (var p in System.Diagnostics.Process.GetProcesses())
            {
                try { _running.Add(p.ProcessName + ".exe"); } catch { }
                finally { p.Dispose(); }
            }
            // Forget the game once it has closed.
            if (_last is not null && fg is null && !_last.Exes.Any(_running.Contains)) _last = null;
        }
    }

    static uint _frontPid;
    static string _frontExe = "";

    /// <summary>
    /// True when this game's window is in front. Cheap enough to call many times a second: the
    /// exe name is only looked up when a different process comes to the front. Call from one thread.
    /// </summary>
    public static bool IsInFront(Game game)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        if (pid != _frontPid)
        {
            _frontPid = pid;
            _frontExe = Path.GetFileName(Games.ImagePath(pid));
        }
        return game.Exes.Contains(_frontExe, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Refresh rate in Hz of the monitor the window in front is on, or 0 if unknown.</summary>
    public static double FrontMonitorHz() => Games.RefreshRate(GetForegroundWindow());

    /// <summary>The game whose window is in front right now, or null.</summary>
    public static Game? ForegroundGame()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            GetWindowThreadProcessId(hwnd, out uint pid);
            return Games.Classify(hwnd, pid);
        }
        catch { return null; }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
}
