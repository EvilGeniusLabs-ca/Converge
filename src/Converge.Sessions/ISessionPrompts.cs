using Converge.Data.Services;

namespace Converge.Sessions
{
    // A server's key as shown to the user, and what Converge knows about it
    public sealed record HostKeyCheck(string Host, int Port, string KeyType, string Fingerprint, HostKeyStatus Status, string? KnownKey);

    // An RDP or VNC server's certificate as shown to the user: why the system could not
    // vouch for it (Problems, in words), the certificate itself, and the one on
    // record when it has changed
    public sealed record CertificateCheck(string Host, int Port, ServerCertificate Certificate, string Issuer,
        DateTime ValidFrom, string Problems, HostKeyStatus Status, ServerCertificate? Known);

    // A password typed at the connect prompt, and whether the user ticked
    // "Remember this password" - saved only once the connect succeeds
    // (Decisions.md: Passwords typed at the prompt)
    public sealed record PasswordReply(string Password, bool Remember);

    // What a session may need to ask the user while connecting. The app answers
    // with dialogs; tests answer with fakes. Called from a background thread.
    public interface ISessionPrompts
    {
        // A server key that is new or has changed: trust it? False cancels the
        // connection.
        Task<bool> TrustHostKeyAsync(HostKeyCheck check);

        // A server certificate the system cannot vouch for, new or changed: trust it?
        // False cancels the connection before any credentials are sent.
        Task<bool> TrustCertificateAsync(CertificateCheck check);

        // No saved password: ask for one. Null cancels the connection.
        Task<PasswordReply?> AskPasswordAsync(string title, string prompt);
    }
}
