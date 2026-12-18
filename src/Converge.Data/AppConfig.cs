using System.Text.Json;
using System.Text.Json.Serialization;

namespace Converge.Data
{
    // How much goes in the log (workplan: Logging, Richard 2026-10-01). Info is
    // always on; the other two are asked for when something needs chasing.
    public enum LogDetail
    {
        // Starts and exits, unlock, each session opened and closed by name, failures, crashes
        Info,
        // Info plus what each session works out with the server: host and port,
        // protocol details, desktop sizes, reconnects
        Detailed,
        // Everything, including traffic: frames, keys, pointer, protocol messages
        Debug,
        // Nothing at all, crashes included: so the log keeps no record of what was
        // done (Richard, 2026-10-08). Converge still ships at Info.
        Off
    }

    // What the Mac's Command key is on a remote desktop that is not a Mac
    // (Decisions.md: System keys on macOS and Linux). The user's choice, honoured
    // whichever way the key arrives (2026-12-18).
    public enum CommandKey
    {
        // The key in Command's place on a PC keyboard
        WindowsKey,
        // As Microsoft's Mac client does: Cmd+C copies, Cmd+V pastes
        Control
    }

    // converge.config: settings needed before the database is unlocked, so they
    // cannot live in it, and settings with no screen yet. Plain JSON next to the
    // database.
    public sealed class AppConfig
    {
        public const string FileName = "converge.config";

        public LogDetail LogLevel { get; set; } = LogDetail.Info;

        // Days of log files kept, Converge's and IronRDP's alike; older ones are
        // deleted (2026-10-08)
        public int LogDaysKept { get; set; } = 14;

        // Where the main window was when Converge closed (appearance.md:
        // Persistence). Here, not in the database: the window opens before the
        // database is unlocked.
        public WindowPlace? MainWindow { get; set; }

        // macOS only: what Command sends to a remote desktop that is not a Mac
        public CommandKey MacCommandKey { get; set; } = CommandKey.WindowsKey;

        // macOS and Linux: say once a run when system keys cannot be taken for a
        // remote desktop. Off once the user ticks "Don't show this again"; back on
        // in Settings (2026-12-18).
        public bool ShowSystemKeysNotice { get; set; } = true;


        // A missing or unreadable file gives the defaults: a broken config must not
        // stop Converge starting.
        public static AppConfig Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    return JsonSerializer.Deserialize(File.ReadAllText(path), AppConfigJson.Default.AppConfig) ?? new AppConfig();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
            }
            return new AppConfig();
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, AppConfigJson.Default.AppConfig));
        }

        // "info", "detailed", "debug", any case, from --log-level or CONVERGE_LOG_LEVEL
        public static LogDetail? ParseLevel(string? text) =>
            Enum.TryParse<LogDetail>(text?.Trim(), ignoreCase: true, out var level) && Enum.IsDefined(level) ? level : null;
    }

    // A window's place: position in screen pixels, size in the window's own units,
    // and whether it was maximised (then the size is the one it returns to)
    public sealed record WindowPlace(int X, int Y, int Width, int Height, bool Maximized = false);

    // Source-generated, so reading and writing the file survives trimming
    [JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(AppConfig))]
    internal sealed partial class AppConfigJson : JsonSerializerContext
    {
    }
}
