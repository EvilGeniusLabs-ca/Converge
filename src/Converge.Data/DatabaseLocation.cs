namespace Converge.Data
{
    // Where the SQLite database lives: converge.db next to the executable
    // (Decisions.md, 2026-09-30), so it is in the same place however Converge is
    // started. On macOS it is ~/Library/Application Support/Converge/converge.db
    // instead (Decisions.md: macOS exception): the exe is inside Converge.app, which
    // a normal user cannot write to and where writing breaks the signature.
    // CONVERGE_DB overrides the path on every platform - the VS Code launch
    // configuration sets it so debugging never touches a real database. The folder
    // is created when the database file is opened (DatabaseFile) or the log starts.
    public static class DatabaseLocation
    {
        public const string EnvironmentVariable = "CONVERGE_DB";

        public const string FileName = "converge.db";

        public static string Path => Resolve(
            Environment.GetEnvironmentVariable(EnvironmentVariable),
            OperatingSystem.IsMacOS(),
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        // The choice itself, given everything it depends on, so it can be tested
        // for every platform on any platform. Built from the home folder rather than
        // SpecialFolder.ApplicationData, which is ~/.config on macOS in .NET.
        public static string Resolve(string? variable, bool isMacOS, string baseDirectory, string homeFolder)
        {
            if (!string.IsNullOrWhiteSpace(variable))
                return System.IO.Path.GetFullPath(variable);
            return isMacOS
                ? System.IO.Path.Combine(homeFolder, "Library", "Application Support", "Converge", FileName)
                : System.IO.Path.Combine(baseDirectory, FileName);
        }

        // The config file and the logs sit with the database, wherever that is
        public static string Folder => System.IO.Path.GetDirectoryName(Path)!;

        public static string ConfigPath => System.IO.Path.Combine(Folder, AppConfig.FileName);

        public static string LogFolder => System.IO.Path.Combine(Folder, "logs");
    }
}
