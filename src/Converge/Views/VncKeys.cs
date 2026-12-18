using System.Collections.Generic;
using Avalonia.Input;
using MarcusW.VncClient;

namespace Converge.Views
{
    // Keys to the X11 key symbols VNC sends. VNC sends what a key means, not where
    // it is: keys that type a character send that character (from the local
    // keyboard layout), the rest - modifiers, navigation, function keys, the keypad
    // - are looked up by physical key. The table follows MarcusW.VncClient's
    // KeyMapping (MIT), moved to physical keys.
    public static class VncKeys
    {
        private static readonly Dictionary<PhysicalKey, KeySymbol> Map = new()
        {
            [PhysicalKey.Escape] = KeySymbol.Escape,
            [PhysicalKey.Backspace] = KeySymbol.BackSpace,
            [PhysicalKey.Tab] = KeySymbol.Tab,
            [PhysicalKey.Enter] = KeySymbol.Return,
            [PhysicalKey.NumPadEnter] = KeySymbol.KP_Enter,
            [PhysicalKey.Space] = KeySymbol.space,
            [PhysicalKey.CapsLock] = KeySymbol.Caps_Lock,
            [PhysicalKey.NumLock] = KeySymbol.Num_Lock,
            [PhysicalKey.ScrollLock] = KeySymbol.Scroll_Lock,
            [PhysicalKey.Pause] = KeySymbol.Pause,
            [PhysicalKey.PrintScreen] = KeySymbol.Print,
            [PhysicalKey.Insert] = KeySymbol.Insert,
            [PhysicalKey.Delete] = KeySymbol.Delete,
            [PhysicalKey.Home] = KeySymbol.Home,
            [PhysicalKey.End] = KeySymbol.End,
            [PhysicalKey.PageUp] = KeySymbol.Prior,
            [PhysicalKey.PageDown] = KeySymbol.Page_Down,
            [PhysicalKey.ArrowLeft] = KeySymbol.Left,
            [PhysicalKey.ArrowUp] = KeySymbol.Up,
            [PhysicalKey.ArrowRight] = KeySymbol.Right,
            [PhysicalKey.ArrowDown] = KeySymbol.Down,
            [PhysicalKey.ShiftLeft] = KeySymbol.Shift_L,
            [PhysicalKey.ShiftRight] = KeySymbol.Shift_R,
            [PhysicalKey.ControlLeft] = KeySymbol.Control_L,
            [PhysicalKey.ControlRight] = KeySymbol.Control_R,
            [PhysicalKey.AltLeft] = KeySymbol.Alt_L,
            [PhysicalKey.AltRight] = KeySymbol.Alt_R,
            [PhysicalKey.MetaLeft] = KeySymbol.Super_L,
            [PhysicalKey.MetaRight] = KeySymbol.Super_R,
            [PhysicalKey.ContextMenu] = KeySymbol.Menu,
            [PhysicalKey.F1] = KeySymbol.F1,
            [PhysicalKey.F2] = KeySymbol.F2,
            [PhysicalKey.F3] = KeySymbol.F3,
            [PhysicalKey.F4] = KeySymbol.F4,
            [PhysicalKey.F5] = KeySymbol.F5,
            [PhysicalKey.F6] = KeySymbol.F6,
            [PhysicalKey.F7] = KeySymbol.F7,
            [PhysicalKey.F8] = KeySymbol.F8,
            [PhysicalKey.F9] = KeySymbol.F9,
            [PhysicalKey.F10] = KeySymbol.F10,
            [PhysicalKey.F11] = KeySymbol.F11,
            [PhysicalKey.F12] = KeySymbol.F12,
            [PhysicalKey.NumPad0] = KeySymbol.KP_0,
            [PhysicalKey.NumPad1] = KeySymbol.KP_1,
            [PhysicalKey.NumPad2] = KeySymbol.KP_2,
            [PhysicalKey.NumPad3] = KeySymbol.KP_3,
            [PhysicalKey.NumPad4] = KeySymbol.KP_4,
            [PhysicalKey.NumPad5] = KeySymbol.KP_5,
            [PhysicalKey.NumPad6] = KeySymbol.KP_6,
            [PhysicalKey.NumPad7] = KeySymbol.KP_7,
            [PhysicalKey.NumPad8] = KeySymbol.KP_8,
            [PhysicalKey.NumPad9] = KeySymbol.KP_9,
            [PhysicalKey.NumPadMultiply] = KeySymbol.KP_Multiply,
            [PhysicalKey.NumPadAdd] = KeySymbol.KP_Add,
            [PhysicalKey.NumPadSubtract] = KeySymbol.KP_Subtract,
            [PhysicalKey.NumPadDecimal] = KeySymbol.KP_Decimal,
            [PhysicalKey.NumPadDivide] = KeySymbol.KP_Divide,
        };

        // Letters and digits by position, for when the key's character is not known
        // (with Ctrl held, Windows reports Ctrl+C as a control character, not "c")
        private static KeySymbol ByPosition(PhysicalKey key) => key switch
        {
            >= PhysicalKey.A and <= PhysicalKey.Z => KeySymbol.a + (key - PhysicalKey.A),
            >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => KeySymbol.XK_0 + (key - PhysicalKey.Digit0),
            _ => KeySymbol.Null
        };

        // The symbol for a key press; Null when there is nothing to send
        public static KeySymbol Get(PhysicalKey key, string? text)
        {
            if (Map.TryGetValue(key, out var symbol))
                return symbol;
            if (text is { Length: 1 } && text[0] >= ' ' && text[0] != '\x7F')
                return FromChar(text[0]);
            return ByPosition(key);
        }

        // Latin-1 characters are their own symbols; others are Unicode symbols
        private static KeySymbol FromChar(char c) => c <= '\xFF' ? (KeySymbol)c : (KeySymbol)(0x1000000 | c);
    }
}
