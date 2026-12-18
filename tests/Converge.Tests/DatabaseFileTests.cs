using Converge.Data;
using Converge.Data.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Converge.Tests;

// Whole-file encryption: what is on disk, which passwords open it, and how an
// unencrypted database from before is brought over.
public sealed class DatabaseFileTests : IDisposable
{
    private readonly TestDatabase _database = new(fresh: true);
    private readonly Vault _vault = new(iterations: 1_000);
    private readonly VaultStore _store;

    public DatabaseFileTests() => _store = new VaultStore(_database, _vault, _database.File);

    public void Dispose() => _database.Dispose();

    private async Task AddConnectionAsync(string name) =>
        await new ConnectionService(_database).AddConnectionAsync(new Connection
        {
            Name = name, Host = "secret-host.example", Port = 22, Protocol = "SSH", AuthType = "Password"
        });

    private byte[] FileBytes()
    {
        _database.File.ClearPool();
        return File.ReadAllBytes(_database.File.Path);
    }

    private static bool Contains(byte[] haystack, string text) =>
        haystack.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(text)) >= 0;

    [Fact]
    public async Task A_new_database_is_encrypted_on_disk()
    {
        _store.Create("master");
        await AddConnectionAsync("web");

        var bytes = FileBytes();

        Assert.Equal(DatabaseState.Encrypted, _database.File.State);
        Assert.False(Contains(bytes, "SQLite format 3"));
        Assert.False(Contains(bytes, "secret-host.example"));
    }

    [Fact]
    public void Only_the_master_password_opens_it()
    {
        _store.Create("master");
        _database.File.ClearPool();

        var reopened = new DatabaseFile(_database.File.Path, kdfIterations: 2);
        Assert.False(reopened.TryOpen("wrong"));
        Assert.True(reopened.TryOpen("master"));

        var store = new VaultStore(new ConvergeDbContextFactory(reopened), new Vault(iterations: 1_000), reopened);
        Assert.True(store.Exists());
        Assert.False(store.TryUnlock("wrong"));
        Assert.True(store.TryUnlock("master"));
    }

    [Fact]
    public async Task An_unencrypted_database_is_encrypted_at_the_first_unlock_and_keeps_its_data()
    {
        // A database from before whole-file encryption: plain file, vault inside it
        var path = _database.File.Path;
        var plainOptions = new DbContextOptionsBuilder<ConvergeDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options;
        using (var db = new ConvergeDbContext(plainOptions))
        {
            db.Database.Migrate();
            new Vault(iterations: 1_000).Create(db, "master");
        }
        Assert.Equal(DatabaseState.Plain, _database.File.State);
        await using (var db = new ConvergeDbContext(plainOptions))
        {
            db.Connections.Add(new Connection { Name = "web", Host = "secret-host.example", Protocol = "SSH", AuthType = "Password" });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.True(_store.Exists());
        Assert.False(_store.TryUnlock("wrong"));
        Assert.Equal(DatabaseState.Plain, _database.File.State);

        Assert.True(_store.TryUnlock("master"));

        Assert.Equal(DatabaseState.Encrypted, _database.File.State);
        Assert.False(Contains(FileBytes(), "secret-host.example"));
        var tree = await new ConnectionService(_database).GetTreeAsync();
        Assert.Equal("web", Assert.Single(tree.RootConnections).Name);
    }

    [Fact]
    public async Task Changing_the_master_password_re_encrypts_the_file()
    {
        _store.Create("old");
        await AddConnectionAsync("web");

        Assert.True(_store.ChangePassword("old", "new").Succeeded);
        _database.File.ClearPool();

        var reopened = new DatabaseFile(_database.File.Path, kdfIterations: 2);
        Assert.False(reopened.TryOpen("old"));
        Assert.True(reopened.TryOpen("new"));
        var tree = await new ConnectionService(new ConvergeDbContextFactory(reopened)).GetTreeAsync();
        Assert.Equal("web", Assert.Single(tree.RootConnections).Name);
    }

    [Fact]
    public void A_wrong_old_password_changes_neither_the_vault_nor_the_file()
    {
        _store.Create("old");

        Assert.False(_store.ChangePassword("wrong", "new").Succeeded);
        _database.File.ClearPool();

        Assert.True(new DatabaseFile(_database.File.Path, kdfIterations: 2).TryOpen("old"));
    }

    [Fact]
    public void Quotes_in_the_password_are_handled()
    {
        _store.Create("it's \"quoted\"");
        _database.File.ClearPool();

        Assert.True(new DatabaseFile(_database.File.Path, kdfIterations: 2).TryOpen("it's \"quoted\""));
    }
}
