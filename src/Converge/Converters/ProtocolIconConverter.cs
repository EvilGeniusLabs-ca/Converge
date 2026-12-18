using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Converge.Data;

namespace Converge.Converters
{
    // The Tabler icon (Assets/Fonts/Tabler, drawn with the TablerIcons font in
    // App.axaml) for a tree item or a protocol name. Takes a Connection, a protocol
    // name, or null for a folder. Characters are from tabler-icons.codepoints.json.
    public sealed class ProtocolIconConverter : IValueConverter
    {
        public const string Folder = "\uEAAD";        // folder
        public const string Ssh = "\uEBEF";           // terminal-2
        public const string Rdp = "\uEA89";           // device-desktop
        public const string Vnc = "\uED18";           // screen-share
        public const string Mac = "\uEA78";           // command
        public const string Other = "\uEBD9";         // plug

        public static string For(string? protocol) => protocol switch
        {
            null => Folder,
            "SSH" => Ssh,
            "RDP" => Rdp,
            "VNC" => Vnc,
            "Mac" => Mac,
            _ => Other
        };

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
        {
            Connection connection => For(connection.Protocol),
            string protocol => For(protocol),
            _ => Folder
        };

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
