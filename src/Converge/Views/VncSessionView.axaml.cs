using System;
using System.Collections.Generic;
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
using KeySymbol = MarcusW.VncClient.KeySymbol;
using MouseButtons = MarcusW.VncClient.MouseButtons;

namespace Converge.Views;

// Shows a VNC session's desktop. Visual behaviour only: draw the session's screen,
// pass keys and the mouse in, and tell the session the area's size in physical
// pixels so a server that can resize keeps the desktop that size. Follows
// RdpSessionView.
public partial class VncSessionView : UserControl
{
    // Resizing sends a new size to the server only once the user pauses, not on
    // every step of a drag
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(300) };

    private VncSession? _session;
    private TopLevel? _topLevel;
    private int _drawPosted;

    public VncSessionView()
    {
        InitializeComponent();
        // A click on the bar over the picture, outside its buttons, stays with the
        // bar: it bubbled to the surface and clicked the remote desktop underneath
        Notice.PointerPressed += (_, e) => e.Handled = true;
        Notice.PointerReleased += (_, e) => e.Handled = true;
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
        Surface.GotFocus += (_, _) =>
        {
            CaptureSystemKeys();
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

        DataContextChanged += (_, _) => Attach(DataContext as VncSession);
        AttachedToVisualTree += (_, _) =>
        {
            Attach(DataContext as VncSession);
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

    private void OnScalingChanged(object? sender, EventArgs e) => _resize.Start();

    // Back from another program with the desktop focused: the clipboard may have
    // changed there
    private void OnActivated(object? sender, EventArgs e)
    {
        if (_session is not null && Surface.IsFocused)
            RemoteClipboard.Offer(_session, _topLevel);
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
        _held.Clear();
        _session?.ReleaseHeld();
    }

    private void Attach(VncSession? session)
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
        session.PropertyChanged += OnSessionChanged;
        RemoteClipboard.Watch(session);
        session.Redraw();
        OnFrameChanged();
        OnPointerChanged();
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
        if (e.PropertyName is nameof(VncSession.FixedDesktop) or nameof(VncSession.StretchesPicture))
            Dispatcher.UIThread.Post(RedrawAll);
        if (e.PropertyName == nameof(Session.IsConnected) && _session?.IsConnected == true)
        {
            _resize.Start();
            // Connected with the keyboard already here: the remote gets the clipboard
            if (Surface.IsFocused)
                RemoteClipboard.Offer(_session, TopLevel.GetTopLevel(this));
        }
    }

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    private void SendSize()
    {
        var size = Surface.Bounds.Size;
        if (_session is null || size.Width < 1 || size.Height < 1)
            return;
        _session.Resize((int)Math.Round(size.Width * Scale), (int)Math.Round(size.Height * Scale));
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

    // Only the changed area goes into the picture (RemoteScreen keeps it as tiles),
    // as for RDP. A server that cannot resize gets its picture stretched to fill
    // the area (DesktopFit): by a whole number pixels are doubled cleanly,
    // otherwise smoothed.
    private void CopyRows(byte[] frame, int width, int height, ChangedArea changed)
    {
        var stretch = 1.0;
        if (_session is { StretchesPicture: true })
        {
            var size = Surface.Bounds.Size;
            stretch = DesktopFit.Stretch((int)Math.Round(size.Width * Scale), (int)Math.Round(size.Height * Scale), width, height);
        }
        RenderOptions.SetBitmapInterpolationMode(Screen, DesktopFit.IsWhole(stretch) ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
        Screen.Update(frame, width, height, changed, Scale / stretch);
        // The pointer is stretched with the picture
        var pointerScale = Math.Max(1, (int)Math.Round(stretch));
        if (pointerScale != _pointerScale)
        {
            _pointerScale = pointerScale;
            OnPointerChanged();
        }
        _session?.ReportShown(width, height, Scale);
    }

    // The server's pointer image becomes the local pointer, stretched with the
    // picture. Until the server sends one, the normal local arrow shows: a server
    // that has agreed to send its pointer stops drawing it into the picture, and
    // the Mac's login screen sent none at all, so hiding the local one left no
    // pointer anywhere (2026-10-07). An empty image is the server hiding its
    // pointer on purpose, and none is shown.
    private Cursor? _pointer;

    // How many screen pixels each pointer pixel takes: the picture's stretch,
    // rounded. A Mac's 1920x1080 desktop stretched 2x on a 4K screen sent a
    // 15x21 pointer that showed at half size and was hard to see (2026-10-07).
    private int _pointerScale = 1;
    private static readonly Cursor Hidden = new(StandardCursorType.None);

    private void OnPointerChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (_session is null)
            return;
        var old = _pointer;
        _pointer = _session.ServerPointer is { Width: > 0, Height: > 0 } p ? MakePointer(p, _pointerScale) : null;
        Surface.Cursor = _pointer ?? (_session.ServerPointer is null ? Cursor.Default : Hidden);
        old?.Dispose();
    });

    // Each pointer pixel as a block of scale x scale screen pixels
    private static Cursor MakePointer(VncPointer pointer, int scale)
    {
        if (scale == 1)
            return PointerImage.Make(pointer.HotspotX, pointer.HotspotY, pointer.Width, pointer.Height, pointer.Rgba);
        var (width, height) = (pointer.Width * scale, pointer.Height * scale);
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                Buffer.BlockCopy(pointer.Rgba, ((y / scale) * pointer.Width + x / scale) * 4, rgba, (y * width + x) * 4, 4);
        return PointerImage.Make(pointer.HotspotX * scale, pointer.HotspotY * scale, width, height, rgba);
    }

    // Every key goes to the server, Tab and the arrows included. A release sends
    // the symbol its press sent, whatever the modifiers are by then.
    private readonly Dictionary<PhysicalKey, KeySymbol> _held = [];

    private void OnKey(KeyEventArgs e, bool pressed)
    {
        if (Key(e.PhysicalKey, e.KeySymbol, pressed))
            e.Handled = true;
    }

    private bool Key(PhysicalKey key, string? text, bool pressed)
    {
        if (_session is null)
            return false;
        if (pressed)
        {
            // A Mac's Command key goes as the user chose (CommandKeyMap); held by
            // the key pressed, so its release sends what its press sent
            var symbol = VncKeys.Get(CommandKeyMap.ForRemote(key, _session.Connection.Protocol), text);
            if (symbol == KeySymbol.Null)
                return true;
            _held[key] = symbol;
            _session.Key(symbol, true);
        }
        else if (_held.Remove(key, out var symbol))
            _session.Key(symbol, false);
        return true;
    }

    private (int X, int Y) Pixel(PointerEventArgs e) => Screen.ToPixel(e.GetPosition(Screen));

    private MouseButtons Buttons(PointerEventArgs e)
    {
        var properties = e.GetCurrentPoint(Surface).Properties;
        var buttons = MouseButtons.None;
        if (properties.IsLeftButtonPressed)
            buttons |= MouseButtons.Left;
        if (properties.IsMiddleButtonPressed)
            buttons |= MouseButtons.Middle;
        if (properties.IsRightButtonPressed)
            buttons |= MouseButtons.Right;
        return buttons;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var (x, y) = Pixel(e);
        _session?.Pointer(x, y, Buttons(e));
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Surface.Focus();
        e.Pointer.Capture(Surface);
        var (x, y) = Pixel(e);
        _session?.Pointer(x, y, Buttons(e));
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (x, y) = Pixel(e);
        _session?.Pointer(x, y, Buttons(e));
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    // Each notch is a press and release of a wheel button. A mouse wheel's notch
    // goes straight through; a touchpad's small steps are added up into notches
    // (WheelSteps).
    private readonly WheelSteps _wheelY = new(), _wheelX = new();

    private void OnPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        var (x, y) = Pixel(e);
        var buttons = Buttons(e);
        var down = _wheelY.Add(e.Delta.Y);
        for (var i = 0; i < Math.Abs(down); i++)
            _session?.Wheel(x, y, buttons, down > 0 ? MouseButtons.WheelUp : MouseButtons.WheelDown);
        var across = _wheelX.Add(e.Delta.X);
        for (var i = 0; i < Math.Abs(across); i++)
            _session?.Wheel(x, y, buttons, across > 0 ? MouseButtons.WheelRight : MouseButtons.WheelLeft);
        e.Handled = true;
    }
}
