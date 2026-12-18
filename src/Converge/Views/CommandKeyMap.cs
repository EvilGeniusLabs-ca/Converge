using System;
using Avalonia.Input;
using Converge.Data;

namespace Converge.Views
{
    // On a Mac, what the Command key becomes on the remote desktop: the Windows key
    // (its place on a PC keyboard) or Control (as Microsoft's Mac client does). The
    // user chooses in Settings and the choice is honoured (2026-12-18). Applied where
    // RDP and VNC turn a key into the remote's key, so it holds whether Command came
    // through the event tap (SystemKeys.MacOS.cs) or the normal way.
    //
    // A remote Mac (the Mac protocol) always gets Command as Command, and on Windows
    // and Linux the key in that place is the Windows key, so it is left alone there.
    public static class CommandKeyMap
    {
        // Set from converge.config at start and from Settings (KeyboardSettings)
        public static CommandKey Command { get; set; } = CommandKey.WindowsKey;

        public static PhysicalKey ForRemote(PhysicalKey key, string protocol) =>
            ForRemote(key, OperatingSystem.IsMacOS(), protocol, Command);

        public static PhysicalKey ForRemote(PhysicalKey key, bool onMac, string protocol, CommandKey command)
        {
            if (!onMac || command != CommandKey.Control || protocol == "Mac")
                return key;
            return key switch
            {
                PhysicalKey.MetaLeft => PhysicalKey.ControlLeft,
                PhysicalKey.MetaRight => PhysicalKey.ControlRight,
                _ => key
            };
        }
    }
}
