using Converge.Services;
using Converge.Utilities;
using Converge.ViewModels;

namespace Converge.Tests;

public sealed class AboutViewModelTests
{
    private readonly FakeLinks _links = new();
    private readonly FakeMusic _music = new();

    [Fact]
    public async Task Donate_and_site_open_their_pages()
    {
        var vm = new AboutViewModel(_links, () => Task.CompletedTask, _music);

        await vm.DonateCommand.ExecuteAsync(null);
        await vm.VisitSiteCommand.ExecuteAsync(null);

        Assert.Equal([AboutViewModel.DonateUrl, AboutViewModel.SiteUrl], _links.Opened);
    }

    [Fact]
    public void Shows_the_assembly_version_and_closes_on_request()
    {
        var vm = new AboutViewModel(_links, () => Task.CompletedTask, _music);
        var closed = false;
        vm.CloseRequested += _ => closed = true;

        vm.CloseCommand.Execute(null);

        Assert.Equal($"Version {AppInfo.Version}", vm.VersionText);
        Assert.Matches(@"^\d+\.\d+\.\d+$", AppInfo.Version);
        Assert.NotEqual("0.0.0", AppInfo.Version);
        Assert.True(closed);
    }

    // The window calls Opened and Closed from its own events, so every way of
    // closing - Close, Esc (the Close button is the cancel button), the window's X,
    // Converge closing under it - reaches Closed.
    [Fact]
    public void Music_plays_while_open_and_stops_on_close()
    {
        var vm = new AboutViewModel(_links, () => Task.CompletedTask, _music);

        vm.Opened();
        Assert.Equal(["start"], _music.Calls);

        vm.CloseCommand.Execute(null);
        vm.Closed();
        Assert.Equal(["start", "stop"], _music.Calls);
    }

    [Fact]
    public void Opening_about_again_starts_the_music_again()
    {
        var first = new AboutViewModel(_links, () => Task.CompletedTask, _music);
        first.Opened();
        first.Closed();

        var second = new AboutViewModel(_links, () => Task.CompletedTask, _music);
        second.Opened();
        second.Closed();

        Assert.Equal(["start", "stop", "start", "stop"], _music.Calls);
    }

    [Fact]
    public async Task A_failing_player_does_not_break_about()
    {
        var vm = new AboutViewModel(_links, () => Task.CompletedTask, new BrokenMusic());
        var closed = false;
        vm.CloseRequested += _ => closed = true;

        vm.Opened();
        await vm.DonateCommand.ExecuteAsync(null);
        vm.CloseCommand.Execute(null);
        vm.Closed();

        Assert.Equal([AboutViewModel.DonateUrl], _links.Opened);
        Assert.True(closed);
    }

    [Fact]
    public void The_track_is_built_into_the_executable()
    {
        var track = AboutMusic.LoadTrack();

        Assert.True(track.Length > 1_000_000);
        Assert.Equal("OggS"u8.ToArray(), track[..4]);
    }

    private sealed class FakeMusic : IAboutMusic
    {
        public List<string> Calls { get; } = [];
        public void Start() => Calls.Add("start");
        public void Stop() => Calls.Add("stop");
    }

    // As when there is no sound device and the player gets it wrong by throwing
    private sealed class BrokenMusic : IAboutMusic
    {
        public void Start() => throw new InvalidOperationException("No sound device");
        public void Stop() => throw new InvalidOperationException("No sound device");
    }

    private sealed class FakeLinks : ILinkOpener
    {
        public List<string> Opened { get; } = [];

        public Task OpenAsync(string url)
        {
            Opened.Add(url);
            return Task.CompletedTask;
        }
    }
}
