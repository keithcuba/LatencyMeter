using Xunit;

namespace LatencyMeter.Tests;

public class StutterDetectorTests
{
    readonly StutterDetector _d = new();

    public StutterDetectorTests() => _d.SetRefreshRate(240);

    void Play(double seconds, double frameMs, bool displayed = true)
    {
        for (double t = 0; t < seconds * 1000; t += frameMs) _d.Add(frameMs, displayed);
    }

    void Frames(params double[] ms) { foreach (var f in ms) _d.Add(f, true); }

    [Fact]
    public void SteadyPlayHasNoStutters()
    {
        Play(20, 1.44);
        Assert.Equal(new StutterStats(0, 0, 0, 0, 0, 0), _d.Stats());
    }

    [Theory]
    [InlineData(7.4, 0)] // 1.8 x one 240 Hz refresh = 7.5 ms
    [InlineData(7.6, 1)]
    public void LimitIsOneAndEightTenthsRefreshesAtHighFps(double spike, int expected)
    {
        Play(3, 1.44);
        Frames(spike);
        Play(1, 1.44);
        Assert.Equal(expected, _d.Stats().Total);
    }

    [Theory]
    [InlineData(29, 0)] // 1.8 x the 16.67 ms normal frame = 30 ms
    [InlineData(31, 1)]
    public void LimitFollowsTheNormalFrameTimeAtLowFps(double spike, int expected)
    {
        Play(3, 16.67);
        Frames(spike);
        Play(1, 16.67);
        Assert.Equal(expected, _d.Stats().Total);
    }

    [Fact]
    public void SkippedRefreshAtAnFpsCapCounts()
    {
        Play(3, 4.17);
        Frames(8.2); // slightly under 2x
        Assert.Equal(1, _d.Stats().Total);
    }

    [Theory]
    [InlineData(49, 0)]
    [InlineData(50, 1)]
    public void SevereFromFiftyMs(double spike, int severe)
    {
        Play(3, 1.44);
        Frames(spike);
        var s = _d.Stats();
        Assert.Equal((1, severe), (s.Total, s.TotalSevere));
    }

    [Fact]
    public void SlowFramesCloseTogetherAreOneStutter()
    {
        Play(3, 1.44);
        Frames(20, 1.44, 15, 1.44, 12);
        Play(0.05, 1.44);
        Frames(10);
        Assert.Equal(1, _d.Stats().Total);

        Play(0.2, 1.44);
        Frames(10);
        Assert.Equal(2, _d.Stats().Total);
    }

    [Fact]
    public void SustainedSlowdownIsAnFpsDropNotStutters()
    {
        Play(3, 1.44);
        Play(5, 10);
        var s = _d.Stats();
        Assert.Equal((0, 1), (s.Total, s.TotalFpsDrops));
    }

    [Fact]
    public void MicroStuttersAreARateAndNeverStutters()
    {
        // 64 slow 4 ms frames a second between 1.4 ms ones, the pattern in the CS2 log.
        for (int i = 0; i < 64 * 15; i++)
        {
            Frames(4);
            for (int j = 0; j < 8; j++) Frames((1000.0 / 64 - 4) / 8);
        }
        var s = _d.Stats();
        Assert.Equal(0, s.Total);
        Assert.InRange(s.MicroPerSecond, 63, 65);
    }

    [Fact]
    public void OnlyTheLastTenSecondsAreRecent()
    {
        Play(3, 1.44);
        Frames(60);
        Play(11, 1.44);
        var s = _d.Stats();
        Assert.Equal((0, 0, 1, 1), (s.Recent, s.RecentSevere, s.Total, s.TotalSevere));
    }

    [Fact]
    public void AltTabIsNotCounted()
    {
        Play(3, 1.44);
        _d.SetActive(false);
        Frames(300);
        Play(5, 33);
        Assert.True(double.IsNaN(_d.Stats().MicroPerSecond));
        _d.SetActive(true);
        Frames(200); // still settling after coming back
        Play(3, 1.44);
        var s = _d.Stats();
        Assert.Equal((0, 0), (s.Total, s.TotalFpsDrops));

        Frames(20);
        Assert.Equal(1, _d.Stats().Total);
    }

    [Fact]
    public void FreezeCountsOnceEvenWithRoughFramesAfterIt()
    {
        Play(3, 1.44);
        Frames(1600, 200, 80, 1.44, 40);
        Play(3, 1.44);
        var s = _d.Stats();
        Assert.Equal((1, 1), (s.Total, s.TotalSevere));
    }

    [Fact]
    public void LongPauseIsNotAStutter()
    {
        Play(3, 1.44);
        Play(20, 102, displayed: false); // minimized or loading: nothing reaches the screen
        Play(3, 1.44);
        Assert.Equal(0, _d.Stats().Total);
    }

    [Fact]
    public void UndisplayedFramesExtendTheOneOnScreen()
    {
        Play(3, 1.44);
        for (int i = 0; i < 6; i++) _d.Add(1.44, false);
        Frames(1.44); // 10 ms without a new picture
        Assert.Equal(1, _d.Stats().Total);
    }

    [Fact]
    public void NonsenseRefreshRateIsIgnored()
    {
        _d.SetRefreshRate(0);
        Play(3, 1.44);
        Frames(8);
        Assert.Equal(1, _d.Stats().Total);
    }

    [Fact]
    public void KeepsUpAtAThousandFps()
    {
        var rnd = new Random(1);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 600_000; i++) _d.Add(0.8 + rnd.NextDouble() * 0.4, true); // 10 minutes
        Assert.True(clock.Elapsed.TotalSeconds < 10, $"took {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(0, _d.Stats().Total);
    }

    [Fact]
    public void FrameStatsReportsStutters()
    {
        var stats = new FrameStats();
        stats.SetRefreshRate(240);
        void Add(double ms) => stats.Add(new Frame(ms, true, 1, 1, 1, double.NaN));
        for (int i = 0; i < 3000; i++) Add(1.44);
        Add(60);
        Add(1.44);
        Assert.Equal((1, 1), (stats.Snapshot().Stutter.Recent, stats.Snapshot().Stutter.RecentSevere));
        Assert.Equal(1, stats.Summary().Stutter.Total);
    }
}
