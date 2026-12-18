using Avalonia.Input;
using Converge.Views;

namespace Converge.Tests;

// Which keys the macOS event tap takes and what the session is handed
// (SystemKeys.MacOS.cs). Key codes are Carbon's kVK_ values; flags are what macOS
// puts on each event.
public sealed class MacOSKeysTests
{
    private const int Tab = 0x30, Space = 0x31, Q = 0x0C, A = 0x00, Digit4 = 0x15, LeftArrow = 0x7B, F4 = 0x76;
    private const int LeftShift = 0x38, LeftOption = 0x3A, LeftControl = 0x3B, CapsLock = 0x39;
    private const int LeftCommand = MacOSKeys.LeftCommand;

    // Device bits and the matching generic flag, as macOS sets them while a key is down
    private const ulong CommandDown = 0x100008, ShiftDown = 0x20002, OptionDown = 0x80020, ControlDown = MacOSKeys.ControlFlag | 0x1;

    private readonly MacOSKeys _keys = new();
    private readonly List<string> _sent = [];

    private void Handler(PhysicalKey key, bool pressed) => _sent.Add((pressed ? "+" : "-") + key);

    private bool Down(int key, ulong flags = 0, bool active = true) =>
        _keys.Take(MacOSKeyEvent.Down, key, flags, active ? Handler : null);

    private bool Up(int key, ulong flags = 0, bool active = true) =>
        _keys.Take(MacOSKeyEvent.Up, key, flags, active ? Handler : null);

    private bool Flags(int key, ulong flags, bool active = true) =>
        _keys.Take(MacOSKeyEvent.FlagsChanged, key, flags, active ? Handler : null);

    [Fact]
    public void Cmd_tab_goes_to_the_session_whole_and_macOS_sees_none_of_it()
    {
        Assert.True(Flags(LeftCommand, CommandDown));
        Assert.True(Down(Tab, CommandDown));
        Assert.True(Up(Tab, CommandDown));
        Assert.True(Flags(LeftCommand, 0));

        Assert.Equal(["+MetaLeft", "+Tab", "-Tab", "-MetaLeft"], _sent);
        Assert.False(_keys.Holding);
    }

    [Fact]
    public void Cmd_shift_4_takes_shift_and_the_digit_too()
    {
        Flags(LeftCommand, CommandDown);
        Assert.True(Flags(LeftShift, CommandDown | ShiftDown));
        Assert.True(Down(Digit4, CommandDown | ShiftDown));
        Assert.True(Up(Digit4, CommandDown | ShiftDown));
        Assert.True(Flags(LeftShift, CommandDown));
        Flags(LeftCommand, 0);

        Assert.Equal(["+MetaLeft", "+ShiftLeft", "+Digit4", "-Digit4", "-ShiftLeft", "-MetaLeft"], _sent);
    }

    [Fact]
    public void Option_and_ordinary_keys_on_their_own_are_left_alone()
    {
        Assert.False(Flags(LeftOption, OptionDown));
        Assert.False(Down(A, OptionDown));
        Assert.False(Up(A, OptionDown));
        Assert.False(Flags(LeftOption, 0));
        Assert.False(Down(Tab));

        Assert.Empty(_sent);
    }

    [Fact]
    public void Nothing_is_taken_while_no_session_has_the_keyboard()
    {
        Assert.False(Flags(LeftCommand, CommandDown, active: false));
        Assert.False(Down(Tab, CommandDown, active: false));
        Assert.False(Flags(LeftCommand, 0, active: false));

        Assert.Empty(_sent);
    }

    [Fact]
    public void A_cmd_held_from_before_is_released_to_macOS()
    {
        // Cmd+Tab into Converge: Cmd went down while another program was in front
        Assert.False(Flags(LeftCommand, 0));
        Assert.Empty(_sent);
    }

    [Fact]
    public void A_key_pressed_before_cmd_is_released_the_normal_way()
    {
        Assert.False(Flags(LeftShift, ShiftDown));
        Flags(LeftCommand, CommandDown | ShiftDown);
        Assert.False(Flags(LeftShift, CommandDown));
        Flags(LeftCommand, 0);

        Assert.Equal(["+MetaLeft", "-MetaLeft"], _sent);
    }

    [Fact]
    public void A_held_key_repeats_to_the_session()
    {
        Flags(LeftCommand, CommandDown);
        Down(Tab, CommandDown);
        Assert.True(Down(Tab, CommandDown));

        Assert.Equal(["+MetaLeft", "+Tab", "+Tab"], _sent);
    }

    [Fact]
    public void Once_cmd_is_taken_its_combination_stays_taken_after_the_session_loses_the_keyboard()
    {
        Flags(LeftCommand, CommandDown);

        // macOS would read Cmd+Q from the flags and quit, without ever seeing Cmd go down
        Assert.True(Down(Q, CommandDown, active: false));
        Assert.True(Up(Q, CommandDown, active: false));
        Assert.True(Flags(LeftCommand, 0, active: false));

        Assert.Equal(["+MetaLeft"], _sent);
        Assert.False(_keys.Holding);
    }

    [Fact]
    public void Control_with_arrows_space_and_function_keys_goes_to_the_session()
    {
        Assert.False(Flags(LeftControl, ControlDown));
        Assert.True(Down(LeftArrow, ControlDown));
        Assert.True(Up(LeftArrow, ControlDown));
        Assert.True(Down(Space, ControlDown));
        Assert.True(Up(Space, ControlDown));
        Assert.True(Down(F4, ControlDown));
        Assert.True(Up(F4, ControlDown));
        Assert.False(Down(A, ControlDown));

        Assert.Equal(["+ArrowLeft", "-ArrowLeft", "+Space", "-Space", "+F4", "-F4"], _sent);
    }

    [Fact]
    public void Arrows_and_space_without_control_are_left_alone()
    {
        Assert.False(Down(LeftArrow));
        Assert.False(Down(Space));
    }

    [Fact]
    public void Caps_lock_is_never_taken()
    {
        Flags(LeftCommand, CommandDown);
        Assert.False(Flags(CapsLock, CommandDown | 0x10000));
    }

    [Fact]
    public void Mac_keys_land_where_avalonia_puts_them()
    {
        Assert.Equal(PhysicalKey.MetaLeft, MacOSKeys.Key(LeftCommand));
        Assert.Equal(PhysicalKey.MetaRight, MacOSKeys.Key(MacOSKeys.RightCommand));
        Assert.Equal(PhysicalKey.Q, MacOSKeys.Key(Q));
        Assert.Equal(PhysicalKey.Digit5, MacOSKeys.Key(0x17));
        Assert.Equal(PhysicalKey.Backquote, MacOSKeys.Key(0x32));
        Assert.Equal(PhysicalKey.IntlBackslash, MacOSKeys.Key(0x0A));
        Assert.Equal(PhysicalKey.Backspace, MacOSKeys.Key(0x33));
        Assert.Equal(PhysicalKey.Delete, MacOSKeys.Key(0x75));
        Assert.Equal(PhysicalKey.F3, MacOSKeys.Key(0x63));
        Assert.Equal(PhysicalKey.NumPad8, MacOSKeys.Key(0x5B));
    }
}
