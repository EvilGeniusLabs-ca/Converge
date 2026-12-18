using System;
using System.Runtime.Versioning;

namespace Converge.Views
{
    // Linux: the keyboard's lights as the X server keeps them (Xkb's named
    // indicators), on Converge's own X connection (X11.cs). Under XWayland the
    // server follows the compositor's Caps Lock and Num Lock; Scroll Lock has no
    // modifier behind it there and may always read as off.
    public static partial class LockKeys
    {
        [SupportedOSPlatform("linux")]
        private static (bool Caps, bool Num, bool Scroll)? ReadLinux()
        {
            var display = X11.Display;
            if (display == IntPtr.Zero)
                return null;
            // A light the keyboard map does not name is off
            bool On(string name)
            {
                var atom = X11.XInternAtom(display, name, 1);
                return atom != IntPtr.Zero
                    && X11.XkbGetNamedIndicator(display, atom, IntPtr.Zero, out var on, IntPtr.Zero, IntPtr.Zero) != 0
                    && on != 0;
            }
            return (On("Caps Lock"), On("Num Lock"), On("Scroll Lock"));
        }
    }
}
