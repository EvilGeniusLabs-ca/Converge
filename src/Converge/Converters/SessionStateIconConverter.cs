using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Converge.Sessions;

namespace Converge.Converters
{
    // The Tabler icon for a session's state, on its tab and its popped-out window.
    // Each state has its own shape, so the state reads without its colour (interface
    // rules: colour is reinforcement, never the message). Characters are from
    // tabler-icons.codepoints.json.
    public sealed class SessionStateIconConverter : IValueConverter
    {
        public const string Connected = "\uF00A";     // plug-connected
        public const string Connecting = "\uF226";    // loader-2
        public const string Disconnected = "\uF180";  // plug-off
        public const string Failed = "\uEA06";        // alert-triangle

        public static string For(SessionState state) => state switch
        {
            SessionState.Connected => Connected,
            SessionState.New or SessionState.Connecting => Connecting,
            SessionState.Failed => Failed,
            _ => Disconnected
        };

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is SessionState state ? For(state) : Disconnected;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
