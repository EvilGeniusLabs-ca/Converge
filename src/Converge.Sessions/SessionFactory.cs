using Converge.Data;
using Converge.Data.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Sessions
{
    // Makes the right kind of session for a connection's protocol.
    public interface ISessionFactory
    {
        Session Create(Connection connection);
    }

    // SSH, RDP and VNC (Decisions.md, 2026-09-30: SSH, then RDP, then VNC); Mac is
    // macOS Screen Sharing over VNC. Anything else gets a placeholder.
    public sealed class SessionFactory(Vault vault, KnownHostsService knownHosts, ServerCertificatesService certificates, ConnectionService connections, ISessionPrompts prompts, ILoggerFactory? loggers = null) : ISessionFactory
    {
        private readonly ILoggerFactory _loggers = loggers ?? NullLoggerFactory.Instance;

        public Session Create(Connection connection) => connection.Protocol switch
        {
            "SSH" => new SshSession(connection, vault, knownHosts, prompts, _loggers.CreateLogger<SshSession>())
                { SavePassword = SavePasswordAsync, SaveAppearance = connections.SetAppearanceAsync },
            "RDP" => new RdpSession(connection, vault, certificates, connections, prompts, _loggers.CreateLogger<RdpSession>())
                { SavePassword = SavePasswordAsync, SaveAppearance = connections.SetAppearanceAsync },
            "VNC" or "Mac" => new VncSession(connection, vault, certificates, prompts, _loggers)
                { SavePassword = SavePasswordAsync, SaveAppearance = connections.SetAppearanceAsync },
            _ => new PlaceholderSession(connection)
        };

        // Encrypted through the Vault, into the database and the open connection,
        // so the next connect uses it
        private async Task SavePasswordAsync(Connection connection, string password)
        {
            var encrypted = vault.Encrypt(password);
            await connections.SetPasswordAsync(connection.Id, encrypted).ConfigureAwait(false);
            connection.Password = encrypted;
        }
    }
}
