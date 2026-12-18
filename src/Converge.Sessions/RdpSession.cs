using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Converge.Data;
using Converge.Data.Services;
using Devolutions.IronRdp;
using Microsoft.Extensions.Logging;
using Connection = Converge.Data.Connection;
using Action = System.Action;

namespace Converge.Sessions
{
    public enum RdpMouseButton { Left, Middle, Right, X1, X2 }

    public enum RemotePointerKind { Default, Hidden, Image }

    // The remote desktop's pointer, shown as the local one: the system arrow,
    // none, or an image (RGBA, not premultiplied) with its hotspot, the point that
    // is the pointer's position
    public sealed record RemotePointer(RemotePointerKind Kind, int HotspotX = 0, int HotspotY = 0, int Width = 0, int Height = 0, byte[]? Rgba = null)
    {
        public static readonly RemotePointer Default = new(RemotePointerKind.Default);
        public static readonly RemotePointer Hidden = new(RemotePointerKind.Hidden);
    }

    // A remote desktop. IronRDP does the protocol (Decisions.md 2026-09-30: RDP
    // engine); this keeps the remote screen as an image, passes keys, mouse, and
    // window size in, and knows nothing about how the screen is drawn.
    //
    // Threads: one loop reads from the server and updates the screen; input comes
    // from the UI thread. IronRDP's objects are not safe to share, so every use of
    // them goes through _gate. Nothing holding the gate may need the UI thread
    // (every await inside is ConfigureAwait(false)), and the UI thread never waits
    // for the gate - together those two once deadlocked on a window resize.
    //
    // The screen reaches the view through a copy: the session thread copies the
    // changed area of IronRDP's image into _frame (holding the gate) at most once
    // per frame the view draws, and the view copies only that area from _frame
    // under _frameLock, which the gate never waits on. Before 2026-10-02 the
    // view copied under the gate and, when the session was busy, tried again
    // about 15 ms later - visible lag while the screen was changing.
    public sealed partial class RdpSession : Session, ISendsKeys, ISyncsClipboard, IRemoteFiles, IMeasuredStream
    {
        private readonly Vault _vault;
        private readonly ISessionPrompts _prompts;
        private readonly ServerCertificatesService _certificates;
        private readonly ConnectionService _connections;
        private readonly SemaphoreSlim _gate = new(1, 1);

        private Framed<SslStream>? _framed;
        private ActiveStage? _stage;
        private DecodedImage? _image;
        private InputDatabase? _input;
        private CancellationTokenSource? _reading;
        // The user is closing the session: the server's goodbye is not the remote
        // end finishing, and a failed goodbye is not a drop
        private volatile bool _closing;

        // The size the view wants, in physical pixels; the desktop opens at it and
        // follows it
        private int _width = 1280, _height = 800, _scale = 100;
        private readonly TaskCompletionSource _sizeKnown = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The image changed since it was last copied to _frame (under the gate),
        // and where
        private volatile bool _dirty;
        private ChangedArea _changed = ChangedArea.Empty;

        // The copy the view draws from, under _frameLock: its size, the area changed
        // since the view last drew, and whether it holds something not yet drawn
        private readonly object _frameLock = new();
        private byte[] _frame = [];
        private int _frameWidth, _frameHeight;
        private ChangedArea _frameChanged = ChangedArea.Empty;
        private bool _frameReady;

        // What the graphics pipeline counts the server sending (the fork's
        // GraphicsPipelineCounts), moved into Stats once a second
        private GraphicsPipelineCounts? _gfxCounts;
        private long _gfxCountsTaken;

        private static readonly (GfxCommandKind Kind, string Name)[] GfxKinds =
        [
            (GfxCommandKind.Progressive, "RemoteFX Progressive"), (GfxCommandKind.Planar, "Planar"),
            (GfxCommandKind.ClearCodec, "ClearCodec"), (GfxCommandKind.SolidFill, "solid fill"),
            (GfxCommandKind.SurfaceToSurface, "surface copy"), (GfxCommandKind.CacheToSurface, "cache copy"),
            (GfxCommandKind.H264, "H.264"),
            (GfxCommandKind.Avc444, "AVC444 (not drawn)"), (GfxCommandKind.Unhandled, "other (not drawn)"),
        ];

        private void TakeGfxCounts()
        {
            if (_gfxCounts is null || Environment.TickCount64 - _gfxCountsTaken < 1000)
                return;
            _gfxCountsTaken = Environment.TickCount64;
            foreach (var (kind, name) in GfxKinds)
                Stats.Format(name, (long)_gfxCounts.Take(kind));
            Stats.Time(StreamStage.H264Decoder, TimeSpan.FromMicroseconds(_gfxCounts.TakeH264DecoderMicros()));
        }

        public RdpSession(Connection connection, Vault vault, ServerCertificatesService certificates, ConnectionService connections, ISessionPrompts prompts, ILogger? logger = null)
            : base(connection, logger)
        {
            _vault = vault;
            _prompts = prompts;
            _certificates = certificates;
            _connections = connections;
        }

        // The server cannot resize the desktop or apply the scaling (DesktopFit), so
        // the view stretches the picture to fill the tab. Set when connecting, from
        // what the connection has learned before.
        public bool FixedDesktop
        {
            get => _fixedDesktop;
            private set => SetProperty(ref _fixedDesktop, value);
        }
        private bool _fixedDesktop;

        // The picture is stretched to fill the tab rather than shown one to one: a
        // server that cannot resize, or a fixed desktop size set for the connection
        // (appearance.md: RDP desktop size)
        public bool StretchesPicture => FixedDesktop || !Appearance.DesktopSize.FitsTab;

        // The view settled at a size this desktop only reaches by an uneven stretch:
        // the user is asked whether to reconnect at the size that fits (Decisions.md:
        // Old RDP servers). Reconnecting is theirs to choose - it takes a few seconds.
        public bool CanRefit
        {
            get => _canRefit;
            private set => SetProperty(ref _canRefit, value);
        }
        private bool _canRefit;

        // A size the user said Not now to: not asked again until the view changes
        private (int Width, int Height) _refitDeclined;

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        private void Refit()
        {
            CanRefit = false;
            Log.LogInformation("{Name}: reconnecting to fit the view", Connection.Name);
            Reopen();
        }

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        private void DeclineRefit()
        {
            CanRefit = false;
            _refitDeclined = (_width, _height);
        }

        // Whether a fixed desktop is shown at an uneven stretch in the current view
        // and the user has not already declined this size
        private void CheckRefit()
        {
            CanRefit = FixedDesktop && Appearance.DesktopSize.FitsTab && IsConnected && (_width, _height) != _refitDeclined
                       && !DesktopFit.IsWhole(DesktopFit.Stretch(_width, _height, FrameWidth, FrameHeight));
        }

