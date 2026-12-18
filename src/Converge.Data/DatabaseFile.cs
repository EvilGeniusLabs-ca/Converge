using Microsoft.Data.Sqlite;

namespace Converge.Data
{
    public enum DatabaseState
    {
        // No file yet: the first start
        Missing,
        // An unencrypted file from before whole-file encryption
        Plain,
        // Encrypted: unreadable until opened with the master password
        Encrypted
    }

    // The database file, encrypted as a whole with the master password
    // (Decisions.md, 2026-09-30). SQLite3 Multiple Ciphers does the encryption, using
    // the SQLCipher 4 format so DB Browser for SQLite can open the file given the
    // password. Nothing can be read from an encrypted file until the password is
    // known, so this holds the password for the rest of the run and every
    // connection string carries it.
    public sealed class DatabaseFile
    {
        private static readonly byte[] PlainHeader = "SQLite format 3\0"u8.ToArray();

        // Microsoft.Data.Sqlite finds the SQLite library by reflection, which trimming
        // can remove from the published app. Naming it here keeps it.
        static DatabaseFile() => SQLitePCL.Batteries_V2.Init();

        private readonly int? _kdfIterations;
        private string? _password;

        // kdfIterations lowers SQLCipher's key stretching; tests only. The default is
        // SQLCipher 4's own (256,000).
        public DatabaseFile(string path, int? kdfIterations = null)
        {
            Path = System.IO.Path.GetFullPath(path);
            _kdfIterations = kdfIterations;

            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
        }

        public string Path { get; }

        // Another database file opened the same way, for import.
        public DatabaseFile Sibling(string path) => new(path, _kdfIterations);

        public DatabaseState State
        {
            get
            {
                var file = new FileInfo(Path);
                if (!file.Exists || file.Length == 0)
                    return DatabaseState.Missing;

                var header = new byte[PlainHeader.Length];
                // Shared: SQLite may already have the file open
                using (var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    stream.ReadExactly(header);
                return header.AsSpan().SequenceEqual(PlainHeader) ? DatabaseState.Plain : DatabaseState.Encrypted;
            }
        }

        public string ConnectionString => BuildConnectionString(_password);

        // Closes this file's idle pooled connections, and only this file's.
        // SqliteConnection.ClearAllPools reaches every database in the process: in
        // the tests, one finishing cleared the pools of others still running, which
        // then failed with "Cannot access a disposed object" - the tests that failed
        // now and then (2026-10-08).
        public void ClearPool() => ClearPool(_password);

        private void ClearPool(string? password)
        {
            using var connection = new SqliteConnection(BuildConnectionString(password));
            SqliteConnection.ClearPool(connection);
        }

        // First start: the file does not exist yet and is created encrypted with this
        // password.
        public void Create(string password)
        {
            if (State != DatabaseState.Missing)
                throw new InvalidOperationException("The database already exists.");
            _password = password;
        }

        // Opens an encrypted file. False, and nothing kept, if the password does not
        // open it.
        public bool TryOpen(string password)
        {
            try
            {
                using var connection = new SqliteConnection(BuildConnectionString(password, pooling: false));
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT count(*) FROM sqlite_master";
                command.ExecuteScalar();
            }
            catch (SqliteException)
            {
                return false;
            }

            _password = password;
            return true;
        }

        // Encrypts an unencrypted file in place.
        public void Encrypt(string password)
        {
            if (State != DatabaseState.Plain)
                throw new InvalidOperationException("Only an unencrypted database can be encrypted.");
            Rekey(currentPassword: null, password);
        }

        // Re-encrypts the whole file under a new password.
        public void ChangePassword(string newPassword)
        {
            if (_password is null)
                throw new InvalidOperationException("The database is not open.");
            Rekey(_password, newPassword);
        }

        private void Rekey(string? currentPassword, string newPassword)
        {
            // Pooled connections still hold the old key
            ClearPool(currentPassword);
            using (var connection = new SqliteConnection(BuildConnectionString(currentPassword, pooling: false)))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"PRAGMA rekey = '{newPassword.Replace("'", "''")}'";
                command.ExecuteNonQuery();
            }
            ClearPool(currentPassword);
            _password = newPassword;
        }

        private string BuildConnectionString(string? password, bool pooling = true)
        {
            // The cipher is chosen in the file name, as a URI, because it has to be set
            // before the password is applied, and the password is applied on open.
            var uri = new Uri(Path).AbsoluteUri + "?cipher=sqlcipher&legacy=4";
            if (_kdfIterations is int iterations)
                uri += $"&kdf_iter={iterations}";

            var builder = new SqliteConnectionStringBuilder { DataSource = uri, Pooling = pooling };
            if (password is not null)
                builder.Password = password;
            return builder.ToString();
        }
    }
}
