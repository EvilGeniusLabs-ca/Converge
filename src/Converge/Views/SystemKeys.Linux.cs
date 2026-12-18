using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Converge.Views
{
    // Linux: the desktop's shortcuts (Super and its combinations, Alt+Tab, Alt+F4,
    // Ctrl+Esc, Print Screen) are the window manager's key grabs, so they never
    // reach a program. While a remote desktop has the keyboard and Converge's window
    // is the active one, Converge takes an active X keyboard grab (XGrabKeyboard) on
    // that window: the window manager's grabs no longer fire, and the keys go to the
    // session instead (Decisions.md: System keys on macOS and Linux). This covers
    // X11 desktops and XWayland.
    //
    // Why a connection of our own, with every key sent on. Under a grab, the X
    // server sends key events only to the connection that grabbed. Grabbing on
    // Avalonia's own connection would leave its key handling untouched, but that
    // connection is internal to Avalonia 12.1 (AvaloniaX11Platform.Display; the
    // window's platform handle gives only the window, "XID"), reachable only by
    // reflection that a new Avalonia version or the trimmer would break. So the grab
    // is on Converge's own connection (X11.cs), and every key event it receives is
    // sent on to Converge's window (XSendEvent), where Avalonia handles it as a key
    // from the keyboard: same keycode, modifiers and layout, so typing, AltGr,
    // repeats and the session views' key handling are as before. System keys arrive
    // the same way, as ordinary key events on the focused session view, so handler
    // is not used: sending them through it instead would race the forwarded keys
    // (Alt up could reach the session before Tab down).
    //
    // A grab takes the whole keyboard, so every key is taken while it is held. It is
    // let go once the session loses the keyboard or the window stops being the
    // active one, and only once every key pressed during it is up again
    // (KeyboardGrabPlan). Ctrl+Alt+F1 to F12 (switching consoles) are handled below
    // any grab and stay local.
    //
    // Avalonia 12.1 has no native Wayland backend: on a Wayland desktop it runs on
    // XWayland. There the compositor decides whether an XWayland grab also stops its
    // own shortcuts (KDE Plasma since 5.27; GNOME only for programs on its allow
    // list). A compositor that declines does not tell the X client - the grab still
    // succeeds and the shortcuts still act locally - so LinuxOnWayland is all the
    // window can go on.
    public static partial class SystemKeys
    {
        // On a Wayland desktop (through XWayland): whether system keys reach the
        // session is up to the desktop, which Converge cannot see
        public static bool LinuxOnWayland => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

        // True once the X server has refused the grab for a while (another program
        // holds the keyboard). Changes once per run, for the window to say that
        // system keys stay local and Send Keys is the way.
        public static bool LinuxGrabRefused { get; private set; }
        public static event Action? LinuxGrabRefusedChanged;

        [SupportedOSPlatform("linux")]
        private static IDisposable CaptureLinux(TopLevel topLevel, Action<PhysicalKey, bool> handler)
        {
            if (topLevel.TryGetPlatformHandle() is not { HandleDescriptor: "XID", Handle: var window } || X11.Display == IntPtr.Zero)
                return Nothing.Instance;
            return X11Grab.Capture(topLevel as Window, window);
        }

        [SupportedOSPlatform("linux")]
        private static class X11Grab
        {
            // Refusals shorter than this are another program's grab ending (a
            // window switcher while Alt is still held), not worth telling anyone
            private static readonly TimeSpan RefusedFor = TimeSpan.FromSeconds(2);

            private static readonly KeyboardGrabPlan _plan = new();

            // The window wanting the grab (zero: none) and whether it is active
            private static IntPtr _wanted;
            private static bool _active;
            private static Window? _watched;
            private static Release? _capture;

            // Where the reader thread sends keys: the window the grab was taken on
            private static volatile IntPtr _forwardTo;

            private static Thread? _reader;
            private static DispatcherTimer? _retry;
            private static DateTime? _refusedSince;
            private static readonly byte[] _keymap = new byte[32];

            public static IDisposable Capture(Window? window, IntPtr handle)
            {
                StartReader();
                Watch(window);
                var capture = new Release();
                _capture = capture;
                _wanted = handle;
                _active = window?.IsActive ?? true;
                _plan.MayHaveLost();
                Update();
                return capture;
            }

            private sealed class Release : IDisposable
            {
                public void Dispose()
                {
                    if (!ReferenceEquals(_capture, this))
                        return;
                    _capture = null;
                    _wanted = IntPtr.Zero;
                    Watch(null);
                    Update();
                }
            }

            // Activation from Avalonia, which follows the window manager's
            // _NET_ACTIVE_WINDOW. Clicking another program must give it its keyboard
            // back, as the foreground-window check does on Windows.
            private static void Watch(Window? window)
            {
                if (ReferenceEquals(window, _watched))
                    return;
                if (_watched is not null)
                {
                    _watched.Activated -= OnActivated;
                    _watched.Deactivated -= OnDeactivated;
                }
                _watched = window;
                if (window is not null)
                {
                    window.Activated += OnActivated;
                    window.Deactivated += OnDeactivated;
                }
            }

            private static void OnActivated(object? sender, EventArgs e)
            {
                _active = true;
                _plan.MayHaveLost();
                Update();
            }

            private static void OnDeactivated(object? sender, EventArgs e)
            {
                _active = false;
                Update();
            }

            // On the UI thread, after anything that may change whether the grab is
            // wanted
            private static void Update()
            {
                var display = X11.Display;
                var wanted = _wanted != IntPtr.Zero && _active;
                switch (_plan.Next(wanted, IsDown))
                {
                    case GrabStep.Grab:
                        // Set first: keys can reach the reader thread before
                        // XGrabKeyboard has returned here
                        _forwardTo = _wanted;
                        if (X11.XGrabKeyboard(display, _wanted, 0, X11.GrabModeAsync, X11.GrabModeAsync, 0) == X11.GrabSuccess)
                        {
                            _plan.Grabbed();
                            _refusedSince = null;
                        }
                        else
                            Refused();
                        break;
                    case GrabStep.Ungrab:
                        X11.XUngrabKeyboard(display, 0);
                        X11.XFlush(display);
                        _plan.LetGo();
                        break;
                }
                if (!wanted || _plan.IsGrabbed)
                    _retry?.Stop();
            }

            // The X server refuses a grab only while another program holds one, so
            // it is tried again for as long as it is wanted
            private static void Refused()
            {
                var now = DateTime.UtcNow;
                _refusedSince ??= now;
                if (now - _refusedSince >= RefusedFor && !LinuxGrabRefused)
                {
                    LinuxGrabRefused = true;
                    LinuxGrabRefusedChanged?.Invoke();
                }
                if (_retry is null)
                {
                    _retry = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                    _retry.Tick += (_, _) => Update();
                }
                _retry.Start();
            }

            private static bool IsDown(int keycode)
            {
                X11.XQueryKeymap(X11.Display, _keymap);
                return (_keymap[keycode / 8] & (1 << (keycode % 8))) != 0;
            }

            // Started once and kept, like the Windows hook
            private static void StartReader()
            {
                if (_reader is not null)
                    return;
                // A held key repeats as presses alone, not release-and-press pairs,
                // as on Avalonia's own connection: otherwise each repeat would look
                // like the key coming up, and the grab could be let go while it is
                // still held
                X11.XkbSetDetectableAutoRepeat(X11.Display, 1, IntPtr.Zero);
                _reader = new Thread(Read) { IsBackground = true, Name = "X11 keyboard grab" };
                _reader.Start();
            }

            // Only key events come to this connection, and only while it holds the
            // grab
            private static unsafe void Read()
            {
                var display = X11.Display;
                var ev = (IntPtr)NativeMemory.AllocZeroed((nuint)X11.EventSize);
                while (true)
                {
                    X11.XNextEvent(display, ev);
                    var key = (X11.XKeyEvent*)ev;
                    if (key->Type is not (X11.KeyPress or X11.KeyRelease))
                        continue;
                    var pressed = key->Type == X11.KeyPress;
                    // Sent on at once, from this thread: going through the UI thread
                    // first would add its delay to every key typed
                    var to = _forwardTo;
                    if (to != IntPtr.Zero)
                    {
                        key->Window = to;
                        key->Subwindow = IntPtr.Zero;
                        X11.XSendEvent(display, to, 0, (nint)(pressed ? X11.KeyPressMask : X11.KeyReleaseMask), ev);
                        X11.XFlush(display);
                    }
                    var keycode = (int)key->Keycode;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (pressed)
                            _plan.Pressed(keycode);
                        else
                        {
                            _plan.Released(keycode);
                            Update();
                        }
                    });
                }
            }
        }
    }
}
