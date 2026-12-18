using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Converge.Sessions;

namespace Converge.Views;

// Shows an RDP session's desktop. Visual behaviour only: draw the session's screen,
// pass keys and the mouse in, and tell the session the area's size in physical
// pixels so the server keeps the desktop that size.
public partial class RdpSessionView : UserControl
{
    // Resizing sends a new size to the server only once the user pauses, not on
    // every step of a drag
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(300) };

    private RdpSession? _session;
    private TopLevel? _topLevel;
    private int _drawPosted;

    public RdpSessionView()
    {
        InitializeComponent();
        // A click on the bar over the picture, outside its buttons, stays with the
        // bar: it bubbled to the surface and clicked the remote desktop underneath
        RefitBar.PointerPressed += (_, e) => e.Handled = true;
        RefitBar.PointerReleased += (_, e) => e.Handled = true;
        _resize.Tick += (_, _) => { _resize.Stop(); SendSize(); };

        Surface.AddHandler(KeyDownEvent, (_, e) => OnKey(e, true), RoutingStrategies.Tunnel);
        Surface.AddHandler(KeyUpEvent, (_, e) => OnKey(e, false), RoutingStrategies.Tunnel);
        Surface.PointerMoved += OnPointerMoved;
        Surface.PointerPressed += OnPointerPressed;
        Surface.PointerReleased += OnPointerReleased;
        Surface.PointerWheelChanged += OnPointerWheel;
        // While the desktop has the keyboard, the keys Windows keeps for itself
        // (Alt+Tab, the Windows key) come here instead (SystemKeys)
        // ...and the session gets the local clipboard (RemoteClipboard)
        // ...and the server is told the local lock keys (LockKeys)
        Surface.GotFocus += (_, _) =>
        {
            CaptureSystemKeys();
            SyncLockKeys();
            if (_session is not null)
                RemoteClipboard.Offer(_session, TopLevel.GetTopLevel(this));
        };
        // Keys held when focus goes elsewhere would stay held on the server
        Surface.LostFocus += (_, _) =>
        {
            StopSystemKeys();
            ReleaseHeld();
        };
        // While connecting, the size goes straight away: the desktop opens at it
        Surface.SizeChanged += (_, _) =>
        {
            if (_session is { IsConnected: false })
                SendSize();
            else
                _resize.Start();
            // A desktop that cannot follow is stretched to the new size at once
            if (_session is { StretchesPicture: true })
                RedrawAll();
        };

        DataContextChanged += (_, _) => Attach(DataContext as RdpSession);
        AttachedToVisualTree += (_, _) =>
        {
            Attach(DataContext as RdpSession);
            Surface.Focus();
            // Moving the window to a monitor with different scaling changes the
            // physical size and the scale factor without changing the layout size
            _topLevel = TopLevel.GetTopLevel(this);
            if (_topLevel is not null)
                _topLevel.ScalingChanged += OnScalingChanged;
            // Alt+Tab to another program deactivates the window without moving
            // focus inside it
            if (_topLevel is Window window)
            {
                window.Deactivated += OnDeactivated;
                window.Activated += OnActivated;
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            StopSystemKeys();
            Attach(null);
            if (_topLevel is not null)
                _topLevel.ScalingChanged -= OnScalingChanged;
            if (_topLevel is Window window)
            {
                window.Deactivated -= OnDeactivated;
                window.Activated -= OnActivated;
            }
            _topLevel = null;
        };
    }

    private void OnScalingChanged(object? sender, EventArgs e)
    {
        _resize.Start();
        OnPointerChanged();
    }

    // Back from another program with the desktop focused: the clipboard and the
    // lock keys may have changed there
    private void OnActivated(object? sender, EventArgs e)
    {
        if (_session is not null && Surface.IsFocused)
        {
            SyncLockKeys();
            RemoteClipboard.Offer(_session, _topLevel);
        }
    }

    private void SyncLockKeys()
    {
        if (_session is not null && LockKeys.Read() is var (caps, num, scroll))
            _session.SyncLockKeys(caps, num, scroll);
    }

    private IDisposable? _systemKeys;

    private void CaptureSystemKeys()
    {
        if (_systemKeys is null && TopLevel.GetTopLevel(this) is { } topLevel)
            _systemKeys = SystemKeys.Capture(topLevel, (key, pressed) => Key(key, null, pressed));
    }

    private void StopSystemKeys()
    {
        _systemKeys?.Dispose();
        _systemKeys = null;
    }

    private void OnDeactivated(object? sender, EventArgs e) => ReleaseHeld();

    private void ReleaseHeld()
    {
        _session?.ReleaseHeld();
    }

    private void Attach(RdpSession? session)
    {
        if (ReferenceEquals(session, _session))
            return;
        ReleaseHeld();
        if (_session is not null)
        {
            _session.FrameChanged -= OnFrameChanged;
            _session.PointerChanged -= OnPointerChanged;
            _session.PropertyChanged -= OnSessionChanged;
        }
        _session = session;
        if (session is null)
            return;
        session.FrameChanged += OnFrameChanged;
        session.PointerChanged += OnPointerChanged;
        OnPointerChanged();
        session.PropertyChanged += OnSessionChanged;
        RemoteClipboard.Watch(session);
        session.Redraw();
        OnFrameChanged();
        SendSize();
    }

    private void RedrawAll()
    {
        _session?.Redraw();
        OnFrameChanged();
    }

    // Once connected, the desktop may have opened before this view knew its size
    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RdpSession.FixedDesktop) or nameof(RdpSession.StretchesPicture))
            Dispatcher.UIThread.Post(RedrawAll);
        if (e.PropertyName == nameof(Session.IsConnected) && _session?.IsConnected == true)
        {
            _resize.Start();
            // Connected with the keyboard already here: the remote gets the lock keys
            // and the clipboard
            if (Surface.IsFocused)
            {
                SyncLockKeys();
                RemoteClipboard.Offer(_session, TopLevel.GetTopLevel(this));
            }
        }
    }

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    private void SendSize()
    {
        var size = Surface.Bounds.Size;
        if (_session is null || size.Width < 1 || size.Height < 1)
            return;
        _session.Resize((int)Math.Round(size.Width * Scale), (int)Math.Round(size.Height * Scale), (int)Math.Round(Scale * 100));
    }

    // From the session's thread: draw once on the UI thread, however many updates
    // arrive before it gets there
    private void OnFrameChanged()
    {
        if (System.Threading.Interlocked.Exchange(ref _drawPosted, 1) == 0)
            Dispatcher.UIThread.Post(RequestDraw);
    }

    // Draw just before Avalonia next draws the window - at most once per frame the
    // screen shows. Posting straight to the UI thread drew far more often than the
    // screen refreshes (over 400 a second during video, 2026-10-02): copies nobody
    // saw, and a frame count that meant nothing.
    private void RequestDraw()
    {
        if (TopLevel.GetTopLevel(this) is { } topLevel)
            topLevel.RequestAnimationFrame(_ => Draw());
        else
            Draw();
    }

    private void Draw()
    {
        System.Threading.Interlocked.Exchange(ref _drawPosted, 0);
        _session?.TakeFrame(CopyRows);
    }

    // The server's pointer becomes the local pointer, the same size as the picture
    // around it. A stretched picture stretches the pointer with it. A scaled desktop
    // (200% on a 4K screen) has a pointer of 64 pixels or more; one of 32 or less is
    // the server's unscaled pointer, half size or smaller beside the picture
    // (2026-10-28), so it is enlarged by the scale.
    private Cursor? _pointer;

    // How much the picture was last stretched (CopyRows)
    private double _stretch = 1.0;

    private double PointerScale(RemotePointer pointer) =>
        _session is { StretchesPicture: true } ? _stretch
        : pointer.Width <= 32 && pointer.Height <= 32 ? Scale
        : 1.0;

    private void OnPointerChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (_session is null)
            return;
        var old = _pointer;
        var pointer = _session.Pointer;
        _pointer = pointer.Kind switch
        {
            RemotePointerKind.Image when pointer.Rgba is { } rgba => PointerImage.Make(pointer.HotspotX, pointer.HotspotY, pointer.Width, pointer.Height, rgba, PointerScale(pointer)),
            RemotePointerKind.Hidden => new Cursor(StandardCursorType.None),
            _ => null
        };
        Surface.Cursor = _pointer ?? Cursor.Default;
        old?.Dispose();
    });

    // Only the changed area goes into the picture (RemoteScreen keeps it as tiles).
    // A server that cannot resize gets its picture stretched to fill the area:
    // by a whole number, pixels are doubled cleanly and stay crisp; otherwise
    // they are smoothed.
    private void CopyRows(byte[] frame, int width, int height, ChangedArea changed)
    {
        var stretch = 1.0;
        if (_session is { StretchesPicture: true })
        {
            var size = Surface.Bounds.Size;
            stretch = DesktopFit.Stretch((int)Math.Round(size.Width * Scale), (int)Math.Round(size.Height * Scale), width, height);
        }
        if (Math.Abs(stretch - _stretch) > 0.001)
        {
            _stretch = stretch;
            OnPointerChanged();
        }
        RenderOptions.SetBitmapInterpolationMode(Screen, DesktopFit.IsWhole(stretch) ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
        Screen.Update(frame, width, height, changed, Scale / stretch);
        _session?.ReportShown(width, height, Scale);
    }

    // Every key goes to the server, Tab and the arrows included
    private void OnKey(KeyEventArgs e, bool pressed)
    {
        if (Key(e.PhysicalKey, e.KeySymbol, pressed))
            e.Handled = true;
    }

    // RDP sends where a key is, not what it types, so the symbol is not needed.
    // A Mac's Command key goes as the user chose (CommandKeyMap).
    private bool Key(PhysicalKey key, string? symbol, bool pressed)
    {
        if (_session is null || !RdpKeys.TryGet(CommandKeyMap.ForRemote(key, _session.Connection.Protocol), out var code, out var extended))
            return false;
        _session.Key(code, extended, pressed);
        return true;
    }

    private (int X, int Y) Pixel(PointerEventArgs e) => Screen.ToPixel(e.GetPosition(Screen));

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var (x, y) = Pixel(e);
        _session?.MouseMove(x, y);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Surface.Focus();
        e.Pointer.Capture(Surface);
        var (x, y) = Pixel(e);
        _session?.MouseMove(x, y);
        var kind = e.GetCurrentPoint(Surface).Properties.PointerUpdateKind;
        if (Button(kind) is { } button)
            _session?.MouseButton(button, true);
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var kind = e.GetCurrentPoint(Surface).Properties.PointerUpdateKind;
        if (Button(kind) is { } button)
            _session?.MouseButton(button, false);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    // RDP counts the wheel in 120ths of a notch. A mouse wheel's notch goes
    // straight through. A touchpad's steps can be fractions of a 120th (Linux,
    // macOS), which were cut off - a step under a 120th lost entirely - so they are
    // added up into whole 120ths (WheelSteps, as VNC adds them up into notches;
    // 2026-10-08).
    private readonly WheelSteps _wheelY = new(), _wheelX = new();

    private void OnPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        var down = _wheelY.Add(e.Delta.Y * 120);
        if (down != 0)
            _session?.Wheel(true, down);
        var across = _wheelX.Add(e.Delta.X * 120);
        if (across != 0)
            _session?.Wheel(false, across);
        e.Handled = true;
    }

    private static RdpMouseButton? Button(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => RdpMouseButton.Left,
        PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => RdpMouseButton.Right,
        PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => RdpMouseButton.Middle,
        PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => RdpMouseButton.X1,
        PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => RdpMouseButton.X2,
        _ => null
    };
}
