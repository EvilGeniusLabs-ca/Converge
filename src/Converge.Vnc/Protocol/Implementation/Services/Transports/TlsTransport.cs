using System.IO;
using System.Net.Security;

namespace MarcusW.VncClient.Protocol.Implementation.Services.Transports
{
    // Converge: TLS inside another transport, built by VeNCrypt's X509 types. The
    // rest of the session talks through it in place of the plain TCP transport.
    public sealed class TlsTransport : ITransport
    {
        private readonly ITransport _inner;
        private readonly SslStream _tls;

        public Stream Stream => _tls;

        public bool IsEncrypted => true;

        public TlsTransport(ITransport inner, SslStream tls)
        {
            _inner = inner;
            _tls = tls;
        }

        // The TCP connection first: that ends a read blocked inside TLS quietly
        // (CountingStream), and SslStream is then disposed with nothing in flight
        public void Dispose()
        {
            _inner.Dispose();
            _tls.Dispose();
        }
    }
}
