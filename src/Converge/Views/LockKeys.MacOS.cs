using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Converge.Views
{
    // macOS: Caps Lock from the keyboard's own state (kCGEventSourceStateHIDSystemState,
    // so it is right even before Converge has seen a key).
    //
    // Macs have no Num Lock or Scroll Lock, and the server is told all three at once,
    // so something has to be said for them. A Mac keypad always types digits, which is
    // a PC keypad with Num Lock on: Num is sent as on, so the remote's keypad types
    // digits too. Sent as off, the remote's keypad would turn into arrows and Home/End
    // under a Mac user who has no key to switch it back. Scroll Lock is sent as off,
    // as nearly every PC has it; on, it changes what the arrow keys do in Excel.
    public static partial class LockKeys
    {
        private const int kCGEventSourceStateHIDSystemState = 1;
        private const ulong kCGEventFlagMaskAlphaShift = 0x10000;

        [SupportedOSPlatform("macos")]
        private static (bool Caps, bool Num, bool Scroll)? ReadMacOS() =>
            ((CGEventSourceFlagsState(kCGEventSourceStateHIDSystemState) & kCGEventFlagMaskAlphaShift) != 0, true, false);

        [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        private static extern ulong CGEventSourceFlagsState(int state);
    }
}
