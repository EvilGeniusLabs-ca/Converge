using Converge.Sessions;
using MarcusW.VncClient;

namespace Converge.Tests;

// The Send Keys menu's combinations and how RDP and VNC spell them.
public sealed class KeyCombinationTests
{
    [Fact]
    public void Keys_are_pressed_in_order_and_released_in_reverse()
    {
        var sent = new List<string>();

        KeyCombinations.Press(["Ctrl", "Alt", "Del"], (key, pressed) => sent.Add((pressed ? "+" : "-") + key));

        Assert.Equal(["+Ctrl", "+Alt", "+Del", "-Del", "-Alt", "-Ctrl"], sent);
    }

    [Fact]
    public void The_menu_lists_every_combination_once_and_each_has_keys_in_both_protocols()
    {
        var listed = KeyCombinations.MenuGroups.SelectMany(g => g).ToList();

        Assert.Equal(Enum.GetValues<KeyCombination>().Order(), listed.Order());
        Assert.Equal(listed.Count, listed.Distinct().Count());
        foreach (var keys in listed)
        {
            Assert.NotEmpty(RdpSession.KeysFor(keys));
            Assert.NotEmpty(VncSession.KeysFor(keys));
            Assert.False(string.IsNullOrWhiteSpace(KeyCombinations.Label(keys)));
        }
    }

    [Fact]
    public void Rdp_sends_ctrl_alt_and_the_extended_delete()
    {
        Assert.Equal([(0x1D, false), (0x38, false), (0x53, true)], RdpSession.KeysFor(KeyCombination.CtrlAltDel));
        Assert.Equal([(0x5B, true), (0x26, false)], RdpSession.KeysFor(KeyCombination.WindowsL));
    }

    [Fact]
    public void Vnc_sends_the_windows_key_as_super()
    {
        Assert.Equal([KeySymbol.Control_L, KeySymbol.Alt_L, KeySymbol.Delete], VncSession.KeysFor(KeyCombination.CtrlAltDel));
        Assert.Equal([KeySymbol.Super_L, KeySymbol.l], VncSession.KeysFor(KeyCombination.WindowsL));
    }
}
