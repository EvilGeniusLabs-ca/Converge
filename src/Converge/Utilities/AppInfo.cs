using System.Reflection;

namespace Converge.Utilities
{
    // The application's version, from the assembly (set by <Version> in
    // Directory.Build.props), as major.minor.patch.
    public static class AppInfo
    {
        public static string Version { get; } =
            typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
