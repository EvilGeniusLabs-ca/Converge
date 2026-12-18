using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace Converge.Views
{
    // While a remote desktop (RDP, VNC) has the keyboard, the key combinations the
    // operating system keeps for itself go to the session instead (Decisions.md:
    // System keys go to the remote desktop). One file per platform:
    // SystemKeys.Windows.cs, SystemKeys.MacOS.cs, SystemKeys.Linux.cs.
    public static partial class SystemKeys
    {
        // While the returned object lives, system keys pressed with the given window
        // in front go to handler (the key, and true for pressed) instead of the
        // operating system. One capture at a time: a new one replaces the last.
        public static IDisposable Capture(TopLevel topLevel, Action<PhysicalKey, bool> handler)
        {
            if (OperatingSystem.IsWindows())
                return CaptureWindows(topLevel, handler);
            if (OperatingSystem.IsMacOS())
                return CaptureMacOS(topLevel, handler);
            if (OperatingSystem.IsLinux())
                return CaptureLinux(topLevel, handler);
            return Nothing.Instance;
        }

        // A capture that took nothing
        private sealed class Nothing : IDisposable
        {
            public static readonly Nothing Instance = new();
            public void Dispose() { }
        }
    }
}
