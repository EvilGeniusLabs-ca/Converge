using Converge.Data.Services;
using Converge.Services;
using Converge.Sessions;

namespace Converge.Tests;

// The RDP server certificates the user has trusted, and how a new or changed one
// is put to them (Decisions.md: RDP server certificates)
public sealed class ServerCertificatesTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ServerCertificatesService _certificates;

    public ServerCertificatesTests() => _certificates = new ServerCertificatesService(_database);

    public void Dispose() => _database.Dispose();

    private static ServerCertificate Cert(string fingerprint, int monthsLeft = 6) =>
        new(fingerprint, "Win2025", DateTime.Today.AddMonths(monthsLeft));

    [Fact]
    public void A_server_is_new_then_trusted_then_changed_when_its_certificate_differs()
    {
        Assert.Equal(HostKeyStatus.New, _certificates.Check("Win2025", 3389, "AA11").Status);

        _certificates.Trust("Win2025", 3389, Cert("AA11"));

        Assert.Equal(HostKeyStatus.Trusted, _certificates.Check("win2025", 3389, "aa11").Status);
        var (status, known) = _certificates.Check("Win2025", 3389, "BB22");
        Assert.Equal(HostKeyStatus.Changed, status);
        Assert.Equal("AA11", known?.Fingerprint);
        Assert.Equal("Win2025", known?.Subject);
    }

    [Fact]
    public void Certificates_are_kept_apart_from_ssh_keys()
    {
        new KnownHostsService(_database).Trust("server", 3389, "ssh-ed25519", "abc");

        Assert.Equal(HostKeyStatus.New, _certificates.Check("server", 3389, "abc").Status);
    }

    [Fact]
    public void Trusting_a_changed_certificate_replaces_the_old_one()
    {
        _certificates.Trust("server", 3389, Cert("AA11"));
        _certificates.Trust("server", 3389, Cert("BB22"));

        Assert.Equal(HostKeyStatus.Trusted, _certificates.Check("server", 3389, "BB22").Status);
        Assert.Equal(HostKeyStatus.Changed, _certificates.Check("server", 3389, "AA11").Status);
    }

    [Fact]
    public void A_new_certificate_explains_itself_and_shows_the_fingerprint()
    {
        var message = SessionPrompts.Message(new CertificateCheck("Win2025", 3389, Cert("AA11"), "Win2025",
            DateTime.Today, "its certificate is self-signed (the server made it itself)", HostKeyStatus.New, null));

        Assert.Contains("self-signed", message);
        Assert.Contains("AA11", message);
        Assert.Contains("Nothing has been sent", message);
    }

    [Fact]
    public void A_changed_certificate_is_a_loud_warning_showing_both()
    {
        var message = SessionPrompts.Message(new CertificateCheck("Win2025", 3389, Cert("BB22"), "Win2025",
            DateTime.Today, "its certificate is self-signed", HostKeyStatus.Changed, Cert("AA11", monthsLeft: 4)));

        Assert.StartsWith("WARNING", message);
        Assert.Contains("AA11", message);
        Assert.Contains("BB22", message);
        Assert.Contains("not the usual renewal", message);
    }

    [Fact]
    public void A_change_when_the_old_certificate_ran_out_reads_as_the_usual_renewal()
    {
        var message = SessionPrompts.Message(new CertificateCheck("Win2025", 3389, Cert("BB22"), "Win2025",
            DateTime.Today, "its certificate is self-signed", HostKeyStatus.Changed, Cert("AA11", monthsLeft: 0)));

        Assert.Contains("looks like the usual renewal", message);
    }
}
