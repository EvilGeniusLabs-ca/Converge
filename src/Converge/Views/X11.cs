using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Converge.Views
{
    // Converge's own connection to the X server, for the keyboard grab
    // (SystemKeys.Linux.cs) and the lock keys (LockKeys.Linux.cs). Avalonia's own
    // connection is internal to it, with no public way to reach it. On a Wayland
    // desktop this is XWayland, the same server Avalonia's windows are on.
    //
    // Avalonia calls XInitThreads before it opens its own connection, so Xlib is
    // safe to use from more than one thread here: the grab's reader thread waits
    // in XNextEvent while the UI thread grabs, lets go and reads the lock keys.
    [SupportedOSPlatform("linux")]
    internal static class X11
    {
        private const string Lib = "libX11.so.6";

        public const int KeyPress = 2, KeyRelease = 3;
        public const long KeyPressMask = 1, KeyReleaseMask = 2;
        public const int GrabModeAsync = 1, GrabSuccess = 0;

        private static readonly Lazy<IntPtr> _display = new(Open);

        // Zero where there is no X server to reach (no DISPLAY)
        public static IntPtr Display => _display.Value;

        private static IntPtr Open()
        {
            XInitThreads();
            return XOpenDisplay(IntPtr.Zero);
        }

        // The start of every key event; XEvent itself is a union of 24 longs
        [StructLayout(LayoutKind.Sequential)]
        public struct XKeyEvent
        {
            public int Type;
            public nint Serial;
            public int SendEvent;
            public IntPtr Display;
            public IntPtr Window, Root, Subwindow;
            public nint Time;
            public int X, Y, XRoot, YRoot;
            public uint State, Keycode;
            public int SameScreen;
        }

        public static int EventSize => 24 * IntPtr.Size;

        [DllImport(Lib)]
        public static extern int XInitThreads();

        [DllImport(Lib)]
        public static extern IntPtr XOpenDisplay(IntPtr name);

        [DllImport(Lib)]
        public static extern int XFlush(IntPtr display);

        [DllImport(Lib)]
        public static extern int XNextEvent(IntPtr display, IntPtr ev);

        [DllImport(Lib)]
        public static extern int XSendEvent(IntPtr display, IntPtr window, int propagate, nint mask, IntPtr ev);

        [DllImport(Lib)]
        public static extern int XGrabKeyboard(IntPtr display, IntPtr window, int ownerEvents, int pointerMode, int keyboardMode, nint time);

        [DllImport(Lib)]
        public static extern int XUngrabKeyboard(IntPtr display, nint time);

        // 32 bytes, one bit per keycode: the keys down now, as the server sees them
        [DllImport(Lib)]
        public static extern int XQueryKeymap(IntPtr display, byte[] keys);

        [DllImport(Lib)]
        public static extern int XkbSetDetectableAutoRepeat(IntPtr display, int detectable, IntPtr supported);

        [DllImport(Lib, CharSet = CharSet.Ansi, BestFitMapping = false)]
        public static extern IntPtr XInternAtom(IntPtr display, string name, int onlyIfExists);

        [DllImport(Lib)]
        public static extern int XkbGetNamedIndicator(IntPtr display, IntPtr name, IntPtr index, out int state, IntPtr map, IntPtr real);
    }
}
