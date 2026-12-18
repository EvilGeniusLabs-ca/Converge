namespace Converge.Sessions
{
    // Key combinations the Send Keys menu sends to a remote desktop (Decisions.md:
    // Session menus). Some can never be passed through from the keyboard
    // (Ctrl+Alt+Del, Windows+L); the rest the keyboard hook passes through on
    // Windows, and the menu is the other way to send them - the only way on Linux
    // and macOS until their hooks exist.
    public enum KeyCombination
    {
        CtrlAltDel,
        CtrlShiftEsc,
        WindowsL,
        Windows,
        AltTab,
        AltF4,
        CtrlEsc,
        PrintScreen,
    }

    // A session that can send key combinations: RDP and VNC
    public interface ISendsKeys
    {
        void SendKeys(KeyCombination keys);
    }

    public static class KeyCombinations
    {
        // In the order the menu shows them, with the gaps where its separators go
        public static IReadOnlyList<IReadOnlyList<KeyCombination>> MenuGroups { get; } =
        [
            [KeyCombination.CtrlAltDel, KeyCombination.CtrlShiftEsc, KeyCombination.WindowsL],
            [KeyCombination.Windows, KeyCombination.AltTab, KeyCombination.AltF4, KeyCombination.CtrlEsc],
            [KeyCombination.PrintScreen],
        ];

        public static string Label(KeyCombination keys) => keys switch
        {
            KeyCombination.CtrlAltDel => "Ctrl+Alt+Del",
            KeyCombination.CtrlShiftEsc => "Ctrl+Shift+Esc (Task Manager)",
            KeyCombination.WindowsL => "Windows+L (Lock)",
            KeyCombination.Windows => "Windows",
            KeyCombination.AltTab => "Alt+Tab",
            KeyCombination.AltF4 => "Alt+F4",
            KeyCombination.CtrlEsc => "Ctrl+Esc",
            KeyCombination.PrintScreen => "Print Screen",
            _ => keys.ToString(),
        };

        // Presses the keys in order, then releases them in reverse, as fingers would
        public static void Press<T>(IReadOnlyList<T> keys, Action<T, bool> send)
        {
            foreach (var key in keys)
                send(key, true);
            for (var i = keys.Count - 1; i >= 0; i--)
                send(keys[i], false);
        }
    }
}
