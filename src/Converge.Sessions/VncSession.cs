using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using Converge.Data.Services;
using MarcusW.VncClient;
using MarcusW.VncClient.Output;
using MarcusW.VncClient.Protocol;
using MarcusW.VncClient.Protocol.Implementation.MessageTypes.Outgoing;
using MarcusW.VncClient.Protocol.Implementation.SecurityTypes;
using MarcusW.VncClient.Protocol.Implementation.Services.Transports;
using MarcusW.VncClient.Protocol.SecurityTypes;
using MarcusW.VncClient.Rendering;
using MarcusW.VncClient.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Connection = Converge.Data.Connection;
using Size = MarcusW.VncClient.Size;

namespace Converge.Sessions
{
    // A VNC desktop. The client code copied from MarcusW.VncClient (Converge.Vnc)
    // does the protocol (Decisions.md 2026-10-01: VNC engine); this keeps the remote
    // screen as an image, passes keys, mouse and the tab's size in, and knows nothing
    // about how the screen is drawn - the same shape as RdpSession.
    //
    // Threads: the client decodes updates on its own thread, straight into the
    // screen buffer, holding _gate for the whole update; input is queued from the
    // UI thread and sent by the client's sender thread. At the end of an update the
    // area it changed is copied to _frame, under _frameLock, which the view draws
    // from; the view never waits for the gate, so an update still arriving over a
    // slow link does not hold up drawing. Before 2026-10-07 the view copied the
    // whole screen under the gate and skipped frames while the decoder had it - the
    // shape RdpSession had until 2026-10-02.
    //
    // The server's pointer is shown as the local pointer when the server sends it
    // (Cursor pseudo-encoding), so it moves with no delay; until then the view
    // shows the normal local arrow.
    //
    // Encryption is VeNCrypt's X509 types, the server's certificate checked as for
    // RDP; a server without them connects with the plain VNC password and the tab
    // says the session is not encrypted (Decisions.md: VNC encryption).
    // The server's pointer as an image: RGBA, transparent where it does not show;
    // the hotspot is the point that is the pointer's position. Empty (0x0) when the
    // server hides the pointer.
    public sealed record VncPointer(int HotspotX, int HotspotY, int Width, int Height, byte[] Rgba);

    public sealed partial class VncSession : Session, ISendsKeys, ISyncsClipboard, IMeasuredStream
    {
        private readonly Vault _vault;
        private readonly ISessionPrompts _prompts;
        private readonly ServerCertificatesService _certificates;
        private readonly SemaphoreSlim _gate = new(1, 1);

        private RfbConnection? _connection;
        private bool _closing;

        // The screen, as RGBA bytes in memory order; pinned, because the decoder
        // writes to it through a pointer
        private byte[] _screen = [];

        // What changed in _screen since it was last copied to _frame (under _gate)
        private ChangedArea _changed = ChangedArea.Empty;
        private volatile bool _dirty;

        // The copy the view draws from, under _frameLock: its size, the area
        // changed since the view last drew, and whether there is anything new
        private readonly object _frameLock = new();
        private byte[] _frame = [];
        private int _frameWidth, _frameHeight;
        private ChangedArea _frameChanged = ChangedArea.Empty;
        private bool _frameReady;

        // The size the view wants, in physical pixels
        private int _width, _height;

        // RGBA in memory order, matching Avalonia's Rgba8888 (and RdpSession's frames)
        private static readonly PixelFormat ScreenFormat =
            new("RGBA", 32, 32, false, true, true, 0xFF, 0xFF, 0xFF, 0xFF, 0, 8, 16, 24);

        // The VNC protocol code logs through the factory, under its own names
        // (MarcusW.VncClient...); AppLog holds its traffic back until Debug
        private readonly ILoggerFactory _loggers;

        public VncSession(Connection connection, Vault vault, ServerCertificatesService certificates, ISessionPrompts prompts, ILoggerFactory? loggers = null)
            : base(connection, loggers?.CreateLogger<VncSession>())
        {
            _loggers = loggers ?? NullLoggerFactory.Instance;
            _vault = vault;
            _prompts = prompts;
            _certificates = certificates;
        }