        // How long after connecting the server is asked to resize, to learn whether
        // it can: display control opens about a second after connecting on servers
        // that have it
        internal static TimeSpan ResizeCheckDelay = TimeSpan.FromSeconds(3);

        // The screen changed, on a background thread. The view takes the new
        // screen when it next draws.
        public event Action? FrameChanged;

        // What the stream does (StreamStats) - the same measure as VNC's, to compare
        // before and after the graphics pipeline
        public StreamStats Stats => _stats ??= new StreamStats(Connection.Name, Log);
        private StreamStats? _stats;

        // As the session opened: colour depth and the pipeline take effect only on
        // connecting, so a later edit does not change what is being measured
        public IReadOnlyList<KeyValuePair<string, string>> StreamFacts()
        {
            var opened = _openedWith ?? Appearance;
            return
            [
                new("Desktop", $"{FrameWidth} x {FrameHeight} at {_desktopScale}%"),
                new("Colour depth", $"{opened.ColourDepth}-bit"),
                new("Graphics pipeline", (opened.GraphicsPipeline ? "On" : "Off") + (opened.PipelineIsAuto ? " (Auto)" : "")),
                new("H.264", !opened.GraphicsPipeline ? "Not used without the graphics pipeline" : H264Decoder()),
                new("Transport", "TCP"),
            ];
        }

        // Which decoder the pipeline got when connecting
        private string H264Decoder() => _gfxCounts?.H264State() switch
        {
            H264State.MediaFoundation => "Offered: Media Foundation, on the processor",
            H264State.OpenH264 => "Offered: OpenH264, on the processor",
            H264State.Failed => "Not offered: the decoder could not start (see the log)",
            _ => "Not offered: no decoder on this system yet",
        };

        // The server changed its pointer, on a background thread. The pointer is
        // shown locally, so moving it costs nothing: drawn into the picture, every
        // move changed the screen and cost a whole-screen copy (2026-10-02).
        public event Action? PointerChanged;

        public RemotePointer Pointer { get; private set; } = RemotePointer.Default;

        // The desktop's current size, in pixels
        public int FrameWidth { get; private set; }
        public int FrameHeight { get; private set; }

        // Hands the view the screen as RGBA pixels, if it changed since the last
        // call (FrameDrawer). Called from the UI thread; never waits for the session.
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

        // Called holding the gate: copies IronRDP's image to _frame for the view,
        // unless the view has not drawn the last copy yet (the changes wait, marked
        // dirty, until it has)
        private void CopyFrame()
        {
            if (!_dirty || _image is null)
                return;
            lock (_frameLock)
            {
                if (_frameReady)
                    return;
                var width = _image.Width;
                var height = _image.Height;
                // Through the graphics pipeline a resize comes as a reset that
                // resizes the image in place, with no reactivation
                if (width != FrameWidth || height != FrameHeight)
                {
                    FrameWidth = width;
                    FrameHeight = height;
                    Log.LogDebug("{Name}: desktop is now {Width}x{Height}", Connection.Name, width, height);
                }
                var size = width * height * 4;
                var changed = _changed;
                if (_frame.Length != size || width != _frameWidth || height != _frameHeight)
                {
                    _frame = new byte[size];
                    (_frameWidth, _frameHeight) = (width, height);
                    changed = ChangedArea.All(width, height);
                }
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                // Only the area that changed (the fork's FillRect)
                changed = changed.Within(width, height);
                if (!changed.IsEmpty)
                    _image.FillRect(_frame, (ushort)changed.Left, (ushort)changed.Top, (ushort)changed.Right, (ushort)changed.Bottom);
                Stats.Time(StreamStage.Copying, System.Diagnostics.Stopwatch.GetElapsedTime(started));
                _frameChanged.Add(changed);
                _frameReady = true;
                _dirty = false;
                _changed = ChangedArea.Empty;
            }
            FrameChanged?.Invoke();
        }

        private void SetPointer(RemotePointer pointer)
        {
            Pointer = pointer.Kind == RemotePointerKind.Image && (pointer.Width == 0 || pointer.Height == 0) ? RemotePointer.Hidden : pointer;
            PointerChanged?.Invoke();
        }

