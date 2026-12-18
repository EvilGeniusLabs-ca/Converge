using Avalonia.Input;
using Converge.Data;
using Converge.Views;

namespace Converge.Tests;

public class CommandKeyMapTests
{
    [Theory]
    [InlineData(PhysicalKey.MetaLeft, PhysicalKey.ControlLeft)]
    [InlineData(PhysicalKey.MetaRight, PhysicalKey.ControlRight)]
    [InlineData(PhysicalKey.C, PhysicalKey.C)]
    public void On_a_mac_set_to_ctrl_cmd_reaches_a_windows_desktop_as_ctrl(PhysicalKey key, PhysicalKey sent) =>
        Assert.Equal(sent, CommandKeyMap.ForRemote(key, onMac: true, "RDP", CommandKey.Control));

    [Fact]
    public void Set_to_the_windows_key_cmd_is_left_as_it_is() =>
        Assert.Equal(PhysicalKey.MetaLeft, CommandKeyMap.ForRemote(PhysicalKey.MetaLeft, onMac: true, "VNC", CommandKey.WindowsKey));

    [Fact]
    public void A_remote_mac_always_gets_cmd_as_cmd() =>
        Assert.Equal(PhysicalKey.MetaLeft, CommandKeyMap.ForRemote(PhysicalKey.MetaLeft, onMac: true, "Mac", CommandKey.Control));

    [Fact]
    public void Off_a_mac_the_windows_key_is_never_changed() =>
        Assert.Equal(PhysicalKey.MetaLeft, CommandKeyMap.ForRemote(PhysicalKey.MetaLeft, onMac: false, "RDP", CommandKey.Control));
}
