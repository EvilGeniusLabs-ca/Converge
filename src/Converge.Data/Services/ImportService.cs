using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Data.Services
{
    public enum ImportStatus
    {
        Imported,
        // The password did not open the file or its vault - or the file is not a
        // Converge database at all; an encrypted file and a random one look the same
        WrongPassword,
        // A zip with no database in it, or an empty file
        NotAConvergeDatabase,
        // The database Converge has open
        SameDatabase
    }

    public sealed record ImportResult(ImportStatus Status, string? FolderName = null, int Connections = 0, int Folders = 0);

    // Brings another Converge database - a .db file or a backup zip - into this one
    // (workplan, 2026-09-30). Everything lands in one new top-level folder,
    // "Imported - <source name> <date>", with the source's own folders kept inside
    // it. Nothing that already exists is touched, so a bad import is undone by
    // deleting that folder. Saved passwords are decrypted with the source's master
    // password and re-encrypted with this one.
    public sealed class ImportService
    {
        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;
        private readonly Vault _vault;
        private readonly DatabaseFile _file;
        private readonly ILogger _log;

        public ImportService(IDbContextFactory<ConvergeDbContext> dbFactory, Vault vault, DatabaseFile file, ILogger<ImportService>? log = null)
        {
            _dbFactory = dbFactory;
            _vault = vault;
            _file = file;
            _log = log ?? NullLogger<ImportService>.Instance;
        }

        public bool IsCurrentDatabase(string path) =>
            string.Equals(
                System.IO.Path.GetFullPath(path), _file.Path,
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        public static string FolderNameFor(string sourcePath, DateTime now) =>
            $"Imported - {System.IO.Path.GetFileNameWithoutExtension(sourcePath)} {now:yyyy-MM-dd}";

        public async Task<ImportResult> ImportAsync(string sourcePath, string password, DateTime now)
        {
            try
            {
                var result = await ImportFromAsync(sourcePath, password, now);
                if (result.Status == ImportStatus.Imported)
                    _log.LogInformation("Imported {Connections} connections and {Folders} folders from {Path} into {Folder}",
                        result.Connections, result.Folders, sourcePath, result.FolderName);
                else
                    _log.LogWarning("Nothing imported from {Path}: {Status}", sourcePath, result.Status);
                return result;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Import from {Path} failed", sourcePath);
                throw;
            }
        }

        private async Task<ImportResult> ImportFromAsync(string sourcePath, string password, DateTime now)
        {
            if (IsCurrentDatabase(sourcePath))
                return new ImportResult(ImportStatus.SameDatabase);

            // Work on a private copy: bringing an older database up to date changes
            // it, and the user's own file must not change.
            var work = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "converge-import", Guid.NewGuid().ToString("N") + ".db");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(work)!);
            DatabaseFile? source = null;
            try
            {
                if (!CopySourceTo(sourcePath, work))
                    return new ImportResult(ImportStatus.NotAConvergeDatabase);

                source = _file.Sibling(work);
                switch (source.State)
                {
                    case DatabaseState.Missing:
                        return new ImportResult(ImportStatus.NotAConvergeDatabase);
                    case DatabaseState.Encrypted when !source.TryOpen(password):
                        return new ImportResult(ImportStatus.WrongPassword);
                }

                var sourceFactory = new ConvergeDbContextFactory(source);
                var sourceVault = _vault.NewWithSameStrength();
                await using (var sourceDb = sourceFactory.CreateDbContext())
                {
                    await sourceDb.Database.MigrateAsync();
                    if (Vault.Exists(sourceDb) && !sourceVault.TryUnlock(sourceDb, password))
                        return new ImportResult(ImportStatus.WrongPassword);
                }

                var tree = await new ConnectionService(sourceFactory).GetTreeAsync();
                return await AddAsync(tree, sourceVault, FolderNameFor(sourcePath, now));
            }
            finally
            {
                // The copy's pool only: the open database keeps its connections
                source?.ClearPool();
                foreach (var path in new[] { work, work + "-journal", work + "-wal", work + "-shm" })
                    File.Delete(path);
            }
        }

        // A .db is copied as is; a zip must hold converge.db (or failing that,
        // exactly one .db file).
        private static bool CopySourceTo(string sourcePath, string work)
        {
            if (!System.IO.Path.GetExtension(sourcePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var output = File.Create(work);
                input.CopyTo(output);
                return true;
            }

            using var archive = ZipFile.OpenRead(sourcePath);
            var entry = archive.GetEntry(BackupService.EntryName)
                        ?? archive.Entries.SingleOrDefault(e => e.Name.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            if (entry is null)
                return false;
            entry.ExtractToFile(work, overwrite: true);
            return true;
        }

        // One save, so the import lands whole or not at all.
        private async Task<ImportResult> AddAsync(ConnectionTree tree, Vault sourceVault, string folderName)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var lastRootOrder = await db.Folders.Where(f => f.ParentId == null).Select(f => (int?)f.Order).MaxAsync() ?? -1;
            var top = new Folder { Name = folderName, Order = lastRootOrder + 1 };

            var folders = 0;
            var connections = 0;

            void Fill(Folder into, IEnumerable<FolderNode> childFolders, IEnumerable<Connection> childConnections)
            {
                var order = 0;
                foreach (var node in childFolders)
                {
                    var folder = new Folder { Name = node.Folder.Name, Order = order++ };
                    into.Children.Add(folder);
                    folders++;
                    Fill(folder, node.Folders, node.Connections);
                }

                order = 0;
                foreach (var original in childConnections)
                {
                    var copy = ConnectionService.DuplicateOf(original);
                    copy.Name = original.Name;
                    copy.FolderId = null;
                    copy.Order = order++;
                    copy.LastUpdated = DateTime.UtcNow;
                    copy.Password = _vault.EncryptOptional(sourceVault.DecryptOptional(original.Password));
                    copy.KeyPassphrase = _vault.EncryptOptional(sourceVault.DecryptOptional(original.KeyPassphrase));
                    into.Connections.Add(copy);
                    connections++;
                }
            }

            Fill(top, tree.Folders, tree.RootConnections);
            db.Folders.Add(top);
            await db.SaveChangesAsync();
            return new ImportResult(ImportStatus.Imported, folderName, connections, folders);
        }
    }
}
