using System.IO.Compression;
using Converge.Data;
using Converge.Data.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Converge.Tests;

// Backup (a zip of the database) and import (another Converge database or backup,
// brought into its own folder).
public sealed class BackupImportTests : IDisposable
{
    private static readonly DateTime Today = new(2026, 9, 30);

    private readonly TestDatabase _source = new(fresh: true);
    private readonly Vault _sourceVault = new(iterations: 1_000);
    private readonly TestDatabase _target = new(fresh: true);
    private readonly Vault _targetVault = new(iterations: 1_000);
    private readonly ImportService _import;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "converge-tests", Guid.NewGuid().ToString("N"));

    public BackupImportTests()
    {
        Directory.CreateDirectory(_folder);
        new VaultStore(_source, _sourceVault, _source.File).Create("source password");
        new VaultStore(_target, _targetVault, _target.File).Create("target password");
        _import = new ImportService(_target, _targetVault, _target.File);
    }

    public void Dispose()
    {
        _source.Dispose();
        _target.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // Source: Servers/Linux/web (with a saved password), Servers/db, and router at the top
    private async Task FillSourceAsync()
    {
        var connections = new ConnectionService(_source);
        var servers = await connections.CreateFolderAsync("Servers", null);
        var linux = await connections.CreateFolderAsync("Linux", servers);
        await connections.AddConnectionAsync(Connection("web", linux, _sourceVault.Encrypt("web secret")));
        await connections.AddConnectionAsync(Connection("db", servers, null));
        await connections.AddConnectionAsync(Connection("router", null, null));
    }

    private static Connection Connection(string name, int? folderId, string? password) => new()
    {
        Name = name, Host = name + ".example", Port = 22, Protocol = "SSH", AuthType = "Password",
        Username = "admin", FolderId = folderId, Password = password
    };

    private string BackUpSource(string name = "work-laptop.zip")
    {
        var path = Path.Combine(_folder, name);
        new BackupService(_source.File).CreateBackup(path);
        return path;
    }

    [Fact]
    public async Task A_backup_is_a_zip_holding_the_encrypted_database()
    {
        await FillSourceAsync();

        var path = BackUpSource();

        using var zip = ZipFile.OpenRead(path);
        var entry = Assert.Single(zip.Entries);
        Assert.Equal(BackupService.EntryName, entry.Name);
        using var inside = new MemoryStream();
        using (var stream = entry.Open())
            stream.CopyTo(inside);
        _source.File.ClearPool();
        Assert.Equal(File.ReadAllBytes(_source.File.Path), inside.ToArray());
        Assert.False(File.Exists(path + ".partial"));
    }

    [Fact]
    public void The_suggested_backup_name_carries_the_date() =>
        Assert.Equal("converge-backup-2026-09-30.zip", BackupService.SuggestedFileName(Today));

    [Fact]
    public async Task Importing_a_backup_brings_everything_into_its_own_folder()
    {
        await FillSourceAsync();
        await new ConnectionService(_target).AddConnectionAsync(Connection("mine", null, null));

        var result = await _import.ImportAsync(BackUpSource(), "source password", Today);

        Assert.Equal(ImportStatus.Imported, result.Status);
        Assert.Equal(3, result.Connections);
        Assert.Equal(2, result.Folders);
        Assert.Equal("Imported - work-laptop 2026-09-30", result.FolderName);

        var tree = await new ConnectionService(_target).GetTreeAsync();
        Assert.Equal("mine", Assert.Single(tree.RootConnections).Name);
        var imported = Assert.Single(tree.Folders);
        Assert.Equal("Imported - work-laptop 2026-09-30", imported.Folder.Name);
        Assert.Equal("router", Assert.Single(imported.Connections).Name);
        var servers = Assert.Single(imported.Folders);
        Assert.Equal("Servers", servers.Folder.Name);
        Assert.Equal("db", Assert.Single(servers.Connections).Name);
        var web = Assert.Single(Assert.Single(servers.Folders).Connections);
        Assert.Equal("web.example", web.Host);
        Assert.Equal("web secret", _targetVault.Decrypt(web.Password!));
    }

    [Fact]
    public async Task A_database_file_imports_directly_and_is_left_unchanged()
    {
        await FillSourceAsync();
        var copy = Path.Combine(_folder, "other.db");
        _source.File.ClearPool();
        File.Copy(_source.File.Path, copy);
        var before = File.ReadAllBytes(copy);

        var result = await _import.ImportAsync(copy, "source password", Today);

        Assert.Equal(ImportStatus.Imported, result.Status);
        Assert.Equal("Imported - other 2026-09-30", result.FolderName);
        Assert.Equal(before, File.ReadAllBytes(copy));
    }

    [Fact]
    public async Task A_wrong_password_imports_nothing()
    {
        await FillSourceAsync();

        var result = await _import.ImportAsync(BackUpSource(), "wrong", Today);

        Assert.Equal(ImportStatus.WrongPassword, result.Status);
        Assert.True((await new ConnectionService(_target).GetTreeAsync()).IsEmpty);
    }

    [Fact]
    public async Task The_open_database_cannot_be_imported()
    {
        var result = await _import.ImportAsync(_target.File.Path, "target password", Today);

        Assert.Equal(ImportStatus.SameDatabase, result.Status);
    }

    [Fact]
    public async Task A_zip_without_a_database_is_refused()
    {
        var path = Path.Combine(_folder, "photos.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            zip.CreateEntry("photo.jpg");

        var result = await _import.ImportAsync(path, "anything", Today);

        Assert.Equal(ImportStatus.NotAConvergeDatabase, result.Status);
    }

    [Fact]
    public async Task An_older_unencrypted_database_imports_with_its_vault_password()
    {
        var path = Path.Combine(_folder, "old.db");
        var options = new DbContextOptionsBuilder<ConvergeDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options;
        var oldVault = new Vault(iterations: 1_000);
        await using (var db = new ConvergeDbContext(options))
        {
            await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
            oldVault.Create(db, "old password");
            db.Connections.Add(Connection("legacy", null, oldVault.Encrypt("legacy secret")));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(ImportStatus.WrongPassword, (await _import.ImportAsync(path, "wrong", Today)).Status);
        var result = await _import.ImportAsync(path, "old password", Today);

        Assert.Equal(ImportStatus.Imported, result.Status);
        var legacy = Assert.Single(Assert.Single((await new ConnectionService(_target).GetTreeAsync()).Folders).Connections);
        Assert.Equal("legacy secret", _targetVault.Decrypt(legacy.Password!));
    }
}