        // The notice over the picture that this session is not encrypted, until the
        // user dismisses it; it comes back on the next connect
        public bool ShowNotEncryptedNotice
        {
            get => _showNotEncryptedNotice;
            private set => SetProperty(ref _showNotEncryptedNotice, value);
        }
        private bool _showNotEncryptedNotice;

        // What the notice says: Apple's login protects the password, the plain VNC
        // password does not (Decisions.md: Apple's login (type 30) now)
        public string NotEncryptedText
        {
            get => _notEncryptedText;
            private set => SetProperty(ref _notEncryptedText, value);
        }
        private string _notEncryptedText = PlainNotice;

        private const string PlainNotice =
            "This session is not encrypted. The server offers only the plain VNC password, so what you type and see can be read on the network.";
        private const string AppleNotice =
            "This session is not encrypted. Your password was sent protected, but what you type and see can be read on the network.";

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        private void DismissNotEncryptedNotice() => ShowNotEncryptedNotice = false;

        // The screen changed, on a background thread. The view takes the new screen
        // when it next draws.
        public event Action? FrameChanged;

        // What the stream does (StreamStats): data, frames, time per stage, updates,
        // encodings
        public StreamStats Stats => _stats ??= new StreamStats(Connection.Name, Log);
        private StreamStats? _stats;

        // Colour depth as asked for on connecting (full colour where the protocol does
        // not offer the setting); picture quality changes live
        public IReadOnlyList<KeyValuePair<string, string>> StreamFacts() =>
        [
            new("Desktop", $"{FrameWidth} x {FrameHeight}"),
            new("Colour depth", $"{(AppearanceService.ColourDepthsFor(Connection.Protocol).Contains(Appearance.ColourDepth) ? Appearance.ColourDepth : 32)}-bit"),
            new("Picture quality", $"{Appearance.PictureQuality}%"),
            new("Encrypted", NotEncrypted ? "No" : "Yes"),
            new("Transport", "TCP"),
        ];

        // The server sent a new pointer image, on a background thread
        public event Action? PointerChanged;

        // The server's pointer, or null until it sends one (the view shows the local
        // arrow until then). Empty (0x0) when the server hides it.
        public VncPointer? ServerPointer { get; private set; }

        // The desktop's current size, in pixels
        public int FrameWidth { get; private set; }
        public int FrameHeight { get; private set; }

        // The server cannot resize its desktop to the view - it shares a real screen
        // (macOS Screen Sharing, Windows servers, krfb) - so the view stretches the
        // picture to fit (DesktopFit), as for old RDP servers
        public bool FixedDesktop => _connection is { DesktopIsResizable: false };

        // The picture is stretched to fill the tab rather than shown one to one: a
        // server that cannot resize, or a desktop size or scaling set for the
        // connection (appearance.md: VNC)
        public bool StretchesPicture =>
            FixedDesktop || !Appearance.DesktopSize.FitsTab || Appearance.Scale is not (Appearance.Automatic or 100);

        // What the desktop should be (appearance.md: VNC): the connection's fixed
        // size, or the view's size shrunk by the scaling - VNC cannot tell a server
        // to scale, so for 200% it asks for half the view and the picture is doubled
        public static (int Width, int Height) WantedDesktop(Appearance appearance, int viewWidth, int viewHeight)
        {
            if (!appearance.DesktopSize.FitsTab)
                return (Math.Clamp(appearance.DesktopSize.Width, 200, 8192), Math.Clamp(appearance.DesktopSize.Height, 200, 8192));
            var scale = appearance.Scale is Appearance.Automatic or <= 0 ? 100 : appearance.Scale;
            return (Math.Clamp(viewWidth * 100 / scale, 200, 8192), Math.Clamp(viewHeight * 100 / scale, 200, 8192));
        }

