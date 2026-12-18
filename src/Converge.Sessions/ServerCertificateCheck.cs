using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Converge.Data.Services;
using Microsoft.Extensions.Logging;

namespace Converge.Sessions
{
    // Checks the certificate a server presents during the TLS handshake, before any
    // credentials are sent - RDP and VNC alike (Decisions.md: RDP server
    // certificates; VNC encryption). A certificate the system vouches for (trusted
    // authority, matching name) is accepted as mstsc does; anything else is checked
    // against the ones the user trusted, and a new or changed one is put to the user.
    // One per connection attempt: Refused says whether the user turned it down.
    public sealed class ServerCertificateCheck(string name, string host, int port, ServerCertificatesService certificates, ISessionPrompts prompts, ILogger log)
    {
        public bool Refused { get; private set; }

        // A RemoteCertificateValidationCallback
        public bool Validate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
        {
            if (certificate is null)
                return false;
            if (errors == SslPolicyErrors.None)
                return true;

            using var cert = new X509Certificate2(certificate);
            var shown = new ServerCertificate(cert.GetCertHashString(HashAlgorithmName.SHA256), cert.GetNameInfo(X509NameType.SimpleName, false), cert.NotAfter);

            var (status, known) = certificates.Check(host, port, shown.Fingerprint);
            log.LogDebug("{Name}: certificate {Subject} {Fingerprint} ({Errors}), {Status}", name, shown.Subject, shown.Fingerprint, errors.ToString(), status.ToString());
            if (status == HostKeyStatus.Trusted)
                return true;

            var check = new CertificateCheck(host, port, shown, cert.GetNameInfo(X509NameType.SimpleName, true),
                cert.NotBefore, Problems(cert, chain, errors, host), status, known);
            var trusted = prompts.TrustCertificateAsync(check).GetAwaiter().GetResult();
            if (trusted)
                certificates.Trust(host, port, shown);
            else
                Refused = true;
            log.LogInformation("{Name}: {Status} certificate {Decision}", name, status.ToString(), trusted ? "trusted" : "refused");
            return trusted;
        }

        // Why the system could not vouch for the certificate, in words
        private static string Problems(X509Certificate2 cert, X509Chain? chain, SslPolicyErrors errors, string host)
        {
            var problems = new List<string>();
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors))
            {
                var statuses = chain?.ChainStatus.Select(s => s.Status) ?? [];
                if (cert.Subject == cert.Issuer)
                    problems.Add("its certificate is self-signed (the server made it itself)");
                else
                    problems.Add("its certificate is not from an authority this computer trusts");
                if (statuses.Contains(X509ChainStatusFlags.NotTimeValid))
                    problems.Add("it has expired or is not yet valid");
            }
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                problems.Add($"it is issued to {cert.GetNameInfo(X509NameType.SimpleName, false)}, not {host}");
            return string.Join(", and ", problems);
        }
    }
}
