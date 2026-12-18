using Converge.Data;
using Converge.Sessions;
using Microsoft.Extensions.Logging;

namespace Converge.Tests;

// Placeholder sessions that connect at once, so tests do not wait - except a
// host named "unreachable", which takes a minute unless the connect is cancelled
public sealed class TestSessionFactory : ISessionFactory
{
    // A host named "failing..." cannot be reached; "droppable..." connects and can
    // then be dropped by the test, as a server would
    public Session Create(Connection connection) =>
        connection.Host.StartsWith("failing") ? new FailingSession(connection)
        : connection.Host.StartsWith("droppable") ? new DroppableSession(connection)
        : new PlaceholderSession(connection, connection.Host.StartsWith("unreachable") ? TimeSpan.FromMinutes(1) : TimeSpan.Zero);
}

// A session whose connect fails, for the Failed path
internal sealed class FailingSession(Connection connection) : Session(connection)
{
    protected override Task OnConnectAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Host unreachable");

    protected override Task OnDisconnectAsync() => Task.CompletedTask;
}

// A session the test ends as the server would
internal sealed class DroppableSession(Connection connection) : Session(connection)
{
    protected override Task OnConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    protected override Task OnDisconnectAsync() => Task.CompletedTask;
    public void Drop(string? error) => Ended(error);
    public void Exit() => Exited();
}

// A session that records the key combinations sent to it, as RDP and VNC send them
internal sealed class KeySession(Connection connection) : Session(connection), ISendsKeys
{
    public List<KeyCombination> Sent { get; } = [];
    protected override Task OnConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    protected override Task OnDisconnectAsync() => Task.CompletedTask;
    public void SendKeys(KeyCombination keys) => Sent.Add(keys);
}

// A session whose connect finishes when the test says, ignoring cancellation -
// as RDP's does while it waits on the network
internal sealed class SlowSession(Connection connection) : Session(connection)
{
    public readonly TaskCompletionSource Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Closes;
    protected override Task OnConnectAsync(CancellationToken cancellationToken) => Answer.Task;
    protected override Task OnDisconnectAsync()
    {
        Closes++;
        return Task.CompletedTask;
    }
}

// Hands back a prepared session, so a test can drive it from outside
internal sealed class FixedSessionFactory(Session session) : ISessionFactory
{
    public Session Create(Connection connection) => session;
}

public sealed class SessionTests
{
    // RDP unless given: RDP and VNC switch to an open session, SSH opens another
    private static Connection Connection(int id, string name, string protocol = "RDP") =>
        new() { Id = id, Name = name, Host = name + ".example", Port = 22, Protocol = protocol, Username = "admin" };

    [Fact]
    public async Task Disconnecting_while_connecting_stops_the_connect_at_once()
    {
        // The placeholder waits a minute, as an unreachable host would, unless cancelled
        var session = new PlaceholderSession(Connection(1, "down"), TimeSpan.FromMinutes(1));
        var connecting = session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.True(session.IsBusy);

        await session.DisconnectAsync();
        await connecting.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Empty(session.Error);
    }

    [Fact]
    public async Task A_connect_that_succeeds_after_disconnecting_is_closed_not_left_running()
    {
        var session = new SlowSession(Connection(1, "late"));
        var connecting = session.ConnectAsync(TestContext.Current.CancellationToken);
        await session.DisconnectAsync();
        Assert.Equal(1, session.Closes);

        session.Answer.SetResult();
        await connecting;

        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(2, session.Closes);
    }

    [Fact]
    public async Task A_session_moves_through_its_states()
    {
        var session = new PlaceholderSession(Connection(1, "web"), TimeSpan.Zero);
        Assert.Equal(SessionState.New, session.State);

        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.True(session.IsConnected);
        Assert.Equal("Connected", session.StatusText);

        await session.DisconnectAsync();
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.True(session.CanReconnect);
    }

    [Fact]
    public async Task A_failed_connect_keeps_the_reason()
    {
        var session = new FailingSession(Connection(1, "web"));

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.Equal("Host unreachable", session.Error);
        Assert.True(session.CanReconnect);
    }

    [Fact]
    public async Task A_session_the_server_ends_is_disconnected_or_failed()
    {
        var clean = new DroppableSession(Connection(1, "a"));
        await clean.ConnectAsync(TestContext.Current.CancellationToken);
        clean.Drop(null);
        Assert.Equal(SessionState.Disconnected, clean.State);

        var broken = new DroppableSession(Connection(2, "b"));
        await broken.ConnectAsync(TestContext.Current.CancellationToken);
        broken.Drop("Connection reset");
        Assert.Equal(SessionState.Failed, broken.State);
        Assert.Equal("Connection reset", broken.Error);
    }