        // 256 colours and 16-bit as the RFB standard formats (3 bits red and green,
        // 2 blue; and 5-6-5); anything else is the server's own format
        public static PixelFormat? PixelFormatFor(int colourDepth) => colourDepth switch
        {
            8 => new PixelFormat("BGR233", 8, 8, false, true, false, 7, 7, 3, 0, 0, 3, 6, 0),
            16 => new PixelFormat("RGB565", 16, 16, false, true, false, 31, 63, 31, 0, 11, 5, 0, 0),
            _ => null
        };

        protected override void AppearanceUpdated(Appearance old, Appearance now)
        {
            OnPropertyChanged(nameof(StretchesPicture));
            // Pixels already on their way would arrive in the old format: a new
            // colour depth takes a new connection
            if (now.ColourDepth != old.ColourDepth && IsConnected)
                ReconnectToApply = true;
            if (now.PictureQuality != old.PictureQuality && _connection is { } connection)
            {
                Log.LogDebug("{Name}: picture quality {Quality}%", Connection.Name, now.PictureQuality);
                connection.ChangeJpegQuality(now.PictureQuality);
            }
            if (now.DesktopSize != old.DesktopSize || now.Scale != old.Scale)
                SendSize();
        }

        // Hands the view the screen if it changed since the last call
        // (FrameDrawer). Called from the UI thread; never waits for the decoder.
        public bool TakeFrame(FrameDrawer draw)
        {
            lock (_frameLock)
            {
                if (!_frameReady || _frameWidth == 0 || _frameHeight == 0)
                    return false;
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                draw(_frame, _frameWidth, _frameHeight, _frameChanged.Within(_frameWidth, _frameHeight));
                Stats.Time(StreamStage.Drawing, System.Diagnostics.Stopwatch.GetElapsedTime(started));
                Stats.Drawn();
                _frameReady = false;
                _frameChanged = ChangedArea.Empty;
            }
            // Changes that came while the view had not drawn yet: copy them now
            if (_dirty)
                _ = Task.Run(async () =>
                {
                    await _gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        CopyFrame();
                    }
                    finally
                    {
                        _gate.Release();
                    }
                });
            return true;
        }

        // A view that has just been attached wants the whole screen on its next
        // TakeFrame, changed or not
        public void Redraw()
        {
            lock (_frameLock)
            {
                if (_frameHeight == 0)
                    return;
                _frameChanged = ChangedArea.All(_frameWidth, _frameHeight);
                _frameReady = true;
            }
        }

        // The view's size in physical pixels. Servers that can resize their desktop
        // (ExtendedDesktopSize, e.g. TigerVNC) are asked to match it, so the picture
        // is shown one to one; others keep their size.
        public void Resize(int width, int height)
        {
            (_width, _height) = (Math.Clamp(width, 200, 8192), Math.Clamp(height, 200, 8192));
            Log.LogDebug("{Name}: view is {Width}x{Height} (desktop {DesktopWidth}x{DesktopHeight}, resizable {Resizable})",
                Connection.Name, _width, _height, FrameWidth, FrameHeight, _connection?.DesktopIsResizable);
            SendSize();
        }

        private readonly HeldInput<KeySymbol> _heldKeys = new();
        private (int X, int Y, MouseButtons Buttons) _pointer;

        public void Key(KeySymbol key, bool pressed)
        {
            if (IsConnected && key != KeySymbol.Null)
            {
                if (pressed)
                    _heldKeys.Pressed(key);
                else
                    _heldKeys.Released(key);
                Log.LogTrace("{Name}: key {Key} {Action}", Connection.Name, key, pressed ? "pressed" : "released");
                _connection?.EnqueueMessage(new KeyEventMessage(pressed, key));
            }
        }

        // The clipboard (Decisions.md: Remote clipboard): text only for VNC, on the
        // classic clipboard (Latin-1). _shared is what both sides last had, so focus
        // changes do not send the same text again and again.
        public event Action<ClipboardContent>? RemoteClipboardChanged;
        private string? _shared;

