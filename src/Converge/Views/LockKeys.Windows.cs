using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Converge.Views
{
    // Windows: GetKeyState's low bit is each key's toggle.
    public static partial class LockKeys
    {
        private const int VK_CAPITAL = 0x14, VK_NUMLOCK = 0x90, VK_SCROLL = 0x91;

        [SupportedOSPlatform("windows")]
        private static (bool Caps, bool Num, bool Scroll)? ReadWindows()
        {
            static bool On(int key) => (GetKeyState(key) & 1) != 0;
            return (On(VK_CAPITAL), On(VK_NUMLOCK), On(VK_SCROLL));
        }

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int key);
    }
}
