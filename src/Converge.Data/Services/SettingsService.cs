using Microsoft.EntityFrameworkCore;

namespace Converge.Data.Services
{
    // Application settings stored as key/value rows (SiteSettings). The vault's own
    // rows are managed by Vault, not here.
    public sealed class SettingsService
    {
        public const string LastPaneWidth = "LastPaneWidth";
        public const string LastBackupFolder = "LastBackupFolder";
        public const string LastImportFolder = "LastImportFolder";
        // The folders open in the connection list, by id (appearance.md: Persistence)
        public const string OpenFolders = "OpenFolders";
        // The connections whose sessions were open when Converge closed, in tab order
        // (appearance.md: Persistence); offered for reopening at the next start
        public const string OpenSessions = "OpenSessions";

        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;

        public SettingsService(IDbContextFactory<ConvergeDbContext> dbFactory) => _dbFactory = dbFactory;

        public string? Get(string key)
        {
            using var db = _dbFactory.CreateDbContext();
            return db.SiteSettings.AsNoTracking().FirstOrDefault(s => s.Key == key)?.Value;
        }

        public void Set(string key, string value)
        {
            using var db = _dbFactory.CreateDbContext();
            var existing = db.SiteSettings.FirstOrDefault(s => s.Key == key);
            if (existing is null)
                db.SiteSettings.Add(new SiteSetting { Key = key, Value = value });
            else
                existing.Value = value;
            db.SaveChanges();
        }
    }
}