        public void OfferLocalClipboard(ClipboardContent content)
        {
            if (!IsConnected || !Connection.SyncClipboard || content.Text is null || content.Text == _shared)
                return;
            _shared = content.Text;
            Log.LogDebug("{Name}: clipboard to the server, {Length} characters", Connection.Name, content.Text!.Length);
            _connection?.EnqueueMessage(new ClientCutTextMessage(content.Text!));
        }

        private void ServerClipboard(string text)
        {
            if (!Connection.SyncClipboard || string.IsNullOrEmpty(text))
                return;
            // The classic clipboard uses LF; the local one gets the platform's line ends
            text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            if (text == _shared)
                return;
            _shared = text;
            Log.LogDebug("{Name}: clipboard from the server, {Length} characters", Connection.Name, text.Length);
            RemoteClipboardChanged?.Invoke(new ClipboardContent(text));
        }

        // The Send Keys menu. Sent straight to the server: these are pressed and
        // released at once, so nothing is left held.
        public void SendKeys(KeyCombination keys)
        {
            if (!IsConnected)
                return;
            Log.LogDebug("{Name}: sending {Keys}", Connection.Name, keys);
            KeyCombinations.Press(KeysFor(keys), (key, pressed) =>
                _connection?.EnqueueMessage(new KeyEventMessage(pressed, key)));
        }

        // X key symbols for each combination; the Windows key is Super
        public static IReadOnlyList<KeySymbol> KeysFor(KeyCombination keys) => keys switch
        {
            KeyCombination.CtrlAltDel => [KeySymbol.Control_L, KeySymbol.Alt_L, KeySymbol.Delete],
            KeyCombination.CtrlShiftEsc => [KeySymbol.Control_L, KeySymbol.Shift_L, KeySymbol.Escape],
            KeyCombination.WindowsL => [KeySymbol.Super_L, KeySymbol.l],
            KeyCombination.Windows => [KeySymbol.Super_L],
            KeyCombination.AltTab => [KeySymbol.Alt_L, KeySymbol.Tab],
            KeyCombination.AltF4 => [KeySymbol.Alt_L, KeySymbol.F4],
            KeyCombination.CtrlEsc => [KeySymbol.Control_L, KeySymbol.Escape],
            KeyCombination.PrintScreen => [KeySymbol.Print],
            _ => [],
        };

        // The pointer's position in desktop pixels and the buttons held
        public void Pointer(int x, int y, MouseButtons buttons)
        {
            if (!IsConnected)
                return;
            _pointer = (x, y, buttons);
            _connection?.EnqueueMessage(new PointerEventMessage(new Position(Math.Max(0, x), Math.Max(0, y)), buttons));
        }

        // Focus left the session: release on the server every key and button it
        // still thinks is held (HeldInput). A VNC pointer event carries all the
        // buttons at once, so one event with none held releases them.
        public void ReleaseHeld()
        {
            var keys = _heldKeys.TakeAll();
            var buttons = _pointer.Buttons;
            if (!IsConnected || (keys.Count == 0 && buttons == MouseButtons.None))
                return;
            Log.LogDebug("{Name}: focus left, releasing {Keys} keys and buttons {Buttons} still held", Connection.Name, keys.Count, buttons.ToString());
            foreach (var key in keys)
                Key(key, false);
            if (buttons != MouseButtons.None)
                Pointer(_pointer.X, _pointer.Y, MouseButtons.None);
        }

        // A wheel notch is a press and release of a wheel "button"
        public void Wheel(int x, int y, MouseButtons buttons, MouseButtons wheel)
        {
            Pointer(x, y, buttons | wheel);
            Pointer(x, y, buttons);
        }

