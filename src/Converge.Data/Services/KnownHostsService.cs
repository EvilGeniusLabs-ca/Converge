using Microsoft.EntityFrameworkCore;

namespace Converge.Data.Services
{
    public enum HostKeyStatus
    {
        // Seen before, same key
        Trusted,
        // Never connected to this host and port before
        New,
        // Seen before with a different key: the server was rebuilt, or someone is
        // in the middle
        Changed
    }

    // The servers the user has trusted, and the key each one showed: Converge's
    // known_hosts. Kept in SiteSettings, one row per host and port, inside the
    // encrypted database.
    public sealed class KnownHostsService
    {
        private const string Prefix = "KnownHost:";

        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;

        public KnownHostsService(IDbContextFactory<ConvergeDbContext> dbFactory) => _dbFactory = dbFactory;

        // The status, and the key on record when it has changed
        public (HostKeyStatus Status, string? KnownKey) Check(string host, int port, string keyType, string fingerprint)
        {
            using var db = _dbFactory.CreateDbContext();
            var known = db.SiteSettings.AsNoTracking().FirstOrDefault(s => s.Key == KeyFor(host, port))?.Value;
            if (known is null)
                return (HostKeyStatus.New, null);
            return known == Describe(keyType, fingerprint) ? (HostKeyStatus.Trusted, known) : (HostKeyStatus.Changed, known);
        }

        // Remembers this key for the host, replacing any older one
        public void Trust(string host, int port, string keyType, string fingerprint)
        {
            using var db = _dbFactory.CreateDbContext();
            var key = KeyFor(host, port);
            var row = db.SiteSettings.FirstOrDefault(s => s.Key == key);
            if (row is null)
                db.SiteSettings.Add(new SiteSetting { Key = key, Value = Describe(keyType, fingerprint) });
            else
                row.Value = Describe(keyType, fingerprint);
            db.SaveChanges();
        }

        public static string Describe(string keyType, string fingerprint) => $"{keyType} SHA256:{fingerprint}";

        private static string KeyFor(string host, int port) => $"{Prefix}{host.Trim().ToLowerInvariant()}:{port}";
    }
}
