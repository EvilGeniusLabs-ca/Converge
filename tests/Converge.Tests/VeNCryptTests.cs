using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MarcusW.VncClient;
using MarcusW.VncClient.Protocol;
using MarcusW.VncClient.Protocol.Implementation.SecurityTypes;
using MarcusW.VncClient.Protocol.Implementation.Services.Transports;
using MarcusW.VncClient.Protocol.SecurityTypes;
using MarcusW.VncClient.Security;
using Microsoft.Extensions.Logging.Abstractions;

namespace Converge.Tests;

// VeNCrypt's X509 types (Decisions.md: VNC encryption), against a fake server on
// loopback that goes as far as the login
public class VeNCryptTests
{
    [Fact]
    public void Account_login_comes_first_with_a_user_name()
    {
        uint[] offered = [VeNCryptSecurityType.X509None, VeNCryptSecurityType.X509Vnc, VeNCryptSecurityType.X509Plain];
        Assert.Equal(VeNCryptSecurityType.X509Plain, VeNCryptSecurityType.Choose(offered, haveUsername: true));
        Assert.Equal(VeNCryptSecurityType.X509Vnc, VeNCryptSecurityType.Choose(offered, haveUsername: false));
    }

    [Fact]
    public void Account_login_is_not_used_without_a_user_name()
    {
        Assert.Null(VeNCryptSecurityType.Choose([VeNCryptSecurityType.X509Plain], haveUsername: false));
        Assert.Equal(VeNCryptSecurityType.X509None, VeNCryptSecurityType.Choose([VeNCryptSecurityType.X509Plain, VeNCryptSecurityType.X509None], haveUsername: false));
    }

    [Fact]
    public void Anonymous_tls_types_are_not_chosen()
    {
        // Plain, TLSNone, TLSVnc, TLSPlain, and VncAuth as a VeNCrypt type
        Assert.Null(VeNCryptSecurityType.Choose([256, 257, 258, 259, 2], haveUsername: true));
    }

    [Fact]
    public async Task A_server_with_only_TLSVnc_ends_in_VeNCryptUnusable()
    {
        await using var server = new FakeServer([258, 2]);
        var error = await Assert.ThrowsAsync<VeNCryptUnusableException>(() => server.ConnectAsync());
        Assert.Contains("TLSVnc", error.Message);
    }

    [Fact]
    public async Task Without_VeNCrypt_the_plain_password_is_chosen()
    {
        await using var server = new FakeServer([261]);
        var login = await Assert.ThrowsAsync<LoginReached>(() => server.ConnectAsync(allowVeNCrypt: false));
        Assert.Equal("VncAuth", login.SecurityType);
        Assert.Equal(2, server.Chosen);
    }

    [Fact]
    public async Task X509Vnc_checks_the_certificate_then_asks_for_the_password_inside_TLS()
    {
        await using var server = new FakeServer([258, 261]);
        string? seen = null;
        var login = await Assert.ThrowsAsync<LoginReached>(() => server.ConnectAsync(validate: (_, cert, _, _) => { seen = cert?.GetCertHashString(); return true; }));
        // The challenge the password answers was sent inside TLS
        Assert.Equal(nameof(PasswordAuthenticationInputRequest), login.Request);
        Assert.Equal(server.Certificate.GetCertHashString(), seen);
        Assert.Equal(VeNCryptSecurityType.X509Vnc, server.SubType);
    }

    [Fact]
    public async Task X509Plain_asks_for_the_account_password()
    {
        await using var server = new FakeServer([261, 262]);
        var login = await Assert.ThrowsAsync<LoginReached>(() => server.ConnectAsync(username: "richard", validate: (_, _, _, _) => true));
        Assert.Equal(nameof(AccountPasswordAuthenticationInputRequest), login.Request);
        Assert.Equal(VeNCryptSecurityType.X509Plain, server.SubType);
    }

    [Fact]
    public async Task A_refused_certificate_stops_before_any_login()
    {
        // A login would end in LoginReached instead
        await using var server = new FakeServer([261]);
        await Assert.ThrowsAsync<AuthenticationException>(() => server.ConnectAsync(validate: (_, _, _, _) => false));
    }

    // Thrown by the handler when the login asks for a password - as far as the
    // fake server goes
    private sealed class LoginReached(string securityType, string request) : Exception
    {
        public string SecurityType { get; } = securityType;
        public string Request { get; } = request;
    }

    private sealed class StopAtLogin : IAuthenticationHandler
    {
        public Task<TInput> ProvideAuthenticationInputAsync<TInput>(RfbConnection connection, ISecurityType securityType, IAuthenticationInputRequest<TInput> request)
            where TInput : class, IAuthenticationInput =>
            throw new LoginReached(securityType.Name, request.GetType().Name);
    }

    // RFB 3.8 offering VeNCrypt (19) and VncAuth (2); VeNCrypt 0.2 with the given
    // types; TLS with a self-signed certificate for a picked X509 type
    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly uint[] _types;
        private readonly Task _serving;

        public X509Certificate2 Certificate { get; }
        public int Chosen { get; private set; }
        public uint SubType { get; private set; }

        public FakeServer(uint[] types)
        {
            _types = types;
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=fake", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
            // Windows' TLS needs the key in a store-backed form, not an ephemeral one
            Certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
            _listener.Start();
            _serving = ServeAsync();
        }

        public Task ConnectAsync(bool allowVeNCrypt = true, string? username = null, RemoteCertificateValidationCallback? validate = null) =>
            new VncClient(NullLoggerFactory.Instance).ConnectAsync(new ConnectParameters
            {
                TransportParameters = new TcpTransportParameters { Host = "127.0.0.1", Port = ((IPEndPoint)_listener.LocalEndpoint).Port },
                AuthenticationHandler = new StopAtLogin(),
                MaxReconnectAttempts = 0,
                AllowVeNCrypt = allowVeNCrypt,
                Username = username,
                ServerCertificateValidation = validate
            });

        private async Task ServeAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                await stream.WriteAsync(Encoding.ASCII.GetBytes("RFB 003.008\n"));
                await ReadAsync(stream, 12);
                await stream.WriteAsync(new byte[] { 2, 19, 2 });
                Chosen = (await ReadAsync(stream, 1))[0];
                if (Chosen == 2)
                    await stream.WriteAsync(new byte[16]);
                if (Chosen != 19)
                {
                    await ReadAsync(stream, 1);
                    return;
                }
                await stream.WriteAsync(new byte[] { 0, 2 });
                await ReadAsync(stream, 2);
                var list = new byte[2 + _types.Length * 4];
                list[0] = 0;
                list[1] = (byte)_types.Length;
                for (var i = 0; i < _types.Length; i++)
                    BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(2 + i * 4), _types[i]);
                await stream.WriteAsync(list);
                SubType = BinaryPrimitives.ReadUInt32BigEndian(await ReadAsync(stream, 4));
                await stream.WriteAsync(new byte[] { 1 });
                using var tls = new SslStream(stream);
                await tls.AuthenticateAsServerAsync(Certificate);
                if (SubType == VeNCryptSecurityType.X509Vnc)
                    await tls.WriteAsync(new byte[16]);
                await ReadAsync(tls, 1);
            }
            catch (Exception)
            {
                // The client hung up - the tests look at what got this far
            }
        }

        private static async Task<byte[]> ReadAsync(Stream stream, int count)
        {
            var buffer = new byte[count];
            await stream.ReadExactlyAsync(buffer);
            return buffer;
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await Task.WhenAny(_serving, Task.Delay(2000));
            Certificate.Dispose();
        }
    }
}
