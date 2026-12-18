using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Converge.Data;
using Converge.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using System;

namespace Converge
{
    internal sealed class Program
    {
        public static IServiceProvider Services { get; private set; } = default!;

        [STAThread]
        public static void Main(string[] args)
        {
            // The log first, so everything after it - a failed start included - is
            // recorded. --log-level, then CONVERGE_LOG_LEVEL, then converge.config.
            AppLog.Start(DatabaseLocation.LogFolder, LogLevelFrom(args), AppConfig.Load(DatabaseLocation.ConfigPath).LogDaysKept);

            // Before anything loads OpenSSL (LinuxTls): Windows 7 Remote Desktop
            // from Linux
            try
            {
                if (LinuxTls.Prepare(DatabaseLocation.Folder) is string openSsl)
                    Log.Information("OpenSSL settings {Path} (security level 0, for old Windows servers)", openSsl);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not set OpenSSL's settings; Windows 7 Remote Desktop may not connect");
            }

            var services = new ServiceCollection();
            services.AddLogging(logging => logging.AddSerilog(dispose: false));

            // One short-lived context per operation: services create their own from
            // the factory. Nothing should hold a ConvergeDbContext for longer. The
            // file is encrypted; the factory opens it with the master password once
            // VaultStore has it.
            services.AddSingleton(new DatabaseFile(DatabaseLocation.Path));
            services.AddSingleton<IDbContextFactory<ConvergeDbContext>, ConvergeDbContextFactory>();
            services.AddSingleton<Converge.Data.Services.ConnectionService>();
            services.AddSingleton<Converge.Data.Services.SettingsService>();
            services.AddSingleton<Converge.Data.Services.Vault>();
            services.AddSingleton<Converge.Data.Services.VaultStore>();
            services.AddSingleton<Converge.Data.Services.BackupService>();
            services.AddSingleton<Converge.Data.Services.ImportService>();
            services.AddSingleton<Converge.Data.Services.RdmImportService>();

            // Open sessions: SSH is built, RDP and VNC are placeholders
            services.AddSingleton<Converge.Data.Services.KnownHostsService>();
            services.AddSingleton<Converge.Data.Services.ServerCertificatesService>();
            services.AddSingleton<Converge.Sessions.ISessionPrompts, SessionPrompts>();
            services.AddSingleton<Converge.Sessions.ISessionFactory, Converge.Sessions.SessionFactory>();
            services.AddSingleton<Converge.Sessions.SessionManager>();
            services.AddSingleton<IAboutMusic, AboutMusic>();
            services.AddSingleton<IDialogService, DialogService>();
            services.AddSingleton<ISessionWindows>(_ => new SessionWindows(() => (Avalonia.Controls.Window)MainWindow()));
            services.AddSingleton<ILogSettings>(_ => new LogSettings(DatabaseLocation.ConfigPath, MainWindow));
            services.AddSingleton<IKeyboardSettings>(_ => new KeyboardSettings(DatabaseLocation.ConfigPath));
            services.AddSingleton<IAppLifetime>(_ => new AppLifetime(MainWindow));
            services.AddSingleton<IWindowPlaces>(_ => new ConfigWindowPlaces(DatabaseLocation.ConfigPath));
            services.AddSingleton<ILinkOpener>(_ => new WindowLinkOpener(MainWindow));
            services.AddSingleton<Converge.ViewModels.MainWindowViewModel>();

            Services = services.BuildServiceProvider();

            // Exceptions on the UI thread end the app as before, but are logged first
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
                Log.Fatal(e.Exception, "Unhandled exception on the UI thread");

            try
            {
                BuildAvaloniaApp()
                    .AfterSetup(_ => Avalonia.Logging.Logger.Sink = new AvaloniaLogSink())
                    .StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Converge stopped with an error");
                throw;
            }
            finally
            {
                AppLog.Stop();
            }
        }

        private static Avalonia.Controls.TopLevel MainWindow() =>
            (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow
            ?? throw new InvalidOperationException("The main window is not open.");

        private static LogDetail LogLevelFrom(string[] args)
        {
            var flag = Array.IndexOf(args, "--log-level");
            if (flag >= 0 && flag + 1 < args.Length && AppConfig.ParseLevel(args[flag + 1]) is LogDetail fromArgs)
                return fromArgs;
            if (AppConfig.ParseLevel(Environment.GetEnvironmentVariable("CONVERGE_LOG_LEVEL")) is LogDetail fromEnvironment)
                return fromEnvironment;
            return AppConfig.Load(DatabaseLocation.ConfigPath).LogLevel;
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
    }
}