        protected override async Task OnConnectAsync(CancellationToken cancellationToken)
        {
            _closing = false;
            // Every connect reads the saved password or asks again; the answer is
            // kept only for this connect's second try without VeNCrypt. Kept across
            // failed connects, a mistyped answer was sent again on every retry
            // without asking (2026-10-07).
            _password = null;
            ServerPointer = null;
            // A new connection: nothing is held on it and its clipboard is unknown,
            // so the local clipboard is offered again
            _heldKeys.TakeAll();
            _pointer = default;
            _shared = null;
            OnContext(() => NotEncrypted = ShowNotEncryptedNotice = false);
            try
            {
                _connection = await OpenAsync(allowVeNCrypt: true, cancellationToken).ConfigureAwait(false);
            }
            catch (VeNCryptUnusableException ex)
            {
                // Chosen VeNCrypt cannot be taken back on the same connection, so
                // connect again without it (TigerVNC's default offers only TLSVnc)
                Log.LogInformation("{Name}: {Reason} Connecting again without encryption.", Connection.Name, ex.Message);
                _connection = await OpenAsync(allowVeNCrypt: false, cancellationToken).ConfigureAwait(false);
            }
            _connection.PropertyChanged += OnConnectionChanged;
            var veNCrypt = _connection.UsedSecurityType as VeNCryptSecurityType;
            var notEncrypted = veNCrypt is null;
            var text = _connection.UsedSecurityType is AppleLoginSecurityType ? AppleNotice : PlainNotice;
            OnContext(() =>
            {
                NotEncryptedText = text;
                NotEncrypted = ShowNotEncryptedNotice = notEncrypted;
            });
            var security = veNCrypt?.SubType is { } subType ? VeNCryptSecurityType.NameOf(subType) : _connection.UsedSecurityType?.Name;
            Log.LogInformation("{Name}: {Security}, {Encryption}", Connection.Name, security, notEncrypted ? "NOT encrypted" : "encrypted");
            Log.LogDebug("{Name}: {ProtocolVersion}, desktop {Size}, resizable {Resizable}", Connection.Name,
                _connection.ProtocolVersion, _connection.RemoteFramebufferSize, _connection.DesktopIsResizable);
            SendSize();
        }

        private async Task<RfbConnection> OpenAsync(bool allowVeNCrypt, CancellationToken cancellationToken)
        {
            var c = Connection;
            var port = c.Port > 0 ? c.Port : 5900;
            var certificate = new ServerCertificateCheck(c.Name, c.Host, port, _certificates, _prompts, Log);
            var parameters = new ConnectParameters
            {
                TransportParameters = new TcpTransportParameters { Host = c.Host, Port = port },
                AuthenticationHandler = new PasswordHandler(this),
                InitialRenderTarget = new ScreenTarget(this),
                InitialOutputHandler = new Output(this),
                ConnectTimeout = TimeSpan.FromSeconds(15),
                Measure = new Measure(Stats),
                // The connection's picture quality (appearance.md: VNC); changed
                // while connected through ChangeJpegQuality
                JpegQualityLevel = Math.Clamp(Appearance.PictureQuality, 0, 100),
                // The connection's colour depth, asked for before the first update;
                // full colour keeps the server's own format, as before
                PixelFormat = PixelFormatFor(AppearanceService.ColourDepthsFor(c.Protocol).Contains(Appearance.ColourDepth) ? Appearance.ColourDepth : 32),
                ServerCertificateValidation = certificate.Validate,
                AllowVeNCrypt = allowVeNCrypt,
                Username = string.IsNullOrWhiteSpace(c.Username) ? null : c.Username.Trim(),
                // A dropped connection ends the session; Reconnect is the user's
                MaxReconnectAttempts = 0
            };
            try
            {
                return await new VncClient(_loggers).ConnectAsync(parameters, cancellationToken).ConfigureAwait(false);
            }
            catch (AuthenticationException) when (certificate.Refused)
            {
                throw new InvalidOperationException("The server's certificate was not trusted, so Converge did not connect.");
            }
        }

        private string? _password;

        // The saved password, or the user's answer when there is none. Account is
        // the user name when the server asked for an account login (X509Plain).
        private async Task<string> PasswordAsync(string? account = null)
        {
            if (_password is not null)
                return _password;
            var c = Connection;
            _password = _vault.DecryptOptional(c.Password)
                        ?? await AskPasswordAsync(_prompts, $"Connect to {c.Name}", account is null ? $"VNC password for {c.Host}:" : $"Password for {account}@{c.Host}:").ConfigureAwait(false)
                        ?? throw new OperationCanceledException("No password was given.");
            return _password;
        }

