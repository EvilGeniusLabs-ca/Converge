using Converge.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Converge.Tests;

// A private encrypted database in a temporary file, deleted afterwards. By default it
// is created with a test password and the real migrations applied, ready for data;
// fresh: true leaves no file, as on the first start. Key stretching is turned down
// so tests stay fast.
public sealed class TestDatabase : IDbContextFactory<ConvergeDbContext>, IDisposable
{
    public const string Password = "test database password";

    private readonly ConvergeDbContextFactory _factory;

    public TestDatabase(bool fresh = false)
    {
        File = new DatabaseFile(
            Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N") + ".db"),
            kdfIterations: 2);
        _factory = new ConvergeDbContextFactory(File);

        if (fresh)
            return;
        File.Create(Password);
        using var db = CreateDbContext();
        db.Database.Migrate();
    }

    public DatabaseFile File { get; }

    public ConvergeDbContext CreateDbContext() => _factory.CreateDbContext();

    public void Dispose()
    {
        File.ClearPool();
        foreach (var path in new[] { File.Path, File.Path + "-journal", File.Path + "-wal", File.Path + "-shm" })
            System.IO.File.Delete(path);
    }
}
