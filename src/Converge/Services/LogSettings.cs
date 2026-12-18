using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Converge.Data;
using Serilog;

namespace Converge.Services
{
    public sealed class LogSettings : ILogSettings
    {
        private readonly string _configPath;
        private readonly Func<TopLevel> _owner;

        // The window is looked up when the folder is opened, as WindowLinkOpener does
        public LogSettings(string configPath, Func<TopLevel> owner)
        {
            _configPath = configPath;
            _owner = owner;
        }

        public LogDetail Level => AppLog.Detail;

        public void SetLevel(LogDetail level)
        {
            if (level == AppLog.Detail)
                return;
            AppLog.SetDetail(level);
            Log.Information("Log level changed to {Detail}", level.ToString());

            var config = AppConfig.Load(_configPath);
            config.LogLevel = level;
            try
            {
                config.Save(_configPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Could not save {Path}; the log level applies until Converge closes", _configPath);
            }
        }

        public bool IronRdpLogRunning => AppLog.IronRdpLogRunning;

        public int DaysKept => AppLog.DaysKept;

        public bool SetDaysKept(int days)
        {
            var restartNeeded = AppLog.SetDaysKept(days);
            var config = AppConfig.Load(_configPath);
            config.LogDaysKept = AppLog.DaysKept;
            try
            {
                config.Save(_configPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Could not save {Path}; the days kept apply until Converge closes", _configPath);
            }
            return restartNeeded;
        }

        public int DeleteLogs() => AppLog.DeleteLogs();

        // No file manager, or the platform refuses: nothing happens rather than an error
        public async Task OpenFolderAsync()
        {
            try
            {
                Directory.CreateDirectory(AppLog.Folder);
                await _owner().Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(AppLog.Folder));
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Could not open the log folder");
            }
        }
    }
}
