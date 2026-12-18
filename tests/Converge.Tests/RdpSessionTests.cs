using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Converge.Data;
using Converge.Data.Services;
using Converge.Sessions;

namespace Converge.Tests;

// RdpSession without a real RDP server: the limits on size and scale, the keys it
// sends, how the user name splits, and the ways a connect fails before the desktop
// opens - no password given, nothing listening, the certificate refused. Edge cases
// the server would have to create are left out (Richard, 2026-10-08: treated as
// bugs if they appear).
public sealed class RdpSessionTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly Prompts _prompts = new("secret");

    public void Dispose() => _database.Dispose();

    private RdpSession Session(int port)
    {
        var session = new RdpSession(
            new Connection { Id = 1, Name = "fake", Protocol = "RDP", Host = "127.0.0.1", Port = port, Username = "user" },
            new Vault(iterations: 1_000), new ServerCertificatesService(_database), new ConnectionService(_database), _prompts);
        // The size a view would give, so connecting does not wait for one
        session.Resize(1280, 800, 100);
        return session;
    }

    // Limits

    [Theory]
    [InlineData(1281, 801, 150, 1280, 801, 150)]
    [InlineData(100, 100, 50, 200, 200, 100)]
    [InlineData(10000, 9000, 600, 8192, 8192, 500)]
    public void Size_and_scale_are_kept_to_what_display_control_accepts(int width, int height, int scale, int expectedWidth, int expectedHeight, int expectedScale)
    {
        Assert.Equal((expectedWidth, expectedHeight, expectedScale), RdpSession.Limit(width, height, scale));
    }

    // Appearance (appearance.md: RDP)

    [Fact]
    public void Automatic_follows_the_view_and_a_fixed_size_and_scale_win_over_it()
    {
        var automatic = AppearanceService.BuiltIn;
        Assert.Equal((2560, 1400, 150), RdpSession.WantedDesktop(automatic, 2560, 1400, 150));

        var fixedSize = automatic with { Scale = 125, DesktopSize = new DesktopSize(1920, 1080) };
        Assert.Equal((1920, 1080, 125), RdpSession.WantedDesktop(fixedSize, 2560, 1400, 150));

        // The resize message takes an even width only
        var cnc = automatic with { DesktopSize = new DesktopSize(843, 843) };
        Assert.Equal((842, 843, 150), RdpSession.WantedDesktop(cnc, 2560, 1400, 150));
    }

    [Fact]
    public void Size_and_scale_apply_at_once_but_colour_and_the_pipeline_need_a_reconnect()
    {
        var opened = AppearanceService.BuiltIn;
        var scaled = opened with { Scale = 200 };

        Assert.Equal(RdpSession.AppearanceChange.Resize, RdpSession.HowToApply(opened, opened, scaled, fixedDesktop: false));
        Assert.Equal(RdpSession.AppearanceChange.Reconnect, RdpSession.HowToApply(opened, opened, scaled, fixedDesktop: true));
        Assert.Equal(RdpSession.AppearanceChange.Reconnect, RdpSession.HowToApply(opened, opened, opened with { ColourDepth = 16 }, fixedDesktop: false));
        Assert.Equal(RdpSession.AppearanceChange.Reconnect, RdpSession.HowToApply(opened, opened, opened with { GraphicsPipeline = true }, fixedDesktop: false));
        Assert.Equal(RdpSession.AppearanceChange.Nothing, RdpSession.HowToApply(opened, opened, opened with { TerminalFontSize = 20 }, fixedDesktop: false));
    }

    [Fact]
    public void A_fixed_desktop_size_stretches_the_picture()
    {
        var connection = new Connection { Id = 1, Name = "fake", Protocol = "RDP", Host = "127.0.0.1", Username = "user" };
        var session = new RdpSession(connection, new Vault(iterations: 1_000), new ServerCertificatesService(_database), new ConnectionService(_database), _prompts);
        var changed = new List<string?>();
        session.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(session.StretchesPicture);

        var manager = new SessionManager(new FixedSessionFactory(session));
        manager.Sessions.Add(session);
        manager.Refresh([new Connection { Id = 1, Name = "fake", Protocol = "RDP", DesktopWidth = 1280, DesktopHeight = 720 }]);

        Assert.True(session.StretchesPicture);
        Assert.Contains(nameof(RdpSession.StretchesPicture), changed);
    }

    // Keys and user names

    [Fact]
    public void Send_Keys_sends_the_scancodes_of_each_combination()
    {
        (byte, bool) ctrl = (0x1D, false), alt = (0x38, false), shift = (0x2A, false), windows = (0x5B, true), esc = (0x01, false);

        Assert.Equal([ctrl, alt, (0x53, true)], RdpSession.KeysFor(KeyCombination.CtrlAltDel));
        Assert.Equal([ctrl, shift, esc], RdpSession.KeysFor(KeyCombination.CtrlShiftEsc));
        Assert.Equal([windows, (0x26, false)], RdpSession.KeysFor(KeyCombination.WindowsL));
        Assert.Equal([windows], RdpSession.KeysFor(KeyCombination.Windows));
        Assert.Equal([alt, (0x0F, false)], RdpSession.KeysFor(KeyCombination.AltTab));
        Assert.Equal([alt, (0x3E, false)], RdpSession.KeysFor(KeyCombination.AltF4));
        Assert.Equal([ctrl, esc], RdpSession.KeysFor(KeyCombination.CtrlEsc));
        Assert.Equal([(0x37, true)], RdpSession.KeysFor(KeyCombination.PrintScreen));
    }

    [Theory]
    [InlineData(@"OFFICE\richard", "richard", "OFFICE")]
    [InlineData("richard", "richard", null)]
    [InlineData("richard@office.local", "richard@office.local", null)]
    public void A_domain_before_a_backslash_goes_as_the_domain(string username, string user, string? domain)
    {
        Assert.Equal((user, domain), RdpSession.SplitUser(username));
    }

    // Failed connects

    [Fact]
    public async Task Cancelling_the_password_prompt_ends_the_connect_as_cancelled()
    {
        _prompts.Password = null;
        await using var session = Session(3389);

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.True(session.Cancelled);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(1, _prompts.PasswordsAsked);
    }

    // No saved password: asked before the tab is made (2026-11-05)
    [Fact]
    public async Task With_no_saved_password_it_is_asked_for_before_the_tab()
    {
        _prompts.Password = null;
        await using var session = Session(3389);

        Assert.False(await session.AskPasswordFirstAsync());
        Assert.True(session.Cancelled);
        Assert.Equal(1, _prompts.PasswordsAsked);
    }

    [Fact]
    public async Task Nothing_listening_fails_the_connect_with_a_reason()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var session = Session(port);

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Failed, session.State);
        Assert.NotEmpty(session.Error);
    }

    [Fact]
    public async Task A_refused_certificate_fails_the_connect_and_says_why()
    {
        await using var server = new TlsOnlyServer();
        await using var session = Session(server.Port);

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, _prompts.CertificatesAsked);
        Assert.Equal(SessionState.Failed, session.State);
        Assert.Equal("The server's certificate was not trusted, so Converge did not connect.", session.Error);
    }

    // Answers the client's connection request choosing plain TLS, then offers a
    // self-signed certificate - as far as an RDP server gets before the client
    // decides whether to trust it
    private sealed class TlsOnlyServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2 _certificate;
        private readonly Task _serving;

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public TlsOnlyServer()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=fake", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
            // Windows' TLS needs the key in a store-backed form, not an ephemeral one
            _certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
            _listener.Start();
            _serving = ServeAsync();
        }

        private async Task ServeAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                // The connection request: a TPKT header with its length, then the rest
                var header = new byte[4];
                await stream.ReadExactlyAsync(header);
                await stream.ReadExactlyAsync(new byte[((header[2] << 8) | header[3]) - 4]);
                // Connection confirm (TPKT, X.224) with a negotiation response
                // choosing TLS (PROTOCOL_SSL)
                await stream.WriteAsync(new byte[]
                {
                    0x03, 0x00, 0x00, 0x13,
                    0x0E, 0xD0, 0x00, 0x00, 0x12, 0x34, 0x00,
                    0x02, 0x00, 0x08, 0x00, 0x01, 0x00, 0x00, 0x00
                });
                using var tls = new SslStream(stream);
                await tls.AuthenticateAsServerAsync(_certificate);
                await tls.ReadExactlyAsync(new byte[1]);
            }
            catch (Exception)
            {
                // The client hung up - the tests look at what the session says
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await Task.WhenAny(_serving, Task.Delay(2000));
            _certificate.Dispose();
        }
    }

    private sealed class Prompts(string? password) : ISessionPrompts
    {
        public string? Password { get; set; } = password;
        public int PasswordsAsked;
        public int CertificatesAsked;

        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) => Task.FromResult(false);

        public Task<bool> TrustCertificateAsync(CertificateCheck check)
        {
            Interlocked.Increment(ref CertificatesAsked);
            return Task.FromResult(false);
        }

        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt)
        {
            Interlocked.Increment(ref PasswordsAsked);
            return Task.FromResult(Password is null ? null : new PasswordReply(Password, false));
        }
    }
}
