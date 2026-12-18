using Microsoft.EntityFrameworkCore;

namespace Converge.Data.Services
{
    // A server's certificate as Converge remembers it: the SHA-256 fingerprint
    // decides; who it was issued to and when it runs out are kept so a changed
    // certificate can be shown next to the old one in words.
    public sealed record ServerCertificate(string Fingerprint, string Subject, DateTime ValidUntil)
    {
        public override string ToString() =>
            $"SHA256:{Fingerprint} (issued to {Subject}, valid until {ValidUntil:yyyy-MM-dd})";
    }

    // The RDP and VNC server certificates the user has trusted - the certificate
    // counterpart of KnownHostsService, kept apart from SSH keys. One row per host
    // and port in SiteSettings, inside the encrypted database; VNC shares the store
    // (Decisions.md: VNC encryption), and the key keeps its "RdpCertificate:" prefix
    // so certificates already trusted are not lost. Certificates the
    // system already trusts (a trusted authority, matching name) never come here;
    // see Decisions.md, RDP server certificates.
    public sealed class ServerCertificatesService
    {
        private const string Prefix = "RdpCertificate:";

        private readonly IDbContextFactory<ConvergeDbContext> _dbFactory;

        public ServerCertificatesService(IDbContextFactory<ConvergeDbContext> dbFactory) => _dbFactory = dbFactory;

        // The status, and the certificate on record when there is one
        public (HostKeyStatus Status, ServerCertificate? Known) Check(string host, int port, string fingerprint)
        {
            using var db = _dbFactory.CreateDbContext();
            var value = db.SiteSettings.AsNoTracking().FirstOrDefault(s => s.Key == KeyFor(host, port))?.Value;
            if (Parse(value) is not { } known)
                return (HostKeyStatus.New, null);
            return string.Equals(known.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)
                ? (HostKeyStatus.Trusted, known)
                : (HostKeyStatus.Changed, known);
        }

        // Remembers this certificate for the host, replacing any older one
        public void Trust(string host, int port, ServerCertificate certificate)
        {
            using var db = _dbFactory.CreateDbContext();
            var key = KeyFor(host, port);
            var value = $"{certificate.Fingerprint}|{certificate.ValidUntil:O}|{certificate.Subject}";
            var row = db.SiteSettings.FirstOrDefault(s => s.Key == key);
            if (row is null)
                db.SiteSettings.Add(new SiteSetting { Key = key, Value = value });
            else
                row.Value = value;
            db.SaveChanges();
        }

        private static ServerCertificate? Parse(string? value)
        {
            var parts = value?.Split('|', 3);
            if (parts is not { Length: 3 } || !DateTime.TryParse(parts[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out var until))
                return null;
            return new ServerCertificate(parts[0], parts[2], until);
        }

        private static string KeyFor(string host, int port) => $"{Prefix}{host.Trim().ToLowerInvariant()}:{port}";
    }
}
