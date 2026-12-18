using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Data.Services
{
    // A backup is a zip holding the database file as it is on disk - already
    // encrypted, so it opens only with the master password in use when it was made.
    // There is no restore in the app: unzip it and put converge.db where Converge
    // keeps its database (Decisions.md, 2026-09-30).
    public sealed class BackupService
    {
        // The name of the database inside every backup zip
        public const string EntryName = "converge.db";

        private readonly DatabaseFile _file;

        private readonly ILogger _log;

        public BackupService(DatabaseFile file, ILogger<BackupService>? log = null)
        {
            _file = file;
            _log = log ?? NullLogger<BackupService>.Instance;
        }

        public string DatabaseFolder => System.IO.Path.GetDirectoryName(_file.Path)!;

        public static string SuggestedFileName(DateTime now) => $"converge-backup-{now:yyyy-MM-dd}.zip";

        // Works for any path the system can write to: local drives, UNC shares, and
        // macOS and Linux paths alike. Written beside the target and renamed at the
        // end, so a backup that fails part-way never leaves a broken zip behind.
        public void CreateBackup(string zipPath)
        {
            var target = System.IO.Path.GetFullPath(zipPath);
            var partial = target + ".partial";

            // Idle pooled connections hold the file open; nothing is written between
            // operations, so the file on disk is complete once they are closed.
            _file.ClearPool();
            try
            {
                using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write))
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
                using (var source = new FileStream(_file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var entry = archive.CreateEntry(EntryName, CompressionLevel.Optimal).Open())
                {
                    source.CopyTo(entry);
                }
                File.Move(partial, target, overwrite: true);
                _log.LogInformation("Backed up to {Path}", target);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Backup to {Path} failed", target);
                throw;
            }
            finally
            {
                File.Delete(partial);
            }
        }
    }
}
