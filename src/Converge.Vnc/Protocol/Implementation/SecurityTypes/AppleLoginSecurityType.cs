using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MarcusW.VncClient.Protocol.SecurityTypes;
using MarcusW.VncClient.Security;

namespace MarcusW.VncClient.Protocol.Implementation.SecurityTypes
{
    // Converge: Apple's login for macOS Screen Sharing (security type 30, "Mac
    // OS X authentication", also used by Apple Remote Desktop). A Diffie-Hellman
    // exchange gives a key that protects the account name and password on the way;
    // the session itself is not encrypted (Decisions.md: Apple's login (type 30)
    // now). Offered only when the connection has a Username, since it logs in with
    // a macOS account.
    //
    // The exchange: the server sends the generator (U16), the key length in bytes
    // (U16), the prime (key length bytes) and its public value (key length bytes).
    // The client picks a private value, works out its public value and the shared
    // secret, and takes MD5 of the secret as an AES-128 key. The user name and
    // password go in a 128-byte block - 64 bytes each, each ending in a zero byte,
    // the rest random - encrypted with AES-128-ECB, then the client's public value.
    // SecurityResult follows as usual.
    public class AppleLoginSecurityType : ISecurityType
    {
        public const byte TypeId = 30;

        private readonly RfbConnectionContext _context;

        public byte Id => TypeId;

        public string Name => "Apple";

        // Above VncAuth (10), below VeNCrypt (50): it protects the password, not the
        // session
        public int Priority => 30;

        public AppleLoginSecurityType(RfbConnectionContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<AuthenticationResult> AuthenticateAsync(IAuthenticationHandler authenticationHandler, CancellationToken cancellationToken = default)
        {
            if (authenticationHandler == null)
                throw new ArgumentNullException(nameof(authenticationHandler));

            ITransport transport = _context.Transport ?? throw new InvalidOperationException("Cannot access transport for authentication.");
            var stream = transport.Stream;
            var username = _context.Connection.Parameters.Username
                           ?? throw new HandshakeFailedException("Apple's login needs a user name.");

            var header = await stream.ReadAllAsync(4, cancellationToken).ConfigureAwait(false);
            var generator = BinaryPrimitives.ReadUInt16BigEndian(header.Span);
            int keyLength = BinaryPrimitives.ReadUInt16BigEndian(header.Span.Slice(2));
            if (keyLength is < 16 or > 1024)
                throw new HandshakeFailedException($"Apple's login sent a key length of {keyLength} bytes.");
            var prime = (await stream.ReadAllAsync(keyLength, cancellationToken).ConfigureAwait(false)).ToArray();
            var serverPublic = (await stream.ReadAllAsync(keyLength, cancellationToken).ConfigureAwait(false)).ToArray();

            var input = await authenticationHandler
                .ProvideAuthenticationInputAsync(_context.Connection, this, new AccountPasswordAuthenticationInputRequest(username)).ConfigureAwait(false);

            var (clientPublic, encrypted) = Answer(generator, prime, serverPublic, username, input.Password);
            var message = new byte[encrypted.Length + clientPublic.Length];
            encrypted.CopyTo(message, 0);
            clientPublic.CopyTo(message, encrypted.Length);
            await stream.WriteAsync(message, cancellationToken).ConfigureAwait(false);

            return new AuthenticationResult();
        }

        public Task ReadServerInitExtensionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        // The client's public value (key length bytes) and the encrypted 128-byte
        // credentials block. Public for tests.
        public static (byte[] ClientPublic, byte[] Credentials) Answer(ushort generator, byte[] prime, byte[] serverPublic, string username, string password)
        {
            var keyLength = prime.Length;
            var p = new BigInteger(prime, isUnsigned: true, isBigEndian: true);
            var g = new BigInteger(generator);
            var y = new BigInteger(serverPublic, isUnsigned: true, isBigEndian: true);

            // A private value below the prime and above 1
            BigInteger x;
            do
            {
                x = new BigInteger(RandomNumberGenerator.GetBytes(keyLength), isUnsigned: true, isBigEndian: true) % p;
            } while (x < 2);

            var clientPublic = Fixed(BigInteger.ModPow(g, x, p), keyLength);
            var secret = Fixed(BigInteger.ModPow(y, x, p), keyLength);
            var key = MD5.HashData(secret);

            var block = RandomNumberGenerator.GetBytes(128);
            Put(block, 0, username);
            Put(block, 64, password);
            using var aes = Aes.Create();
            aes.Key = key;
            var credentials = aes.EncryptEcb(block, PaddingMode.None);
            return (clientPublic, credentials);
        }

        // A number as exactly length bytes, big-endian, zeros in front
        private static byte[] Fixed(BigInteger value, int length)
        {
            var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
            if (bytes.Length == length)
                return bytes;
            var result = new byte[length];
            bytes.CopyTo(result, length - bytes.Length);
            return result;
        }

        // UTF-8 text into a 64-byte field, ending in a zero byte; longer text is cut
        private static void Put(byte[] block, int offset, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var length = Math.Min(bytes.Length, 63);
            bytes.AsSpan(0, length).CopyTo(block.AsSpan(offset));
            block[offset + length] = 0;
        }
    }
}