    [Fact]
    public async Task Opening_an_open_connection_switches_to_it_and_reconnects_it_if_it_ended()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var web = Connection(1, "web");
        var first = await manager.OpenAsync(web);
        await manager.OpenAsync(Connection(2, "db"));
        await first.DisconnectAsync();

        var again = await manager.OpenAsync(web);

        Assert.Same(first, again);
        Assert.Same(first, manager.ActiveSession);
        Assert.True(first.IsConnected);
        Assert.Equal(2, manager.Sessions.Count);
    }

    [Fact]
    public async Task An_edited_connection_reaches_its_open_sessions_for_the_next_connect()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var session = await manager.OpenAsync(Connection(1, "web"));
        await session.DisconnectAsync();
        var edited = Connection(1, "web");
        edited.Username = "fixed";

        manager.Refresh([edited, Connection(2, "other")]);

        Assert.Same(edited, session.Connection);
    }

    [Fact]
    public async Task A_clean_exit_closes_the_tab_but_a_drop_keeps_it()
    {
        var exiting = new DroppableSession(Connection(1, "a"));
        var manager = new SessionManager(new FixedSessionFactory(exiting));
        await manager.OpenAsync(exiting.Connection);

        exiting.Exit();

        Assert.Empty(manager.Sessions);

        var dropping = new DroppableSession(Connection(2, "b"));
        manager = new SessionManager(new FixedSessionFactory(dropping));
        await manager.OpenAsync(dropping.Connection);

        dropping.Drop("Connection reset");

        Assert.Single(manager.Sessions);
        Assert.True(dropping.CanReconnect);
    }

    [Fact]
    public void The_factory_makes_ssh_rdp_and_vnc_sessions_and_placeholders_for_the_rest()
    {
        using var database = new TestDatabase();
        var factory = new SessionFactory(new Converge.Data.Services.Vault(iterations: 1_000),
            new Converge.Data.Services.KnownHostsService(database),
            new Converge.Data.Services.ServerCertificatesService(database), new Converge.Data.Services.ConnectionService(database), new NoPrompts());

        Assert.IsType<SshSession>(factory.Create(Connection(1, "a", "SSH")));
        Assert.IsType<RdpSession>(factory.Create(new Connection { Id = 2, Name = "b", Protocol = "RDP" }));
        Assert.IsType<VncSession>(factory.Create(new Connection { Id = 3, Name = "c", Protocol = "VNC" }));
        Assert.IsType<VncSession>(factory.Create(new Connection { Id = 5, Name = "e", Protocol = "Mac" }));
        Assert.IsType<PlaceholderSession>(factory.Create(new Connection { Id = 4, Name = "d", Protocol = "Telnet" }));
    }

    private sealed class NoPrompts : ISessionPrompts
    {
        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) => Task.FromResult(false);
        public Task<bool> TrustCertificateAsync(CertificateCheck check) => Task.FromResult(false);
        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt) => Task.FromResult<PasswordReply?>(null);
    }

    [Fact]
    public async Task Moving_a_tab_changes_the_order_and_keeps_the_tab_in_front()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var a = await manager.OpenAsync(Connection(1, "a"));
        var b = await manager.OpenAsync(Connection(2, "b"));
        var c = await manager.OpenAsync(Connection(3, "c"));
        manager.ActiveSession = b;

        manager.Move(a, 2);
        Assert.Equal([b, c, a], manager.Sessions);
        Assert.Same(b, manager.ActiveSession);

        manager.Move(a, 0);
        Assert.Equal([a, b, c], manager.Sessions);

        // Past either end goes to that end
        manager.Move(b, 99);
        Assert.Equal([a, c, b], manager.Sessions);
        manager.Move(b, -1);
        Assert.Equal([b, a, c], manager.Sessions);
        Assert.Same(b, manager.ActiveSession);
    }

    [Fact]
    public async Task Tab_actions_are_logged_by_name_and_a_moving_tab_is_not_a_switch()
    {
        var log = new RecordingLogger();
        var manager = new SessionManager(new TestSessionFactory(), log);
        var a = await manager.OpenAsync(Connection(1, "a"));
        var b = await manager.OpenAsync(Connection(2, "b"));
        log.Lines.Clear();

        // The tab strip drops its selection while a tab moves, then restores it
        manager.ActiveSession = null;
        manager.Move(a, 1);
        manager.ActiveSession = b;
        manager.PopOut(b);
        manager.FullScreenChanged(b, true);
        manager.Dock(b);
        await manager.CloseAsync(a);

        Assert.Equal(
        [
            "a: tab moved from place 1 to 2",
            "a: tab in front",
            "b: popped out into its own window",
            "b: full screen on",
            "b: docked back into a tab",
            "b: tab in front",
            "a: tab closed",
        ], log.Lines);
    }

    private sealed class RecordingLogger : ILogger<SessionManager>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Assert.Equal(LogLevel.Debug, logLevel);
            Lines.Add(formatter(state, exception));
        }
    }

    [Fact]
    public async Task Moving_a_session_that_is_not_open_does_nothing()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var a = await manager.OpenAsync(Connection(1, "a"));
        var stray = new DroppableSession(Connection(9, "stray"));

        manager.Move(stray, 0);

        Assert.Equal([a], manager.Sessions);
    }

    [Fact]
    public async Task Popping_out_takes_a_session_out_of_the_tabs_and_dock_brings_it_back_in_front()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var a = await manager.OpenAsync(Connection(1, "a"));
        var b = await manager.OpenAsync(Connection(2, "b"));
        var c = await manager.OpenAsync(Connection(3, "c"));
        manager.ActiveSession = b;

        manager.PopOut(b);
        Assert.Equal([a, c], manager.Sessions);
        Assert.Equal([b], manager.PoppedOut);
        Assert.Same(c, manager.ActiveSession);
        Assert.Same(b, manager.FindOpen(2));
        Assert.Equal([a, c, b], manager.All);

        manager.Dock(b);
        Assert.Equal([a, c, b], manager.Sessions);
        Assert.Empty(manager.PoppedOut);
        Assert.Same(b, manager.ActiveSession);
        Assert.True(b.IsConnected);
    }

    [Fact]
    public async Task Opening_a_popped_out_connection_leaves_the_tab_in_front_alone()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var web = Connection(1, "web");
        var popped = await manager.OpenAsync(web);
        var db = await manager.OpenAsync(Connection(2, "db"));
        manager.PopOut(popped);
        await popped.DisconnectAsync();

        var again = await manager.OpenAsync(web);

        Assert.Same(popped, again);
        Assert.Same(db, manager.ActiveSession);
        Assert.True(popped.IsConnected);
        Assert.Equal([db], manager.Sessions);
    }

    [Fact]
    public async Task Closing_a_popped_out_session_and_closing_all_include_popped_out_ones()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var a = await manager.OpenAsync(Connection(1, "a"));
        var b = await manager.OpenAsync(Connection(2, "b"));
        var c = await manager.OpenAsync(Connection(3, "c"));
        manager.PopOut(a);
        manager.PopOut(b);

        await manager.CloseAsync(a);
        Assert.Equal([b], manager.PoppedOut);
        Assert.Same(c, manager.ActiveSession);

        await manager.CloseAllAsync();
        Assert.Empty(manager.All);
        Assert.False(b.IsConnected);
    }

    [Fact]
    public async Task Opening_an_open_ssh_connection_starts_another_session_with_a_numbered_title()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var web = Connection(1, "web", "SSH");

        var first = await manager.OpenAsync(web);
        var second = await manager.OpenAsync(web);
        var third = await manager.OpenAsync(web);

        Assert.Equal(["web", "web (2)", "web (3)"], manager.Sessions.Select(s => s.Title));
        Assert.Same(third, manager.ActiveSession);
        Assert.Equal([first, second, third], manager.FindAllOpen(1));

        // A closed number is used again before a new one
        await manager.CloseAsync(second);
        var again = await manager.OpenAsync(web);
        Assert.Equal("web (2)", again.Title);
    }

    [Fact]
    public async Task Rdp_and_vnc_switch_to_the_open_session()
    {
        var manager = new SessionManager(new TestSessionFactory());
        foreach (var protocol in new[] { "RDP", "VNC" })
        {
            var connection = Connection(protocol == "RDP" ? 1 : 2, protocol, protocol);
            var first = await manager.OpenAsync(connection);
            Assert.Same(first, await manager.OpenAsync(connection));
        }
        Assert.Equal(2, manager.Sessions.Count);
    }

    [Fact]
    public async Task Closing_the_tab_in_front_brings_its_neighbour_forward()
    {
        var manager = new SessionManager(new TestSessionFactory());
        var a = await manager.OpenAsync(Connection(1, "a"));
        var b = await manager.OpenAsync(Connection(2, "b"));
        var c = await manager.OpenAsync(Connection(3, "c"));
        manager.ActiveSession = b;

        await manager.CloseAsync(b);
        Assert.Same(c, manager.ActiveSession);

        await manager.CloseAsync(c);
        Assert.Same(a, manager.ActiveSession);

        await manager.CloseAsync(a);
        Assert.Null(manager.ActiveSession);
        Assert.False(manager.HasSessions);
    }
}
