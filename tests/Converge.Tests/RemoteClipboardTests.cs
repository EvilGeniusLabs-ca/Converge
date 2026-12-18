using Converge.Sessions;
using MarcusW.VncClient.Protocol.Implementation.MessageTypes.Outgoing;

namespace Converge.Tests;

// The clipboard text as it goes to and comes from a VNC or RDP server.
public sealed class RemoteClipboardTests
{
    [Fact]
    public void Vnc_classic_clipboard_is_latin1_with_lf_line_ends()
    {
        var bytes = ClientCutTextMessage.Encode("café\r\nnaïve");

        Assert.Equal("café\nnaïve", System.Text.Encoding.Latin1.GetString(bytes));
    }

    [Fact]
    public void Vnc_classic_clipboard_turns_characters_outside_latin1_into_question_marks()
    {
        var bytes = ClientCutTextMessage.Encode("a→b €");

        Assert.Equal("a?b ?", System.Text.Encoding.Latin1.GetString(bytes));
    }

    [Fact]
    public void Rdp_text_is_utf16_with_crlf_and_a_closing_null()
    {
        var bytes = RdpClipboardText.Encode("café\n→");

        Assert.Equal("café\r\n→\0", System.Text.Encoding.Unicode.GetString(bytes));
    }

    [Fact]
    public void Rdp_text_reads_up_to_the_null_with_the_platform_line_ends()
    {
        var bytes = System.Text.Encoding.Unicode.GetBytes("a\r\nb\0garbage");

        Assert.Equal("a" + Environment.NewLine + "b", RdpClipboardText.Decode(bytes));
    }

    [Fact]
    public void Rdp_text_round_trips()
    {
        var text = "line one" + Environment.NewLine + "line two → done";

        Assert.Equal(text, RdpClipboardText.Decode(RdpClipboardText.Encode(text)));
    }
}