        private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
        {
            var connection = _connection;
            if (connection is null)
                return;
            switch (e.PropertyName)
            {
                // Known once the server has answered the first update request
                case nameof(RfbConnection.DesktopIsResizable):
                    SendSize();
                    OnContext(() =>
                    {
                        OnPropertyChanged(nameof(FixedDesktop));
                        OnPropertyChanged(nameof(StretchesPicture));
                    });
                    break;
                case nameof(RfbConnection.ConnectionState):
                    if (_closing)
                        break;
                    if (connection.ConnectionState == ConnectionState.Interrupted)
                    {
                        var cause = connection.InterruptionCause;
                        Log.LogDebug(cause, "{Name}: connection interrupted", Connection.Name);
                        _stats?.Summarize();
                        // The server closing the connection is how a VNC session ends
                        // normally (the user logged out); anything else is an error
                        Ended(cause is null or UnexpectedEndOfStreamException ? null : cause.Message);
                    }
                    else if (connection.ConnectionState == ConnectionState.Closed)
                        Ended();
                    break;
            }
        }

        private void SendSize()
        {
            var connection = _connection;
            if (connection is null || !connection.DesktopIsResizable || _width == 0)
                return;
            var (width, height) = WantedDesktop(Appearance, _width, _height);
            if (width == FrameWidth && height == FrameHeight)
                return;
            var size = new Size(width, height);
            connection.EnqueueMessage(new SetDesktopSizeMessage((current, layout) =>
            {
                // One screen covering the whole desktop; multiple monitors are not
                // supported
                var screen = layout.Count > 0
                    ? new Screen(layout.First().Id, new Rectangle(Position.Origin, size), layout.First().Flags)
                    : new Screen(1, new Rectangle(Position.Origin, size), 0);
                return (size, ImmutableHashSet.Create(screen));
            }));
        }

        protected override async Task OnDisconnectAsync()
        {
            _stats?.Summarize();
            _closing = true;
            var connection = _connection;
            _connection = null;
            if (connection is not null)
            {
                connection.PropertyChanged -= OnConnectionChanged;
                try
                {
                    await connection.CloseAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Closing anyway
                }
                connection.Dispose();
            }
            _password = null;
        }

        // Called by the decoder for every update: the buffer to write the new
        // pixels into, held (with the gate) until the update is written
        private IFramebufferReference Grab(Size size)
        {
            _gate.Wait();
            if (size.Width != FrameWidth || size.Height != FrameHeight || _screen.Length == 0)
            {
                _screen = GC.AllocateArray<byte>(size.Width * size.Height * 4, pinned: true);
                FrameWidth = size.Width;
                FrameHeight = size.Height;
                _changed = ChangedArea.All(size.Width, size.Height);
                Log.LogDebug("{Name}: desktop is {Width}x{Height}", Connection.Name, FrameWidth, FrameHeight);
            }
            return new ScreenReference(this, size);
        }

        // A rectangle the decoder wrote; called holding the gate
        private void MarkChanged(Rectangle rectangle)
        {
            _changed.Add(rectangle.Position.X, rectangle.Position.Y,
                rectangle.Position.X + rectangle.Size.Width - 1, rectangle.Position.Y + rectangle.Size.Height - 1);
            _dirty = true;
        }

        // The update is written: pass its changes on, then let the gate go
        private void Written()
        {
            try
            {
                CopyFrame();
            }
            finally
            {
                _gate.Release();
            }
        }