        // An area of the image changed (edges inclusive); called holding the gate
        private void Changed(int left, int top, int right, int bottom)
        {
            Stats.Update(1);
            if (_gfxCounts is null)
                Stats.Format("RemoteFX or bitmaps");
            _changed.Add(left, top, right, bottom);
            _dirty = true;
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

        // The view's size in physical pixels and its scaling in percent (150 for a
        // screen at 150%). Before connecting it sets the size and scaling the desktop
        // opens at; afterwards the server is asked to resize the desktop (display
        // control), so the picture is never stretched. The scaling lets the server
        // draw text and controls at the size they appear locally rather than tiny.
        public void Resize(int width, int height, int scale)
        {
            (_width, _height, _scale) = Limit(width, height, scale);
            _sizeKnown.TrySetResult();
            Log.LogDebug("{Name}: view is {Width}x{Height} at {Scale}% (desktop {DesktopWidth}x{DesktopHeight}, connected {Connected})",
                Connection.Name, _width, _height, _scale, FrameWidth, FrameHeight, IsConnected);
            CheckRefit();
            SendWanted();
        }

        // The scale the desktop was last asked for
        private int _desktopScale = 100;

        // What the desktop should be: the connection's fixed size and scaling where
        // set (appearance.md), otherwise the view's size and its monitor's scaling
        private (int Width, int Height, int Scale) Wanted() => WantedDesktop(Appearance, _width, _height, _scale);

        public static (int Width, int Height, int Scale) WantedDesktop(Appearance appearance, int viewWidth, int viewHeight, int viewScale)
        {
            var scale = appearance.Scale == Appearance.Automatic ? viewScale : appearance.Scale;
            var (width, height) = appearance.DesktopSize.FitsTab
                ? (viewWidth, viewHeight)
                : (appearance.DesktopSize.Width, appearance.DesktopSize.Height);
            return Limit(width, height, scale);
        }

        public enum AppearanceChange { Nothing, Resize, Reconnect }

        // How an open session takes a changed appearance: colour depth and the
        // graphics pipeline only by reconnecting; size and scaling at once, unless
        // the server cannot resize
        public static AppearanceChange HowToApply(Appearance openedWith, Appearance old, Appearance now, bool fixedDesktop)
        {
            if (now.ColourDepth != openedWith.ColourDepth || now.GraphicsPipeline != openedWith.GraphicsPipeline)
                return AppearanceChange.Reconnect;
            if (now.Scale == old.Scale && now.DesktopSize == old.DesktopSize)
                return AppearanceChange.Nothing;
            return fixedDesktop ? AppearanceChange.Reconnect : AppearanceChange.Resize;
        }

        // Asks the server for the wanted size and scaling, if it differs from what
        // the desktop is (display control). A server that cannot resize keeps its
        // size; the picture is stretched instead.
        private void SendWanted()
        {
            if (!IsConnected || FixedDesktop)
                return;
            var (width, height, scale) = Wanted();
            if (scale == _desktopScale && ((width == FrameWidth && height == FrameHeight) || IsExactFixedSize()))
                return;
            _desktopScale = scale;
            _ = RunAsync(stage => stage.EncodedResizeWithScale((uint)width, (uint)height, (uint)scale));
        }

        // The desktop is the connection's fixed size exactly, odd width included -
        // it was asked for at connect, and the resize message would round it down
        private bool IsExactFixedSize()
        {
            var size = Appearance.DesktopSize;
            return !size.FitsTab && FrameWidth == Math.Clamp(size.Width, 200, 8192) && FrameHeight == Math.Clamp(size.Height, 200, 8192);
        }

        // What the session opened with: colour depth and the graphics pipeline are
        // settled when connecting and need a new connection to change
        private Appearance? _openedWith;

        protected override void AppearanceUpdated(Appearance old, Appearance now)
        {
            OnPropertyChanged(nameof(StretchesPicture));
            if (!IsConnected || _openedWith is null)
                return;
            switch (HowToApply(_openedWith, old, now, FixedDesktop))
            {
                case AppearanceChange.Reconnect:
                    ReconnectToApply = true;
                    break;
                case AppearanceChange.Resize:
                    SendWanted();
                    CheckRefit();
                    break;
            }
        }

        // What display control accepts: 200 to 8192 pixels, width even, and a scale
        // factor of 100 to 500 percent
        public static (int Width, int Height, int Scale) Limit(int width, int height, int scale) =>
            (Math.Clamp(width, 200, 8192) & ~1, Math.Clamp(height, 200, 8192), Math.Clamp(scale, 100, 500));

        private readonly HeldInput<(byte Scancode, bool Extended)> _heldKeys = new();
        private readonly HeldInput<RdpMouseButton> _heldButtons = new();

        // Keys by scancode (set 1); extended keys are the E0 ones - right Ctrl and
        // Alt, arrows, the navigation block, the Windows keys
        public void Key(byte scancode, bool extended, bool pressed)
        {
            if (!IsConnected)
                return;
            if (pressed)
                _heldKeys.Pressed((scancode, extended));
            else
                _heldKeys.Released((scancode, extended));
            SendKey(scancode, extended, pressed);
        }

        // Focus left the session: release on the server every key and button it
        // still thinks is held (HeldInput)
        public void ReleaseHeld()
        {
            var keys = _heldKeys.TakeAll();
            var buttons = _heldButtons.TakeAll();
            if (!IsConnected || keys.Count + buttons.Count == 0)
                return;
            Log.LogDebug("{Name}: focus left, releasing {Keys} keys and {Buttons} buttons still held", Connection.Name, keys.Count, buttons.Count);
            foreach (var (scancode, extended) in keys)
                SendKey(scancode, extended, false);
            foreach (var button in buttons)
                SendButton(button, false);
        }

        // Tells the server which lock keys are on locally, as mstsc does on
        // connecting and whenever the session gets focus; otherwise Caps Lock and
        // Num Lock could be on at one end and off at the other (2026-10-08)
        public void SyncLockKeys(bool caps, bool num, bool scroll)
        {
            if (!IsConnected)
                return;
            Log.LogTrace("{Name}: lock keys: Caps {Caps}, Num {Num}, Scroll {Scroll}", Connection.Name, caps, num, scroll);
            _ = RunAsync(stage =>
            {
                var events = InputDatabase.SynchronizeEvent(scroll, num, caps, false);
                return stage.ProcessFastpathInput(_image!, events);
            });
        }

        // The Send Keys menu. Sent straight to the server: these are pressed and
        // released at once, so nothing is left held.
        public void SendKeys(KeyCombination keys)
        {
            if (!IsConnected)
                return;
            Log.LogDebug("{Name}: sending {Keys}", Connection.Name, keys);
            KeyCombinations.Press(KeysFor(keys), (key, pressed) => SendKey(key.Scancode, key.Extended, pressed));
        }

        // Scancodes (set 1) for each combination; extended keys are the E0 ones
        public static IReadOnlyList<(byte Scancode, bool Extended)> KeysFor(KeyCombination keys)
        {
            (byte, bool) ctrl = (0x1D, false), alt = (0x38, false), shift = (0x2A, false),
                windows = (0x5B, true), esc = (0x01, false);
            return keys switch
            {
                KeyCombination.CtrlAltDel => [ctrl, alt, (0x53, true)],
                KeyCombination.CtrlShiftEsc => [ctrl, shift, esc],
                KeyCombination.WindowsL => [windows, (0x26, false)],
                KeyCombination.Windows => [windows],
                KeyCombination.AltTab => [alt, (0x0F, false)],
                KeyCombination.AltF4 => [alt, (0x3E, false)],
                KeyCombination.CtrlEsc => [ctrl, esc],
                KeyCombination.PrintScreen => [(0x37, true)],
                _ => [],
            };
        }

        private void SendKey(byte scancode, bool extended, bool pressed) => Input(() =>
        {
            Log.LogTrace("{Name}: key {Scancode:X2}{Extended} {Action}", Connection.Name, scancode, extended ? " (E0)" : "", pressed ? "pressed" : "released");
            var code = Scancode.FromU8(extended, scancode);
            return pressed ? code.AsOperationKeyPressed() : code.AsOperationKeyReleased();
        });

        public void MouseMove(int x, int y) => Input(() =>
        {
            var position = MousePosition.New((ushort)Math.Clamp(x, 0, ushort.MaxValue), (ushort)Math.Clamp(y, 0, ushort.MaxValue));
            return position.AsMoveOperation();
        });

        public void MouseButton(RdpMouseButton button, bool pressed)
        {
            if (!IsConnected)
                return;
            if (pressed)
                _heldButtons.Pressed(button);
            else
                _heldButtons.Released(button);
            SendButton(button, pressed);
        }

        private void SendButton(RdpMouseButton button, bool pressed) => Input(() =>
        {
            Log.LogTrace("{Name}: {Button} button {Action}", Connection.Name, button, pressed ? "pressed" : "released");
            var b = Devolutions.IronRdp.MouseButton.New(button switch
            {
                RdpMouseButton.Middle => MouseButtonType.Middle,
                RdpMouseButton.Right => MouseButtonType.Right,
                RdpMouseButton.X1 => MouseButtonType.X1,
                RdpMouseButton.X2 => MouseButtonType.X2,
                _ => MouseButtonType.Left
            });
            return pressed ? b.AsOperationMouseButtonPressed() : b.AsOperationMouseButtonReleased();
        });

        // One notch of a mouse wheel is 120 units
        public void Wheel(bool vertical, int units) => Input(() =>
        {
            var rotation = WheelRotations.New(vertical, (short)Math.Clamp(units, short.MinValue, short.MaxValue));
            return rotation.AsOperation();
        });

        // No saved password: asked before the tab is made
        protected override PasswordPrompt? PasswordNeededFirst()
        {
            var c = Connection;
            return _vault.DecryptOptional(c.Password) is null
                ? new PasswordPrompt(_prompts, $"Connect to {c.Name}", $"Password for {c.Username}@{c.Host}:")
                : null;
        }

        protected override async Task OnConnectAsync(CancellationToken cancellationToken)
        {
            _closing = false;
            // A new connection: nothing is held on it
            _heldKeys.TakeAll();
            _heldButtons.TakeAll();
            var c = Connection;
            var password = _vault.DecryptOptional(c.Password)
                           ?? await AskPasswordAsync(_prompts, $"Connect to {c.Name}", $"Password for {c.Username}@{c.Host}:")
                           ?? throw new OperationCanceledException("No password was given.");

            // The tab is usually laid out just after connecting starts; wait briefly
            // for its size so the desktop opens at it. Servers that cannot resize
            // (xrdp before 0.10) keep the size they open at.
            await Task.WhenAny(_sizeKnown.Task, Task.Delay(1000, cancellationToken));

            var (user, domain) = SplitUser(c.Username);
            var builder = ConfigBuilder.New();
            builder.WithUsernameAndPassword(user, password);
            if (domain is not null)
                builder.Domain = domain;
            // Offer NLA and plain TLS, as mstsc does: Windows picks NLA; servers
            // without it (xrdp, or Windows with NLA turned off) pick TLS. IronRDP
            // offered only NLA by default, and xrdp then fell back to the old RDP
            // security, which IronRDP refuses.
            builder.EnableCredssp = true;
            builder.EnableTls = true;
            // A server known not to resize or scale opens at the size before scaling,
            // and the view stretches the picture (DesktopFit)
            FixedDesktop = c.RdpFixedDesktop;
            CanRefit = false;
            _refitDeclined = default;
            var appearance = Appearance;
            _openedWith = appearance;
            var (width, height, scale) = Wanted();
            // A fixed size is asked for exactly at connect - the resize message later
            // takes only an even width (843 x 843 for a CNC machine's screen)
            if (!appearance.DesktopSize.FitsTab)
                (width, height) = (Math.Clamp(appearance.DesktopSize.Width, 200, 8192), Math.Clamp(appearance.DesktopSize.Height, 200, 8192));
            if (FixedDesktop)
                ((width, height), scale) = (appearance.DesktopSize.FitsTab ? DesktopFit.OpeningSize(_width, _height, _scale) : (width, height), 100);
            _desktopScale = scale;
            Log.LogDebug("{Name}: user {User}, domain {Domain}, asking for desktop {Width}x{Height} at {Scale}%{Fixed}",
                Connection.Name, user, domain ?? "(none)", width, height, scale, FixedDesktop ? " (server cannot resize, picture stretched)" : "");
            builder.SetDesktopSize((ushort)height, (ushort)width);
            builder.SetDesktopScaleFactor((uint)scale);
            builder.ClientName = Environment.MachineName;
            builder.ClientDir = "C:\\";
            var flags = PerformanceFlags.NewDefault();
            builder.PerformanceFlags = flags;
            // Compressed screen updates (RemoteFX and IronRDP's defaults), as mstsc
            // asks for; without a bitmap config servers send plain bitmaps, which
            // lagged behind mstsc (the fork's SetBitmapCodecs, 2026-10-02)
            // CONVERGE_RDP_CODECS chooses for testing: "none" for plain bitmaps as
            // before, or a list such as "remotefx" (default: IronRDP's defaults)
            var codecs = Environment.GetEnvironmentVariable("CONVERGE_RDP_CODECS");
            // The colour depth is the connection's (appearance.md: RDP colour depth):
            // fewer bits send less data
            if (!string.Equals(codecs, "none", StringComparison.OrdinalIgnoreCase))
                builder.SetBitmapCodecs((uint)appearance.ColourDepth, true, codecs ?? "");
            Log.LogDebug("{Name}: screen codecs {Codecs}, {Depth}-bit colour", Connection.Name, codecs ?? "default", appearance.ColourDepth);
            // The graphics pipeline, as mstsc uses (rdp.md: Graphics pipeline with
            // H.264): the server sends its screen through IronRDP's pipeline client,
            // which draws into the same image. Auto by default: on when this computer
            // decodes H.264 (Decisions.md: Graphics pipeline: Auto, On, Off); off
            // uses RemoteFX and bitmaps.
            var gfx = appearance.GraphicsPipeline;
            builder.SetGraphicsPipeline(gfx);
            _gfxCounts = gfx ? GraphicsPipelineCounts.New() : null;
            if (_gfxCounts is not null)
                builder.SetGraphicsPipelineCounts(_gfxCounts);
            // H.264 on the pipeline (Decisions.md: H.264 for RDP): Windows' own
            // decoder, Media Foundation, on the processor for now. Linux and macOS
            // wait for OpenH264 downloaded from Cisco; without a decoder H.264 is not
            // offered and the pipeline uses its other codecs.
            if (gfx && OperatingSystem.IsWindows())
                builder.SetH264MediaFoundation();
            Log.LogDebug("{Name}: graphics pipeline {Gfx}", Connection.Name, gfx ? "offered" : "off");
            // Log straight in with the saved credentials, as mstsc does; without it
            // xrdp shows its own login screen
            builder.Autologon = true;
            // The server sends its pointer's shapes and Converge shows them as the
            // local pointer (PointerChanged), not drawn into the picture
            builder.EnableServerPointer = true;
            builder.PointerSoftwareRendering = false;
            var config = builder.Build();

            var port = c.Port > 0 ? c.Port : 3389;
            var certificate = new ServerCertificateCheck(c.Name, c.Host, port, _certificates, _prompts, Log);
            // The clipboard channel only when this connection shares the clipboard
            _clipboard = c.SyncClipboard ? ClipboardBridge.New(Path.GetTempPath()) : null;
            _clipboardReady = false;
            _clipboardShared = null;
            _clipboardLocal = null;
            _clipboardLocalDib = null;
            _clipboardWanted.Clear();
            _clipboardLocalFiles = [];
            _clipboardLocks.Clear();
            _copiedFiles = null;
            _clipboardFileListFormat = null;
            var clipboardFactory = _clipboard?.BackendFactory();
            ConnectionResult result;
            Framed<SslStream> framed;
            try
            {
                (result, framed) = await Task.Run(() => OpenAsync(config, c.Host, port, clipboardFactory, certificate), cancellationToken);
            }
            catch (AuthenticationException) when (certificate.Refused)
            {
                throw new InvalidOperationException("The server's certificate was not trusted, so Converge did not connect.");
            }

            _framed = framed;
            var tls = framed.GetInner().Item1;
            Log.LogDebug("{Name}: TLS {Protocol}, {Cipher}", Connection.Name, tls.SslProtocol.ToString(), tls.NegotiatedCipherSuite.ToString());
            _image = DecodedImage.New(PixelFormat.RgbA32, result.DesktopSize.Width, result.DesktopSize.Height);
            FrameWidth = _image.Width;
            FrameHeight = _image.Height;
            Log.LogDebug("{Name}: server gave desktop {Width}x{Height}", Connection.Name, FrameWidth, FrameHeight);
            _stage = ActiveStage.New(result);
            _input = InputDatabase.New();
            _reading = new CancellationTokenSource();
            _ = ReadAsync(_reading.Token);
            if (_clipboard is not null)
                _ = ClipboardTimeoutsAsync(_reading.Token);
            _ = CheckResizingAsync(_reading.Token);
        }

        // RDP has no way to ask a server whether it can resize the desktop and apply
        // the scaling, so a little after connecting it is asked to, at the view's
        // size: a server without display control produces nothing to send. When the
        // answer differs from what the connection remembered, it is saved and the
        // session reopens once at the right size - Windows 7 the first time, or a
        // server since upgraded. Nothing to learn at 100% with the desktop already
        // the view's size.
        private async Task CheckResizingAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(ResizeCheckDelay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            var (wantedWidth, wantedHeight, wantedScale) = Wanted();
            if (!FixedDesktop && wantedScale == 100 && wantedWidth == FrameWidth && wantedHeight == FrameHeight)
                return;

            bool? canResize = null;
            await RunAsync(stage =>
            {
                var outputs = stage.EncodedResizeWithScale((uint)wantedWidth, (uint)wantedHeight, (uint)wantedScale);
                canResize = outputs is not null;
                return outputs;
            }).ConfigureAwait(false);
            if (canResize is not bool can || can != FixedDesktop || token.IsCancellationRequested)
                return;

            Log.LogInformation("{Name}: the server {Can} resize the desktop; reopening", Connection.Name, can ? "can" : "cannot");
            Connection.RdpFixedDesktop = !can;
            try
            {
                await _connections.SetRdpFixedDesktopAsync(Connection.Id, !can).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "{Name}: could not save whether the server can resize", Connection.Name);
            }
            Reopen();
        }

