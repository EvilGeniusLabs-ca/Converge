using Converge.Data;
using Converge.Sessions;
using Microsoft.Extensions.Logging;

namespace Converge.Tests;

public sealed class AppConfigTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "converge-tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_folder, AppConfig.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_missing_config_gives_the_info_level()
    {
        Assert.Equal(LogDetail.Info, AppConfig.Load(ConfigPath).LogLevel);
    }

    [Fact]
    public void The_log_level_is_saved_and_read_back()
    {
        new AppConfig { LogLevel = LogDetail.Detailed }.Save(ConfigPath);

        Assert.Equal(LogDetail.Detailed, AppConfig.Load(ConfigPath).LogLevel);
        Assert.Contains("\"Detailed\"", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void Days_kept_are_read_from_a_hand_edited_config()
    {
        Directory.CreateDirectory(_folder);
        // As a user would add it to a config that had only the log level
        File.WriteAllText(ConfigPath, """{ "LogLevel": "Detailed", "LogDaysKept": 30 }""");

        var config = AppConfig.Load(ConfigPath);

        Assert.Equal(30, config.LogDaysKept);
        Assert.Equal(14, new AppConfig().LogDaysKept);
    }

    [Fact]
    public void Off_is_read_and_written_as_a_log_level()
    {
        new AppConfig { LogLevel = LogDetail.Off }.Save(ConfigPath);

        Assert.Equal(LogDetail.Off, AppConfig.Load(ConfigPath).LogLevel);
        Assert.Equal(LogDetail.Off, AppConfig.ParseLevel("off"));
    }

    [Fact]
    public void A_broken_config_gives_the_defaults_rather_than_stopping_Converge()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(ConfigPath, "{ not json");

        Assert.Equal(LogDetail.Info, AppConfig.Load(ConfigPath).LogLevel);
    }

    [Theory]
    [InlineData("info", LogDetail.Info)]
    [InlineData("Detailed", LogDetail.Detailed)]
    [InlineData(" DEBUG ", LogDetail.Debug)]
    [InlineData("verbose", null)]
    [InlineData("7", null)]
    [InlineData(null, null)]
    public void Log_levels_are_read_from_text(string? text, LogDetail? expected)
    {
        Assert.Equal(expected, AppConfig.ParseLevel(text));
    }
}

public sealed class SessionLoggingTests
{
    private static Connection Connection() =>
        new() { Id = 1, Name = "Web server", Host = "web.example", Port = 22, Protocol = "SSH", Username = "admin" };

    [Fact]
    public async Task At_info_a_session_is_named_and_where_it_goes_is_not_said()
    {
        var log = new RecordingLogger();
        var session = new PlaceholderSession(Connection(), TimeSpan.Zero, log);

        await session.ConnectAsync(TestContext.Current.CancellationToken);
        await session.DisconnectAsync();

        var info = log.Lines.Where(l => l.Level >= LogLevel.Information).Select(l => l.Message).ToList();
        Assert.Contains("Connecting to Web server", info);
        Assert.Contains("Connected to Web server", info);
        Assert.Contains("Disconnected from Web server", info);
        Assert.DoesNotContain(info, m => m.Contains("web.example") || m.Contains("admin"));
    }

    [Fact]
    public async Task Where_a_session_goes_is_logged_below_info()
    {
        var log = new RecordingLogger();

        await new PlaceholderSession(Connection(), TimeSpan.Zero, log).ConnectAsync(TestContext.Current.CancellationToken);

        Assert.Contains(log.Lines, l => l.Level == LogLevel.Debug && l.Message.Contains("admin@web.example:22"));
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }
}

public sealed class IronRdpLogTests
{
    [Theory]
    [InlineData(null, "debug,ironrdp_session::fast_path=info,ironrdp::connector::config::ffi=off")]
    [InlineData("", "debug,ironrdp_session::fast_path=info,ironrdp::connector::config::ffi=off")]
    [InlineData("trace", "trace,ironrdp::connector::config::ffi=off")]
    public void The_config_line_carrying_the_password_is_always_switched_off(string? fromUser, string expected)
    {
        Assert.Equal(expected, Converge.Services.AppLog.IronRdpFilter(fromUser));
    }
}

public sealed class LinuxTlsTests
{
    [Fact]
    public void Old_windows_servers_are_allowed_by_the_settings_and_nothing_changes_off_linux()
    {
        Assert.Contains("@SECLEVEL=0", Converge.Services.LinuxTls.Settings);
        if (!OperatingSystem.IsLinux())
            Assert.Null(Converge.Services.LinuxTls.Prepare(Path.GetTempPath()));
    }
}
