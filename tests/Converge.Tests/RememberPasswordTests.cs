using Converge.Data;
using Converge.Sessions;

namespace Converge.Tests;

// A password typed at the connect prompt is saved only when "Remember" is ticked
// and the connect succeeds (Decisions.md: Passwords typed at the prompt)
public class RememberPasswordTests
{
    [Fact]
    public async Task Ticked_and_connected_saves_the_password()
    {
        var saved = new List<string>();
        var session = new PromptingSession(new PasswordReply("secret", Remember: true), succeed: true, saved);
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["secret"], saved);
    }

    [Fact]
    public async Task Ticked_but_failed_saves_nothing()
    {
        var saved = new List<string>();
        var session = new PromptingSession(new PasswordReply("typo", Remember: true), succeed: false, saved);
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Failed, session.State);
        Assert.Empty(saved);
    }

    [Fact]
    public async Task Not_ticked_saves_nothing()
    {
        var saved = new List<string>();
        var session = new PromptingSession(new PasswordReply("secret", Remember: false), succeed: true, saved);
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Empty(saved);
    }

    [Fact]
    public async Task A_later_connect_without_the_prompt_saves_nothing_again()
    {
        var saved = new List<string>();
        var session = new PromptingSession(new PasswordReply("secret", Remember: true), succeed: true, saved);
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        await session.DisconnectAsync();
        session.Ask = false;
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["secret"], saved);
    }

    // Cancelling the prompt means "do not connect": no failure, and the tab closes
    // (2026-11-05)
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the protocol's library wraps the cancellation in its own error
    public async Task Cancelling_the_prompt_ends_the_connect_as_cancelled_not_failed(bool wrapped)
    {
        var session = new CancellingSession(wrapped);
        var raised = 0;
        session.PromptCancelled += (_, _) => raised++;

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.True(session.Cancelled);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Empty(session.Error);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task Cancelling_the_prompt_closes_the_tab()
    {
        var manager = new SessionManager(new FixedSessionFactory(new CancellingSession(wrapped: false)));

        var session = await manager.OpenAsync(new Connection { Id = 1, Name = "c", Protocol = "RDP" });

        Assert.True(session.Cancelled);
        Assert.Empty(manager.Sessions);
    }

    [Fact]
    public async Task A_failure_after_a_password_was_given_is_still_a_failure()
    {
        var session = new PromptingSession(new PasswordReply("typo", Remember: false), succeed: false, []);

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.False(session.Cancelled);
        Assert.Equal(SessionState.Failed, session.State);
    }

    // SSH and RDP with no saved password ask before the tab is made: cancelling
    // never adds a tab (2026-11-05)
    [Fact]
    public async Task Cancelled_before_the_tab_no_tab_is_ever_made()
    {
        var session = new AskFirstSession(null);
        var manager = new SessionManager(new FixedSessionFactory(session));
        var changes = 0;
        manager.Sessions.CollectionChanged += (_, _) => changes++;

        await manager.OpenAsync(new Connection { Id = 1, Name = "c", Protocol = "RDP" });

        Assert.True(session.Cancelled);
        Assert.Equal(0, changes);
        Assert.Equal(0, session.Connects);
    }

    [Fact]
    public async Task Answered_before_the_tab_the_connect_uses_it_without_asking_again()
    {
        var saved = new List<string>();
        var session = new AskFirstSession(new PasswordReply("secret", Remember: true), saved);
        var manager = new SessionManager(new FixedSessionFactory(session));

        await manager.OpenAsync(new Connection { Id = 1, Name = "c", Protocol = "RDP" });

        Assert.Equal(SessionState.Connected, session.State);
        Assert.Equal(["secret"], session.Passwords);
        Assert.Equal(1, session.Prompts.Asked);
        Assert.Equal(["secret"], saved);
        Assert.Single(manager.Sessions);
    }

    // Needs a password first; its connect asks again the way the protocols do,
    // which the answer given first satisfies
    private sealed class AskFirstSession : Session
    {
        public CountingPrompts Prompts { get; }
        public List<string?> Passwords { get; } = [];
        public int Connects;

        public AskFirstSession(PasswordReply? reply, List<string>? saved = null) : base(new Connection { Id = 1, Name = "c" })
        {
            Prompts = new CountingPrompts(reply);
            SavePassword = (_, password) =>
            {
                saved?.Add(password);
                return Task.CompletedTask;
            };
        }

        protected override PasswordPrompt? PasswordNeededFirst() => new(Prompts, "Connect", "Password:");

        protected override async Task OnConnectAsync(CancellationToken cancellationToken)
        {
            Connects++;
            Passwords.Add(await AskPasswordAsync(Prompts, "Connect", "Password:"));
        }

        protected override Task OnDisconnectAsync() => Task.CompletedTask;
    }

    private sealed class CountingPrompts(PasswordReply? reply) : ISessionPrompts
    {
        public int Asked;
        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) => Task.FromResult(false);
        public Task<bool> TrustCertificateAsync(CertificateCheck check) => Task.FromResult(false);
        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt)
        {
            Asked++;
            return Task.FromResult(reply);
        }
    }

    // Asks for a password and is answered with Cancel, then fails the way the
    // protocols do
    private sealed class CancellingSession(bool wrapped) : Session(new Connection { Id = 1, Name = "c" })
    {
        protected override async Task OnConnectAsync(CancellationToken cancellationToken)
        {
            if (await AskPasswordAsync(new Prompts(null), "Connect", "Password:") is null)
            {
                var cancelled = new OperationCanceledException("No password was given.");
                throw wrapped ? new InvalidOperationException("Authentication failed", cancelled) : cancelled;
            }
        }

        protected override Task OnDisconnectAsync() => Task.CompletedTask;
    }

    private sealed class PromptingSession : Session
    {
        private readonly Prompts _prompts;
        private readonly bool _succeed;

        public bool Ask { get; set; } = true;

        public PromptingSession(PasswordReply reply, bool succeed, List<string> saved) : base(new Connection { Id = 1, Name = "c" })
        {
            _prompts = new Prompts(reply);
            _succeed = succeed;
            SavePassword = (_, password) =>
            {
                saved.Add(password);
                return Task.CompletedTask;
            };
        }

        protected override async Task OnConnectAsync(CancellationToken cancellationToken)
        {
            if (Ask)
                await AskPasswordAsync(_prompts, "Connect", "Password:");
            if (!_succeed)
                throw new InvalidOperationException("Authentication failed");
        }

        protected override Task OnDisconnectAsync() => Task.CompletedTask;
    }

    private sealed class Prompts(PasswordReply? reply) : ISessionPrompts
    {
        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) => Task.FromResult(false);
        public Task<bool> TrustCertificateAsync(CertificateCheck check) => Task.FromResult(false);
        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt) => Task.FromResult<PasswordReply?>(reply);
    }
}