        // Called holding the gate: copies the changed rows of the screen to _frame
        // for the view, unless the view has not drawn the last copy yet (the
        // changes wait, marked dirty, until it has)
        private void CopyFrame()
        {
            if (!_dirty || _screen.Length == 0)
                return;
            lock (_frameLock)
            {
                if (_frameReady)
                    return;
                var (width, height) = (FrameWidth, FrameHeight);
                var changed = _changed;
                if (_frame.Length != _screen.Length || width != _frameWidth || height != _frameHeight)
                {
                    _frame = new byte[_screen.Length];
                    (_frameWidth, _frameHeight) = (width, height);
                    changed = ChangedArea.All(width, height);
                }
                changed = changed.Within(width, height);
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!changed.IsEmpty)
                {
                    var rowBytes = width * 4;
                    var start = changed.Left * 4;
                    var length = (changed.Right - changed.Left + 1) * 4;
                    for (var y = changed.Top; y <= changed.Bottom; y++)
                        Buffer.BlockCopy(_screen, y * rowBytes + start, _frame, y * rowBytes + start, length);
                }
                Stats.Time(StreamStage.Copying, System.Diagnostics.Stopwatch.GetElapsedTime(started));
                _frameChanged.Add(changed);
                _frameReady = true;
                _dirty = false;
                _changed = ChangedArea.Empty;
            }
            FrameChanged?.Invoke();
        }

        // What the server sends, into StreamStats. An update's time is split into
        // waiting on the network (its reads) and decoding (the rest). All on the
        // receive thread.
        private sealed class Measure(StreamStats stats) : IStreamMeasure
        {
            private long _updateStarted;
            private TimeSpan _waited;
            private bool _inUpdate;

            public void Read(int bytes, TimeSpan waited)
            {
                stats.Received(bytes);
                if (_inUpdate)
                    _waited += waited;
            }

            public void UpdateStarted()
            {
                _updateStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                _waited = TimeSpan.Zero;
                _inUpdate = true;
            }

            public void Rectangle(string encoding) => stats.Format(encoding);

            public void UpdateEnded(int rectangles)
            {
                _inUpdate = false;
                var total = System.Diagnostics.Stopwatch.GetElapsedTime(_updateStarted);
                stats.Time(StreamStage.Waiting, _waited);
                stats.Time(StreamStage.Decoding, total - _waited);
                stats.Update(rectangles);
            }
        }

        private sealed class ScreenTarget(VncSession session) : IRenderTarget
        {
            public IFramebufferReference GrabFramebufferReference(Size size, IImmutableSet<Screen> layout) => session.Grab(size);
        }

        private sealed class ScreenReference(VncSession session, Size size) : IFramebufferReference
        {
            private bool _done;

            public IntPtr Address => Marshal.UnsafeAddrOfPinnedArrayElement(session._screen, 0);
            public Size Size => size;
            public PixelFormat Format => ScreenFormat;
            public double HorizontalDpi => 96;
            public double VerticalDpi => 96;

            public void MarkChanged(Rectangle rectangle) => session.MarkChanged(rectangle);

            public void Dispose()
            {
                if (_done)
                    return;
                _done = true;
                session.Written();
            }
        }

        private sealed class Output(VncSession session) : IOutputHandler
        {
            public void RingBell()
            {
            }

            public void HandleServerClipboardUpdate(string text) => session.ServerClipboard(text);

            public void HandleServerCursor(Position hotspot, Size size, byte[] rgba)
            {
                session.ServerPointer = new VncPointer(hotspot.X, hotspot.Y, size.Width, size.Height, rgba);
                session.PointerChanged?.Invoke();
            }
        }

        private sealed class PasswordHandler(VncSession session) : IAuthenticationHandler
        {
            public async Task<TInput> ProvideAuthenticationInputAsync<TInput>(RfbConnection connection, ISecurityType securityType, IAuthenticationInputRequest<TInput> request)
                where TInput : class, IAuthenticationInput
            {
                if (request is PasswordAuthenticationInputRequest)
                    return (TInput)(IAuthenticationInput)new PasswordAuthenticationInput(await session.PasswordAsync().ConfigureAwait(false));
                if (request is AccountPasswordAuthenticationInputRequest account)
                    return (TInput)(IAuthenticationInput)new PasswordAuthenticationInput(await session.PasswordAsync(account.Username).ConfigureAwait(false));
                throw new InvalidOperationException($"The server asked for a kind of login Converge does not support yet ({securityType.Name}).");
            }
        }
    }
}
