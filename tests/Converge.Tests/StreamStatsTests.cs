using Converge.Sessions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Tests;

public class StreamStatsTests
{
    // A clock the test moves by hand
    private sealed class Clock : TimeProvider
    {
        public long Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Ticks;
        public void Advance(TimeSpan by) => Ticks += by.Ticks;
    }

    [Fact]
    public void Rates_are_worked_out_once_a_second_has_passed()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock);

        stats.Received(512 * 1024);
        for (var i = 0; i < 30; i++)
            stats.Drawn();
        Assert.Equal(0, stats.KilobytesPerSecond);

        clock.Advance(TimeSpan.FromSeconds(2));
        stats.Received(512 * 1024);

        Assert.Equal(512, stats.KilobytesPerSecond, 3);
        Assert.Equal(15, stats.FramesPerSecond, 3);
    }

    [Fact]
    public void A_quiet_spell_does_not_dilute_the_rate()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock);

        clock.Advance(TimeSpan.FromSeconds(30));
        stats.Received(1024 * 1024);

        Assert.Equal(1024, stats.KilobytesPerSecond, 3);
    }

    [Fact]
    public void Averages_cover_only_the_busy_seconds()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock);
        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Received(100 * 1024);
        clock.Advance(TimeSpan.FromSeconds(20));
        stats.Received(300 * 1024);

        Assert.Equal(200, stats.AverageKilobytesPerSecond, 3);
    }

    [Fact]
    public void Processor_use_is_a_share_of_the_whole_machine()
    {
        var clock = new Clock();
        var processor = TimeSpan.Zero;
        var stats = new StreamStats("test", NullLogger.Instance, clock, () => processor);

        stats.Received(1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        processor = TimeSpan.FromSeconds(Environment.ProcessorCount * 0.25);
        stats.Tick();

        Assert.Equal(25, stats.ProcessorPercent, 3);
    }

    [Fact]
    public void The_summary_gives_time_per_stage_updates_and_each_formats_share()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock, () => TimeSpan.Zero);
        stats.Received(1024);
        stats.Time(StreamStage.Decoding, TimeSpan.FromMilliseconds(500));
        stats.Time(StreamStage.Decoding, TimeSpan.FromMilliseconds(100));
        stats.Update(3);
        stats.Update(1);
        stats.Format("Tight", 3);
        stats.Format("CopyRect");

        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();
        var summary = stats.Describe();

        Assert.Contains("600 ms decoding", summary);
        Assert.Contains("2 screen updates a second, 2.0 rectangles each", summary);
        Assert.Contains("formats Tight 75%, CopyRect 25%", summary);
    }

    // Decisions.md: Connection information window - Start over is the window's
    // alone; the log's summary line keeps the whole session
    [Fact]
    public void Starting_over_clears_the_readout_but_not_the_session()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock, () => TimeSpan.Zero);
        stats.Received(100 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();

        stats.StartOver();
        Assert.Equal(0, stats.Readout().BusySeconds);
        Assert.Equal("", stats.Readout().Description);

        stats.Received(300 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();

        var readout = stats.Readout();
        Assert.Equal(1, readout.BusySeconds);
        Assert.Equal(300 * 1024 * 8 / 1_000_000.0, readout.AverageMegabitsPerSecond, 3);
        Assert.StartsWith("2 busy seconds", stats.Describe());
        Assert.Equal(200, stats.AverageKilobytesPerSecond, 3);
    }

    [Fact]
    public void The_readout_gives_now_average_and_peak_in_megabits()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock, () => TimeSpan.Zero);
        stats.Received(1000 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();
        stats.Received(500 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();

        var readout = stats.Readout();
        Assert.Equal(500 * 1024 * 8 / 1_000_000.0, readout.MegabitsPerSecond, 3);
        Assert.Equal(1000 * 1024 * 8 / 1_000_000.0, readout.PeakMegabitsPerSecond, 3);
        Assert.Equal(750 * 1024 * 8 / 1_000_000.0, readout.AverageMegabitsPerSecond, 3);
    }

    [Fact]
    public void Each_second_starts_counting_again()
    {
        var clock = new Clock();
        var stats = new StreamStats("test", NullLogger.Instance, clock);
        stats.Received(2048);
        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();
        Assert.Equal(2, stats.KilobytesPerSecond, 3);

        clock.Advance(TimeSpan.FromSeconds(1));
        stats.Tick();
        Assert.Equal(0, stats.KilobytesPerSecond, 3);
        Assert.Equal(0, stats.FramesPerSecond, 3);
    }
}
