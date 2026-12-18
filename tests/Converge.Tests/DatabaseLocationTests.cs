using Converge.Data;

namespace Converge.Tests;

// Changes a process-wide environment variable, so these tests must not run
// alongside anything else that reads CONVERGE_DB.
[Collection(nameof(DatabaseLocationTests))]
public class DatabaseLocationTests : IDisposable
{
    private readonly string? _original = Environment.GetEnvironmentVariable(DatabaseLocation.EnvironmentVariable);
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "converge-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(DatabaseLocation.EnvironmentVariable, _original);
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void Without_the_variable_the_database_is_the_platform_default()
    {
        Environment.SetEnvironmentVariable(DatabaseLocation.EnvironmentVariable, null);

        var expected = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Converge", "converge.db")
            : Path.Combine(AppContext.BaseDirectory, "converge.db");
        Assert.Equal(expected, DatabaseLocation.Path);
    }

    [Fact]
    public void On_Windows_and_Linux_the_default_is_next_to_the_executable()
    {
        var baseDirectory = Path.Combine(_tempRoot, "app");
        var home = Path.Combine(_tempRoot, "home");

        Assert.Equal(Path.Combine(baseDirectory, "converge.db"),
            DatabaseLocation.Resolve(null, isMacOS: false, baseDirectory, home));
    }

    [Fact]
    public void On_macOS_the_default_is_in_Application_Support()
    {
        var baseDirectory = Path.Combine(_tempRoot, "Converge.app", "Contents", "MacOS");
        var home = Path.Combine(_tempRoot, "home");

        Assert.Equal(Path.Combine(home, "Library", "Application Support", "Converge", "converge.db"),
            DatabaseLocation.Resolve(null, isMacOS: true, baseDirectory, home));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_variable_wins_on_every_platform(bool isMacOS)
    {
        var path = Path.Combine(_tempRoot, "dev.db");

        Assert.Equal(Path.GetFullPath(path),
            DatabaseLocation.Resolve(path, isMacOS, Path.Combine(_tempRoot, "app"), Path.Combine(_tempRoot, "home")));
    }

    [Fact]
    public void A_blank_variable_is_ignored()
    {
        var baseDirectory = Path.Combine(_tempRoot, "app");

        Assert.Equal(Path.Combine(baseDirectory, "converge.db"),
            DatabaseLocation.Resolve("  ", isMacOS: false, baseDirectory, Path.Combine(_tempRoot, "home")));
    }

    [Fact]
    public void The_variable_sets_the_database_path()
    {
        var path = Path.Combine(_tempRoot, "dev.db");
        Environment.SetEnvironmentVariable(DatabaseLocation.EnvironmentVariable, path);

        Assert.Equal(Path.GetFullPath(path), DatabaseLocation.Path);
    }

    [Fact]
    public void Opening_the_database_file_creates_the_missing_folder()
    {
        var path = Path.Combine(_tempRoot, "nested", "dev.db");
        Environment.SetEnvironmentVariable(DatabaseLocation.EnvironmentVariable, path);

        _ = new DatabaseFile(DatabaseLocation.Path);

        Assert.True(Directory.Exists(Path.GetDirectoryName(path)));
    }
}
