using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Data.Services
{
    // The master password: it unlocks both the database file (encrypted as a whole)
    // and the vault inside it (saved passwords, encrypted again on their own).
    // Creating, unlocking, and changing the password go through here, so the two
    // never disagree. Also brings the database up to date, since that can only
    // happen once the file is open.
    public sealed class VaultStore
    {
        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;
        private readonly Vault _vault;
        private readonly DatabaseFile _file;
        private readonly ILogger _log;

        public VaultStore(IDbContextFactory<ConvergeDbContext> dbFactory, Vault vault, DatabaseFile file, ILogger<VaultStore>? log = null)
        {
            _dbFactory = dbFactory;
            _vault = vault;
            _file = file;
            _log = log ?? NullLogger<VaultStore>.Instance;
        }

        // An encrypted file always has a vault: both are made with the same password.
        public bool Exists() => _file.State switch
        {
            DatabaseState.Missing => false,
            DatabaseState.Encrypted => true,
            _ => MigrateThen(Vault.Exists)
        };

        // First run: set the master password, creating the database encrypted (or
        // encrypting an unencrypted one that has no vault yet), and leave the vault
        // unlocked.
        public void Create(string password)
        {
            switch (_file.State)
            {
                case DatabaseState.Missing:
                    _file.Create(password);
                    break;
                case DatabaseState.Plain:
                    Migrate();
                    _file.Encrypt(password);
                    break;
                default:
                    throw new InvalidOperationException("The database already has a master password.");
            }

            MigrateThen(db => { _vault.Create(db, password); return true; });
            _log.LogInformation("Master password set, database encrypted");
        }

        // False if the password is wrong. An unencrypted database from before
        // whole-file encryption is encrypted with the password once it is confirmed.
        public bool TryUnlock(string password)
        {
            var unlocked = Unlock(password);
            if (unlocked)
                _log.LogInformation("Unlocked");
            else
                _log.LogWarning("Unlock failed: wrong master password");
            return unlocked;
        }

        private bool Unlock(string password)
        {
            switch (_file.State)
            {
                case DatabaseState.Plain:
                    if (!MigrateThen(db => _vault.TryUnlock(db, password)))
                        return false;
                    _file.Encrypt(password);
                    _log.LogInformation("Older unencrypted database encrypted with the master password");
                    return true;
                case DatabaseState.Encrypted:
                    return _file.TryOpen(password) && MigrateThen(db => _vault.TryUnlock(db, password));
                default:
                    return false;
            }
        }

        // The vault first: it checks the old password and fails without changing
        // anything. Then the file. If the file cannot be re-encrypted, the vault goes
        // back to the old password so the two still match.
        public ChangePasswordResult ChangePassword(string oldPassword, string newPassword)
        {
            using var db = _dbFactory.CreateDbContext();
            var result = _vault.ChangePassword(db, oldPassword, newPassword);
            if (!result.Succeeded)
            {
                _log.LogWarning("Master password not changed");
                return result;
            }

            try
            {
                _file.ChangePassword(newPassword);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Master password not changed: the database could not be re-encrypted");
                _vault.ChangePassword(db, newPassword, oldPassword);
                throw;
            }
            _log.LogInformation("Master password changed");
            return result;
        }

        private void Migrate()
        {
            using var db = _dbFactory.CreateDbContext();
            Migrate(db);
        }

        private bool MigrateThen(Func<ConvergeDbContext, bool> action)
        {
            using var db = _dbFactory.CreateDbContext();
            Migrate(db);
            return action(db);
        }

        private void Migrate(ConvergeDbContext db)
        {
            var pending = db.Database.GetPendingMigrations().ToList();
            if (pending.Count > 0)
                _log.LogInformation("Bringing the database up to date: {Migrations}", string.Join(", ", pending));
            db.Database.Migrate();
        }
    }
}
