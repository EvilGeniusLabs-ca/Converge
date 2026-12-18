using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MarcusW.VncClient.Protocol.Implementation.Services.Transports;
using MarcusW.VncClient.Protocol.SecurityTypes;
using MarcusW.VncClient.Security;

namespace MarcusW.VncClient.Protocol.Implementation.SecurityTypes
{
    // Converge: VeNCrypt (security type 19) with its X509 types only - TLS whose
    // server certificate is checked, then a login inside it (Decisions.md: VNC
    // encryption). The anonymous TLS types (TLSNone, TLSVnc, TLSPlain) cannot show
    // which server answered and are not supported; a server offering nothing else
    // ends in VeNCryptUnusableException, and the caller connects again without
    // VeNCrypt.
    //
    // The exchange, after the client picks type 19: the server sends its VeNCrypt
    // version (U8 major, U8 minor), the client answers 0.2, the server acknowledges
    // (U8, 0 = accepted), sends its types (U8 count, U32 each), and the client sends
    // the one it picked (U32). For a TLS type the server then says yes (U8, 1), TLS
    // starts, and the login runs inside it. SecurityResult follows as usual.
    public class VeNCryptSecurityType : ISecurityType
    {
        public const uint X509None = 260;
        public const uint X509Vnc = 261;
        public const uint X509Plain = 262;

        private readonly RfbConnectionContext _context;

        public byte Id => (byte)WellKnownSecurityType.VeNCrypt;

        public string Name => "VeNCrypt";

        // Above VncAuth (10): an encrypted session whenever the server offers one
        public int Priority => 50;

        // The type used, once chosen: X509None, X509Vnc or X509Plain
        public uint? SubType { get; private set; }

        public VeNCryptSecurityType(RfbConnectionContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<AuthenticationResult> AuthenticateAsync(IAuthenticationHandler authenticationHandler, CancellationToken cancellationToken = default)
        {
            if (authenticationHandler == null)
                throw new ArgumentNullException(nameof(authenticationHandler));

            ITransport transport = _context.Transport ?? throw new InvalidOperationException("Cannot access transport for authentication.");
            var stream = transport.Stream;

            // Version: 0.2 is the one with U32 types, and the only one in use
            var version = await stream.ReadAllAsync(2, cancellationToken).ConfigureAwait(false);
            var (major, minor) = (version.Span[0], version.Span[1]);
            if (major != 0 || minor < 2)
                throw new VeNCryptUnusableException($"The server's VeNCrypt is version {major}.{minor}; Converge needs 0.2.");
            await stream.WriteAsync(new byte[] { 0, 2 }, cancellationToken).ConfigureAwait(false);
            if ((await stream.ReadAllAsync(1, cancellationToken).ConfigureAwait(false)).Span[0] != 0)
                throw new VeNCryptUnusableException("The server did not accept VeNCrypt version 0.2.");

            // The server's types, and the best one Converge supports
            int count = (await stream.ReadAllAsync(1, cancellationToken).ConfigureAwait(false)).Span[0];
            var bytes = await stream.ReadAllAsync(count * 4, cancellationToken).ConfigureAwait(false);
            var offered = new List<uint>();
            for (var i = 0; i < count; i++)
                offered.Add(BinaryPrimitives.ReadUInt32BigEndian(bytes.Span.Slice(i * 4, 4)));
            var username = _context.Connection.Parameters.Username;
            var subType = Choose(offered, !string.IsNullOrEmpty(username))
                          ?? throw new VeNCryptUnusableException($"The server's VeNCrypt offers no type Converge supports ({string.Join(", ", offered.Select(NameOf))}).");
            var picked = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(picked, subType);
            await stream.WriteAsync(picked, cancellationToken).ConfigureAwait(false);
            if ((await stream.ReadAllAsync(1, cancellationToken).ConfigureAwait(false)).Span[0] != 1)
                throw new HandshakeFailedException($"The server refused VeNCrypt {NameOf(subType)}.");
            SubType = subType;

            // TLS, with the server's certificate checked before anything else is sent
            var tls = new SslStream(stream, leaveInnerStreamOpen: true);
            var tunnel = new TlsTransport(transport, tls);
            try
            {
                var host = (_context.Connection.Parameters.TransportParameters as TcpTransportParameters)?.Host ?? "";
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = host,
                    RemoteCertificateValidationCallback = _context.Connection.Parameters.ServerCertificateValidation
                }, cancellationToken).ConfigureAwait(false);

                // The login, inside TLS
                switch (subType)
                {
                    case X509Vnc:
                    {
                        var challenge = await tls.ReadAllAsync(16, cancellationToken).ConfigureAwait(false);
                        var input = await authenticationHandler
                            .ProvideAuthenticationInputAsync(_context.Connection, this, new PasswordAuthenticationInputRequest()).ConfigureAwait(false);
                        var response = VncAuthenticationSecurityType.CreateChallengeResponse(challenge, Encoding.UTF8.GetBytes(input.Password));
                        await tls.WriteAsync(response, cancellationToken).ConfigureAwait(false);
                        break;
                    }
                    case X509Plain:
                    {
                        var input = await authenticationHandler
                            .ProvideAuthenticationInputAsync(_context.Connection, this, new AccountPasswordAuthenticationInputRequest(username!)).ConfigureAwait(false);
                        var user = Encoding.UTF8.GetBytes(username!);
                        var password = Encoding.UTF8.GetBytes(input.Password);
                        var message = new byte[8 + user.Length + password.Length];
                        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(0, 4), (uint)user.Length);
                        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(4, 4), (uint)password.Length);
                        user.CopyTo(message, 8);
                        password.CopyTo(message, 8 + user.Length);
                        await tls.WriteAsync(message, cancellationToken).ConfigureAwait(false);
                        break;
                    }
                }
            }
            catch
            {
                tls.Dispose();
                throw;
            }

            return new AuthenticationResult(tunnel, expectSecurityResult: true);
        }

        public Task ReadServerInitExtensionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        // With a user name, the account login comes first; without one it cannot be
        // used. Then the VNC password, then no login at all (still encrypted).
        public static uint? Choose(IReadOnlyCollection<uint> offered, bool haveUsername)
        {
            uint[] order = haveUsername ? [X509Plain, X509Vnc, X509None] : [X509Vnc, X509None];
            foreach (var type in order)
                if (offered.Contains(type))
                    return type;
            return null;
        }

        public static string NameOf(uint type) => type switch
        {
            256 => "Plain",
            257 => "TLSNone",
            258 => "TLSVnc",
            259 => "TLSPlain",
            X509None => "X509None",
            X509Vnc => "X509Vnc",
            X509Plain => "X509Plain",
            _ => type.ToString()
        };
    }
}
