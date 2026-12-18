using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Converge.Data;
using Converge.Utilities;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Converge.Services
{
    // The log file (workplan: Logging, Richard 2026-10-01). Always on at Info, so a
    // failed start always leaves something to read; Detailed and Debug are asked for.
    // Set up first thing in Main, before the services, and changed while running
    // through LogSettings. Modelled on Thermalith's DiagnosticLog, which logs only on
    // request because its serial traffic filled the log - here the noisy part is the
    // Debug level, and only that is on request.
    //
    // Never log a secret: no master password, saved password, passphrase, or anything
    // the vault decrypted. At Info a session is named, nothing more; host, port, and
    // user appear from Detailed up.
    public static class AppLog
    {
        // A file a day, the days kept set in converge.config (two weeks unless set),
        // and no file past 10 MB, so even Debug left on cannot fill the disk.
        // IronRDP's log is rolled the same way (StartIronRdpLog).
        private const long MaxFileBytes = 10 * 1024 * 1024;

        // 0 keeps them forever (Settings, 2026-10-08)
        public static int DaysKept { get; private set; } = 14;
        private const string Template = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

        private static readonly LoggingLevelSwitch Level = new(LogEventLevel.Information);

        // The VNC protocol code (copied from MarcusW.VncClient) names the host at
        // Information and logs every message it sends and receives at Debug, so it is
        // held one level back: only warnings at Info, its Information at Detailed,
        // everything at Debug
        private static readonly LoggingLevelSwitch VncLibrary = new(LogEventLevel.Warning);

        public static LogDetail Detail { get; private set; } = LogDetail.Info;

        public static string Folder { get; private set; } = string.Empty;

        public static void Start(string folder, LogDetail detail, int daysKept = 14)
        {
            Folder = folder;
            DaysKept = Math.Max(0, daysKept);
            _starting = true;
            SetDetail(detail);
            _starting = false;

            // Crashes go in the log before the process ends: background threads here,
            // the UI thread in Program, and tasks nobody waited for. At Off nothing
            // is written, crashes included.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception, Converge is closing");
                Log.CloseAndFlush();
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
                Log.Error(e.Exception, "Unobserved task exception");
        }

        // Whether the log file is open: not at Off, where no file is made at all
        private static bool _fileOpen;
        private static bool _starting;

        private static void OpenFile()
        {
            if (_fileOpen || string.IsNullOrEmpty(Folder))
                return;
            try
            {
                Directory.CreateDirectory(Folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Nowhere to write: Converge still runs, with no log
                return;
            }

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.ControlledBy(Level)
                .MinimumLevel.Override("MarcusW", VncLibrary)
                // Lines from the static Log (startup, crashes) carry no source of their own
                .Enrich.WithProperty(Constants.SourceContextPropertyName, "Converge")
                .WriteTo.File(Path.Combine(Folder, "converge-.log"),
                    outputTemplate: Template,
                    rollingInterval: RollingInterval.Day,
                    // By age, not by count: a busy day can roll into several files
                    retainedFileCountLimit: null,
                    retainedFileTimeLimit: DaysKept == 0 ? null : TimeSpan.FromDays(DaysKept),
                    fileSizeLimitBytes: MaxFileBytes,
                    rollOnFileSizeLimit: true,
                    // A second copy of Converge writes to the same file rather than failing
                    shared: true)
                .CreateLogger();
            _fileOpen = true;

            Log.Information(_starting ? "Converge {Version} starting, log level {Detail}" : "Converge {Version} logging again, log level {Detail}",
                AppInfo.Version, Detail.ToString());
            Log.Information("{Runtime} on {OS} ({Architecture})", RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture.ToString());
            Log.Information("Database {Path}", DatabaseLocation.Path);
        }

        // Above Fatal: nothing passes
        private const LogEventLevel Nothing = (LogEventLevel)((int)LogEventLevel.Fatal + 1);

        public static void SetDetail(LogDetail detail)
        {
            Detail = detail;
            Level.MinimumLevel = detail switch
            {
                LogDetail.Off => Nothing,
                LogDetail.Debug => LogEventLevel.Verbose,
                LogDetail.Detailed => LogEventLevel.Debug,
                _ => LogEventLevel.Information
            };
            VncLibrary.MinimumLevel = detail switch
            {
                LogDetail.Off => Nothing,
                LogDetail.Debug => LogEventLevel.Verbose,
                LogDetail.Detailed => LogEventLevel.Information,
                _ => LogEventLevel.Warning
            };
            if (detail == LogDetail.Off)
                return;
            OpenFile();
            if (detail == LogDetail.Debug)
                StartIronRdpLog();
        }

        // A new number of days to keep logs: Converge's log takes it at once (its file
        // is reopened with the new limit); IronRDP's reads it only when it starts,
        // so true means it is running with the old number until Converge restarts
        public static bool SetDaysKept(int days)
        {
            DaysKept = Math.Max(0, days);
            if (_fileOpen)
            {
                Log.CloseAndFlush();
                _fileOpen = false;
                OpenFile();
            }
            Log.Information("Logs kept for {Days}", DaysKept == 0 ? "ever" : $"{DaysKept} days");
            return _ironRdpLogging;
        }

        // IronRDP's own log, once started, runs until Converge closes (it can be
        // started only once per run): at Off it is still being written this run
        public static bool IronRdpLogRunning => _ironRdpLogging;

        // Closes the log and deletes every log file, Converge's and IronRDP's - the
        // user turning the log off and wanting no record left (2026-10-08). The number
        // that could not be deleted is returned (in use by another program).
        public static int DeleteLogs()
        {
            Log.CloseAndFlush();
            _fileOpen = false;
            var failed = 0;
            if (!string.IsNullOrEmpty(Folder) && Directory.Exists(Folder))
            {
                foreach (var pattern in new[] { "converge-*.log", "ironrdp-*.log", "ironrdp.log" })
                {
                    foreach (var file in Directory.EnumerateFiles(Folder, pattern))
                    {
                        try
                        {
                            File.Delete(file);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            failed++;
                        }
                    }
                }
            }
            if (Detail != LogDetail.Off)
                OpenFile();
            return failed;
        }

        // IronRDP (the RDP engine, in Rust) does not log through Converge: it writes
        // its own file, ironrdp.log next to Converge's, named and levelled by two
        // environment variables read when it starts logging. That can happen only
        // once per run, so it starts the first time the level is Debug and keeps
        // going until Converge closes; IRONRDP_LOG set by hand wins over "debug".
        private static bool _ironRdpLogging;

        // IronRDP logs its whole connection config at debug, password included, from
        // this target. It is always switched off, even under a hand-set IRONRDP_LOG.
        private const string IronRdpConfigTarget = "ironrdp::connector::config::ffi";

        // At debug, IronRDP logs every screen update it receives: most of the file,
        // and nothing worth reading (2026-10-08). Kept at info unless IRONRDP_LOG is
        // set by hand.
        private const string IronRdpQuiet = "ironrdp_session::fast_path=info";

        public static string IronRdpFilter(string? fromUser) =>
            (string.IsNullOrWhiteSpace(fromUser) ? $"debug,{IronRdpQuiet}" : fromUser) + $",{IronRdpConfigTarget}=off";

        private static void StartIronRdpLog()
        {
            if (_ironRdpLogging || string.IsNullOrEmpty(Folder))
                return;
            _ironRdpLogging = true;
            try
            {
                // Before the fork rolled it, IronRDP wrote one ironrdp.log forever;
                // what is left of it goes
                var single = Path.Combine(Folder, "ironrdp.log");
                if (File.Exists(single))
                    File.Delete(single);
                // The fork's binding writes ironrdp-YYYYMMDD.log, then _001 and on
                // past the size limit, and deletes days past those kept
                Environment.SetEnvironmentVariable("IRONRDP_LOG_PATH", single);
                // Forever is as many days as the binding can count: nothing is ever
                // old enough to delete
                Environment.SetEnvironmentVariable("IRONRDP_LOG_DAYS", (DaysKept == 0 ? uint.MaxValue : (uint)DaysKept).ToString(System.Globalization.CultureInfo.InvariantCulture));
                Environment.SetEnvironmentVariable("IRONRDP_LOG_MAX_BYTES", MaxFileBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Environment.SetEnvironmentVariable("IRONRDP_LOG", IronRdpFilter(Environment.GetEnvironmentVariable("IRONRDP_LOG")));
                Devolutions.IronRdp.Log.InitWithEnv();
                Log.Information("IronRDP logging to {Folder} (ironrdp-YYYYMMDD.log), {Days} days kept", Folder, DaysKept);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not start IronRDP's log");
            }
        }

        public static void Stop()
        {
            Log.Information("Converge closed");
            Log.CloseAndFlush();
        }
    }
}
