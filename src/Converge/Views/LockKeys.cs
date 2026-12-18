using System;

namespace Converge.Views
{
    // Whether Caps Lock, Num Lock and Scroll Lock are on locally, so a remote
    // desktop can be told and match (as mstsc does on connecting and on focus).
    // One file per platform: LockKeys.Windows.cs, LockKeys.MacOS.cs, LockKeys.Linux.cs.
    // Null where it cannot be read: the remote keeps its own.
    public static partial class LockKeys
    {
        public static (bool Caps, bool Num, bool Scroll)? Read()
        {
            if (OperatingSystem.IsWindows())
                return ReadWindows();
            if (OperatingSystem.IsMacOS())
                return ReadMacOS();
            if (OperatingSystem.IsLinux())
                return ReadLinux();
            return null;
        }
    }
}
