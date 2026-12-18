using Avalonia.Controls;
using Avalonia.Platform;

namespace Converge.Utilities
{
    // The application icon as a window icon, loaded from the embedded assets.
    // .ico on Windows, .png elsewhere. Always through AssetLoader: WindowIcon(string)
    // treats its argument as a file path, so an avares:// URI crashes on Linux.
    public static class AppIcon
    {
        public static WindowIcon Load()
        {
            var name = OperatingSystem.IsWindows() ? "icon.ico" : "icon.png";
            using var stream = AssetLoader.Open(new Uri($"avares://Converge/Assets/{name}"));
            return new WindowIcon(stream);
        }
    }
}
