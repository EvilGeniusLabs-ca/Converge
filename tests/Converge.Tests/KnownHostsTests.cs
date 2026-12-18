using Converge.Data.Services;
using Converge.Services;
using Converge.Sessions;

namespace Converge.Tests;

// Converge's known_hosts: which server keys the user has trusted
public sealed class KnownHostsTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly KnownHostsService _hosts;

    public KnownHostsTests() => _hosts = new KnownHostsService(_database);

    public void Dispose() => _database.Dispose();

    [Fact]
    public void A_host_is_new_then_trusted_then_changed_when_its_key_differs()
    {
        Assert.Equal(HostKeyStatus.New, _hosts.Check("Beelink", 22, "ssh-ed25519", "abc").Status);

        _hosts.Trust("Beelink", 22, "ssh-ed25519", "abc");

        Assert.Equal(HostKeyStatus.Trusted, _hosts.Check("beelink", 22, "ssh-ed25519", "abc").Status);
        var (status, known) = _hosts.Check("Beelink", 22, "ssh-ed25519", "xyz");
        Assert.Equal(HostKeyStatus.Changed, status);
        Assert.Equal("ssh-ed25519 SHA256:abc", known);
    }

    [Fact]
    public void Each_port_is_its_own_host()
    {
        _hosts.Trust("server", 22, "ssh-ed25519", "abc");

        Assert.Equal(HostKeyStatus.New, _hosts.Check("server", 2222, "ssh-ed25519", "abc").Status);
    }

    [Fact]
    public void Trusting_a_changed_key_replaces_the_old_one()
    {
        _hosts.Trust("server", 22, "ssh-ed25519", "abc");
        _hosts.Trust("server", 22, "ssh-ed25519", "xyz");

        Assert.Equal(HostKeyStatus.Trusted, _hosts.Check("server", 22, "ssh-ed25519", "xyz").Status);
        Assert.Equal(HostKeyStatus.Changed, _hosts.Check("server", 22, "ssh-ed25519", "abc").Status);
    }

    [Fact]
    public void A_changed_key_is_a_loud_warning_showing_both_keys()
    {
        var message = SessionPrompts.Message(new HostKeyCheck(
            "server", 22, "ssh-ed25519", "xyz", HostKeyStatus.Changed, "ssh-ed25519 SHA256:abc"));

        Assert.StartsWith("WARNING", message);
        Assert.Contains("SHA256:abc", message);
        Assert.Contains("SHA256:xyz", message);
    }
}
