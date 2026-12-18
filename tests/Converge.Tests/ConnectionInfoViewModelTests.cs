using Converge.Data;
using Converge.Sessions;
using Converge.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Tests;

// The connection information window (Decisions.md: Connection information window)
public class ConnectionInfoViewModelTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Ticks;
        public void Advance(TimeSpan by) => Ticks += by.Ticks;
    }

    private sealed class MeasuredSession(StreamStats stats) : Session(new Connection { Id = 1, Name = "Win2025" }), IMeasuredStream
    {
        public StreamStats Stats { get; } = stats;

        public IReadOnlyList<KeyValuePair<string, string>> StreamFacts() =>
            [new("Desktop", "1920 x 1080 at 100%"), new("Graphics pipeline", "Off")];

        protected override Task OnConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        protected override Task OnDisconnectAsync() => Task.CompletedTask;
    }

    private static (ConnectionInfoViewModel Info, StreamStats Stats, Clock Clock) Open()
    {
        var clock = new Clock();
        var stats = new StreamStats("Win2025", NullLogger.Instance, clock, () => TimeSpan.Zero);
        var session = new MeasuredSession(stats);
        return (new ConnectionInfoViewModel(session, session), stats, clock);
    }

    [Fact]
    public void Before_anything_changes_it_says_why_there_is_no_average()
    {
        var (info, _, _) = Open();

        Assert.All(info.Figures, f => Assert.Equal("-", f.Average));
        Assert.StartsWith("No average yet", info.Coverage);
        Assert.Equal("Win2025: Desktop 1920 x 1080 at 100%; Graphics pipeline Off; nothing measured yet", info.CopyText());
    }

    [Fact]
    public void An_idle_desktop_reads_zero_now_and_keeps_its_average()
    {
        var (info, stats, clock) = Open();
        stats.Received(1000 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        info.Refresh();
        Assert.Equal("8.2", info.Figures[0].Now);

        // A quiet second: the refresh works it out though nothing arrived
        clock.Advance(TimeSpan.FromSeconds(1));
        info.Refresh();

        Assert.Equal("0.0", info.Figures[0].Now);
        Assert.Equal("8.2", info.Figures[0].Average);
        Assert.StartsWith("Average and peak over 1 busy second,", info.Coverage);
    }

    [Fact]
    public void Copy_gives_the_settings_then_the_summary_line_words()
    {
        var (info, stats, clock) = Open();
        stats.Received(1000 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        info.Refresh();

        Assert.StartsWith("Win2025: Desktop 1920 x 1080 at 100%; Graphics pipeline Off; 1 busy seconds; received average 1000 KB/s",
            info.CopyText());
    }

    [Fact]
    public void Start_over_empties_the_window()
    {
        var (info, stats, clock) = Open();
        stats.Received(1000 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        info.Refresh();

        info.StartOverCommand.Execute(null);

        Assert.StartsWith("No average yet", info.Coverage);
        Assert.NotEqual("", stats.Describe());
    }

    [Fact]
    public void A_session_that_is_not_connected_says_so()
    {
        var (info, _, _) = Open();

        Assert.NotEqual("", info.NotConnected);
    }
}
