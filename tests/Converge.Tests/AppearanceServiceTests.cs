using Converge.Data;
using Converge.Data.Services;
using Converge.Sessions;

namespace Converge.Tests;

// What applies to a session: the connection's own setting, else Converge's
// default (appearance.md)
public sealed class AppearanceServiceTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ConnectionService _connections;
    public AppearanceServiceTests() => _connections = new ConnectionService(_database);

    public void Dispose() => _database.Dispose();

    private static Connection Rdp() => new() { Name = "win", Host = "win", Protocol = "RDP", AuthType = "Password" };

    [Fact]
    public void With_nothing_set_a_session_gets_todays_behaviour()
    {
        var applies = AppearanceService.For(Rdp(), h264Available: false);

        Assert.Equal(AppearanceService.BuiltIn, applies);
        Assert.Equal(Appearance.Automatic, applies.Scale);
        Assert.True(applies.DesktopSize.FitsTab);
        Assert.Equal(32, applies.ColourDepth);
        Assert.False(applies.GraphicsPipeline);
    }

    [Fact]
    public void Auto_turns_the_pipeline_on_only_with_an_h264_decoder()
    {
        Assert.True(AppearanceService.For(Rdp(), h264Available: true).GraphicsPipeline);
        Assert.False(AppearanceService.For(Rdp(), h264Available: false).GraphicsPipeline);
        Assert.True(AppearanceService.For(Rdp(), h264Available: true).PipelineIsAuto);
    }

    [Fact]
    public void On_or_off_on_the_connection_wins_over_auto()
    {
        var off = Rdp();
        off.GraphicsPipeline = false;
        var on = Rdp();
        on.GraphicsPipeline = true;

        Assert.False(AppearanceService.For(off, h264Available: true).GraphicsPipeline);
        Assert.True(AppearanceService.For(on, h264Available: false).GraphicsPipeline);
        Assert.False(AppearanceService.For(on, h264Available: false).PipelineIsAuto);
    }

    [Fact]
    public void The_connections_own_settings_win_over_converges_defaults()
    {
        var connection = Rdp();
        connection.Scale = 200;
        connection.DesktopWidth = 843;
        connection.DesktopHeight = 843;

        var applies = AppearanceService.For(connection, h264Available: false);

        Assert.Equal(200, applies.Scale);
        Assert.Equal(new DesktopSize(843, 843), applies.DesktopSize);
        Assert.Equal(AppearanceService.BuiltIn.ColourDepth, applies.ColourDepth);
    }

    [Fact]
    public void The_mac_is_not_offered_256_colours()
    {
        Assert.Equal([8, 16, 32], AppearanceService.ColourDepthsFor("VNC"));
        Assert.Equal([16, 32], AppearanceService.ColourDepthsFor("Mac"));
        Assert.Equal([15, 16, 24, 32], AppearanceService.ColourDepthsFor("RDP"));
    }

    [Fact]
    public async Task A_session_saving_its_appearance_changes_nothing_else()
    {
        var id = await _connections.AddConnectionAsync(Rdp());
        var before = (await _connections.GetConnectionAsync(id))!;

        var changed = (await _connections.GetConnectionAsync(id))!;
        changed.TerminalFontSize = 20;
        changed.Name = "not saved";
        await _connections.SetAppearanceAsync(changed);

        var after = (await _connections.GetConnectionAsync(id))!;
        Assert.Equal(20, after.TerminalFontSize);
        Assert.Equal(before.Name, after.Name);
        Assert.Equal(before.LastUpdated, after.LastUpdated);
    }

    [Fact]
    public async Task Ctrl_plus_and_minus_step_the_terminal_text_and_remember_it_until_it_is_the_default_again()
    {
        var connection = new Connection { Id = 1, Name = "shell", Protocol = "SSH" };
        var saved = new List<double?>();
        await using var session = new SshSession(connection, new Vault(iterations: 1_000), new KnownHostsService(_database), new NoPrompts())
        {
            SaveAppearance = c => { saved.Add(c.TerminalFontSize); return Task.CompletedTask; }
        };
        Assert.Equal(14, session.Appearance.TerminalFontSize);

        await session.ChangeFontSizeAsync(2);
        Assert.Equal(16, session.Appearance.TerminalFontSize);

        await session.ChangeFontSizeAsync(-2);
        Assert.Equal(14, session.Appearance.TerminalFontSize);
        // Remembered at each step; back at the default it is no longer an override
        Assert.Equal([16, null], saved);

        await session.ChangeFontSizeAsync(-100);
        Assert.Equal(SshSession.SmallestFontSize, session.Appearance.TerminalFontSize);
    }

    [Fact]
    public async Task An_open_session_follows_an_edit_to_its_connection()
    {
        var connection = new Connection { Id = 1, Name = "win", Protocol = "RDP" };
        await using var session = new PlaceholderSession(connection);
        Assert.Equal(Appearance.Automatic, session.Appearance.Scale);

        var manager = new SessionManager(new FixedSessionFactory(session));
        await manager.OpenAsync(connection);
        manager.Refresh([new Connection { Id = 1, Name = "win", Protocol = "RDP", Scale = 200 }]);

        Assert.Equal(200, session.Appearance.Scale);
    }

    private sealed class NoPrompts : ISessionPrompts
    {
        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) => Task.FromResult(false);
        public Task<bool> TrustCertificateAsync(CertificateCheck check) => Task.FromResult(false);
        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt) => Task.FromResult<PasswordReply?>(null);
    }

    [Fact]
    public async Task Overrides_are_saved_edited_and_duplicated_with_the_connection()
    {
        var connection = Rdp();
        connection.Scale = 175;
        connection.GraphicsPipeline = true;
        var id = await _connections.AddConnectionAsync(connection);

        var saved = Assert.Single((await _connections.GetTreeAsync()).RootConnections);
        Assert.Equal(175, saved.Scale);
        Assert.True(saved.GraphicsPipeline);
        Assert.Null(saved.ColourDepth);

        saved.Scale = null;
        saved.ColourDepth = 24;
        await _connections.UpdateConnectionAsync(saved);
        var edited = Assert.Single((await _connections.GetTreeAsync()).RootConnections);
        Assert.Equal(id, edited.Id);
        Assert.Null(edited.Scale);
        Assert.Equal(24, edited.ColourDepth);

        var copy = ConnectionService.DuplicateOf(edited);
        Assert.Equal(24, copy.ColourDepth);
        Assert.True(copy.GraphicsPipeline);
    }
}
