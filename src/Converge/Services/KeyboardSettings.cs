using System;
using System.IO;
using Converge.Data;
using Converge.Views;
using Serilog;

namespace Converge.Services
{
    public sealed class KeyboardSettings : IKeyboardSettings
    {
        private readonly string _configPath;

        public const string MacMessage =
            "Converge cannot send keys such as Cmd+Tab and Cmd+Space to the remote desktop: it does not have Accessibility permission.\n\n" +
            "To allow it, open System Settings > Privacy & Security > Accessibility and switch Converge on. Until then those keys act on this Mac; Send Keys on the session menu still sends them.";

        public const string LinuxMessage =
            "Converge cannot send keys such as Super and Alt+Tab to the remote desktop: another program is holding the keyboard.\n\n" +
            "Until it lets go, those keys act on this computer; Send Keys on the session menu still sends them. Converge keeps trying.";

        // Made once at start (the main window's view model takes it), so the saved
        // choices are in force before the first session opens
        public KeyboardSettings(string configPath)
        {
            _configPath = configPath;
            var config = AppConfig.Load(configPath);
            CommandKeyMap.Command = config.MacCommandKey;
            ShowSystemKeysNotice = config.ShowSystemKeysNotice;
            SystemKeys.AskForPermission = ShowSystemKeysNotice;
            SystemKeys.AccessibilityRefused += () => SystemKeysUnavailable?.Invoke(MacMessage);
            SystemKeys.LinuxGrabRefusedChanged += () => SystemKeysUnavailable?.Invoke(LinuxMessage);
        }

        public event Action<string>? SystemKeysUnavailable;

        public CommandKey CommandKey => CommandKeyMap.Command;

        public void SetCommandKey(CommandKey key)
        {
            CommandKeyMap.Command = key;
            Save(config => config.MacCommandKey = key);
        }

        public bool ShowSystemKeysNotice { get; private set; }

        public void SetShowSystemKeysNotice(bool show)
        {
            ShowSystemKeysNotice = show;
            SystemKeys.AskForPermission = show;
            Save(config => config.ShowSystemKeysNotice = show);
        }

        private void Save(Action<AppConfig> change)
        {
            var config = AppConfig.Load(_configPath);
            change(config);
            try
            {
                config.Save(_configPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Could not save {Path}; the keyboard setting applies until Converge closes", _configPath);
            }
        }
    }
}
