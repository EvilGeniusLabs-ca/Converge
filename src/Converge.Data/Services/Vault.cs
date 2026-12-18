namespace Converge.Data.Services
{
    // The master-password vault. Holds the derived key while the app is unlocked and
    // is the only place connection secrets are encrypted or decrypted.
    //
    // Stored in SiteSettings: EncryptionSalt (PBKDF2 salt) and EncryptionCheck (a known
    // value encrypted with the key; decrypting it proves the password is right).
    // Secrets stored encrypted: Connection.Password and Connection.KeyPassphrase.
    public sealed class Vault
    {
        public const string SaltKey = "EncryptionSalt";
        public const string CheckKey = "EncryptionCheck";
        private const string CheckValue = "CONVERGE-TEST";

        private readonly int _iterations;
        private byte[]? _key;

        public Vault() : this(100_000) { }

        // Tests pass a low iteration count; the app always uses the default.
        public Vault(int iterations) => _iterations = iterations;

        public bool IsUnlocked => _key is not null;

        // A separate, locked vault with the same key stretching: for opening another
        // database's vault, as import does.
        public Vault NewWithSameStrength() => new(_iterations);

        public static bool Exists(ConvergeDbContext db) =>
            db.SiteSettings.Any(s => s.Key == SaltKey);

        // First run: set the master password and leave the vault unlocked.
        public void Create(ConvergeDbContext db, string password)
        {
            if (string.IsNullOrWhiteSpace(password))
                throw new ArgumentException("The master password cannot be empty.", nameof(password));
            if (Exists(db))
                throw new InvalidOperationException("A vault already exists.");

            var salt = CryptoUtils.GenerateSalt();
            var key = CryptoUtils.DeriveKey(password, salt, _iterations);
            db.SiteSettings.Add(new SiteSetting { Key = SaltKey, Value = salt });
            db.SiteSettings.Add(new SiteSetting { Key = CheckKey, Value = CryptoUtils.Encrypt(CheckValue, key) });
            db.SaveChanges();
            _key = key;
        }

        // True and unlocked when the password is right; false and unchanged otherwise.
        public bool TryUnlock(ConvergeDbContext db, string password)
        {
            var key = TryDeriveVerifiedKey(db, password);
            if (key is null)
                return false;
            _key = key;
            return true;
        }

        public void Lock() => _key = null;

        public string Encrypt(string plainText) => CryptoUtils.Encrypt(plainText, RequireKey());

        public string Decrypt(string encryptedText) => CryptoUtils.Decrypt(encryptedText, RequireKey());

        // Empty or null in, null out - a blank field stores nothing.
        public string? EncryptOptional(string? plainText) =>
            string.IsNullOrEmpty(plainText) ? null : Encrypt(plainText);

        public string? DecryptOptional(string? encryptedText) =>
            string.IsNullOrEmpty(encryptedText) ? null : Decrypt(encryptedText);

        // All or nothing. Fails without changing anything if the old password is wrong
        // or any stored secret will not decrypt with it; otherwise re-encrypts every
        // secret under a new salt and key in one transaction and stays unlocked.
        public ChangePasswordResult ChangePassword(ConvergeDbContext db, string oldPassword, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword))
                return ChangePasswordResult.Fail("New password cannot be empty.");

            var oldKey = TryDeriveVerifiedKey(db, oldPassword);
            if (oldKey is null)
                return ChangePasswordResult.Fail("Old password is incorrect.");

            var connections = db.Connections.ToList();
            var plain = new List<(Connection Connection, string? Password, string? Passphrase)>();
            foreach (var connection in connections)
            {
                try
                {
                    plain.Add((connection,
                        DecryptWith(connection.Password, oldKey),
                        DecryptWith(connection.KeyPassphrase, oldKey)));
                }
                catch (InvalidOperationException)
                {
                    return ChangePasswordResult.Fail(
                        $"The saved password for connection '{connection.Name}' could not be decrypted. Nothing was changed.");
                }
            }

            var newSalt = CryptoUtils.GenerateSalt();
            var newKey = CryptoUtils.DeriveKey(newPassword, newSalt, _iterations);

            using var transaction = db.Database.BeginTransaction();
            foreach (var (connection, password, passphrase) in plain)
            {
                connection.Password = password is null ? null : CryptoUtils.Encrypt(password, newKey);
                connection.KeyPassphrase = passphrase is null ? null : CryptoUtils.Encrypt(passphrase, newKey);
            }
            db.SiteSettings.Single(s => s.Key == SaltKey).Value = newSalt;
            db.SiteSettings.Single(s => s.Key == CheckKey).Value = CryptoUtils.Encrypt(CheckValue, newKey);
            db.SaveChanges();
            transaction.Commit();

            _key = newKey;
            return ChangePasswordResult.Ok;
        }

        private byte[]? TryDeriveVerifiedKey(ConvergeDbContext db, string password)
        {
            var salt = db.SiteSettings.FirstOrDefault(s => s.Key == SaltKey)?.Value;
            var check = db.SiteSettings.FirstOrDefault(s => s.Key == CheckKey)?.Value;
            if (salt is null || check is null || string.IsNullOrEmpty(password))
                return null;

            var key = CryptoUtils.DeriveKey(password, salt, _iterations);
            try
            {
                return CryptoUtils.Decrypt(check, key) == CheckValue ? key : null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static string? DecryptWith(string? encryptedText, byte[] key) =>
            string.IsNullOrEmpty(encryptedText) ? null : CryptoUtils.Decrypt(encryptedText, key);

        private byte[] RequireKey() =>
            _key ?? throw new InvalidOperationException("The vault is locked.");
    }

    public sealed record ChangePasswordResult(bool Succeeded, string? Error)
    {
        public static ChangePasswordResult Ok { get; } = new(true, null);
        public static ChangePasswordResult Fail(string error) => new(false, error);
    }
}
