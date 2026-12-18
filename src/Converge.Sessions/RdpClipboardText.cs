using System.Text;

namespace Converge.Sessions
{
    // Text on RDP's clipboard channel: Windows' CF_UNICODETEXT, UTF-16 with CRLF line
    // ends and a closing null character.
    public static class RdpClipboardText
    {
        public const uint UnicodeText = 13;

        public static byte[] Encode(string text)
        {
            var crlf = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            return Encoding.Unicode.GetBytes(crlf + "\0");
        }

        // Up to the first null character; the line ends become the platform's
        public static string Decode(byte[] data)
        {
            var text = Encoding.Unicode.GetString(data, 0, data.Length - data.Length % 2);
            var end = text.IndexOf('\0');
            if (end >= 0)
                text = text[..end];
            return text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
    }
}
