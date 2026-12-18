using System.Text;
using Converge.Data;
using Converge.Data.Services;
using Renci.SshNet;
using Renci.SshNet.Common;
using Microsoft.Extensions.Logging;

namespace Converge.Sessions
{
    // An SSH shell. SSH.NET does the connection; this passes the shell's output
    // out as bytes and the user's keystrokes and window size in, and knows nothing
    // about how the terminal is drawn (the app wires it to a terminal control -
    // SvcSystems.UI.Terminal, Decisions.md 2026-09-30).
    //
    // Credentials are decrypted by the vault only here, at the moment of use. The
    // server's key is checked against the ones already trusted; a new or changed
    // key is put to the user before anything is sent.
    public sealed class SshSession : Session
    {
        public const string TerminalType = "xterm-256color";

        private readonly Vault _vault;
        private readonly KnownHostsService _knownHosts;
        private readonly ISessionPrompts _prompts;

        private SshClient? _client;
        private ShellStream? _shell;
        private CancellationTokenSource? _reading;
        private bool _hostKeyRefused;

        // The terminal's size, kept so the shell opens at the right size and follows
        // it afterwards
        private uint _columns = 120, _rows = 32, _width, _height;

        public SshSession(Connection connection, Vault vault, KnownHostsService knownHosts, ISessionPrompts prompts, ILogger? logger = null)
            : base(connection, logger)
        {
            _vault = vault;
            _knownHosts = knownHosts;
            _prompts = prompts;
        }

        // Shell output, on a background thread, in the order it arrived
        public event Action<byte[]>? OutputReceived;

        public void Send(ReadOnlyMemory<byte> data)
        {
            if (_shell is { CanWrite: true } shell)
            {
                Log.LogTrace("{Name}: sent {Bytes} bytes", Connection.Name, data.Length);
                shell.Write(data.ToArray(), 0, data.Length);
                shell.Flush();
            }
        }

        // Ctrl+plus and Ctrl+minus, and the session menu: the terminal's text a
        // point bigger or smaller, at once, remembered for this connection
        // (appearance.md: SSH). Back at the default it is no longer an override, so
        // a later change to the default reaches it.
        public const double SmallestFontSize = 6, LargestFontSize = 48;

        public Task ChangeFontSizeAsync(int steps)
        {
            var size = Math.Clamp(Math.Round(Appearance.TerminalFontSize) + steps, SmallestFontSize, LargestFontSize);
            if (size == Appearance.TerminalFontSize)
                return Task.CompletedTask;
            var defaultSize = AppearanceService.BuiltIn.TerminalFontSize;
            Log.LogDebug("{Name}: terminal font size {Size}", Connection.Name, size);
            return ChangeAppearanceAsync(c => c.TerminalFontSize = size == defaultSize ? null : size);
        }

        public void Resize(int columns, int rows, double width, double height)
        {
            if (columns <= 0 || rows <= 0)
                return;
            (_columns, _rows, _width, _height) = ((uint)columns, (uint)rows, (uint)Math.Max(0, width), (uint)Math.Max(0, height));
            Log.LogDebug("{Name}: terminal {Columns}x{Rows}", Connection.Name, columns, rows);
            _shell?.ChangeWindowSize(_columns, _rows, _width, _height);
        }

        protected override async Task OnConnectAsync(CancellationToken cancellationToken)
        {
            var info = await ConnectionInfoAsync();
            var client = new SshClient(info) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
            client.HostKeyReceived += (_, e) => e.CanTrust = TrustHostKey(e);
            client.ErrorOccurred += (_, e) =>
            {
                Log.LogDebug(e.Exception, "{Name}: SSH error", Connection.Name);
                Ended(e.Exception.Message);
            };

            _hostKeyRefused = false;
            try
            {
                // Off the UI thread: the host key question blocks SSH.NET's thread
                // while the app shows a dialog on the UI thread
                await Task.Run(() => client.ConnectAsync(cancellationToken), cancellationToken);
            }
            catch when (_hostKeyRefused)
            {
                client.Dispose();
                throw new InvalidOperationException("The server's key was not trusted, so Converge did not connect.");
            }
            catch
            {
                client.Dispose();
                throw;
            }

            _client = client;
            Log.LogDebug("{Name}: {ServerVersion}, {Cipher}, host key {KeyType}", Connection.Name,
                client.ConnectionInfo.ServerVersion, client.ConnectionInfo.CurrentServerEncryption, client.ConnectionInfo.CurrentHostKeyAlgorithm);
            _shell = client.CreateShellStream(TerminalType, _columns, _rows, _width, _height, 65536);
            _reading = new CancellationTokenSource();
            _ = ReadAsync(_shell, client, _reading.Token);
        }

