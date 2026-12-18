using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MarcusW.VncClient.Utils
{
    // Converge: the TCP connection's stream as the session sees it. It reports
    // every read from it and how long the read waited, so the session can show how
    // much the server sends and how long it waits on the network (StreamStats,
    // 2026-10-02 and 2026-10-08), and it keeps a deliberate close quiet: once Closing
    // is set, a read or write that fails because the connection was closed ends
    // the stream (a read returns 0, a write is dropped) instead of throwing. The
    // receive thread sits in a blocking read that only closing the socket can end;
    // with TLS that failure would pass up through SslStream, and the debugger
    // stops on every such close (2026-10-07). Failures before Closing still throw.
    public sealed class CountingStream(Stream inner, IStreamMeasure? measure) : Stream
    {
        // Set just before the connection is closed on purpose
        public volatile bool Closing;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            try
            {
                var started = Stopwatch.GetTimestamp();
                return Count(inner.Read(buffer), started);
            }
            catch (Exception ex) when (Closing && IsClosed(ex))
            {
                return 0;
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                var started = Stopwatch.GetTimestamp();
                return Count(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false), started);
            }
            catch (Exception ex) when (Closing && IsClosed(ex))
            {
                return 0;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            try
            {
                inner.Write(buffer);
            }
            catch (Exception ex) when (Closing && IsClosed(ex))
            {
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (Closing && IsClosed(ex))
            {
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
            try
            {
                inner.Flush();
            }
            catch (Exception ex) when (Closing && IsClosed(ex))
            {
            }
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.Run(Flush, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        // What a socket closed under a read or write fails with
        private static bool IsClosed(Exception ex) => ex is IOException or ObjectDisposedException;

        private int Count(int read, long started)
        {
            if (read > 0)
                measure?.Read(read, Stopwatch.GetElapsedTime(started));
            return read;
        }
    }
}