        // TLS 1.0 and 1.1 are offered as well, for old servers (Decisions.md: RDP
        // server certificates); the server picks, so modern ones use 1.2 or 1.3
        private static Task<(ConnectionResult, Framed<SslStream>)> OpenAsync(Config config, string host, int port, CliprdrBackendFactory? clipboard, ServerCertificateCheck certificate) =>
            Devolutions.IronRdp.Connection.Connect(config, host, clipboard, port, certificate.Validate, allowLegacyTls: true);

        protected override async Task OnDisconnectAsync()
        {
            _closing = true;
            if (_stage is not null)
            {
                try
                {
                    await RunAsync(stage => stage.GracefulShutdown()).ConfigureAwait(false);
                }
                catch
                {
                    // Closing anyway
                }
            }
            Close();
        }

        // "DOMAIN\user" splits into user and domain; anything else (user@domain
        // included) goes to the server as it is
        public static (string User, string? Domain) SplitUser(string username)
        {
            var slash = username.IndexOf('\\');
            if (slash > 0)
                return (username[(slash + 1)..], username[..slash]);
            return (username, null);
        }

        private void Input(Func<Operation> make)
        {
            if (!IsConnected)
                return;
            _ = RunAsync(stage =>
            {
                var operation = make();
                var events = _input!.Apply(operation);
                return stage.ProcessFastpathInput(_image!, events);
            });
        }

