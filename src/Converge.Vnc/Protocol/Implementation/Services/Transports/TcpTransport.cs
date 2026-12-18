using System;
using System.IO;
using System.Net.Sockets;

namespace MarcusW.VncClient.Protocol.Implementation.Services.Transports
{
    /// <summary>
    /// A transport which provides a stream for communication over a plain TCP connection.
    /// </summary>
    public sealed class TcpTransport : ITransport
    {
        private readonly TcpClient _tcpClient;
        private readonly Utils.CountingStream _stream;

        /// <inhertitdoc />
        public Stream Stream => _stream;

        /// <inhertitdoc />
        public bool IsEncrypted => false;

        /// <summary>
        /// Initializes a new instance of the <see cref="TcpTransport"/>.
        /// </summary>
        /// <param name="tcpClient">The tcp client.</param>
        /// <param name="measure">Converge: told of every read, if given.</param>
        public TcpTransport(TcpClient tcpClient, IStreamMeasure? measure = null)
        {
            _tcpClient = tcpClient ?? throw new ArgumentNullException(nameof(tcpClient));
            _stream = new Utils.CountingStream(tcpClient.GetStream(), measure);
        }

        /// <inhertitdoc />
        public void Dispose()
        {
            // Converge: a close on purpose - reads and writes cut off by it end
            // quietly (CountingStream)
            _stream.Closing = true;
            _tcpClient.Dispose();
        }
    }
}
