using System.Globalization;
using Converge.Converters;
using Converge.Data;
using Converge.Sessions;

namespace Converge.Tests;

public sealed class ProtocolIconConverterTests
{
    private readonly ProtocolIconConverter _converter = new();

    private object Convert(object? value) => _converter.Convert(value, typeof(string), null, CultureInfo.InvariantCulture);

    [Fact]
    public void Each_protocol_has_its_own_icon_and_a_folder_gets_the_folder()
    {
        string[] icons =
        [
            ProtocolIconConverter.Folder, ProtocolIconConverter.Ssh, ProtocolIconConverter.Rdp,
            ProtocolIconConverter.Vnc, ProtocolIconConverter.Mac, ProtocolIconConverter.Other
        ];
        Assert.Equal(icons.Length, icons.Distinct().Count());

        Assert.Equal(ProtocolIconConverter.Folder, Convert(null));
        Assert.Equal(ProtocolIconConverter.Ssh, Convert(new Connection { Protocol = "SSH" }));
        Assert.Equal(ProtocolIconConverter.Rdp, Convert("RDP"));
        Assert.Equal(ProtocolIconConverter.Vnc, Convert("VNC"));
        Assert.Equal(ProtocolIconConverter.Mac, Convert(new Connection { Protocol = "Mac" }));
        Assert.Equal(ProtocolIconConverter.Other, Convert("Telnet"));
    }
}

public sealed class SessionStateIconConverterTests
{
    [Fact]
    public void Connected_connecting_failed_and_disconnected_each_have_their_own_shape()
    {
        string[] icons =
        [
            SessionStateIconConverter.For(SessionState.Connected),
            SessionStateIconConverter.For(SessionState.Connecting),
            SessionStateIconConverter.For(SessionState.Failed),
            SessionStateIconConverter.For(SessionState.Disconnected)
        ];
        Assert.Equal(icons.Length, icons.Distinct().Count());
        // Not yet asked to connect looks like connecting: the connect follows at once
        Assert.Equal(SessionStateIconConverter.Connecting, SessionStateIconConverter.For(SessionState.New));
    }
}
