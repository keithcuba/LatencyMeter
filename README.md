<img src="docs/icon.png" width="96" align="right" alt="">

# LatencyMeter

A small Windows app that shows how smooth a game runs, how much input latency it has, and what
the bottleneck is (CPU or GPU), in real time. It's a front end for Intel's
[PresentMon](https://github.com/GameTechDev/PresentMon), and every capture is logged to CSV.

## Try it
1. Download `LatencyMeter-win-x64.zip` from the [latest release](../../releases/latest).
2. Unzip it anywhere (desktop, USB stick...).
3. Run `LatencyMeter.exe` and allow admin rights (PresentMon needs them to trace frames).
4. Start a game, then press **START** in the app or **Ctrl+Alt+1** in the game.

Needs 64-bit Windows 10 or 11. Nothing to install: the .NET runtime and PresentMon are
included. Windows SmartScreen may warn because the exe isn't code-signed; choose
**More info > Run anyway**.

A minimal front end for Intel PresentMon (console version, 2.x) that shows how smooth a game
runs, how much input latency it has, and what the bottleneck is, in real time. Every capture is
logged to CSV.

## Which app is the game
There's no list of supported games: any game is detected when its window is in front. An app
counts as a game when it isn't a known non-game app (browsers, Discord, OBS, Steam and other
launchers, media players, Office, the Windows shell and anything installed in the Windows folder),
and either:
- it shows a game sign: it's installed in a game library folder (Steam, Epic, Riot, Xbox, GOG,
  Ubisoft, EA, Rockstar...), it's built on a game engine or store SDK (Unreal `-Shipping` exe,
  Unity, Steam/Epic/GOG SDKs, DLSS/FSR/XeSS), or an anti-cheat blocks reading it; or
- its window covers the whole screen (exclusive fullscreen or borderless) and it renders with
  Direct3D, Vulkan or OpenGL.

If a game isn't detected (for example a windowed game installed somewhere unusual), or an app is
detected that shouldn't be, add its exe name to `settings.ini`, comma-separated:
```
include=mygame.exe
exclude=someapp.exe
```
The built-in non-game list is `Games.Excluded` in `Games.cs`.
## Use
There's no game list: the game is detected automatically when it's the window in front. It stays
detected while it runs, so you can switch to the app and press START. An app that has never been
in front is never detected, and apps that aren't games are never captured.

Capture never starts on its own. It starts only when you:
- press **START** (captures the detected game), or
- press **Ctrl+Alt+1** while the game is in front. If anything else is in front, nothing
  is captured.

**Ctrl+Alt+0** or **STOP** ends the capture. **Overlay** shows a small always-on-top view that
never takes focus from the game (drag to move, right-click to hide). It shows over
borderless-windowed games, not exclusive fullscreen.

## Logs (automatic)
Each capture writes one file to the `logs` folder next to the exe (**Open Logs** opens it):
| File | Contents |
|---|---|
| `<exe>_<time>_metrics.csv` | One row per second: Time, FPS, FrameTime_ms, Jitter_ms, Low1_fps, Low01_fps, Stutters_10s, PCLatency_ms, RenderLatency_ms, CPUFrametime_ms, GPUFrametime_ms, Bottleneck, PresentMode, GPUUsage_pct. When the capture stops, an **Average** row is added right under the header (numbers averaged over the capture; Bottleneck and PresentMode show the most common value). |

## Metrics
**Smoothness**: FPS with the frame time in ms; 1% / 0.1% lows; jitter (frame-time spread, last 10 s);
stutters (last 10 s); micro-stutters per second.

A **stutter** is a frame that takes at least 1.8× your normal frame time (the median of the previous
second) or 1.8× one monitor refresh, whichever is longer: 7.5 ms at 700 FPS on a 240 Hz monitor.
- Slow frames within 100 ms of each other count as one stutter. It's **severe** if one took 50 ms or more.
- Ten or more slow frames in a row are an FPS drop, not a stutter.
- **Micro-stutters** are frames of at least 2× normal that stay under that limit. A steady stream of
  them makes a game feel choppy even at high FPS.
- Nothing is counted while the game isn't in front, for a second after you return to it, or for a
  second after a freeze of half a second or more.

**Bottleneck**: CPU frametime and GPU frametime, with bars scaled to the total frame time. The bar
that's nearly full is what limits FPS: **GPU-bound**, **CPU-bound (core maxed)**, **CPU-bound or
in-game cap** (an in-game FPS limiter counts as CPU time), or **Frame cap / V-Sync**.

**Latency**: PC Latency (from the game's Reflex markers, same as FrameView); render latency (CPU
frame start to pixels on screen); present mode (*Independent Flip* is the low-latency path;
*Composed* modes add latency).

**Load**: GPU usage, CPU usage, CPU clock (average), GPU clock max (highest graphics clock seen
during the capture; NVIDIA GPUs, read from the driver's nvml.dll).

## Portable folder
Everything the app uses or writes lives in the folder with the exe:

```
LatencyMeter.exe
PresentMon\PresentMon-2.x.x-x64.exe
logs\          capture CSVs
settings.ini   PresentMon location, overlay position, include/exclude apps
crash.log      only if something goes wrong
```

Copy that folder to another PC and run `LatencyMeter.exe` from it.

## Build from source
Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).
```
cd src/LatencyMeter
dotnet publish -c Release -o ../../dist
```
This builds one self-contained `LatencyMeter.exe` (about 50 MB) with the .NET runtime built in.
Put the PresentMon console exe in `dist/PresentMon/`.

Run the tests (any OS) with `dotnet test` in `tests/LatencyMeter.Tests`.

Releases are built by GitHub Actions (`.github/workflows/release.yml`): pushing a tag like
`v1.0.0` builds the exe, bundles the latest PresentMon console build and publishes the zip.

## Credits
Frame data comes from [Intel PresentMon](https://github.com/GameTechDev/PresentMon) (MIT License),
which the release zip includes along with its license.