        // Runs one step on the stage under the gate and acts on what it produced
        private async Task RunAsync(Func<ActiveStage, ActiveStageOutputIterator?> step)
        {
            var failed = false;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_stage is null || _image is null)
                    return;
                // Null when there is nothing to send - e.g. a resize on a server
                // without display control (xrdp before 0.10), where the desktop
                // keeps its size
                using var outputs = step(_stage);
                if (outputs is not null)
                    await HandleAsync(outputs).ConfigureAwait(false);
                else
                    Log.LogDebug("{Name}: step produced nothing (no display control?)", Connection.Name);
                await ClipboardEventsAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.LogDebug(ex, "{Name}: RDP step failed", Connection.Name);
                if (!_closing)
                {
                    Ended(ex.Message);
                    failed = true;
                }
            }
            finally
            {
                _gate.Release();
            }
            // A failed session is closed, or its read loop would carry on and, on
            // Reconnect, read the new connection alongside the new loop. Off this
            // thread: Close waits for the gate, and this may be the UI thread.
            if (failed)
                _ = Task.Run(Close);
        }

        private async Task ReadAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var (action, payload) = await _framed!.ReadPdu().ConfigureAwait(false);
                    // After decryption: the TLS framing on the wire adds a little
                    Stats.Received(payload.Length);
                    await _gate.WaitAsync(token).ConfigureAwait(false);
                    bool keepGoing;
                    try
                    {
                        var started = System.Diagnostics.Stopwatch.GetTimestamp();
                        using var outputs = _stage!.Process(_image!, action, payload);
                        Stats.Time(StreamStage.Decoding, System.Diagnostics.Stopwatch.GetElapsedTime(started));
                        TakeGfxCounts();
                        keepGoing = await HandleAsync(outputs).ConfigureAwait(false);
                        if (keepGoing)
                            await ClipboardEventsAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        _gate.Release();
                    }
                    if (!keepGoing)
                    {
                        // The server ended the session: the user logged off or signed
                        // out - unless it is answering the user's own Disconnect,
                        // which keeps the tab open
                        if (!_closing)
                            Exited();
                        Close();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    Log.LogDebug(ex, "{Name}: reading from the server failed", Connection.Name);
                    Ended(ex.Message);
                    Close();
                }
            }
        }

        // The clipboard (Decisions.md: Remote clipboard): text and images; files
        // next. A copy on the server is fetched at once - every format wanted, one
        // after another - and handed to the local clipboard; the local clipboard is
        // announced when the session gets focus and sent when the server pastes it.
        // _clipboardShared is the key of what both sides last had, so focus changes
        // do not announce the same content again.
        public event Action<ClipboardContent>? RemoteClipboardChanged;
        private ClipboardBridge? _clipboard;
        private bool _clipboardReady;
        private string? _clipboardShared;
        private ClipboardContent? _clipboardLocal;
        // Local files offered to the server, in the order of the list it was given;
        // a lock from the server keeps the list it was made on, as the clipboard may
        // change while it is still pasting
        private IReadOnlyList<ClipboardFile> _clipboardLocalFiles = [];
        private readonly Dictionary<uint, IReadOnlyList<ClipboardFile>> _clipboardLocks = new();
        private byte[]? _clipboardLocalDib;
        // Formats asked of the server for its latest copy, and what has come back
        private readonly Queue<uint> _clipboardWanted = new();
        // Files copied on the server: the id its file list format has, the latest
        // list, and reads waiting for their contents, by stream id
        private uint? _clipboardFileListFormat;
        private RemoteFileList? _copiedFiles;
        private int _copiedFilesGeneration;
        // After the server copies files, the local clipboard as it was then is
        // remembered and not announced, or clicking back into the session would
        // replace the server's copy with an old local one (on Linux and macOS the
        // local clipboard does not change; on Windows it holds the virtual files).
        // Empty string: waiting to be told what it was.
        private string? _localKeyAtRemoteFiles;
        private uint _nextStreamId;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, TaskCompletionSource<byte[]>> _fileReads = new();
        private string? _clipboardText;
        private byte[]? _clipboardPng;

        public void OfferLocalClipboard(ClipboardContent content)
        {
            if (!IsConnected || _clipboard is null)
                return;
            // The first offer after the server copied files is the local clipboard as
            // it was at that moment (RemoteClipboard reports it straight away): the one
            // to leave alone until it changes
            if (_localKeyAtRemoteFiles == "")
            {
                _localKeyAtRemoteFiles = content.Key;
                return;
            }
            if (content.Key == _localKeyAtRemoteFiles)
                return;
            _localKeyAtRemoteFiles = null;
            if (content.IsEmpty || content.Key == _clipboardShared)
                return;
            // Taking over the server's clipboard while a paste from it is still
            // reading makes Windows drop the file it is serving, lock or not (seen
            // 2026-10-05: a local copy mid-transfer ended a 632 MB paste). The new
            // local clipboard waits until the transfer has gone quiet.
            if (DownloadBusy)
            {
                Interlocked.Exchange(ref _heldLocal, content);
                Log.LogDebug("{Name}: local clipboard held back while files are pasted from the server", Connection.Name);
                AnnounceWhenQuiet();
                return;
            }
            _clipboardLocal = content;
            _clipboardLocalDib = null;
            _clipboardShared = content.Key;
            _clipboardLocalFiles = content.Files is { } files ? ClipboardFiles.Collect(files) : [];
            if (_clipboardReady)
                _ = ClipboardStepAsync(AnnounceLocal);
        }

        // A paste from the server is reading, or read in the last few seconds
        private int _fileReadsActive;
        private long _lastFileRead;
        private ClipboardContent? _heldLocal;
        private int _waitingForQuiet;

        private bool DownloadBusy =>
            Volatile.Read(ref _fileReadsActive) > 0 || Environment.TickCount64 - Interlocked.Read(ref _lastFileRead) < 5000;

        private void AnnounceWhenQuiet()
        {
            if (Interlocked.Exchange(ref _waitingForQuiet, 1) == 1)
                return;
            _ = Task.Run(async () =>
            {
                while (DownloadBusy && IsConnected)
                    await Task.Delay(1000).ConfigureAwait(false);
                Volatile.Write(ref _waitingForQuiet, 0);
                if (Interlocked.Exchange(ref _heldLocal, null) is { } held && IsConnected)
                {
                    Log.LogDebug("{Name}: files from the server done, announcing the held local clipboard", Connection.Name);
                    OfferLocalClipboard(held);
                }
            });
        }

        // Our formats: files when files were copied, otherwise text, and an image as
        // a Windows bitmap and as PNG
        private VecU8 AnnounceLocal(ActiveStage stage)
        {
            if (_clipboardLocalFiles.Count > 0)
            {
                var files = ClipboardFileList.New();
                foreach (var file in _clipboardLocalFiles)
                    files.Add(file.Name, file.RelativePath ?? "", (ulong)file.Size, file.Attributes, (ulong)file.LastWriteFileTime);
                Log.LogDebug("{Name}: clipboard announced to the server ({Count} files and folders)", Connection.Name, _clipboardLocalFiles.Count);
                return stage.ClipboardInitiateFileCopy(files);
            }
            var formats = ClipboardFormatList.New();
            if (_clipboardLocal?.Text is not null)
                formats.Add(RdpClipboardText.UnicodeText, "");
            if (_clipboardLocal?.Png is not null)
            {
                formats.Add(RdpClipboardImage.Dib, "");
                formats.Add(RdpClipboardImage.LocalPngId, RdpClipboardImage.PngName);
            }
            Log.LogDebug("{Name}: clipboard announced to the server (text {Text}, image {Image})", Connection.Name,
                _clipboardLocal?.Text is not null, _clipboardLocal?.Png is not null);
            return stage.ClipboardInitiateCopy(formats);
        }

        // A clipboard step outside the read loop: under the gate, then whatever the
        // clipboard wants next
        private async Task ClipboardStepAsync(Func<ActiveStage, VecU8> step)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_stage is null)
                    return;
                await SendAsync(step(_stage)).ConfigureAwait(false);
                await ClipboardEventsAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.LogDebug(ex, "{Name}: clipboard step failed", Connection.Name);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task SendAsync(VecU8 frame)
        {
            using (frame)
            {
                var bytes = new byte[frame.Size];
                if (bytes.Length == 0)
                    return;
                frame.Fill(bytes);
                await _framed!.Write(bytes).ConfigureAwait(false);
            }
        }

        // Called holding the gate: answers every clipboard event waiting
        private async Task ClipboardEventsAsync()
        {
            if (_clipboard is null || _stage is null)
                return;
            while (_clipboard.NextEvent() is { } clipboardEvent)
            {
                using (clipboardEvent)
                {
                    var frame = OnClipboardEvent(_stage, clipboardEvent);
                    if (frame is not null)
                        await SendAsync(frame).ConfigureAwait(false);
                }
            }
        }

        private VecU8? OnClipboardEvent(ActiveStage stage, ClipboardEvent e)
        {
            switch (e.Kind())
            {
                case ClipboardEventKind.Ready:
                    _clipboardReady = true;
                    Log.LogDebug("{Name}: clipboard channel ready", Connection.Name);
                    return null;
                case ClipboardEventKind.RequestFormatList:
                    return AnnounceLocal(stage);
                case ClipboardEventKind.RemoteCopy:
                    return OnRemoteCopy(stage, e);
                case ClipboardEventKind.FormatDataResponse:
                    return OnRemoteData(stage, e);
                case ClipboardEventKind.FormatDataRequest:
                    return OnLocalDataWanted(stage, e.RequestedFormat());
                case ClipboardEventKind.Lock:
                    _clipboardLocks[e.LockId()] = _clipboardLocalFiles;
                    return null;
                case ClipboardEventKind.Unlock:
                    _clipboardLocks.Remove(e.LockId());
                    return null;
                case ClipboardEventKind.RemoteFileList:
                    OnRemoteFileList(e);
                    return null;
                case ClipboardEventKind.FileContentsResponse:
                    using (var response = e.FileContentsResponse())
                    {
                        if (response is not null && _fileReads.TryRemove(response.StreamId(), out var read))
                        {
                            if (response.IsError())
                                read.TrySetException(new IOException("The remote could not give the file."));
                            else
                            {
                                using var data = response.Data();
                                var bytes = new byte[data.Size];
                                data.Fill(bytes);
                                read.TrySetResult(bytes);
                            }
                        }
                    }
                    return null;
                case ClipboardEventKind.FileContentsRequest:
                    {
                        var request = e.FileContentsRequest();
                        return request is null ? null : OnLocalFileWanted(stage, request);
                    }
                default:
                    return null;
            }
        }

        // The server copied: ask for its text and its image (PNG when it has one,
        // otherwise the Windows bitmap)
        private VecU8? OnRemoteCopy(ActiveStage stage, ClipboardEvent e)
        {
            _clipboardWanted.Clear();
            _clipboardText = null;
            _clipboardPng = null;
            // A new copy: the files of the last one can no longer be read
            _copiedFiles = null;
            _clipboardFileListFormat = null;
            _localKeyAtRemoteFiles = null;
            FailFileReads("The remote copied something else.");
            uint? png = null, dib = null, fileList = null;
            var text = false;
            for (nuint i = 0; i < e.FormatCount(); i++)
            {
                var id = e.FormatId(i);
                if (id == RdpClipboardText.UnicodeText)
                    text = true;
                else if (id == RdpClipboardImage.Dib)
                    dib = id;
                else if (string.Equals(e.FormatName(i), RdpClipboardImage.PngName, StringComparison.OrdinalIgnoreCase))
                    png = id;
                else if (string.Equals(e.FormatName(i), FileListFormatName, StringComparison.Ordinal))
                    fileList = id;
            }
            // Files: only their list is fetched now (names and sizes), not their
            // contents; what else a file manager offers alongside is left
            if (fileList is uint files)
            {
                _clipboardFileListFormat = files;
                _clipboardWanted.Enqueue(files);
                Log.LogDebug("{Name}: server copied files", Connection.Name);
                return stage.ClipboardInitiatePaste(files);
            }
            if (text)
                _clipboardWanted.Enqueue(RdpClipboardText.UnicodeText);
            if ((png ?? dib) is uint image)
                _clipboardWanted.Enqueue(image);
            Log.LogDebug("{Name}: server copied (text {Text}, image {Image})", Connection.Name, text, png is not null ? "PNG" : dib is not null ? "bitmap" : "none");
            return _clipboardWanted.TryPeek(out var first) ? stage.ClipboardInitiatePaste(first) : null;
        }

        // One format's data from the server; ask for the next, or hand everything to
        // the local clipboard
        private VecU8? OnRemoteData(ActiveStage stage, ClipboardEvent e)
        {
            if (!_clipboardWanted.TryDequeue(out var format))
                return null;
            // The file list could not be read; nothing to offer
            if (format == _clipboardFileListFormat)
                return null;
            if (!e.IsError())
            {
                using var data = e.Data();
                var bytes = new byte[data.Size];
                data.Fill(bytes);
                if (format == RdpClipboardText.UnicodeText)
                    _clipboardText = RdpClipboardText.Decode(bytes);
                else if (format == RdpClipboardImage.Dib)
                    _clipboardPng = RdpClipboardImage.DibToPng(bytes);
                else
                    _clipboardPng = bytes;
            }
            if (_clipboardWanted.TryPeek(out var next))
                return stage.ClipboardInitiatePaste(next);

            var content = new ClipboardContent(_clipboardText, _clipboardPng);
            _clipboardText = null;
            _clipboardPng = null;
            if (!content.IsEmpty && content.Key != _clipboardShared)
            {
                _clipboardShared = content.Key;
                _clipboardLocal = content;
                _clipboardLocalDib = null;
                Log.LogDebug("{Name}: clipboard from the server (text {Text} characters, image {Image} bytes)", Connection.Name,
                    content.Text?.Length ?? 0, content.Png?.Length ?? 0);
                RemoteClipboardChanged?.Invoke(content);
            }
            return null;
        }

        // Windows' registered name for a file list on the clipboard
        private const string FileListFormatName = "FileGroupDescriptorW";

        // The server's file list (names and sizes) for its latest copy
        private void OnRemoteFileList(ClipboardEvent e)
        {
            _clipboardWanted.TryDequeue(out _);
            var files = new List<RemoteFile>();
            for (nuint i = 0; i < e.FileCount(); i++)
            {
                var relative = e.FileRelativePath(i);
                files.Add(new RemoteFile(e.FileName(i), relative.Length == 0 ? null : relative,
                    (e.FileAttributes(i) & 0x10) != 0, e.FileSize(i), (long)e.FileLastWriteTime(i)));
            }
            var list = new RemoteFileList(this, files, e.ClipDataId(), ++_copiedFilesGeneration);
            _copiedFiles = list;
            var content = new ClipboardContent(null, remoteFiles: list);
            if (content.IsEmpty)
                return;
            _clipboardShared = content.Key;
            _clipboardLocal = null;
            _localKeyAtRemoteFiles = "";
            Log.LogDebug("{Name}: server copied {Count} files and folders, {Size} bytes", Connection.Name, files.Count, list.TotalSize);
            RemoteClipboardChanged?.Invoke(content);
        }

        public RemoteFileList? CopiedFiles => _copiedFiles;

        // Up to a megabyte at a time: one request to the server and its answer
        public async Task<int> ReadAsync(RemoteFileList list, int index, long position, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            if (!ReferenceEquals(list, _copiedFiles) || !IsConnected)
                throw new IOException("The files are no longer on the remote's clipboard.");
            var size = (uint)Math.Min(buffer.Length, 1 << 20);
            if (size == 0)
                return 0;
            var streamId = Interlocked.Increment(ref _nextStreamId);
            var read = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _fileReads[streamId] = read;
            Interlocked.Increment(ref _fileReadsActive);
            try
            {
                await ClipboardStepAsync(stage => stage.ClipboardRequestFileContents(streamId, index, false, (ulong)position, size, list.LockId)).ConfigureAwait(false);
                var data = await read.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
                var count = Math.Min(data.Length, buffer.Length);
                data.AsSpan(0, count).CopyTo(buffer.Span);
                return count;
            }
            finally
            {
                _fileReads.TryRemove(streamId, out _);
                Interlocked.Exchange(ref _lastFileRead, Environment.TickCount64);
                Interlocked.Decrement(ref _fileReadsActive);
            }
        }

        private void FailFileReads(string why)
        {
            foreach (var key in _fileReads.Keys)
            {
                if (_fileReads.TryRemove(key, out var read))
                    read.TrySetException(new IOException(why));
            }
        }

        // Locks on the server's copies expire after a while; IronRDP clears them when
        // asked
        private async Task ClipboardTimeoutsAsync(CancellationToken token)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (_clipboardReady)
                        await ClipboardStepAsync(stage => stage.ClipboardDriveTimeouts()).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        // The server pastes our files: a file's size, or a range of its contents
        private VecU8 OnLocalFileWanted(ActiveStage stage, FfiFileContentsRequest request)
        {
            var streamId = request.StreamId();
            var files = request.HasDataId() && _clipboardLocks.TryGetValue(request.DataId(), out var locked) ? locked : _clipboardLocalFiles;
            var index = request.Index();
            if (index < 0 || index >= files.Count || files[index].IsFolder)
                return stage.ClipboardSubmitFileError(streamId);
            var file = files[index];
            try
            {
                if (request.IsSizeRequest())
                {
                    Log.LogDebug("{Name}: server pastes {File} ({Size} bytes)", Connection.Name, file.Name, file.Size);
                    return stage.ClipboardSubmitFileSize(streamId, (ulong)new FileInfo(file.FullPath).Length);
                }
                using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                stream.Position = (long)request.Position();
                var buffer = new byte[request.RequestedSize()];
                var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                return stage.ClipboardSubmitFileData(streamId, read == buffer.Length ? buffer : buffer[..read]);
            }
            catch (Exception ex)
            {
                Log.LogDebug(ex, "{Name}: reading {File} for the server failed", Connection.Name, file.FullPath);
                return stage.ClipboardSubmitFileError(streamId);
            }
        }

        // The server pastes what we announced
        private VecU8 OnLocalDataWanted(ActiveStage stage, uint format)
        {
            byte[]? data = null;
            if (format == RdpClipboardText.UnicodeText && _clipboardLocal?.Text is { } text)
                data = RdpClipboardText.Encode(text);
            else if (format == RdpClipboardImage.Dib && _clipboardLocal?.Png is { } png)
                data = _clipboardLocalDib ??= RdpClipboardImage.PngToDib(png);
            else if (format == RdpClipboardImage.LocalPngId)
                data = _clipboardLocal?.Png;
            Log.LogDebug("{Name}: clipboard to the server, format {Format}, {Length} bytes", Connection.Name, format, data?.Length ?? 0);
            return data is null ? stage.ClipboardSubmitFormatData([], true) : stage.ClipboardSubmitFormatData(data, false);
        }

        // Called holding the gate. False when the server ended the session.
        private async Task<bool> HandleAsync(ActiveStageOutputIterator outputs)
        {
            try
            {
                while (!outputs.IsEmpty())
                {
                    var output = outputs.Next()!;
                    switch (output.EnumType)
                    {
                        case ActiveStageOutputType.ResponseFrame:
                            {
                                var frame = output.ResponseFrame;
                                var bytes = new byte[frame.Size];
                                frame.Fill(bytes);
                                await _framed!.Write(bytes).ConfigureAwait(false);
                            }
                            break;
                        case ActiveStageOutputType.GraphicsUpdate:
                            {
                                var area = output.GraphicsUpdate;
                                Changed(area.Left, area.Top, area.Right, area.Bottom);
                            }
                            break;
                        case ActiveStageOutputType.PointerDefault:
                            SetPointer(RemotePointer.Default);
                            break;
                        case ActiveStageOutputType.PointerHidden:
                            SetPointer(RemotePointer.Hidden);
                            break;
                        case ActiveStageOutputType.PointerBitmap:
                            {
                                var pointer = output.PointerBitmap;
                                var data = pointer.Data;
                                var rgba = new byte[data.Size];
                                data.Fill(rgba);
                                SetPointer(new RemotePointer(RemotePointerKind.Image, pointer.HotspotX, pointer.HotspotY,
                                    pointer.Width, pointer.Height, rgba));
                            }
                            break;
                        case ActiveStageOutputType.Terminate:
                            return false;
                        case ActiveStageOutputType.DeactivateAll:
                            Log.LogDebug("{Name}: server deactivated, reactivating", Connection.Name);
                            // The server re-establishes the session, usually after a
                            // resize: run the activation again and start a new screen
                            // at the new size
                            await ReactivateAsync(_stage!.CreateConnectionActivation()).ConfigureAwait(false);
                            Changed(0, 0, FrameWidth - 1, FrameHeight - 1);
                            break;
                    }
                }
                return true;
            }
            finally
            {
                CopyFrame();
            }
        }

        private async Task ReactivateAsync(ConnectionActivationSequence sequence)
        {
            using (var buffer = WriteBuf.New())
            {
                while (true)
                {
                    await Devolutions.IronRdp.Connection.SingleSequenceStep(sequence, buffer, _framed!).ConfigureAwait(false);
                    var state = sequence.State;
                    if (state.Type != ConnectionActivationStateType.Finalized)
                        continue;

                    var finalized = state.Finalized;
                    var size = finalized.DesktopSize;
                    _image = DecodedImage.New(PixelFormat.RgbA32, size.Width, size.Height);
                    FrameWidth = _image.Width;
                    FrameHeight = _image.Height;
                    Log.LogDebug("{Name}: reactivated at {Width}x{Height}", Connection.Name, FrameWidth, FrameHeight);
                    _stage!.Reactivate(sequence.IoChannelId, sequence.UserChannelId, finalized.ShareId,
                        finalized.EnableServerPointer, finalized.PointerSoftwareRendering,
                        finalized.StaticChannelChunkSize, finalized.WindowSupportLevel);
                    _stage.EnableServerPointer = finalized.EnableServerPointer;
                    return;
                }
            }
        }

        private void Close()
        {
            // The last counts first, so the summary has them
            _gfxCountsTaken = 0;
            TakeGfxCounts();
            _stats?.Summarize();
            _reading?.Cancel();
            try
            {
                _framed?.GetInner().Item1.Dispose();
            }
            catch
            {
                // Already closed
            }
            _framed = null;
            _gate.Wait();
            try
            {
                _stage?.Dispose();
                _stage = null;
                _clipboard = null;
                _copiedFiles = null;
                FailFileReads("The session closed.");
                _input = null;
                _image = null;
                _dirty = false;
                _changed = ChangedArea.Empty;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