        protected override Task OnDisconnectAsync()
        {
            Close();
            return Task.CompletedTask;
        }

        // Password login with no saved password: asked before the tab is made
        protected override PasswordPrompt? PasswordNeededFirst()
        {
            var c = Connection;
            return c.AuthType != "Key File" && _vault.DecryptOptional(c.Password) is null
                ? new PasswordPrompt(_prompts, $"Connect to {c.Name}", $"Password for {c.Username}@{c.Host}:")
                : null;
        }

        private async Task<ConnectionInfo> ConnectionInfoAsync()
        {
            var c = Connection;
            AuthenticationMethod method;
            if (c.AuthType == "Key File")
            {
                if (string.IsNullOrWhiteSpace(c.KeyFilePath))
                    throw new InvalidOperationException("No private key file is set for this connection.");
                var passphrase = _vault.DecryptOptional(c.KeyPassphrase);
                var key = string.IsNullOrEmpty(passphrase) ? new PrivateKeyFile(c.KeyFilePath) : new PrivateKeyFile(c.KeyFilePath, passphrase);
                method = new PrivateKeyAuthenticationMethod(c.Username, key);
            }
            else
            {
                var password = _vault.DecryptOptional(c.Password)
                               ?? await AskPasswordAsync(_prompts, $"Connect to {c.Name}", $"Password for {c.Username}@{c.Host}:")
                               ?? throw new OperationCanceledException("No password was given.");
                return new ConnectionInfo(c.Host, c.Port, c.Username,
                    new PasswordAuthenticationMethod(c.Username, password),
                    KeyboardInteractive(c.Username, password));
            }
            return new ConnectionInfo(c.Host, c.Port, c.Username, method);
        }

        // Many servers ask for a password through keyboard-interactive rather than
        // plain password authentication; answer their prompts with the same password.
        private static KeyboardInteractiveAuthenticationMethod KeyboardInteractive(string user, string password)
        {
            var method = new KeyboardInteractiveAuthenticationMethod(user);
            method.AuthenticationPrompt += (_, e) =>
            {
                foreach (var prompt in e.Prompts)
                    prompt.Response = password;
            };
            return method;
        }

        private bool TrustHostKey(HostKeyEventArgs e)
        {
            var host = Connection.Host;
            var port = Connection.Port;
            var (status, known) = _knownHosts.Check(host, port, e.HostKeyName, e.FingerPrintSHA256);
            Log.LogDebug("{Name}: host key {KeyType} {Fingerprint}, {Status}", Connection.Name, e.HostKeyName, e.FingerPrintSHA256, status.ToString());
            if (status == HostKeyStatus.Trusted)
                return true;

            var trusted = _prompts.TrustHostKeyAsync(new HostKeyCheck(host, port, e.HostKeyName, e.FingerPrintSHA256, status, known))
                .GetAwaiter().GetResult();
            if (trusted)
                _knownHosts.Trust(host, port, e.HostKeyName, e.FingerPrintSHA256);
            else
                _hostKeyRefused = true;
            Log.LogInformation("{Name}: {Status} host key {Decision}", Connection.Name, status.ToString(), trusted ? "trusted" : "refused");
            return trusted;
        }

        private async Task ReadAsync(ShellStream shell, SshClient client, CancellationToken token)
        {
            var buffer = new byte[16384];
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var read = await shell.ReadAsync(buffer, token);
                    if (read == 0)
                        break;
                    Log.LogTrace("{Name}: received {Bytes} bytes", Connection.Name, read);
                    OutputReceived?.Invoke(buffer.AsSpan(0, read).ToArray());
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.LogDebug(ex, "{Name}: reading the shell failed", Connection.Name);
                if (!token.IsCancellationRequested)
                    Ended(ex.Message);
                return;
            }

            if (token.IsCancellationRequested)
                return;

            // The shell ended while the connection was still up: the user typed exit
            // or logged out. Anything else is a dropped connection.
            if (client.IsConnected)
                Exited();
            else
                Ended("The connection was lost.");
            Close();
        }

        private void Close()
        {
            _reading?.Cancel();
            _shell?.Dispose();
            _shell = null;
            _client?.Dispose();
            _client = null;
        }

        // Text sent as keystrokes, e.g. a paste
        public void Send(string text) => Send(Encoding.UTF8.GetBytes(text));
    }
}
