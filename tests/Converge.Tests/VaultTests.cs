using Converge.Data;
using Converge.Data.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Converge.Tests;

// Against a real SQLite database held in memory, with the real migrations applied.
public sealed class VaultTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ConvergeDbContext _db;

    public VaultTests()
    {
        _connection.Open();
        _db = new ConvergeDbContext(new DbContextOptionsBuilder<ConvergeDbContext>().UseSqlite(_connection).Options);
        _db.Database.Migrate();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private static Vault NewVault() => new(iterations: 1_000);

    private Connection AddConnection(Vault vault, string name, string? password, string? passphrase = null)
    {
        var connection = new Connection
        {
            Name = name,
            Host = "host",
            Protocol = "SSH",
            AuthType = "Password",
            Password = vault.EncryptOptional(password),
            KeyPassphrase = vault.EncryptOptional(passphrase)
        };
        _db.Connections.Add(connection);
        _db.SaveChanges();
        return connection;
    }

    [Fact]
    public void A_new_database_has_no_vault()
    {
        Assert.False(Vault.Exists(_db));
    }

    [Fact]
    public void Create_makes_a_vault_and_leaves_it_unlocked()
    {
        var vault = NewVault();

        vault.Create(_db, "master");

        Assert.True(Vault.Exists(_db));
        Assert.True(vault.IsUnlocked);
    }

    [Fact]
    public void TryUnlock_accepts_the_right_password()
    {
        NewVault().Create(_db, "master");
        var vault = NewVault();

        Assert.True(vault.TryUnlock(_db, "master"));
        Assert.True(vault.IsUnlocked);
    }

    [Fact]
    public void TryUnlock_rejects_a_wrong_password_and_stays_locked()
    {
        NewVault().Create(_db, "master");
        var vault = NewVault();

        Assert.False(vault.TryUnlock(_db, "wrong"));
        Assert.False(vault.IsUnlocked);
    }

    [Fact]
    public void A_locked_vault_refuses_to_encrypt_or_decrypt()
    {
        var vault = NewVault();

        Assert.Throws<InvalidOperationException>(() => vault.Encrypt("x"));
        Assert.Throws<InvalidOperationException>(() => vault.Decrypt("x"));
    }

    [Fact]
    public void Secrets_are_stored_encrypted_and_decrypt_after_a_restart()
    {
        var vault = NewVault();
        vault.Create(_db, "master");
        var saved = AddConnection(vault, "web", "hunter2", "key-pass");

        Assert.NotEqual("hunter2", saved.Password);
        Assert.NotEqual("key-pass", saved.KeyPassphrase);

        var afterRestart = NewVault();
        afterRestart.TryUnlock(_db, "master");
        Assert.Equal("hunter2", afterRestart.DecryptOptional(saved.Password));
        Assert.Equal("key-pass", afterRestart.DecryptOptional(saved.KeyPassphrase));
    }

    [Fact]
    public void Blank_secrets_are_stored_as_null()
    {
        var vault = NewVault();
        vault.Create(_db, "master");

        Assert.Null(vault.EncryptOptional(""));
        Assert.Null(vault.EncryptOptional(null));
        Assert.Null(vault.DecryptOptional(null));
    }

    [Fact]
    public void ChangePassword_re_encrypts_every_secret_under_the_new_password()
    {
        var vault = NewVault();
        vault.Create(_db, "old");
        var a = AddConnection(vault, "a", "pw-a", "phrase-a");
        var b = AddConnection(vault, "b", null);

        var result = vault.ChangePassword(_db, "old", "new");

        Assert.True(result.Succeeded);
        var reopened = NewVault();
        Assert.False(reopened.TryUnlock(_db, "old"));
        Assert.True(reopened.TryUnlock(_db, "new"));
        Assert.Equal("pw-a", reopened.DecryptOptional(a.Password));
        Assert.Equal("phrase-a", reopened.DecryptOptional(a.KeyPassphrase));
        Assert.Null(b.Password);
    }

    [Fact]
    public void ChangePassword_with_the_wrong_old_password_fails_and_changes_nothing()
    {
        var vault = NewVault();
        vault.Create(_db, "old");
        var a = AddConnection(vault, "a", "pw-a");
        var passwordBefore = a.Password;

        var result = vault.ChangePassword(_db, "not-it", "new");

        Assert.False(result.Succeeded);
        Assert.Equal("Old password is incorrect.", result.Error);
        Assert.Equal(passwordBefore, a.Password);
        Assert.True(NewVault().TryUnlock(_db, "old"));
    }

    [Fact]
    public void ChangePassword_fails_and_changes_nothing_when_a_saved_secret_will_not_decrypt()
    {
        var vault = NewVault();
        vault.Create(_db, "old");
        var good = AddConnection(vault, "good", "pw");
        var goodBefore = good.Password;
        AddConnection(vault, "damaged", null).Password = "not-ciphertext";
        _db.SaveChanges();

        var result = vault.ChangePassword(_db, "old", "new");

        Assert.False(result.Succeeded);
        Assert.Contains("'damaged'", result.Error);
        Assert.Equal(goodBefore, good.Password);
        Assert.True(NewVault().TryUnlock(_db, "old"));
        Assert.False(NewVault().TryUnlock(_db, "new"));
    }

    [Fact]
    public void ChangePassword_refuses_an_empty_new_password()
    {
        var vault = NewVault();
        vault.Create(_db, "old");

        var result = vault.ChangePassword(_db, "old", " ");

        Assert.False(result.Succeeded);
        Assert.True(NewVault().TryUnlock(_db, "old"));
    }
}
