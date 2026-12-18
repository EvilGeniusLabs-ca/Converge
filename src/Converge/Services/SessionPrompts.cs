using System.Threading.Tasks;
using Avalonia.Threading;
using Converge.Data.Services;
using Converge.Sessions;

namespace Converge.Services
{
    // Answers a session's questions with the app's dialogs. Sessions ask from a
    // background thread; the dialogs are shown on the UI thread.
    public sealed class SessionPrompts : ISessionPrompts
    {
        private readonly IDialogService _dialogs;

        public SessionPrompts(IDialogService dialogs) => _dialogs = dialogs;

        public Task<bool> TrustHostKeyAsync(HostKeyCheck check) =>
            Dispatcher.UIThread.InvokeAsync(() => _dialogs.ConfirmAsync(Message(check)));

        public Task<bool> TrustCertificateAsync(CertificateCheck check) =>
            Dispatcher.UIThread.InvokeAsync(() => _dialogs.ConfirmAsync(Message(check)));

        // Plain words: what happened, what is normal, what to do (Decisions.md, RDP
        // server certificates - the user decides, and understands what they decide)
        public static string Message(CertificateCheck check)
        {
            var server = check.Port == 3389 ? check.Host : $"{check.Host}:{check.Port}";
            var shown =
                $"Issued to: {check.Certificate.Subject}\n" +
                $"Issued by: {check.Issuer}\n" +
                $"Valid: {check.ValidFrom:yyyy-MM-dd} to {check.Certificate.ValidUntil:yyyy-MM-dd}\n" +
                $"Fingerprint (SHA-256): {check.Certificate.Fingerprint}";

            if (check.Status == HostKeyStatus.Changed && check.Known is { } known)
            {
                var renewal = known.ValidUntil < DateTime.Now.AddDays(30)
                    ? $"The old certificate ran out on {known.ValidUntil:yyyy-MM-dd}, so this looks like the usual renewal."
                    : $"The old certificate was still valid until {known.ValidUntil:yyyy-MM-dd}, so this is not the usual renewal - make sure you know why it changed.";
                return $"WARNING: the certificate for {server} has CHANGED since you last connected.\n\n" +
                       "Windows replaces its own Remote Desktop certificate about every six months, so a change around " +
                       "the old one's end date is normal. " + renewal + "\n\n" +
                       "If you cannot explain the change, someone may be intercepting the connection - do not connect.\n\n" +
                       $"Before: {known}\n\nNow:\n{shown}\n\n" +
                       "Trust the new certificate and connect? Nothing has been sent to the server yet.";
            }

            return $"Converge has not connected to {server} before, and this computer cannot confirm the server's identity: " +
                   $"{check.Problems}.\n\n" +
                   "That is normal for most Remote Desktop servers: unless someone installs a certificate, Windows makes its own. " +
                   "Trusting it means Converge will recognise this server from now on and warn you if its certificate ever changes.\n\n" +
                   $"{shown}\n\n" +
                   "If you can, check the fingerprint against the server. Trust this certificate and connect? " +
                   "Nothing has been sent to the server yet.";
        }

        public Task<PasswordReply?> AskPasswordAsync(string title, string prompt) =>
            Dispatcher.UIThread.InvokeAsync(() => _dialogs.PromptConnectionPasswordAsync(title, prompt));

        public static string Message(HostKeyCheck check)
        {
            var shown = KnownHostsService.Describe(check.KeyType, check.Fingerprint);
            var server = check.Port == 22 ? check.Host : $"{check.Host}:{check.Port}";
            return check.Status == HostKeyStatus.Changed
                ? $"WARNING: the key for {server} has CHANGED.\n\n" +
                  $"Before: {check.KnownKey}\nNow: {shown}\n\n" +
                  "If the server was reinstalled or its keys were replaced, this is expected. " +
                  "Otherwise someone may be intercepting the connection - do not connect.\n\n" +
                  "Trust the new key and connect?"
                : $"This is the first connection to {server}.\n\nIts key is:\n{shown}\n\n" +
                  "If you can, check this matches the server before trusting it. Trust it and connect?";
        }
    }
}
