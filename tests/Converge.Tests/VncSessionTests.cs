using Converge.Data;
using Converge.Data.Services;
using Converge.Sessions;
using MarcusW.VncClient;

namespace Converge.Tests;

// VncSession against a fake server on loopback (FakeVncServer): state, sizes,
// pointer and keys, clipboard. No real VNC server and no window.
public sealed class VncSessionTests : IAsyncDisposable
{
    private readonly TestDatabase _database = new();
    private readonly Prompts _prompts = new("secret");
    private FakeVncServer _server = new();

    private VncSession Session(bool syncClipboard = true, Action<Connection>? settings = null)
    {
        var connection = new Connection { Id = 1, Name = "fake", Protocol = "VNC", Host = "127.0.0.1", Port = _server.Port, SyncClipboard = syncClipboard };
        settings?.Invoke(connection);
        return new VncSession(connection, new Vault(iterations: 1_000), new ServerCertificatesService(_database), _prompts);
    }

    private async Task<VncSession> ConnectedAsync(bool syncClipboard = true, Action<Connection>? settings = null)
    {
        var session = Session(syncClipboard, settings);
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Connected, session.State);
        return session;
    }

    // State changes from the protocol's threads arrive a moment later. The
    // condition is checked once a try: TakeFrame hands a frame over only once.
    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500; i++)
        {
            if (condition())
                return;
            await Task.Delay(10);
        }
        Assert.Fail("Waited five seconds and it did not happen.");
    }

    private async Task PasswordServerAsync(bool refuse = false)
    {
        await _server.DisposeAsync();
        _server = new FakeVncServer(password: true) { RefuseLogin = refuse };
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _database.Dispose();
    }

    // State

    [Fact]
    public async Task Connects_and_says_it_is_not_encrypted()
    {
        await using var session = await ConnectedAsync();

        await Until(() => session.NotEncrypted);
        Assert.True(session.ShowNotEncryptedNotice);
        Assert.Contains("plain VNC password", session.NotEncryptedText);
        Assert.Null(session.ServerPointer);
    }

    [Fact]
    public async Task The_server_closing_the_connection_ends_the_session_without_an_error()
    {
        await using var session = await ConnectedAsync();

        _server.CloseClient();

        await Until(() => session.State != SessionState.Connected);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Empty(session.Error);
    }

    [Fact]
    public async Task Nonsense_from_the_server_fails_the_session_with_an_error()
    {
        await using var session = await ConnectedAsync();

        await _server.SendNonsenseAsync();

        await Until(() => session.State != SessionState.Connected);
        Assert.Equal(SessionState.Failed, session.State);
        Assert.NotEmpty(session.Error);
    }

    [Fact]
    public async Task Disconnect_closes_the_connection()
    {
        await using var session = await ConnectedAsync();

        await session.DisconnectAsync();

        Assert.Equal(SessionState.Disconnected, session.State);
        await _server.GoneAsync();
    }

    [Fact]
    public async Task Reconnect_opens_a_new_connection_with_nothing_held()
    {
        await using var session = await ConnectedAsync();
        session.Key(KeySymbol.Shift_L, true);
        Assert.Equal(new ClientKey(true, (uint)KeySymbol.Shift_L), await _server.NextAsync<ClientKey>());
        _server.CloseClient();
        await Until(() => session.State == SessionState.Disconnected);

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Connected, session.State);
        Assert.Equal(2, _server.Connections);
        // Shift was held on the old connection only: nothing to release
        session.ReleaseHeld();
        session.Key(KeySymbol.a, true);
        Assert.Equal(new ClientKey(true, (uint)KeySymbol.a), await _server.NextAsync<ClientKey>());
    }

    [Fact]
    public async Task Without_a_saved_password_the_user_is_asked()
    {
        await PasswordServerAsync();
        await using var session = await ConnectedAsync();

        Assert.Equal(1, _prompts.Asked);
    }

    [Fact]
    public async Task A_refused_login_fails_and_the_next_connect_asks_again()
    {
        await PasswordServerAsync(refuse: true);
        await using var session = Session();

        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Failed, session.State);
        Assert.Contains("Wrong password", session.Error);

        _server.RefuseLogin = false;
        await session.ConnectAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Connected, session.State);
        Assert.Equal(2, _prompts.Asked);
    }

    [Fact]
    public async Task Cancelling_the_password_prompt_ends_the_connect_as_cancelled()
    {
        await PasswordServerAsync();
        _prompts.Password = null;
        await using var session = Session();

        await session.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.True(session.Cancelled);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(0, _server.Connections);
    }

    // Sizes

    [Fact]
    public async Task An_update_is_drawn_in_RGBA_at_the_desktop_size()
    {
        await using var session = await ConnectedAsync();

        await _server.SendUpdateAsync(0, 0, 64, 48, 0x112233);

        byte[]? pixels = null;
        var (width, height) = (0, 0);
        await Until(() => session.TakeFrame((p, w, h, _) => (pixels, width, height) = (p.ToArray(), w, h)));
        Assert.Equal((64, 48), (width, height));
        Assert.Equal((64, 48), (session.FrameWidth, session.FrameHeight));
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, pixels![..3]);
    }

    [Fact]
    public async Task Only_the_changed_area_is_handed_on()
    {
        await using var session = await ConnectedAsync();
        await _server.SendUpdateAsync(0, 0, 64, 48, 0x000000);
        await Until(() => session.TakeFrame((_, _, _, _) => { }));

        await _server.SendUpdateAsync(10, 5, 4, 3, 0xFFFFFF);

        ChangedArea changed = default;
        byte[]? pixels = null;
        await Until(() => session.TakeFrame((p, _, _, c) => (pixels, changed) = (p.ToArray(), c)));
        Assert.Equal((10, 5, 13, 7), (changed.Left, changed.Top, changed.Right, changed.Bottom));
        Assert.Equal(0xFF, pixels![(5 * 64 + 10) * 4]);
        Assert.Equal(0x00, pixels[(5 * 64 + 9) * 4]);
    }

    [Fact]
    public async Task Redraw_hands_on_the_whole_screen()
    {
        await using var session = await ConnectedAsync();
        await _server.SendUpdateAsync(0, 0, 64, 48, 0x000000);
        await Until(() => session.TakeFrame((_, _, _, _) => { }));

        session.Redraw();

        ChangedArea changed = default;
        Assert.True(session.TakeFrame((_, _, _, c) => changed = c));
        Assert.Equal((0, 0, 63, 47), (changed.Left, changed.Top, changed.Right, changed.Bottom));
    }

    [Fact]
    public async Task A_server_that_cannot_resize_is_stretched_and_not_asked_to_resize()
    {
        await using var session = await ConnectedAsync();
        Assert.True(session.FixedDesktop);

        session.Resize(800, 600);
        session.Key(KeySymbol.a, true);

        // The key is the next thing sent: no size request before it
        await _server.NextAsync<ClientKey>();
    }

    [Fact]
    public async Task A_server_that_can_resize_is_asked_for_the_view_size()
    {
        await using var session = await ConnectedAsync();

        await _server.SendDesktopSizeAsync(64, 48);
        await Until(() => !session.FixedDesktop);
        session.Resize(800, 600);

        Assert.Equal(new ClientDesktopSize(800, 600), await _server.NextAsync<ClientDesktopSize>());
    }

    [Fact]
    public async Task Scaling_asks_for_a_smaller_desktop_and_stretches_it()
    {
        await using var session = await ConnectedAsync(settings: c => c.Scale = 200);
        Assert.True(session.StretchesPicture);

        await _server.SendDesktopSizeAsync(64, 48);
        await Until(() => !session.FixedDesktop);
        session.Resize(1600, 1000);

        Assert.Equal(new ClientDesktopSize(800, 500), await _server.NextAsync<ClientDesktopSize>());
    }

    [Fact]
    public async Task A_fixed_desktop_size_is_asked_for_whatever_the_view()
    {
        await using var session = await ConnectedAsync(settings: c => (c.DesktopWidth, c.DesktopHeight) = (843, 843));

        await _server.SendDesktopSizeAsync(64, 48);
        await Until(() => !session.FixedDesktop);
        session.Resize(1600, 1000);

        Assert.Equal(new ClientDesktopSize(843, 843), await _server.NextAsync<ClientDesktopSize>());
    }

    [Fact]
    public async Task A_new_picture_quality_is_sent_to_the_server_at_once()
    {
        await using var session = await ConnectedAsync();
        // The fine-grained JPEG quality pseudo-encoding is -512 plus the percentage
        Assert.Contains(-512 + 100, (await _server.NextAsync<ClientEncodings>()).Ids);

        var manager = new SessionManager(new FixedSessionFactory(session));
        manager.Sessions.Add(session);
        manager.Refresh([new Connection { Id = 1, Name = "fake", Protocol = "VNC", PictureQuality = 40 }]);

        Assert.Contains(-512 + 40, (await _server.NextAsync<ClientEncodings>()).Ids);
    }

    [Theory]
    [InlineData(8, 7, 7, 3)]
    [InlineData(16, 31, 63, 31)]
    public async Task A_lower_colour_depth_is_asked_for_and_drawn_right(int depth, int redMax, int greenMax, int blueMax)
    {
        await using var session = await ConnectedAsync(settings: c => c.ColourDepth = depth);

        var asked = await _server.NextAsync<ClientPixelFormat>();
        Assert.Equal((depth, redMax, greenMax, blueMax), (asked.BitsPerPixel, asked.RedMax, asked.GreenMax, asked.BlueMax));

        await _server.SendUpdateAsync(0, 0, 64, 48, 0xFF00FF);
        byte[]? pixels = null;
        await Until(() => session.TakeFrame((p, _, _, _) => pixels = p.ToArray()));
        Assert.Equal(new byte[] { 0xFF, 0x00, 0xFF }, pixels![..3]);
    }

    [Fact]
    public async Task Full_colour_keeps_the_servers_own_format()
    {
        await using var session = await ConnectedAsync();

        await _server.SendUpdateAsync(0, 0, 64, 48, 0x112233);
        await Until(() => session.TakeFrame((_, _, _, _) => { }));

        Assert.Null(VncSession.PixelFormatFor(32));
    }

    [Fact]
    public void Vnc_scaling_shrinks_the_view_and_a_fixed_size_wins()
    {
        var builtIn = Converge.Data.Services.AppearanceService.BuiltIn;
        Assert.Equal((1600, 1000), VncSession.WantedDesktop(builtIn, 1600, 1000));
        Assert.Equal((1280, 800), VncSession.WantedDesktop(builtIn with { Scale = 125 }, 1600, 1000));
        Assert.Equal((843, 843), VncSession.WantedDesktop(builtIn with { DesktopSize = new Converge.Data.Services.DesktopSize(843, 843) }, 1600, 1000));
    }

    [Fact]
    public async Task A_view_size_known_before_the_server_can_resize_is_sent_once_it_can()
    {
        await using var session = await ConnectedAsync();
        session.Resize(800, 600);

        await _server.SendDesktopSizeAsync(64, 48);

        Assert.Equal(new ClientDesktopSize(800, 600), await _server.NextAsync<ClientDesktopSize>());
    }

    [Fact]
    public async Task The_size_asked_for_is_kept_within_limits()
    {
        await using var session = await ConnectedAsync();
        await _server.SendDesktopSizeAsync(64, 48);
        await Until(() => !session.FixedDesktop);

        session.Resize(50, 10_000);

        Assert.Equal(new ClientDesktopSize(200, 8192), await _server.NextAsync<ClientDesktopSize>());
    }

    [Fact]
    public async Task A_new_desktop_size_from_the_server_is_drawn_at_that_size()
    {
        await using var session = await ConnectedAsync();
        await _server.SendUpdateAsync(0, 0, 64, 48, 0x000000);
        await Until(() => session.TakeFrame((_, _, _, _) => { }));

        await _server.SendDesktopSizeAsync(100, 80);
        await _server.SendUpdateAsync(0, 0, 100, 80, 0x0000FF);

        var (width, height) = (0, 0);
        await Until(() => session.TakeFrame((_, w, h, _) => (width, height) = (w, h)) && width == 100);
        Assert.Equal((100, 80), (width, height));
        Assert.Equal((100, 80), (session.FrameWidth, session.FrameHeight));
    }

    // Pointer and keys

    [Fact]
    public async Task A_key_is_pressed_and_released_on_the_server()
    {
        await using var session = await ConnectedAsync();

        session.Key(KeySymbol.a, true);
        session.Key(KeySymbol.a, false);

        Assert.Equal(new ClientKey(true, (uint)KeySymbol.a), await _server.NextAsync<ClientKey>());
        Assert.Equal(new ClientKey(false, (uint)KeySymbol.a), await _server.NextAsync<ClientKey>());
    }

    [Fact]
    public async Task Send_Keys_presses_in_order_and_releases_in_reverse()
    {
        await using var session = await ConnectedAsync();

        session.SendKeys(KeyCombination.CtrlAltDel);

        uint[] keys = [(uint)KeySymbol.Control_L, (uint)KeySymbol.Alt_L, (uint)KeySymbol.Delete];
        foreach (var key in keys)
            Assert.Equal(new ClientKey(true, key), await _server.NextAsync<ClientKey>());
        foreach (var key in Enumerable.Reverse(keys))
            Assert.Equal(new ClientKey(false, key), await _server.NextAsync<ClientKey>());
    }

    [Fact]
    public async Task The_pointer_carries_the_buttons_and_stays_on_the_desktop()
    {
        await using var session = await ConnectedAsync();

        session.Pointer(-5, 10, MouseButtons.Left | MouseButtons.Right);

        Assert.Equal(new ClientPointer(0b101, 0, 10), await _server.NextAsync<ClientPointer>());
    }

    [Fact]
    public async Task A_wheel_notch_is_a_press_and_release_of_the_wheel_button()
    {
        await using var session = await ConnectedAsync();

        session.Wheel(3, 4, MouseButtons.None, MouseButtons.WheelDown);

        Assert.Equal(new ClientPointer((byte)MouseButtons.WheelDown, 3, 4), await _server.NextAsync<ClientPointer>());
        Assert.Equal(new ClientPointer(0, 3, 4), await _server.NextAsync<ClientPointer>());
    }

    [Fact]
    public async Task Losing_focus_releases_held_keys_and_buttons_once()
    {
        await using var session = await ConnectedAsync();
        session.Key(KeySymbol.Shift_L, true);
        session.Pointer(5, 6, MouseButtons.Left);
        await _server.NextAsync<ClientKey>();
        await _server.NextAsync<ClientPointer>();

        session.ReleaseHeld();
        session.ReleaseHeld();
        session.Key(KeySymbol.a, true);

        Assert.Equal(new ClientKey(false, (uint)KeySymbol.Shift_L), await _server.NextAsync<ClientKey>());
        Assert.Equal(new ClientPointer(0, 5, 6), await _server.NextAsync<ClientPointer>());
        // The second ReleaseHeld had nothing left to send
        Assert.Equal(new ClientKey(true, (uint)KeySymbol.a), await _server.NextAsync<ClientKey>());
    }

    [Fact]
    public async Task The_servers_pointer_image_arrives_as_RGBA_with_its_hotspot()
    {
        await using var session = await ConnectedAsync();
        var changed = 0;
        session.PointerChanged += () => Interlocked.Increment(ref changed);

        // Two pixels wide, the first showing
        await _server.SendPointerAsync(1, 0, 2, 1, 0x112233, [0b1000_0000]);

        await Until(() => changed == 1);
        var pointer = session.ServerPointer!;
        Assert.Equal((1, 0, 2, 1), (pointer.HotspotX, pointer.HotspotY, pointer.Width, pointer.Height));
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 255, 0x11, 0x22, 0x33, 0 }, pointer.Rgba);
    }

    // Clipboard

    [Fact]
    public async Task Local_text_goes_to_the_server_once_with_LF_line_ends()
    {
        await using var session = await ConnectedAsync();

        session.OfferLocalClipboard(new ClipboardContent("one\r\ntwo"));
        session.OfferLocalClipboard(new ClipboardContent("one\r\ntwo"));
        session.Key(KeySymbol.a, true);

        Assert.Equal(new ClientCutText("one\ntwo"), await _server.NextAsync<ClientCutText>());
        await _server.NextAsync<ClientKey>();
    }

    [Fact]
    public async Task With_the_clipboard_switched_off_nothing_is_sent_or_raised()
    {
        await using var session = await ConnectedAsync(syncClipboard: false);
        var raised = 0;
        session.RemoteClipboardChanged += _ => raised++;

        session.OfferLocalClipboard(new ClipboardContent("local"));
        await _server.SendCutTextAsync("remote");
        session.Key(KeySymbol.a, true);

        await _server.NextAsync<ClientKey>();
        await _server.SendUpdateAsync(0, 0, 1, 1, 0);
        await Until(() => session.TakeFrame((_, _, _, _) => { }));
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task Server_text_arrives_with_local_line_ends_and_is_not_sent_back()
    {
        await using var session = await ConnectedAsync();
        var received = new List<string?>();
        session.RemoteClipboardChanged += content => { lock (received) received.Add(content.Text); };

        await _server.SendCutTextAsync("one\ntwo");
        await _server.SendCutTextAsync("one\ntwo");
        await _server.SendCutTextAsync("three");

        await Until(() => { lock (received) return received.Count == 2; });
        Assert.Equal(["one" + Environment.NewLine + "two", "three"], received);
        // The local clipboard now holds what the server sent: offering it is not news
        session.OfferLocalClipboard(new ClipboardContent("three"));
        session.Key(KeySymbol.a, true);
        await _server.NextAsync<ClientKey>();
    }

    private sealed class Prompts(string? password) : ISessionPrompts
    {
        public string? Password { get; set; } = password;
        public int Asked;

        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) => Task.FromResult(false);
        public Task<bool> TrustCertificateAsync(CertificateCheck check) => Task.FromResult(false);

        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt)
        {
            Interlocked.Increment(ref Asked);
            return Task.FromResult(Password is null ? null : new PasswordReply(Password, false));
        }
    }
}
